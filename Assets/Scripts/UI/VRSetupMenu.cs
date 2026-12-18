using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

/// <summary>Единая настройка полёта перед игрой и через шляпу, без зависимости от платформы.</summary>
public class VRSetupMenu : MonoBehaviour
{
    public static bool IsOpen { get; private set; }
    BroomController _broom;
    HatMenu _hat;
    BriefingCard _card;
    Material _material;
    InputAction _stick, _confirm;
    DominantHand _hand;
    FlightSteering _steering;
    int _row;
    bool _latched, _confirmArmed;
    bool _open;
    float _openedAt, _restoreTime;
    string _status = "Сядь удобно. Калибровка доступна до посадки на метлу.";

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetSession() => IsOpen = false;

    public void Open()
    {
        if (_open) return;
        _broom = FindAnyObjectByType<BroomController>();
        _hat = FindAnyObjectByType<HatMenu>();
        if (_hat != null) { _hat.CloseImmediately(); _hat.enabled = false; }
        _restoreTime = Time.timeScale > 0f ? Time.timeScale : 1f;
        Time.timeScale = 0f;
        _hand = VRPreferences.Hand;
        _steering = VRPreferences.Steering;
        _row = 0;
        _latched = false;
        _confirmArmed = false;
        _open = IsOpen = true;
        _openedAt = Time.unscaledTime;
        // На экране настройки подходят оба контроллера, в том числе до выбора руки.
        _stick = new InputAction("VR Setup Navigation", InputActionType.Value);
        _stick.AddBinding("<XRController>{LeftHand}/primary2DAxis");
        _stick.AddBinding("<XRController>{RightHand}/primary2DAxis");
        _stick.Enable();
        _confirm = VRPreferences.ConfirmAction("VR Setup Confirm", true);
        _material = new Material(Shader.Find("UI/Default"));
        _material.SetInt("unity_GUIZTestMode", (int)UnityEngine.Rendering.CompareFunction.Always);
        _material.renderQueue = 5000;
        Rebuild();
    }

    public void Complete()
    {
        if (!_open) return;
        VRPreferences.Apply(_hand, _steering);
        VRPreferences.SessionConfigured = true;
        Close();
    }

    void Close()
    {
        _open = IsOpen = false;
        if (_card != null)
        {
            _card.gameObject.SetActive(false);
            Destroy(_card.gameObject);
        }
        _stick?.Dispose(); _stick = null;
        _confirm?.Dispose(); _confirm = null;
        if (_material != null) Destroy(_material);
        if (_hat != null) _hat.enabled = true;
        Time.timeScale = _restoreTime;
        Debug.Log("[VR Setup] Closed; hand=" + VRPreferences.Hand + "; steering=" + VRPreferences.Steering);
    }

    void OnDestroy() { if (_open) Close(); }

    void Update()
    {
        if (!_open || Time.unscaledTime - _openedAt < 0.5f) return;
        if (!_confirm.IsPressed()) _confirmArmed = true;
        var kb = Keyboard.current;
        Vector2 axis = _stick.ReadValue<Vector2>();
        bool up = kb != null && kb.upArrowKey.wasPressedThisFrame;
        bool down = kb != null && kb.downArrowKey.wasPressedThisFrame;
        bool change = kb != null && (kb.leftArrowKey.wasPressedThisFrame || kb.rightArrowKey.wasPressedThisFrame);
        bool dirty = false;
        if (!_latched && axis.sqrMagnitude > 0.5f)
        {
            if (Mathf.Abs(axis.y) > Mathf.Abs(axis.x)) { up |= axis.y > 0; down |= axis.y < 0; }
            else change = true;
            _latched = true;
        }
        if (axis.sqrMagnitude < 0.1f) _latched = false;
        if (up || down) { _row = (_row + (up ? 3 : 1)) % 4; dirty = true; }
        if (kb != null && kb.digit1Key.wasPressedThisFrame) { _hand = DominantHand.Right; dirty = true; }
        if (kb != null && kb.digit2Key.wasPressedThisFrame) { _hand = DominantHand.Left; dirty = true; }
        if (change)
        {
            if (_row == 0) _hand = _hand == DominantHand.Right ? DominantHand.Left : DominantHand.Right;
            if (_row == 1) CycleSteering();
            dirty = true;
        }
        if (_confirmArmed && _confirm.WasPressedThisFrame())
        {
            if (_row == 0) { _hand = _hand == DominantHand.Right ? DominantHand.Left : DominantHand.Right; dirty = true; }
            else if (_row == 1) { CycleSteering(); dirty = true; }
            else if (_row == 2)
            {
                _status = _broom != null && _broom.CalibrateSeatedPose()
                    ? "Поза настроена. Метла перед тобой. Смотри прямо при посадке."
                    : "Сначала приземлись и отпусти метлу, затем повтори калибровку.";
                dirty = true;
            }
            else { Complete(); return; }
        }
        if (dirty) Rebuild();
    }

    void CycleSteering()
    {
        _steering = _steering == FlightSteering.Simple ? FlightSteering.HoldCourse :
            _steering == FlightSteering.HoldCourse ? FlightSteering.FollowHead : FlightSteering.Simple;
    }

    void Rebuild()
    {
        if (_card != null)
        {
            _card.gameObject.SetActive(false);
            Destroy(_card.gameObject);
        }
        string Mark(int row) => _row == row ? "> " : "";
        string hand = _hand == DominantHand.Right ? "ПРАВАЯ" : "ЛЕВАЯ";
        bool simple = _steering == FlightSteering.Simple;
        string steering = simple ? "ПРОСТОЙ ПОЛЁТ. R2 — вперёд, L2 — назад. Правый стик — поворот, левый — высота и сдвиг." :
            (_steering == FlightSteering.HoldCourse ? "УДЕРЖАНИЕ КУРСА" : "ЗА ВЗГЛЯДОМ") +
            ". Курок ведущей — газ, второй — тормоз. Стик ведущей — высота и поворот.";
        _card = BriefingCard.Create(transform, Camera.main != null ? Camera.main.transform : null,
            "РУКА И УПРАВЛЕНИЕ", "ПОЛЁТ", new[]
            {
                Mark(0) + "Ведущая рука — " + hand + ". " + (_hand == DominantHand.Left ? "X" : "A") + " — посадка. Мяч можно брать любой рукой.",
                Mark(1) + steering,
                Mark(2) + "КАЛИБРОВКА СИДЯ. " + _status,
                Mark(3) + "СОХРАНИТЬ И ПРОДОЛЖИТЬ. " + (simple ? "Для взлёта нажми правый курок." : "Для взлёта возьми метлу двумя руками.")
            }, "СТИК / СТРЕЛКИ — ПУНКТ; ВЛЕВО/ВПРАВО — ИЗМЕНИТЬ\nКУРОК / A / X / ENTER — ВЫБРАТЬ; 1/2 — РУКА");
        var canvas = _card.GetComponent<Canvas>();
        canvas.overrideSorting = true;
        canvas.sortingOrder = 200;
        foreach (var graphic in _card.GetComponentsInChildren<Graphic>(true)) graphic.material = _material;
        foreach (var label in _card.GetComponentsInChildren<Text>(true))
            if (label.name == "Text") label.fontSize = 40;
        _card.transform.Find("Content/Footer").GetComponent<Text>().fontSize = 30;
    }
}
