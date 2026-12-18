using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Filtering;
using UnityEngine.XR.Interaction.Toolkit.Interactors;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

/// <summary>
/// Квоффл — багровый мяч матча.
///   Waiting — лежит в сундуке, ждёт вбрасывания;
///   Free    — летит или катится (гравитация слабее обычной);
///   Held    — в руке у игрока в шлеме (кнопка хвата, можно лучом);
///   Carried — несёт бот (мяч следует за его рукой; игрок может выхватить его рукой или отобрать, подлетев вплотную).
/// Пас игроку в шлеме «волшебный»: подлетев, мяч зависает перед грудью, чтобы его было легко поймать.
/// </summary>
[RequireComponent(typeof(Rigidbody))]
[RequireComponent(typeof(XRGrabInteractable))]
public class Quaffle : MonoBehaviour, IXRSelectFilter
{
    public enum QuaffleState { Waiting, Free, Held, Carried }

    [SerializeField] private float gravityScale = 0.6f;

    public QuaffleState State { get; private set; } = QuaffleState.Waiting;
    public bool IsHeld => State == QuaffleState.Held;
    public bool IsInHand => State == QuaffleState.Held || State == QuaffleState.Carried;
    public QuidditchPlayer Holder { get; private set; }
    public QuidditchPlayer PassTarget { get; private set; }
    public QuidditchPlayer ThrownBy { get; private set; }
    public float ThrowTime { get; private set; } = -10f;
    public QTeam? LastTeam { get; private set; }
    public float GroundTime { get; private set; }
    public Vector3 PreviousPosition { get; private set; }
    public Vector3 Velocity => _rb.linearVelocity;
    public float GravityScale => gravityScale;
    public Rigidbody Body => _rb;

    public event System.Action<QuidditchPlayer, QuidditchPlayer> Thrown;
    public event System.Action<QuidditchPlayer> Controlled;

    Rigidbody _rb;
    XRGrabInteractable _grab;
    Collider _collider;
    TrailRenderer _trail;
    readonly HashSet<Collider> _groundContacts = new HashSet<Collider>();
    bool _scriptedRelease;
    IXRSelectInteractor _hand;
    readonly Queue<(float time, Vector3 position)> _handSamples = new Queue<(float, Vector3)>();
    [SerializeField] float maxCatchDistance = 3.5f;
    [SerializeField] float stealReach = 0.9f;
    [SerializeField] float handThrowScale = 1.4f;
    public float BallRadius => _collider is SphereCollider sphere
        ? sphere.radius * Mathf.Max(Mathf.Abs(transform.lossyScale.x), Mathf.Abs(transform.lossyScale.y), Mathf.Abs(transform.lossyScale.z)) : 0.16f;
    public bool canProcess => isActiveAndEnabled;

    public bool CanHumanCatch(Vector3 handPosition)
    {
        var match = QuidditchMatch.Instance;
        if (match == null || !match.CanHandleQuaffle(match.Human) || State == QuaffleState.Waiting) return false;
        if (ThrownBy == match.Human && Time.time - ThrowTime < 0.35f) return false;
        float reach = match.Human.Role == QRole.Keeper ? 0.8f : (State == QuaffleState.Carried ? stealReach : maxCatchDistance);
        return Vector3.Distance(handPosition, transform.position) <= reach;
    }

    public bool Process(IXRSelectInteractor interactor, IXRSelectInteractable interactable)
    {
        if (interactor == null) return false;
        if (_grab.interactorsSelecting.Contains(interactor)) return true;
        return CanHumanCatch(interactor.transform.position);
    }
    float _hoverTime;
    readonly List<Collider> _ignored = new List<Collider>();
    float _restoreCollisionsAt = -1f;

    void Awake()
    {
        _rb = GetComponent<Rigidbody>();
        _grab = GetComponent<XRGrabInteractable>();
        _collider = GetComponent<Collider>();
        _rb.useGravity = false;
        if (_collider != null)
            _collider.sharedMaterial = new PhysicsMaterial("Quaffle")
            {
                bounciness = 0.45f, dynamicFriction = 0.5f, staticFriction = 0.6f,
                bounceCombine = PhysicsMaterialCombine.Maximum,
            };

        _trail = gameObject.AddComponent<TrailRenderer>();
        _trail.time = 0.4f;
        _trail.startWidth = 0.24f;
        _trail.endWidth = 0f;
        _trail.minVertexDistance = 0.1f;
        _trail.material = new Material(Shader.Find("Sprites/Default"));
        var g = new Gradient();
        g.SetKeys(new[] { new GradientColorKey(new Color(1f, 0.3f, 0.25f), 0f), new GradientColorKey(new Color(0.5f, 0f, 0.05f), 1f) },
                  new[] { new GradientAlphaKey(0.5f, 0f), new GradientAlphaKey(0f, 1f) });
        _trail.colorGradient = g;
        _trail.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        _trail.emitting = false;

        // Взмах вычисляется относительно XR Origin: скорость метлы добавляется ровно один раз.
        // Отложенный Detach XRI не должен перезаписывать вбрасывания и штрафные.
        _grab.throwOnDetach = false;
        _grab.selectFilters.Add(this);
        _grab.selectEntered.AddListener(OnCaught);
        _grab.selectExited.AddListener(OnReleased);
        PreviousPosition = transform.position;
    }

    void OnDestroy()
    {
        if (_grab == null) return;
        _grab.selectEntered.RemoveListener(OnCaught);
        _grab.selectExited.RemoveListener(OnReleased);
        _grab.selectFilters.Remove(this);
    }

    void OnCaught(SelectEnterEventArgs args)
    {
        var match = QuidditchMatch.Instance;
        match?.ResolveQuaffleFlight();
        if (match == null || !match.CanHandleQuaffle(match.Human) || State == QuaffleState.Waiting)
        {
            CancelGrab();
            return;
        }
        ReleaseHolderCollisions();
        Holder = match != null ? match.Human : null;
        if (Holder != null) LastTeam = Holder.Team;
        IgnorePlayerCollisions(Holder);
        PassTarget = null;
        _hand = args.interactorObject;
        _handSamples.Clear();
        RecordHand();
        PreviousPosition = transform.position;
        SetState(QuaffleState.Held);
        Controlled?.Invoke(Holder);
        match?.OnQuaffleControlled(Holder);
    }

    void LateUpdate()
    {
        if (!IsHeld) return;
        if (Time.timeScale <= 0f) { _handSamples.Clear(); return; }
        RecordHand();
    }

    void RecordHand()
    {
        if (_hand == null || Holder == null) return;
        var local = Holder.transform.InverseTransformPoint(_hand.transform.position);
        if (_handSamples.Count > 0 && Time.time - _handSamples.Peek().time > 0.16f)
            while (_handSamples.Count > 1 && Time.time - _handSamples.Peek().time > 0.12f) _handSamples.Dequeue();
        _handSamples.Enqueue((Time.time, local));
        while (_handSamples.Count > 24) _handSamples.Dequeue();
    }

    public static Vector3 ReleaseVelocity(Vector3 localHandVelocity, Vector3 riderVelocity, float scale)
    {
        if (!QuidditchGoalRules.Finite(localHandVelocity) || !QuidditchGoalRules.Finite(riderVelocity)) return Vector3.zero;
        return Vector3.ClampMagnitude(Vector3.ClampMagnitude(localHandVelocity, 24f) * Mathf.Clamp(scale, 0f, 2f) + riderVelocity, 48f);
    }

    void OnReleased(SelectExitEventArgs args)
    {
        if (_scriptedRelease) { _hand = null; _handSamples.Clear(); return; }
        // Сначала судья видит путь в руке, затем меняется состояние на свободный мяч.
        QuidditchMatch.Instance?.ResolveQuaffleFlight();
        if (State != QuaffleState.Held) return;
        var thrower = Holder;
        Vector3 relativeVelocity = Vector3.zero;
        if (Time.timeScale > 0f && !args.isCanceled && _hand != null && Holder != null && _handSamples.Count > 0)
        {
            var first = _handSamples.Peek();
            float dt = Time.time - first.time;
            if (dt > 0.005f)
            {
                Vector3 now = Holder.transform.InverseTransformPoint(_hand.transform.position);
                relativeVelocity = Holder.transform.TransformVector((now - first.position) / dt);
            }
        }
        var broom = thrower != null ? thrower.GetComponentInChildren<BroomController>() : null;
        // Метла — отдельный объект сцены, а не дочерний объект XR Origin.
        if (broom == null) broom = FindAnyObjectByType<BroomController>();
        Vector3 inherited = broom != null && broom.IsMounted ? broom.Velocity : Vector3.zero;
        Vector3 velocity = ReleaseVelocity(relativeVelocity, inherited, args.isCanceled ? 0f : handThrowScale);
        _hand = null;
        _handSamples.Clear();
        Holder = null;
        PassTarget = null;
        ThrownBy = thrower;
        ThrowTime = Time.time;
        PreviousPosition = transform.position; // Участок пути в руке не становится броском задним числом.
        _rb.isKinematic = false;
        _rb.useGravity = false;
        _rb.linearVelocity = velocity;
        _restoreCollisionsAt = Time.time + 0.4f;
        SetState(QuaffleState.Free);
        Thrown?.Invoke(thrower, null);
    }

    void CancelGrab()
    {
        _scriptedRelease = true;
        try { ForceDrop(); }
        finally { _scriptedRelease = false; }
        _hand = null;
        _handSamples.Clear();
    }

    public void SetLastTeam(QTeam team) => LastTeam = team;

    /// <summary>Положить мяч в точку и ждать вбрасывания.</summary>
    public void Park(Vector3 position)
    {
        CancelGrab();
        ReleaseHolderCollisions();
        Holder = null;
        PassTarget = null;
        ThrownBy = null;
        LastTeam = null;
        _groundContacts.Clear();
        _rb.isKinematic = true;
        transform.position = position;
        PreviousPosition = position;
        _grab.enabled = false;
        SetState(QuaffleState.Waiting);
        _trail.Clear();
    }

    /// <summary>Вбросить мяч из точки (судья).</summary>
    public void Toss(Vector3 from, Vector3 velocity)
    {
        Throw(from, velocity, null, null);
        LastTeam = null;
    }

    /// <summary>Бот берёт мяч: мяч следует за его рукой.</summary>
    public void Carry(QuidditchPlayer bot)
    {
        var match = QuidditchMatch.Instance;
        match?.ResolveQuaffleFlight();
        if (bot == null || bot.IsHuman || match == null || !match.CanHandleQuaffle(bot)) return;
        CancelGrab();
        ReleaseHolderCollisions();
        _grab.enabled = true;
        _rb.isKinematic = false;
        Holder = bot;
        LastTeam = bot.Team;
        PassTarget = null;
        // не толкаться с телом того, кто несёт
        if (_collider != null)
            foreach (var c in bot.GetComponentsInChildren<Collider>())
            {
                Physics.IgnoreCollision(_collider, c, true);
                _ignored.Add(c);
            }
        ThrownBy = null;
        PreviousPosition = transform.position;
        SetState(QuaffleState.Carried);
        Controlled?.Invoke(bot);
        match.OnQuaffleControlled(bot);
    }

    /// <summary>Бросок или пас: из точки, с заданной скоростью. receiver — кому пас (для «волшебной» ловли человеком).</summary>
    public void Throw(Vector3 from, Vector3 velocity, QuidditchPlayer thrower, QuidditchPlayer receiver)
    {
        if (IsInHand)
        {
            QuidditchMatch.Instance?.ResolveQuaffleFlight();
            if (State == QuaffleState.Waiting) return;
        }
        CancelGrab();
        ReleaseHolderCollisions();
        IgnorePlayerCollisions(thrower);
        _groundContacts.Clear();
        _grab.enabled = true;
        _rb.isKinematic = false;
        transform.position = from;
        _rb.position = from;
        PreviousPosition = from;
        _rb.linearVelocity = QuidditchGoalRules.Finite(velocity) ? Vector3.ClampMagnitude(velocity, 48f) : Vector3.zero;
        _rb.angularVelocity = Random.insideUnitSphere * 4f;
        ThrownBy = thrower;
        ThrowTime = Time.time;
        LastTeam = thrower != null ? thrower.Team : null;
        Holder = null;
        PassTarget = receiver;
        _hoverTime = 0f;
        _restoreCollisionsAt = Time.time + 0.4f;      // столкновения с бросившим вернутся, когда мяч отлетит
        SetState(QuaffleState.Free);
        Thrown?.Invoke(thrower, receiver);
    }

    /// <summary>Выбить мяч из рук игрока в шлеме.</summary>
    public void ForceDrop()
    {
        if (_grab.isSelected && _grab.interactionManager != null)
            _grab.interactionManager.CancelInteractableSelection((IXRSelectInteractable)_grab);
    }

    /// <summary>Отбить мяч (вратарь).</summary>
    public void Deflect(Vector3 velocity, QuidditchPlayer by)
    {
        var match = QuidditchMatch.Instance;
        match?.ResolveQuaffleFlight();
        if (State == QuaffleState.Waiting || (match != null && !match.CanHandleQuaffle(by))) return;
        Throw(transform.position, velocity, by, null);
        if (State == QuaffleState.Free && ThrownBy == by) match?.OnKeeperDeflected(by);
    }

    void SetState(QuaffleState s)
    {
        State = s;
        GroundTime = 0f;
        _trail.emitting = s == QuaffleState.Free;
    }

    /// <summary>Матч вызывает после проверки колец: запомнить позицию для следующего кадра.</summary>
    public void CommitPosition() => PreviousPosition = transform.position;

    void FixedUpdate()
    {
        if (_restoreCollisionsAt > 0f && Time.time > _restoreCollisionsAt && State != QuaffleState.Carried) ReleaseHolderCollisions();
        if (_rb.isKinematic) return;

        if (State == QuaffleState.Carried)
        {
            if (Holder == null) { SetState(QuaffleState.Free); return; }
            var bot = Holder.GetComponent<QuidditchBot>();
            Vector3 hand = bot != null ? bot.HandPoint : Holder.BodyPoint;
            _rb.linearVelocity = (hand - _rb.position) / Time.fixedDeltaTime * 0.8f;
            _rb.angularVelocity *= 0.9f;
            return;
        }
        if (State != QuaffleState.Free) return;

        // «Волшебный» пас игроку в шлеме: подлетев, мяч зависает перед ним
        if (PassTarget != null && PassTarget.IsHuman && Camera.main != null)
        {
            Transform head = Camera.main.transform;
            Vector3 forward = head.forward;
            forward.y = 0f;
            if (forward.sqrMagnitude < 1e-4f) forward = Vector3.forward;
            forward.Normalize();
            Vector3 hover = head.position + Vector3.down * 0.35f + forward * 0.5f;
            if (_hoverTime > 0f || Vector3.Distance(_rb.position, hover) < 3.5f)
            {
                _hoverTime += Time.fixedDeltaTime;
                _rb.linearVelocity = (hover - _rb.position) * 6f + PassTarget.Velocity;
                if (_hoverTime > 3f) PassTarget = null;
                return;
            }
        }

        _rb.AddForce(Physics.gravity * gravityScale, ForceMode.Acceleration);
        _groundContacts.RemoveWhere(c => c == null);
        if (_groundContacts.Count > 0 && _rb.linearVelocity.magnitude < 2.5f) GroundTime += Time.fixedDeltaTime;
        else GroundTime = 0f;
    }

    void IgnorePlayerCollisions(QuidditchPlayer player)
    {
        if (player == null || _collider == null) return;
        void Ignore(Collider collider)
        {
            if (collider == null || collider == _collider || _ignored.Contains(collider)) return;
            Physics.IgnoreCollision(_collider, collider, true);
            _ignored.Add(collider);
        }
        foreach (var collider in player.GetComponentsInChildren<Collider>(true)) Ignore(collider);
        if (player.IsHuman)
        {
            var broom = FindAnyObjectByType<BroomController>();
            if (broom != null) foreach (var collider in broom.GetComponentsInChildren<Collider>(true)) Ignore(collider);
        }
    }

    void ReleaseHolderCollisions()
    {
        if (_collider != null)
            foreach (var c in _ignored) if (c != null) Physics.IgnoreCollision(_collider, c, false);
        _ignored.Clear();
        _restoreCollisionsAt = -1f;
    }

    void OnCollisionStay(Collision collision)
    {
        bool supported = false;
        for (int i = 0; i < collision.contactCount; i++)
            if (collision.GetContact(i).normal.y > 0.5f) { supported = true; break; }
        if (supported) _groundContacts.Add(collision.collider);
        else _groundContacts.Remove(collision.collider);
    }
    void OnCollisionExit(Collision collision) => _groundContacts.Remove(collision.collider);
}
