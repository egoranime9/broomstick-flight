using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR.Interaction.Toolkit.Inputs;
using UnityEngine.XR.Interaction.Toolkit.Inputs.Haptics;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

/// <summary>
/// Простой полёт: правый курок взлетает и разгоняет, левый включает задний ход.
/// Левый стик управляет высотой и смещением, правый поворачивает риг и метлу.
/// В двух прежних режимах доступны управление ведущей рукой и взлёт двумя хватами.
/// </summary>
[RequireComponent(typeof(Rigidbody))]
[RequireComponent(typeof(XRGrabInteractable))]
public class BroomController : MonoBehaviour
{
    public enum FlightState { OnFoot, Mounting, Flying, Landing }

    [Header("Ссылки (если пусто — найдутся сами)")]
    [SerializeField] private XROrigin rig;
    [SerializeField] private Transform head;

    [Header("Посадка на метлу")]
    [Tooltip("Насколько ниже глаз проходит древко, м")]
    [SerializeField] private float seatBelowEyes = 0.7f;
    [Tooltip("Насколько позади середины метлы ты сидишь, м")]
    [SerializeField] private float seatBehindMiddle = 0.25f;
    [Tooltip("Сколько длится «запрыгивание» на метлу, с")]
    [SerializeField] private float mountDuration = 0.45f;
    [Tooltip("На сколько метров метла подбрасывает при посадке")]
    [SerializeField] private float mountLift = 0.6f;

    [Header("Скорость, м/с и м/с²")]
    [SerializeField] private float topSpeed = 16f;
    [SerializeField] private float accelerationRate = 7f;
    [Tooltip("Как быстро метла сбавляет ход, если отпустить газ")]
    [SerializeField] private float coastDeceleration = 2f;
    [Tooltip("Как быстро метла останавливается на тормозе")]
    [SerializeField] private float brakeDeceleration = 16f;
    [Tooltip("Скорость подъёма и спуска стиком")]
    [SerializeField] private float climbSpeed = 5f;
    [Tooltip("Скорость снижения при посадке")]
    [SerializeField] private float landingSpeed = 4f;

    [Header("Повороты")]
    [SerializeField, Range(30f, 120f)] float simpleTurnRate = 80f;
    [Tooltip("Как быстро курс догоняет взгляд. Меньше — плавнее, больше — резче")]
    [SerializeField] private float steerSharpness = 2.5f;
    [SerializeField] private float snapTurnDegrees = 45f;

    [Header("Ограничения")]
    [SerializeField] private float maxHeightAboveGround = 250f;
    [Tooltip("Отступ от края террейна, дальше которого не улететь, м")]
    [SerializeField] private float worldEdgeMargin = 15f;

    [Header("Вид метлы в полёте")]
    [SerializeField] private float maxVisualPitch = 25f;
    [SerializeField] private float maxVisualBank = 20f;

    [Header("Кнопки (если пусто — берутся из XRI Default Input Actions)")]
    [SerializeField] private InputActionProperty throttleInput;    // XRI Right Interaction/Activate Value
    [SerializeField] private InputActionProperty brakeInput;       // XRI Left Interaction/Activate Value
    [SerializeField] private InputActionProperty steerStick;       // XRI Right/Thumbstick
    [SerializeField] private InputActionProperty leftGripInput;    // XRI Left Interaction/Select Value
    [SerializeField] private InputActionProperty rightGripInput;   // XRI Right Interaction/Select Value

    // Состояние полёта — его читают мост к платформе и тактильные скрипты.
    public FlightState State => _state;
    public bool IsMounted => _state != FlightState.OnFoot;
    public float CurrentSpeed { get; private set; }
    public float YawRateNow { get; private set; }       // град/с, знак = сторона поворота
    public float PitchAngle { get; private set; }       // град, минус = снижение
    public Vector3 Velocity { get; private set; }
    public bool IsBoosting { get; private set; }

    private FlightState _state = FlightState.OnFoot;
    private Rigidbody _rb;
    private XRGrabInteractable _grab;
    private Collider[] _broomColliders;
    private CharacterController _body;
    private HapticImpulsePlayer[] _haptics;
    private InputAction _landAction, _aimAction;
    private InputActionProperty _rightThrottle, _leftBrake, _rightStick;
    private InputAction _leftStick;
    private bool _inputsReady;
    private bool _waitControlRelease;
    private Transform _seatCalibration;
    public Vector3 Course => _course;

    private Vector3 _handleLocal;      // направление «к черенку» в осях метлы
    private Vector3 _upLocal;
    private Vector3 _middleLocal;      // середина древка
    private Vector3 _course = Vector3.forward;
    private Vector3 _knock;            // толчок от удара, затухает
    private GameFlow _flow;
    private float _sideSpeed;
    private float _speed;
    private float _vertical;
    private float _visualPitch;
    private float _visualBank;
    private float _mountT;
    private Vector3 _mountFromPos;
    private Quaternion _mountFromRot;
    private bool _snapLatched;
    private bool _waitGripRelease;
    private RigidbodyInterpolation _savedInterpolation;
    private readonly RaycastHit[] _hits = new RaycastHit[16];

    // ───────────────────────── жизненный цикл ─────────────────────────

    private void Awake()
    {
        _rb = GetComponent<Rigidbody>();
        _rb.isKinematic = true;
        _rb.useGravity = false;
        _grab = GetComponent<XRGrabInteractable>();
        _broomColliders = GetComponentsInChildren<Collider>(true);
        ComputeBroomAxes();

    }

    private void OnEnable()
    {
        VRPreferences.Changed += ApplyPreferences;
        _landAction?.Enable(); _aimAction?.Enable(); _leftStick?.Enable();
        foreach (var action in _fallbackActions) action.Enable();
    }
    private void OnDisable()
    {
        VRPreferences.Changed -= ApplyPreferences;
        _landAction?.Disable(); _aimAction?.Disable(); _leftStick?.Disable();
        foreach (var action in _fallbackActions) action.Disable();
    }
    private void OnDestroy()
    {
        _landAction?.Dispose(); _aimAction?.Dispose(); _leftStick?.Dispose();
        foreach (var action in _fallbackActions) action.Dispose();
    }

    private void Start()
    {
        if (rig == null) rig = FindAnyObjectByType<XROrigin>();
        if (head == null)
        {
            if (rig != null && rig.Camera != null) head = rig.Camera.transform;
            else if (Camera.main != null) head = Camera.main.transform;
        }

        if (rig != null)
        {
            _body = rig.GetComponent<CharacterController>();
            if (_body == null) _body = rig.gameObject.AddComponent<CharacterController>();
            _body.radius = 0.25f;
            _body.skinWidth = 0.04f;
            _body.stepOffset = 0.4f;
            _body.slopeLimit = 60f;
            _body.minMoveDistance = 0f;
            _haptics = rig.GetComponentsInChildren<HapticImpulsePlayer>(true);
        }
        else
        {
            Debug.LogWarning("[Broom] На сцене нет XR Origin — летать некому.");
        }

        SetIgnoreBody(true);
        _flow = FindAnyObjectByType<GameFlow>();
        ResolveActions();
        _rightThrottle = throttleInput;
        _leftBrake = brakeInput;
        _rightStick = steerStick;
        _leftStick = new InputAction("Broom Left Stick", InputActionType.Value, "<XRController>{LeftHand}/primary2DAxis");
        _leftStick.Enable();
        _inputsReady = true;
        ApplyPreferences();
        BuildSeatCalibration();
    }

    private void ApplyPreferences()
    {
        if (!_inputsReady) return;
        bool mirror = VRPreferences.IsLeft && !VRPreferences.Simple;
        _sideSpeed = 0f;
        throttleInput = mirror ? _leftBrake : _rightThrottle;
        brakeInput = mirror ? _rightThrottle : _leftBrake;
        steerStick = mirror ? new InputActionProperty(_leftStick) : _rightStick;
        _landAction?.Dispose();
        _aimAction?.Dispose();
        _landAction = VRPreferences.HandAction("Broom Land", InputActionType.Button, true, "primaryButton");
        _aimAction = VRPreferences.HandAction("Broom Aim Course", InputActionType.Button, true, "secondaryButton");
        if (VRPreferences.Simple)
        {
            _landAction.AddBinding("<Gamepad>/buttonSouth");
            _aimAction.AddBinding("<Gamepad>/buttonEast");
        }
        _landAction.Enable(); _aimAction.Enable();
        _waitControlRelease = true;
        _snapLatched = true; // После меню нужно отпустить стик, прежде чем поворачивать.
        if (VRPreferences.Steering != FlightSteering.FollowHead) _course = Flat(_course);
    }

    private void BuildSeatCalibration()
    {
        if (rig == null || rig.CameraFloorOffsetObject == null) return;
        var parent = rig.CameraFloorOffsetObject.transform;
        // Отдельный сдвиг для камеры И рук: обновление XROrigin не стирает калибровку.
        _seatCalibration = new GameObject("Seated Calibration").transform;
        _seatCalibration.SetParent(parent, false);
        var children = new System.Collections.Generic.List<Transform>();
        foreach (Transform child in parent) if (child != _seatCalibration) children.Add(child);
        foreach (var child in children) child.SetParent(_seatCalibration, true);
        _seatCalibration.localPosition = Vector3.up * VRPreferences.SeatOffset;
    }

    public bool CalibrateSeatedPose()
    {
        if (IsMounted || head == null || rig == null || _seatCalibration == null || _grab.isSelected) return false;
        float height = rig.transform.InverseTransformPoint(head.position).y;
        if (!float.IsFinite(height) || height < 0.1f || height > 3f) return false;
        float scale = rig.transform.InverseTransformVector(_seatCalibration.parent.TransformVector(Vector3.up)).y;
        if (Mathf.Abs(scale) < 0.01f) return false;
        _seatCalibration.localPosition += Vector3.up * ((1.25f - height) / scale);
        VRPreferences.SeatOffset = _seatCalibration.localPosition.y;
        BringBroomWithinReach();
        Physics.SyncTransforms();
        return true;
    }

    public bool BringBroomWithinReach()
    {
        if (IsMounted || head == null || _grab.isSelected) return false;
        Vector3 forward = Flat(head.forward);
        Quaternion rotation = Quaternion.LookRotation(forward, Vector3.up)
            * Quaternion.Inverse(Quaternion.LookRotation(_handleLocal, _upLocal));
        Vector3 middle = head.position + forward * 0.45f - Vector3.up * 0.4f;
        transform.SetPositionAndRotation(middle - rotation * Vector3.Scale(transform.lossyScale, _middleLocal), rotation);
        KeepBroomAboveGround();
        return true;
    }

    private void Update()
    {
        if (rig == null || head == null || _body == null) return;
        float dt = Time.deltaTime;
        if (VRPreferences.Simple && dt <= 0f) _waitControlRelease = true;

        switch (_state)
        {
            case FlightState.OnFoot: UpdateOnFoot(dt); break;
            case FlightState.Mounting: UpdateMounting(dt); break;
            case FlightState.Flying: UpdateFlying(dt); break;
            case FlightState.Landing: UpdateLanding(dt); break;
        }
    }

    private void LateUpdate()
    {
        if (_state == FlightState.OnFoot || head == null) return;

        // Метла всегда под игроком: её ставим уже после того, как сдвинулись риг и голова
        SeatPose(Time.deltaTime, out Vector3 pos, out Quaternion rot);
        if (_state == FlightState.Mounting)
        {
            float k = Mathf.SmoothStep(0f, 1f, _mountT);
            pos = Vector3.Lerp(_mountFromPos, pos, k);
            rot = Quaternion.Slerp(_mountFromRot, rot, k);
        }
        transform.SetPositionAndRotation(pos, rot);
    }

    // ───────────────────────── пешком ─────────────────────────

    private void UpdateOnFoot(float dt)
    {
        if (_waitGripRelease)
        {
            // После посадки ждём, пока игрок отпустит обе кнопки хвата, иначе метла сразу прыгнет в руки
            if (ReadFloat(leftGripInput) < 0.3f && ReadFloat(rightGripInput) < 0.3f)
            {
                _waitGripRelease = false;
                _grab.enabled = true;
            }
        }
        else if (dt > 0f && _grab.enabled && (!VRPreferences.Simple || _flow == null || !_flow.BlocksTakeoff)
            && ((VRPreferences.Simple && SimpleTakeoff(dt)) || _grab.interactorsSelecting.Count >= 2))
        {
            BeginMount();
            return;
        }

        if (dt > 0f) FollowGround(dt);
        if (!_grab.isSelected) KeepBroomAboveGround();
    }

    /// <summary>Держит пол XR Origin на уровне земли под головой — чтобы не проваливаться в холмы.</summary>
    private void FollowGround(float dt)
    {
        if (!TryGroundHeight(head.position, out float ground)) return;
        Vector3 p = rig.transform.position;
        float diff = ground - p.y;
        if (Mathf.Abs(diff) < 0.002f) return;
        p.y = Mathf.Abs(diff) > 2f ? ground : p.y + diff * (1f - Mathf.Exp(-12f * dt));
        rig.transform.position = p;
    }

    /// <summary>Отпущенная метла не уходит в траву.</summary>
    private void KeepBroomAboveGround()
    {
        float bottom = float.MaxValue;
        foreach (var c in _broomColliders)
            if (c != null && c.enabled && !c.isTrigger) bottom = Mathf.Min(bottom, c.bounds.min.y);
        if (bottom == float.MaxValue) return;
        if (!TryGroundHeight(transform.position, out float ground)) return;

        const float clearance = 0.05f;
        if (bottom < ground + clearance)
            transform.position += Vector3.up * (ground + clearance - bottom);
    }

    // ───────────────────────── посадка на метлу ─────────────────────────

    private void BeginMount()
    {
        // Отпускаем метлу из рук и выключаем хват, пока сидим на ней
        if (_grab.interactionManager != null)
            _grab.interactionManager.CancelInteractableSelection((IXRSelectInteractable)_grab);
        _grab.enabled = false;

        _savedInterpolation = _rb.interpolation;
        _rb.interpolation = RigidbodyInterpolation.None;
        SetIgnoreBody(true);

        _course = Flat(head.forward);
        _speed = 0f;
        _vertical = _sideSpeed = 0f;
        _visualPitch = 0f;
        _visualBank = 0f;
        _snapLatched = false;
        _mountT = 0f;
        _mountFromPos = transform.position;
        _mountFromRot = transform.rotation;
        Physics.SyncTransforms();

        Pulse(0.6f, 0.2f);
        _state = FlightState.Mounting;
    }

    private void UpdateMounting(float dt)
    {
        if (dt <= 0f) return;
        float step = dt / Mathf.Max(0.01f, VRPreferences.Simple ? 1.15f : mountDuration);
        float before = _mountT;
        _mountT = Mathf.Min(1f, _mountT + step);

        UpdateBodyCapsule();
        float rise = VRPreferences.Simple
            ? 2.85f * (Mathf.SmoothStep(0f, 1f, _mountT) - Mathf.SmoothStep(0f, 1f, before))
            : mountLift * (_mountT - before);
        _body.Move(Vector3.up * rise);

        if (_mountT >= 1f) _state = FlightState.Flying;
    }

    // ───────────────────────── полёт ─────────────────────────

    // Flight controls stay on physical sides, even with left-handed ball handling.
    private void ReadSimple(out float forward, out float reverse, out Vector2 move, out float yaw)
    {
        forward = ReadFloat(throttleInput);
        reverse = ReadFloat(brakeInput);
        move = _leftStick.ReadValue<Vector2>();
        yaw = ReadVector(steerStick).x;
        var pad = Gamepad.current;
        if (pad != null)
        {
            forward = Mathf.Max(forward, pad.rightTrigger.ReadValue());
            reverse = Mathf.Max(reverse, pad.leftTrigger.ReadValue());
            var stick = pad.leftStick.ReadValue();
            if (stick.sqrMagnitude > move.sqrMagnitude) move = stick;
            float turn = pad.rightStick.ReadValue().x;
            if (Mathf.Abs(turn) > Mathf.Abs(yaw)) yaw = turn;
        }
        forward = Mathf.InverseLerp(0.08f, 1f, forward);
        reverse = Mathf.InverseLerp(0.08f, 1f, reverse);
        move = Vector2.ClampMagnitude(new Vector2(Axis(move.x), Axis(move.y)), 1f);
        yaw = Axis(yaw);
    }

    private static float Axis(float v) => Mathf.Sign(v) * Mathf.InverseLerp(0.16f, 1f, Mathf.Abs(v));

    private bool SimpleTakeoff(float dt)
    {
        if (dt <= 0f || VRSetupMenu.IsOpen || (_flow != null && _flow.BlocksTakeoff))
        {
            _waitControlRelease = true;
            return false;
        }
        ReadSimple(out float forward, out float reverse, out Vector2 move, out float yaw);
        if (_waitControlRelease)
        {
            if (forward == 0f && reverse == 0f && move == Vector2.zero && yaw == 0f &&
                !_landAction.IsPressed() && !_aimAction.IsPressed()) _waitControlRelease = false;
            return false;
        }
        if (forward < 0.18f || reverse > 0f) return false;
        if (!_grab.isSelected) BringBroomWithinReach();
        return true;
    }

    private void FlySimple(float dt)
    {
        ReadSimple(out float forward, out float reverse, out Vector2 move, out float yaw);
        if (_waitControlRelease)
        {
            if (forward == 0f && reverse == 0f && move == Vector2.zero && yaw == 0f &&
                !_landAction.IsPressed() && !_aimAction.IsPressed()) _waitControlRelease = false;
            forward = reverse = yaw = 0f;
            move = Vector2.zero;
        }
        if (!_waitControlRelease && _landAction.WasPressedThisFrame())
        {
            _state = FlightState.Landing;
            _waitControlRelease = forward > 0f;
            _sideSpeed = 0f;
            Pulse(0.3f, 0.1f);
            return;
        }

        // Turn the origin around the tracked head. Looking at the ball never changes height.
        Vector3 before = Flat(_course);
        _course = before;
        if (!_waitControlRelease && _aimAction.WasPressedThisFrame()) _course = Flat(head.forward);
        if (yaw != 0f)
        {
            float angle = yaw * simpleTurnRate * Mathf.Min(dt, 0.05f);
            rig.RotateAroundCameraUsingOriginUp(angle);
            _course = Quaternion.AngleAxis(angle, Vector3.up) * _course;
            Physics.SyncTransforms();
        }

        bool holdingBoth = forward > 0f && reverse > 0f;
        float target = holdingBoth ? 0f : topSpeed * (forward - reverse * 0.5f);
        // Pass through zero first. No forward coasting while trying to back up.
        if (target * _speed < 0f) target = 0f;
        float rate = Mathf.Abs(target) > Mathf.Abs(_speed) ? accelerationRate : brakeDeceleration * (holdingBoth ? 2f : 1.5f);
        _speed = Mathf.MoveTowards(_speed, target, rate * dt);
        if (holdingBoth) move = Vector2.zero;
        _vertical = Mathf.MoveTowards(_vertical, move.y * climbSpeed, 22f * dt);
        _sideSpeed = Mathf.MoveTowards(_sideSpeed, move.x * climbSpeed, 22f * dt);
        Vector3 lateral = Vector3.Cross(Vector3.up, _course) * _sideSpeed;
        Move(_course * _speed + lateral + Vector3.up * _vertical, dt);
        UpdateTelemetry(before, holdingBoth ? 0f : forward, dt);
    }

    private void UpdateFlying(float dt)
    {
        if (dt <= 0f) return;    // меню-шляпа остановило время
        if (VRPreferences.Simple) { FlySimple(dt); return; }

        float throttle = ReadFloat(throttleInput);
        float brake = ReadFloat(brakeInput);
        Vector2 stick = ReadVector(steerStick);

        if (_waitControlRelease)
        {
            if (throttle < 0.1f && brake < 0.1f && stick.sqrMagnitude < 0.1f
                && !_landAction.IsPressed() && !_aimAction.IsPressed()) _waitControlRelease = false;
            throttle = brake = 0f;
            stick = Vector2.zero;
        }

        if (!_waitControlRelease && _landAction.WasPressedThisFrame())
        {
            _state = FlightState.Landing;
            Pulse(0.3f, 0.1f);
            return;
        }

        Vector3 previousFlat = Flat(_course);
        // Поворот рывком: вращаем весь XR Origin вокруг головы
        if (!_snapLatched && Mathf.Abs(stick.x) > 0.75f)
        {
            float angle = Mathf.Sign(stick.x) * snapTurnDegrees;
            rig.RotateAroundCameraUsingOriginUp(angle);
            _course = Quaternion.AngleAxis(angle, Vector3.up) * _course;
            _snapLatched = true;
            Physics.SyncTransforms();
        }
        else if (Mathf.Abs(stick.x) < 0.3f)
        {
            _snapLatched = false;
        }

        if (VRPreferences.Steering == FlightSteering.FollowHead)
            _course = Vector3.Slerp(_course, head.forward, 1f - Mathf.Exp(-steerSharpness * dt)).normalized;
        else
        {
            // Осмотр мяча и партнёров не меняет направление движения.
            if (!_waitControlRelease && _aimAction.WasPressedThisFrame()) _course = Flat(head.forward);
            _course = Flat(_course);
        }

        // Скорость: газ разгоняет, без газа метла медленно сбавляет, тормоз останавливает
        if (brake > 0.1f)
        {
            _speed = Mathf.MoveTowards(_speed, 0f, brakeDeceleration * brake * dt);
        }
        else
        {
            float target = topSpeed * throttle;
            float rate = target > _speed ? accelerationRate : coastDeceleration;
            _speed = Mathf.MoveTowards(_speed, target, rate * dt);
        }

        // Подъём и спуск стиком
        float verticalTarget = brake > 0.1f ? 0f : Mathf.Abs(stick.y) > 0.15f ? stick.y * climbSpeed : 0f;
        _vertical = Mathf.Lerp(_vertical, verticalTarget, 1f - Mathf.Exp(-6f * dt));

        Move(_course * _speed + Vector3.up * _vertical, dt);
        UpdateTelemetry(previousFlat, throttle, dt);
    }

    private void UpdateLanding(float dt)
    {
        if (dt <= 0f) return;

        float throttle = ReadFloat(throttleInput);
        if (VRPreferences.Simple && Gamepad.current != null)
            throttle = Mathf.Max(throttle, Gamepad.current.rightTrigger.ReadValue());
        if (_waitControlRelease)
        {
            if (throttle < 0.1f && !_landAction.IsPressed() && !_aimAction.IsPressed()) _waitControlRelease = false;
            throttle = 0f;
        }
        if (throttle > 0.5f)                 // передумал садиться
        {
            _state = FlightState.Flying;
            return;
        }

        Vector3 previousFlat = Flat(_course);
        _speed = Mathf.MoveTowards(_speed, 0f, brakeDeceleration * 0.5f * dt);

        // У земли снижаемся медленнее, чтобы не «шлёпнуться»
        float height = HeightAboveGround();
        float down = Mathf.Min(landingSpeed, 0.4f + height * 1.5f);
        _vertical = Mathf.MoveTowards(_vertical, -down, 10f * dt);

        Move(previousFlat * _speed + Vector3.up * _vertical, dt);
        UpdateTelemetry(previousFlat, 0f, dt);

        if (_body.isGrounded || height < 0.03f) Dismount();
    }

    private void Dismount()
    {
        _state = FlightState.OnFoot;
        _speed = 0f;
        _vertical = _sideSpeed = 0f;
        CurrentSpeed = 0f;
        YawRateNow = 0f;
        PitchAngle = 0f;
        Velocity = Vector3.zero;
        IsBoosting = false;

        _rb.interpolation = _savedInterpolation;
        _waitControlRelease = VRPreferences.Simple;
        _waitGripRelease = true;             // хват включится, когда обе руки отпустят кнопки
        Pulse(0.4f, 0.15f);
    }

    /// <summary>Двигает игрока CharacterController-ом: земля и холмы не пускают вниз.</summary>
    private void Move(Vector3 velocity, float dt)
    {
        // Потолок по высоте
        if (velocity.y > 0f && HeightAboveGround() > maxHeightAboveGround) velocity.y = 0f;

        // Край мира: дальше террейна не улетаем
        var terrain = Terrain.activeTerrain;
        if (terrain != null && terrain.terrainData != null)
        {
            Vector3 min = terrain.transform.position + new Vector3(worldEdgeMargin, 0f, worldEdgeMargin);
            Vector3 max = terrain.transform.position + terrain.terrainData.size - new Vector3(worldEdgeMargin, 0f, worldEdgeMargin);
            Vector3 h = head.position;
            if ((h.x < min.x && velocity.x < 0f) || (h.x > max.x && velocity.x > 0f)) velocity.x = 0f;
            if ((h.z < min.z && velocity.z < 0f) || (h.z > max.z && velocity.z > 0f)) velocity.z = 0f;
        }

        UpdateBodyCapsule();
        velocity += _knock;
        _knock = Vector3.MoveTowards(_knock, Vector3.zero, 9f * dt);

        _body.Move(velocity * dt);
        Velocity = _body.velocity;
    }

    /// <summary>Капсула игрока: от пола XR Origin до головы, по месту головы.</summary>
    private void UpdateBodyCapsule()
    {
        Vector3 local = rig.transform.InverseTransformPoint(head.position);
        float height = Mathf.Clamp(local.y, 0.6f, 2.2f);
        _body.height = height;
        _body.center = new Vector3(local.x, height * 0.5f + _body.skinWidth, local.z);
    }

    private void UpdateTelemetry(Vector3 previousFlat, float throttle, float dt)
    {
        CurrentSpeed = _speed;
        YawRateNow = Vector3.SignedAngle(previousFlat, Flat(_course), Vector3.up) / dt;
        Vector3 v = Velocity;
        float flat = new Vector2(v.x, v.z).magnitude;
        PitchAngle = v.sqrMagnitude > 0.01f ? Mathf.Atan2(v.y, flat) * Mathf.Rad2Deg : 0f;
        IsBoosting = throttle > 0.9f;
    }

    // ───────────────────────── поза метлы ─────────────────────────

    /// <summary>Где должна быть метла, чтобы игрок на ней сидел.</summary>
    private void SeatPose(float dt, out Vector3 position, out Quaternion rotation)
    {
        Vector3 forward = Flat(_course);

        // Нос вверх при наборе высоты, вниз при снижении
        Vector3 motion = _course * _speed + Vector3.up * _vertical;
        float targetPitch = 0f;
        if (motion.sqrMagnitude > 0.04f)
        {
            float elevation = Mathf.Atan2(motion.y, new Vector2(motion.x, motion.z).magnitude) * Mathf.Rad2Deg;
            targetPitch = Mathf.Clamp(elevation, -maxVisualPitch, maxVisualPitch) * Mathf.Clamp01(motion.magnitude / 3f);
        }
        float targetBank = Mathf.Clamp(-YawRateNow * 0.4f, -maxVisualBank, maxVisualBank);
        if (dt > 0f)
        {
            float k = 1f - Mathf.Exp(-4f * dt);
            _visualPitch = Mathf.Lerp(_visualPitch, targetPitch, k);
            _visualBank = Mathf.Lerp(_visualBank, targetBank, k);
        }

        Quaternion world = Quaternion.LookRotation(forward, Vector3.up) * Quaternion.Euler(-_visualPitch, 0f, _visualBank);
        rotation = world * Quaternion.Inverse(Quaternion.LookRotation(_handleLocal, _upLocal));

        Vector3 seatWorld = head.position - Vector3.up * seatBelowEyes - forward * 0.1f;
        Vector3 seatLocal = _middleLocal - _handleLocal * seatBehindMiddle;
        position = seatWorld - rotation * Vector3.Scale(transform.lossyScale, seatLocal);
    }

    /// <summary>Оси модели: куда смотрит черенок и где середина древка.</summary>
    private void ComputeBroomAxes()
    {
        var capsule = GetComponent<CapsuleCollider>();
        var grip = transform.Find("GripPoint");
        var secondary = transform.Find("SecondaryGripPoint");

        _middleLocal = capsule != null ? capsule.center : Vector3.zero;
        if (grip != null && secondary != null && (secondary.localPosition - grip.localPosition).sqrMagnitude > 1e-4f)
        {
            _handleLocal = (secondary.localPosition - grip.localPosition).normalized;
            _middleLocal = grip.localPosition;
        }
        else if (capsule != null)
        {
            _handleLocal = capsule.direction == 0 ? Vector3.right : capsule.direction == 1 ? Vector3.up : Vector3.forward;
        }
        else
        {
            _handleLocal = Vector3.forward;
        }

        Vector3 up = Mathf.Abs(Vector3.Dot(_handleLocal, Vector3.up)) < 0.9f ? Vector3.up : Vector3.forward;
        _upLocal = Vector3.ProjectOnPlane(up, _handleLocal).normalized;
    }

    // ───────────────────────── помощники ─────────────────────────

    private float HeightAboveGround()
    {
        return TryGroundHeight(head.position, out float ground) ? rig.transform.position.y - ground : float.MaxValue;
    }

    /// <summary>Высота поверхности под точкой (земля, террейн, любые коллайдеры, кроме метлы и самого игрока).</summary>
    private bool TryGroundHeight(Vector3 point, out float height)
    {
        height = float.NegativeInfinity;
        int count = Physics.RaycastNonAlloc(point + Vector3.up * 30f, Vector3.down, _hits, 3000f, ~0, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
        {
            var c = _hits[i].collider;
            if (c == null || IsOurs(c)) continue;
            height = Mathf.Max(height, _hits[i].point.y);
        }
        return !float.IsNegativeInfinity(height);
    }

    private bool IsOurs(Collider c)
    {
        Transform t = c.transform;
        return t.IsChildOf(transform) || (rig != null && t.IsChildOf(rig.transform));
    }

    private void SetIgnoreBody(bool ignore)
    {
        if (_body == null) return;
        foreach (var c in _broomColliders)
            if (c != null) Physics.IgnoreCollision(_body, c, ignore);
    }

    private Vector3 Flat(Vector3 v)
    {
        v.y = 0f;
        if (v.sqrMagnitude < 1e-4f) v = rig != null ? rig.transform.forward : Vector3.forward;
        v.y = 0f;
        return v.normalized;
    }

    /// <summary>Толкнуть игрока в полёте (например, при попадании мяча). Скорость в м/с, затухает сама.</summary>
    public void Knock(Vector3 velocity)
    {
        if (IsMounted) _knock += velocity;
    }

    /// <summary>Короткая вибрация обоих контроллеров.</summary>
    public void Pulse(float amplitude, float duration)
    {
        if (_haptics == null) return;
        foreach (var h in _haptics)
            if (h != null) h.SendHapticImpulse(amplitude, duration);
    }

    private readonly System.Collections.Generic.List<InputAction> _fallbackActions = new();

    private void ResolveActions()
    {
        foreach (var manager in FindObjectsByType<InputActionManager>(FindObjectsSortMode.None))
        {
            if (manager.actionAssets == null) continue;
            foreach (var asset in manager.actionAssets)
            {
                if (asset == null) continue;
                Fill(ref throttleInput, asset, "XRI Right Interaction/Activate Value");
                Fill(ref brakeInput, asset, "XRI Left Interaction/Activate Value");
                Fill(ref steerStick, asset, "XRI Right/Thumbstick");
                Fill(ref leftGripInput, asset, "XRI Left Interaction/Select Value");
                Fill(ref rightGripInput, asset, "XRI Right Interaction/Select Value");
            }
        }

        BindIfMissing(ref throttleInput, "Broom right trigger", "<XRController>{RightHand}/trigger");
        BindIfMissing(ref brakeInput, "Broom left trigger", "<XRController>{LeftHand}/trigger");
        BindIfMissing(ref steerStick, "Broom right stick", "<XRController>{RightHand}/primary2DAxis");
        BindIfMissing(ref leftGripInput, "Broom left grip", "<XRController>{LeftHand}/grip");
        BindIfMissing(ref rightGripInput, "Broom right grip", "<XRController>{RightHand}/grip");
    }

    private void BindIfMissing(ref InputActionProperty property, string name, string binding)
    {
        if (property.action != null && property.action.bindings.Count > 0) return;
        var action = new InputAction(name, InputActionType.Value, binding);
        action.Enable();
        _fallbackActions.Add(action);
        property = new InputActionProperty(action);
    }

    private static void Fill(ref InputActionProperty property, InputActionAsset asset, string path)
    {
        var current = property.action;
        if (current != null && current.bindings.Count > 0) return;
        var found = asset.FindAction(path);
        if (found != null) property = new InputActionProperty(found);
    }

    private static float ReadFloat(InputActionProperty property)
    {
        var action = property.action;
        if (action == null) return 0f;
        if (!action.enabled) action.Enable();
        return action.ReadValue<float>();
    }

    private static Vector2 ReadVector(InputActionProperty property)
    {
        var action = property.action;
        if (action == null) return Vector2.zero;
        if (!action.enabled) action.Enable();
        return action.ReadValue<Vector2>();
    }
}
