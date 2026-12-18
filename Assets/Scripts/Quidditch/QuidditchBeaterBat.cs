using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Filtering;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

/// <summary>Бита в руке: направление и сила удара определяются взмахом относительно XR Origin.</summary>
[DefaultExecutionOrder(-50)]
public sealed class QuidditchBeaterBat : MonoBehaviour, IXRSelectFilter
{
    public bool canProcess => isActiveAndEnabled;
    public bool IsHeld => _grab != null && _grab.isSelected;
    public int Strikes { get; private set; }
    public bool UsesExistingModel { get; private set; }
    public Vector3 BladeStart => transform.TransformPoint(Vector3.forward * 0.22f);
    public Vector3 BladeTip => transform.TransformPoint(Vector3.forward * 0.78f);
    public Vector3 SwingVelocity => _swingVelocity;
    QuidditchMatch _match;
    Transform _head, _visual;
    XRGrabInteractable _grab;
    Rigidbody _body;
    Collider _collider;
    Material _wood;
    InputAction _recover;
    Vector3 _previousBase, _previousTip, _lastLocalTip, _swingVelocity;
    float _sampleAt, _nextStrike;
    bool _sampleValid;

    public static QuidditchBeaterBat Create(QuidditchMatch match, Transform head)
    {
        var go = new GameObject("Player Beater Bat"); go.transform.SetParent(match.transform, false);
        var bat = go.AddComponent<QuidditchBeaterBat>(); bat.Initialize(match, head); return bat;
    }
    void Initialize(QuidditchMatch match, Transform head)
    {
        _match = match; _head = head;
        var collider = gameObject.AddComponent<CapsuleCollider>();
        collider.direction = 2; collider.center = Vector3.forward * 0.38f; collider.height = 0.8f; collider.radius = 0.065f; collider.isTrigger = true;
        _collider = collider;
        _body = gameObject.AddComponent<Rigidbody>(); _body.isKinematic = true; _body.useGravity = false;
        _grab = gameObject.AddComponent<XRGrabInteractable>();
        _grab.movementType = XRBaseInteractable.MovementType.Instantaneous;
        _grab.throwOnDetach = false; _grab.useDynamicAttach = false;
        var attach = new GameObject("Handle Attach").transform; attach.SetParent(transform, false); _grab.attachTransform = attach;
        _grab.selectMode = InteractableSelectMode.Single;
        _grab.selectFilters.Add(this);
        _grab.selectEntered.AddListener(OnGrab); _grab.selectExited.AddListener(OnRelease);
        _visual = new GameObject("Bat Model").transform; _visual.SetParent(transform, false);
        _wood = new Material(Shader.Find("Universal Render Pipeline/Lit")); _wood.color = new Color(0.3f, 0.13f, 0.045f);
        UsesExistingModel = CopyExistingBat();
        if (!UsesExistingModel) { Piece("Handle", 0.18f, 0.36f, 0.035f); Piece("Blade", 0.56f, 0.45f, 0.07f); }
        VRPreferences.Changed += ConfigureInput; ConfigureInput();
        ResetToHolster();
    }
    bool CopyExistingBat()
    {
        foreach (var player in _match.Players)
        {
            if (player == null || player.IsHuman || player.Role != QRole.Beater) continue;
            var look = player.GetComponent<RiderLook>();
            var source = look != null && look.bat != null ? look.bat.GetComponentInChildren<MeshFilter>() : null;
            var renderer = source != null ? source.GetComponent<Renderer>() : null;
            if (source == null || source.sharedMesh == null || renderer == null) continue;
            var bounds = source.sharedMesh.bounds;
            Vector3 size = bounds.size;
            float span = Mathf.Max(size.x, size.y, size.z);
            if (span < 0.0001f) continue;
            Vector3 axis = size.y >= size.x && size.y >= size.z ? Vector3.up : size.x >= size.z ? Vector3.right : Vector3.forward;
            Quaternion rotation = Quaternion.FromToRotation(axis, Vector3.forward);
            float scale = 0.78f / span;
            var model = new GameObject("Rider Bat Mesh", typeof(MeshFilter), typeof(MeshRenderer));
            model.transform.SetParent(_visual, false);
            model.transform.localScale = Vector3.one * scale;
            model.transform.localRotation = rotation;
            model.transform.localPosition = Vector3.forward * 0.39f - rotation * (bounds.center * scale);
            model.GetComponent<MeshFilter>().sharedMesh = source.sharedMesh;
            var target = model.GetComponent<MeshRenderer>(); target.sharedMaterials = renderer.sharedMaterials;
            var properties = new MaterialPropertyBlock(); renderer.GetPropertyBlock(properties); target.SetPropertyBlock(properties);
            return true;
        }
        return false;
    }
    void Piece(string name, float z, float length, float radius)
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Cylinder); go.name = name; go.transform.SetParent(_visual, false);
        go.transform.localPosition = Vector3.forward * z; go.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
        go.transform.localScale = new Vector3(radius * 2f, length * 0.5f, radius * 2f);
        var c = go.GetComponent<Collider>(); c.enabled = false; Destroy(c); go.GetComponent<Renderer>().sharedMaterial = _wood;
    }
    void ConfigureInput()
    {
        _recover?.Dispose(); _recover = VRPreferences.HandAction("Recover Bat", InputActionType.Button, true, "primary2DAxisClick");
        _recover.AddBinding("<Keyboard>/f"); _recover.Enable();
        if (_grab != null) ResetToHolster();
    }
    public bool Process(IXRSelectInteractor interactor, IXRSelectInteractable interactable)
    {
        if (interactor == null || _match == null || _match.Human == null || _match.Human.Role != QRole.Beater
            || _match.IsFinished || _match.Human.IsStunned || Time.timeScale <= 0f) return false;
        var component = interactor as Component;
        return component != null && component.transform.IsChildOf(_match.Human.transform)
            && (_grab.interactorsSelecting.Contains(interactor) || Vector3.Distance(interactor.transform.position, transform.position) <= 0.35f);
    }
    void OnGrab(SelectEnterEventArgs args) { _sampleValid = false; _swingVelocity = Vector3.zero; }
    void OnRelease(SelectExitEventArgs args) { _sampleValid = false; _swingVelocity = Vector3.zero; }
    public void ResetToHolster()
    {
        if (_grab != null && _grab.isSelected && _grab.interactionManager != null)
            _grab.interactionManager.CancelInteractableSelection((IXRSelectInteractable)_grab);
        _sampleValid = false; _swingVelocity = Vector3.zero;
        if (_head == null) return;
        Quaternion yaw = Quaternion.Euler(0f, _head.eulerAngles.y, 0f);
        Vector3 position = _head.position + yaw * new Vector3(VRPreferences.IsLeft ? -0.35f : 0.35f, -0.4f, 0.4f);
        transform.SetPositionAndRotation(position, yaw * Quaternion.Euler(-20f, 0f, 0f));
        if (_body != null) { _body.position = position; _body.rotation = transform.rotation; }
    }
    void Update()
    {
        if (_match == null || _grab == null) return;
        bool available = _match.Human != null && _match.Human.Role == QRole.Beater && !_match.IsFinished;
        _visual.gameObject.SetActive(available); _collider.enabled = available;
        if (!available || _match.Human.IsStunned)
        {
            if (IsHeld) ResetToHolster();
            _grab.enabled = available; _sampleValid = false; _swingVelocity = Vector3.zero; return;
        }
        _grab.enabled = true;
        if (_recover.WasPressedThisFrame() && Time.timeScale > 0f) ResetToHolster();
        if (!IsHeld) { ResetToHolster(); return; }
        if (Time.deltaTime <= 0f || !_match.IsLive || _match.IsPenalty) { _sampleValid = false; _swingVelocity = Vector3.zero; return; }
        Vector3 localTip = _match.Human.transform.InverseTransformPoint(BladeTip);
        float dt = Time.time - _sampleAt;
        _previousBase = _sampleValid ? _previousBase : BladeStart;
        _previousTip = _sampleValid ? _previousTip : BladeTip;
        if (_sampleValid && dt > 0.002f && dt < 0.15f && Vector3.Distance(localTip, _lastLocalTip) < 1.2f)
            _swingVelocity = Vector3.ClampMagnitude(_match.Human.transform.TransformVector((localTip - _lastLocalTip) / dt), 25f);
        else _swingVelocity = Vector3.zero;
        _lastLocalTip = localTip; _sampleAt = Time.time; _sampleValid = true;
    }
    void LateUpdate() { _previousBase = BladeStart; _previousTip = BladeTip; }

    /// <summary>Вызывается бладжером до проверки попадания в тело; движущийся мяч и бита проверяются вместе.</summary>
    public bool TryIntercept(Bludger ball, Vector3 previousBall)
    {
        if (_match == null || !IsHeld || !_sampleValid || !_match.IsLive || _match.IsPenalty || _match.IsFinished
            || _match.Human.Role != QRole.Beater || _match.Human.IsStunned || Time.timeScale <= 0f
            || ball == null || !ball.Active || Time.time < _nextStrike || _swingVelocity.magnitude < 2f) return false;
        if (!SweptContact(_previousBase, _previousTip, BladeStart, BladeTip, previousBall, ball.transform.position,
            ball.Radius + 0.075f, out float time)) return false;
        Vector3 velocity = _swingVelocity.normalized * Mathf.Clamp(_swingVelocity.magnitude * 1.6f + 5f, 9f, 28f);
        var broom = Object.FindAnyObjectByType<BroomController>();
        if (broom != null && broom.IsMounted) velocity += Vector3.ClampMagnitude(broom.Velocity, 20f) * 0.25f;
        ball.transform.position = Vector3.Lerp(previousBall, ball.transform.position, time);
        ball.Strike(velocity, null, _match.Human);
        _nextStrike = Time.time + 0.22f; Strikes++;
        return true;
    }
    public static bool SweptContact(Vector3 oldBase, Vector3 oldTip, Vector3 newBase, Vector3 newTip,
        Vector3 oldBall, Vector3 newBall, float radius, out float time)
    {
        // Подшаги относительного движения исключают большинство пролётов сквозь биту между кадрами.
        int steps = Mathf.Clamp(Mathf.CeilToInt((Vector3.Distance(oldTip, newTip) + Vector3.Distance(oldBall, newBall)) / Mathf.Max(radius * 0.5f, 0.02f)), 4, 64);
        for (int i = 0; i <= steps; i++)
        {
            float t = i / (float)steps;
            Vector3 a = Vector3.Lerp(oldBase, newBase, t), b = Vector3.Lerp(oldTip, newTip, t), ball = Vector3.Lerp(oldBall, newBall, t);
            Vector3 path = b - a;
            float along = path.sqrMagnitude > 0.00001f ? Mathf.Clamp01(Vector3.Dot(ball - a, path) / path.sqrMagnitude) : 0f;
            if (Vector3.Distance(ball, a + path * along) <= radius) { time = t; return true; }
        }
        time = 0f; return false;
    }
    void OnDestroy()
    {
        VRPreferences.Changed -= ConfigureInput; _recover?.Dispose();
        if (_grab != null) { _grab.selectFilters.Remove(this); _grab.selectEntered.RemoveListener(OnGrab); _grab.selectExited.RemoveListener(OnRelease); }
        if (_wood != null) Destroy(_wood);
    }
}
