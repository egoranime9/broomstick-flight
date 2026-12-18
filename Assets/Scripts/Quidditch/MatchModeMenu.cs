using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>Выбор режима перед каждым матчем, в том числе при прямом запуске Level5.</summary>
public class MatchModeMenu : MonoBehaviour
{
    QuidditchMatch _match;
    Transform _head;
    HatMenu _hat;
    BriefingCard _card;
    Material _menuMaterial;
    MatchMode _selected = MatchMode.Canonical;
    InputAction _stick, _confirm;
    bool _stickLatched;
    bool _confirmArmed;
    float _openedAt;

    public void Initialize(QuidditchMatch match, Transform head)
    {
        _match = match;
        _head = head;
        _hat = FindAnyObjectByType<HatMenu>();
        _openedAt = Time.unscaledTime;
        VRPreferences.Changed += ConfigureInput;
        ConfigureInput();
        // Карточка должна читаться и тогда, когда контроллеры находятся перед лицом.
        _menuMaterial = new Material(Shader.Find("UI/Default"));
        _menuMaterial.SetInt("unity_GUIZTestMode", (int)UnityEngine.Rendering.CompareFunction.Always);
        _menuMaterial.renderQueue = 5000;
        Rebuild();
    }

    void ConfigureInput()
    {
        _stick?.Dispose(); _confirm?.Dispose();
        _stick = VRPreferences.HandAction("Match Mode", InputActionType.Value, false, "primary2DAxis");
        _stick.Enable();
        _confirm = VRPreferences.ConfirmAction("Confirm Match Mode");
        if (_card != null) Rebuild();
        _openedAt = Time.unscaledTime;
        _confirmArmed = false;
    }

    void Update()
    {
        if (_match == null || _stick == null) return;
        bool paused = Time.timeScale <= 0f || (_hat != null && _hat.IsOpen);
        if (_card != null) _card.gameObject.SetActive(!paused);
        if (paused) { _confirmArmed = false; return; }
        if (Time.unscaledTime - _openedAt < 0.5f) return;
        if (!_confirm.IsPressed()) _confirmArmed = true;

        var kb = Keyboard.current;
        var choice = _selected;
        QRole role = _match.Human != null ? _match.Human.Role : QRole.Chaser;
        QRole nextRole = role;
        if (kb != null)
        {
            if (kb.digit1Key.wasPressedThisFrame || kb.numpad1Key.wasPressedThisFrame) choice = MatchMode.Canonical;
            if (kb.digit2Key.wasPressedThisFrame || kb.numpad2Key.wasPressedThisFrame) choice = MatchMode.Demo;
            if (kb.digit3Key.wasPressedThisFrame) nextRole = QRole.Chaser;
            if (kb.digit4Key.wasPressedThisFrame) nextRole = QRole.Seeker;
            if (kb.digit5Key.wasPressedThisFrame) nextRole = QRole.Keeper;
            if (kb.digit6Key.wasPressedThisFrame) nextRole = QRole.Beater;
            if (kb.leftArrowKey.wasPressedThisFrame || kb.rightArrowKey.wasPressedThisFrame)
                nextRole = (QRole)(((int)role + 1) % 4);
            if (kb.upArrowKey.wasPressedThisFrame || kb.downArrowKey.wasPressedThisFrame)
                choice = _selected == MatchMode.Canonical ? MatchMode.Demo : MatchMode.Canonical;
        }
        Vector2 stick = _stick.ReadValue<Vector2>();
        if (!_stickLatched && stick.sqrMagnitude > 0.5f)
        {
            if (Mathf.Abs(stick.x) > Mathf.Abs(stick.y)) nextRole = (QRole)(((int)role + 1) % 4);
            else choice = _selected == MatchMode.Canonical ? MatchMode.Demo : MatchMode.Canonical;
            _stickLatched = true;
        }
        if (stick.sqrMagnitude < 0.1f) _stickLatched = false;
        if (nextRole != role && _match.SelectHumanRole(nextRole)) Rebuild();
        if (choice != _selected) { _selected = choice; Rebuild(); }
        if (_confirmArmed && _confirm.WasPressedThisFrame()) _match.SelectMode(_selected);
    }

    void Rebuild()
    {
        if (_card != null) Destroy(_card.gameObject);
        _card = BriefingCard.Create(transform, _head, "ВЫБЕРИ РЕЖИМ МАТЧА",
            _selected == MatchMode.Canonical ? "КАНОН" : "ДЕМО", new[]
        {
            (_selected == MatchMode.Canonical ? "> " : "") + "КАНОН: без таймера. Снитч: +150 очков и конец матча.",
            (_selected == MatchMode.Demo ? "> " : "") + "ДЕМО: до 7 минут. Снитч: +150 очков и конец матча.",
            "Гол: +10. Побеждает команда с большим счётом. На паузе таймер стоит.",
            "ТВОЯ РОЛЬ: " + QuidditchMatch.RoleName(_match.Human != null ? _match.Human.Role : QRole.Chaser)
                + " — " + RoleDescription(_match.Human != null ? _match.Human.Role : QRole.Chaser)
        }, "СТИК: ↑↓ РЕЖИМ (1/2), ←→ РОЛЬ (3–6)\nКУРОК ВЕДУЩЕЙ / " + VRPreferences.MainButtonLabel + " / ENTER — НАЧАТЬ");
        var canvas = _card.GetComponent<Canvas>();
        canvas.overrideSorting = true;
        canvas.sortingOrder = 100;
        foreach (var graphic in _card.GetComponentsInChildren<UnityEngine.UI.Graphic>(true))
            graphic.material = _menuMaterial;
        var footer = _card.transform.Find("Content/Footer").GetComponent<UnityEngine.UI.Text>();
        footer.fontSize = 32;
    }

    static string RoleDescription(QRole role)
    {
        switch (role)
        {
            case QRole.Keeper: return "ловля, отбивание рукой, ввод и пасы";
            case QRole.Beater: return "возьми биту и отбивай бладжеры взмахом";
            case QRole.Seeker: return "найди снитч и поймай рукой";
            default: return "квоффл, пасы и голы";
        }
    }

    void OnDestroy()
    {
        VRPreferences.Changed -= ConfigureInput;
        _stick?.Dispose();
        _confirm?.Dispose();
        if (_menuMaterial != null) Destroy(_menuMaterial);
    }
}
