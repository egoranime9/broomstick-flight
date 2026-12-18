using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

// One guide per GameFlow. World space keeps it in both eyes of the OpenXR camera.
public sealed class ControlsGuide : MonoBehaviour
{
    enum Page { Start, Setup, Mode, Hat, Flight, Results }
    static bool _collapsed;
    InputAction _toggle;
    Camera _camera;
    RectTransform _panel;
    Material _material;
    Font _font;
    Text _heading, _body, _output, _vest, _toggleLabel;
    FuturiftBroomBridge _bridge;
    StartupMenu _start;
    HatMenu _hat;
    Page _page;
    QRole? _role;
    bool _dirty = true, _sending;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetGuide() => _collapsed = false;

    void Start()
    {
        _camera = Camera.main;
        if (_camera == null) { enabled = false; return; }
        _start = GetComponent<StartupMenu>();
        _bridge = FindAnyObjectByType<FuturiftBroomBridge>();
        _hat = FindAnyObjectByType<HatMenu>();
        VRPreferences.Changed += Bind;
        Bind();
        _panel = (RectTransform)new GameObject("Controls • VR", typeof(RectTransform), typeof(Canvas),
            typeof(CanvasScaler), typeof(Image)).transform;
        _panel.SetParent(_camera.transform, false);
        _panel.pivot = new Vector2(0, 1);
        var canvas = _panel.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        canvas.sortingOrder = 220;
        _panel.GetComponent<CanvasScaler>().dynamicPixelsPerUnit = 3;
        _material = new Material(Shader.Find("UI/Default")) { renderQueue = 5000 };
        _material.SetInt("unity_GUIZTestMode", (int)UnityEngine.Rendering.CompareFunction.Always);
        var bg = _panel.GetComponent<Image>();
        bg.material = _material;
        bg.color = new Color32(9, 17, 15, 225);
        bg.raycastTarget = false;
        _font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        _heading = Label("Section", 31, new Color32(164, 232, 114, 255), FontStyle.Bold);
        _body = Label("Bindings", 29, new Color32(249, 248, 238, 255), FontStyle.Normal);
        _output = Label("FutuRift", 26, new Color32(255, 213, 135, 255), FontStyle.Normal);
        _vest = Label("Vest", 26, new Color32(148, 216, 255, 255), FontStyle.Normal);
        _toggleLabel = Label("Toggle", 25, new Color32(164, 232, 114, 255), FontStyle.Bold);
    }

    Text Label(string id, int size, Color color, FontStyle style)
    {
        var t = new GameObject(id, typeof(RectTransform), typeof(Text)).GetComponent<Text>();
        t.rectTransform.SetParent(_panel, false);
        t.rectTransform.anchorMin = t.rectTransform.anchorMax = t.rectTransform.pivot = new Vector2(0, 1);
        t.rectTransform.sizeDelta = new Vector2(536, 48);
        t.material = _material;
        t.font = _font;
        t.fontSize = size;
        t.fontStyle = style;
        t.color = color;
        t.horizontalOverflow = HorizontalWrapMode.Wrap;
        t.verticalOverflow = VerticalWrapMode.Overflow;
        t.raycastTarget = false;
        return t;
    }

    void Bind()
    {
        _toggle?.Dispose();
        _toggle = VRPreferences.HandAction("Show bindings", InputActionType.Button, false, "secondaryButton");
        _toggle.AddBinding("<Keyboard>/f1");
        _toggle.Enable();
        _dirty = true;
    }

    void OnDestroy()
    {
        VRPreferences.Changed -= Bind;
        _toggle?.Dispose();
        if (_panel != null) Destroy(_panel.gameObject);
        if (_material != null) Destroy(_material);
    }

    void LateUpdate()
    {
        if (_camera == null || _panel == null) return;
        if (_toggle.WasPressedThisFrame()) { _collapsed = !_collapsed; _dirty = true; }
        var match = QuidditchMatch.Instance;
        Page page = _start != null ? Page.Start : VRSetupMenu.IsOpen ? Page.Setup :
            _hat != null && _hat.IsOpen ? Page.Hat :
            match != null && !match.IsPractice && !match.Mode.HasValue ? Page.Mode :
            match != null && match.IsFinished && !match.IsPractice ? Page.Results : Page.Flight;
        QRole? role = match != null && match.Human != null ? match.Human.Role : (QRole?)null;
        bool sending = _bridge != null && _bridge.OutputEnabled;
        if (_dirty || page != _page || role != _role || sending != _sending)
        {
            _dirty = false;
            _page = page;
            _role = role;
            _sending = sending;
            Layout();
        }
        if (!_collapsed && _bridge != null)
            _output.text = sending ? _bridge.Indicator + "   ·   F8 выкл.\n" + _bridge.Telemetry : _bridge.Indicator;

        if (!_collapsed && VestWind.Instance != null)
            _vest.text = VestWind.Instance.Indicator;

        const float z = 1.4f;
        bool vr = _camera.stereoEnabled;
        float top = vr ? 0.66f : Mathf.Tan(_camera.fieldOfView * Mathf.Deg2Rad * 0.5f) * 0.95f;
        float left = vr ? 0.78f : top * _camera.aspect;
        float width = Mathf.Min(vr ? 0.40f : left * 0.58f, top * 0.98f);
        if (page != Page.Flight && left > 0.42f) width = Mathf.Min(width, left - 0.36f);
        _panel.localPosition = new Vector3(-left, top, 1f) * z;
        _panel.localScale = Vector3.one * (z * width / 580f);
    }

    void Layout()
    {
        bool left = VRPreferences.IsLeft;
        string side = left ? "Л" : "П", other = left ? "П" : "Л";
        string a = VRPreferences.MainButtonLabel, b = left ? "Y" : "B";
        string toggle = (left ? "B" : "Y") + " / F1";
        _heading.text = "УПРАВЛЕНИЕ";
        _toggleLabel.text = toggle + (_collapsed ? "    ПОКАЗАТЬ УПРАВЛЕНИЕ" : "    СВЕРНУТЬ");
        switch (_page)
        {
            case Page.Start:
                _body.text = "Стик ↑↓ / стрелки — выбор\nКурок / A / X / Enter — открыть\n1   Быстрый матч с ботами\n2   Настроить матч\n3   Обучение\n4   Вкл. / выкл. FutuRift\nF7   Тест жилета на старте";
                break;
            case Page.Setup:
                _body.text = "Стик ↑↓ / стрелки — пункт\nСтик ←→ / стрелки — сменить\n1 / 2 — правая / левая рука\nКурок / A / X / Enter — выбрать\nДля выхода выбери «Сохранить»";
                break;
            case Page.Mode:
                _body.text = other + " стик ↑↓ / ↑↓ — режим\n1   Канон     2   Демо\n" + other + " стик ←→ / ←→ — роль\n3   Охотник     4   Ловец\n5   Вратарь     6   Загонщик\n" + side + " курок / " + a + " / Enter — начать";
                break;
            case Page.Hat:
                _body.text = other + " стик → / N — следующий\nИли встряхни шляпу к другой руке\n" + side + " курок / Enter — выбрать\nНадень шляпу / P — вернуться";
                break;
            case Page.Results:
                _body.text = a + " — ещё один матч\nШляпа / P — меню";
                break;
            default:
                _heading.text = "ПОЛЁТ   /   " + VRPreferences.MainHandLabel;
                _body.text = VRPreferences.Simple
                    ? "R2 — взлёт и вперёд   /   L2 — назад\nОба курка — тормоз\n" +
                      "Правый стик ←→ — поворот\nЛевый ↑↓ — высота, ←→ — сдвиг\n" +
                      a + " — посадка   /   " + b + " — курс по взгляду"
                    : "Оба хвата на метле — взлёт\n" +
                      side + " курок — газ / отмена посадки\n" + other + " курок — тормоз\n" +
                      side + " стик ↑↓ — высота, ←→ — поворот\n" +
                      (VRPreferences.Steering == FlightSteering.HoldCourse ? b + " — взять курс по взгляду" : "Взгляд задаёт курс") +
                      "\n" + a + " — посадка";
                _body.text += "\n" + other + " хват у головы / P — снять шляпу";
                if (_role.HasValue)
                {
                    _body.text += "\n<color=#A4E872><b>" + QuidditchMatch.RoleName(_role.Value) + "</b></color>\n";
                    if (_role == QRole.Beater)
                        _body.text += "Хват — бита, взмах — удар\nКлик " + side + " стика / F — вернуть биту";
                    else if (_role == QRole.Seeker)
                        _body.text += "Хват рядом со снитчем — поймать";
                    else
                        _body.text += "Хват — взять или отобрать мяч\nВзмах и отпусти — бросок\nВзгляд + клик " + side + " стика / F — пас" +
                            (_role == QRole.Keeper ? "\nЛадонью можно отбить мяч" : "");
                }
                if (QuidditchMatch.Instance == null || QuidditchMatch.Instance.IsPractice)
                    _body.text += "\n" + side + " курок / " + a + " / Enter — дальше";
                break;
        }
        _body.text += "\nF6 / клик " + other + " стика — сила жилета";
        float y = 16f;
        void Place(Text label, float height)
        {
            label.rectTransform.anchoredPosition = new Vector2(22, -y);
            label.rectTransform.sizeDelta = new Vector2(536, height);
            y += height;
        }
        _heading.enabled = _body.enabled = _vest.enabled = _output.enabled = !_collapsed;
        if (!_collapsed)
        {
            Place(_heading, 48);
            Place(_body, Mathf.Ceil(_body.preferredHeight) + 16);
            Place(_output, _sending ? 72 : 40);
            Place(_vest, 40);
        }
        Place(_toggleLabel, 38);
        _panel.sizeDelta = new Vector2(580, y + 8);
    }
}
