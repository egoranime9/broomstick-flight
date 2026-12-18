using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

/// <summary>
/// Мяч для третьего уровня. Берётся свободной рукой (кнопка хвата), бросается отпусканием кнопки.
/// Бросок учитывает скорость метлы — XRI считает скорость руки в мире, вместе с полётом.
///
/// Состояния:
///   Hovering  — парит: на старте возле метлы, а когда ты в полёте — перед тобой, чуть сбоку, под рукой;
///   Held      — в руке (с ним можно и влететь в кольцо);
///   Flying    — брошен, летит по дуге (гравитация слабее обычной — мяч «волшебный»);
///   Lost      — упал на землю или летит слишком долго: через пару секунд вернётся;
///   Returning — сам летит обратно к игроку сквозь всё на пути.
/// Засчитывается пролёт через кольцо только в состояниях Held и Flying.
/// </summary>
[RequireComponent(typeof(Rigidbody))]
[RequireComponent(typeof(XRGrabInteractable))]
public class GameBall : MonoBehaviour
{
    public enum BallState { Hovering, Held, Flying, Lost, Returning }

    [Tooltip("Доля обычной гравитации, пока мяч летит")]
    [SerializeField] private float gravityScale = 0.6f;
    [Tooltip("Через сколько секунд после падения мяч полетит обратно")]
    [SerializeField] private float lostDelay = 1.5f;
    [Tooltip("Сколько секунд мяч может лететь, прежде чем считаться потерянным")]
    [SerializeField] private float maxFlightTime = 7f;
    [Tooltip("Скорость возвращения, м/с")]
    [SerializeField] private float returnSpeed = 18f;
    [Tooltip("Где мяч парит относительно головы в полёте: вправо, вверх, вперёд (м)")]
    [SerializeField] private Vector3 hoverOffset = new Vector3(0.3f, -0.4f, 0.5f);
    [SerializeField] private Transform head;

    public BallState State { get; private set; } = BallState.Hovering;
    public bool CountsForScoring => State == BallState.Held || State == BallState.Flying;
    public bool IsInPlay => State == BallState.Held || State == BallState.Flying;

    Rigidbody _rb;
    XRGrabInteractable _grab;
    Collider _collider;
    TrailRenderer _trail;
    BroomController _broom;
    Vector3 _spawnPoint;
    float _stateTime;

    void Awake()
    {
        _rb = GetComponent<Rigidbody>();
        _grab = GetComponent<XRGrabInteractable>();
        _collider = GetComponent<Collider>();
        _rb.useGravity = false;
        _spawnPoint = transform.position;

        if (_collider != null)
        {
            _collider.sharedMaterial = new PhysicsMaterial("Ball Leather")
            {
                bounciness = 0.5f,
                dynamicFriction = 0.5f,
                staticFriction = 0.6f,
                bounceCombine = PhysicsMaterialCombine.Maximum,
            };
        }

        _trail = gameObject.AddComponent<TrailRenderer>();
        _trail.time = 0.45f;
        _trail.startWidth = 0.22f;
        _trail.endWidth = 0f;
        _trail.minVertexDistance = 0.08f;
        _trail.material = new Material(Shader.Find("Sprites/Default"));
        var gradient = new Gradient();
        gradient.SetKeys(
            new[] { new GradientColorKey(new Color(1f, 0.25f, 0.2f), 0f), new GradientColorKey(new Color(0.5f, 0f, 0.05f), 1f) },
            new[] { new GradientAlphaKey(0.55f, 0f), new GradientAlphaKey(0f, 1f) });
        _trail.colorGradient = gradient;
        _trail.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        _trail.emitting = false;

        _grab.selectEntered.AddListener(OnGrabbed);
        _grab.selectExited.AddListener(OnReleased);
    }

    void OnDestroy()
    {
        if (_grab == null) return;
        _grab.selectEntered.RemoveListener(OnGrabbed);
        _grab.selectExited.RemoveListener(OnReleased);
    }

    void Start()
    {
        if (head == null && Camera.main != null) head = Camera.main.transform;
        _broom = FindAnyObjectByType<BroomController>();

        // Мяч не толкается с телом игрока и с метлой
        if (_collider != null)
        {
            var origin = FindAnyObjectByType<XROrigin>();
            var body = origin != null ? origin.GetComponent<CharacterController>() : null;
            if (body != null) Physics.IgnoreCollision(_collider, body, true);
            if (_broom != null)
                foreach (var c in _broom.GetComponentsInChildren<Collider>(true))
                    Physics.IgnoreCollision(_collider, c, true);
        }
        SetState(BallState.Hovering);
    }

    /// <summary>Вернуть мяч на стартовое место (например, при перезапуске уровня).</summary>
    public void ResetToSpawn()
    {
        if (_grab.isSelected && _grab.interactionManager != null)
            _grab.interactionManager.CancelInteractableSelection((IXRSelectInteractable)_grab);
        _rb.linearVelocity = Vector3.zero;
        _rb.angularVelocity = Vector3.zero;
        transform.position = _spawnPoint;
        SetState(BallState.Hovering);
    }

    void OnGrabbed(SelectEnterEventArgs args) => SetState(BallState.Held);

    void OnReleased(SelectExitEventArgs args)
    {
        _rb.useGravity = false;      // гравитацию добавляем сами, слабее обычной
        SetState(BallState.Flying);
    }

    void SetState(BallState state)
    {
        State = state;
        _stateTime = 0f;
        if (_collider != null) _collider.isTrigger = state == BallState.Returning;   // возвращается сквозь всё
        if (_trail != null) _trail.emitting = state == BallState.Flying || state == BallState.Returning;
    }

    void Update()
    {
        _stateTime += Time.deltaTime;
    }

    void FixedUpdate()
    {
        if (_grab.isSelected) return;      // в руке мячом управляет XRI

        switch (State)
        {
            case BallState.Flying:
                _rb.AddForce(Physics.gravity * gravityScale, ForceMode.Acceleration);
                if (_stateTime > maxFlightTime || transform.position.y < -50f) SetState(BallState.Lost);
                break;

            case BallState.Lost:
                _rb.AddForce(Physics.gravity * gravityScale, ForceMode.Acceleration);
                if (_stateTime > lostDelay) SetState(BallState.Returning);
                break;

            case BallState.Returning:
            {
                Vector3 to = HoverTarget() - _rb.position;
                float distance = to.magnitude;
                if (distance < 0.15f)
                {
                    SetState(BallState.Hovering);
                    break;
                }
                Vector3 wanted = to / distance * Mathf.Min(returnSpeed, distance * 3f + 2f) + FollowVelocity();
                _rb.linearVelocity = Vector3.Lerp(_rb.linearVelocity, wanted, 0.2f);
                _rb.angularVelocity *= 0.9f;
                break;
            }

            case BallState.Hovering:
            {
                // Парит на месте, мягко покачиваясь; в полёте держится рядом с игроком
                Vector3 target = HoverTarget() + Vector3.up * (Mathf.Sin(Time.time * 2f) * 0.03f);
                Vector3 wanted = (target - _rb.position) * 8f + FollowVelocity();
                _rb.linearVelocity = Vector3.Lerp(_rb.linearVelocity, wanted, 0.3f);
                _rb.angularVelocity = Vector3.Lerp(_rb.angularVelocity, new Vector3(0f, 1.2f, 0f), 0.1f);
                break;
            }
        }
    }

    void OnCollisionEnter(Collision collision)
    {
        // Упал на землю — потерян; от камня колец просто отскакивает
        if (State == BallState.Flying && collision.collider is TerrainCollider) SetState(BallState.Lost);
    }

    Vector3 HoverTarget()
    {
        bool mounted = _broom != null && _broom.IsMounted;
        if (!mounted || head == null) return _spawnPoint;
        Vector3 forward = head.forward;
        forward.y = 0f;
        if (forward.sqrMagnitude < 1e-4f) forward = head.up;
        forward.Normalize();
        Vector3 right = Vector3.Cross(Vector3.up, forward);
        return head.position + right * (VRPreferences.IsLeft ? -Mathf.Abs(hoverOffset.x) : Mathf.Abs(hoverOffset.x)) + Vector3.up * hoverOffset.y + forward * hoverOffset.z;
    }

    Vector3 FollowVelocity() => _broom != null && _broom.IsMounted ? _broom.Velocity : Vector3.zero;
}
