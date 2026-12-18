using System;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

public sealed class StartupMenu : MonoBehaviour
{
    public enum Choice { Quick, Custom, Training, Platform }
    Action<Choice> _selected;
    InputAction _selection, _confirm;
    BriefingCard _card;
    Material _material;
    HatMenu _hat;
    FuturiftBroomBridge _bridge;
    readonly RectTransform[] _rows = new RectTransform[4];
    readonly Image[] _background = new Image[4];
    Text _platform;
    int _index;
    bool _armed, _latched, _open;

    public void Open(HatMenu hat, Action<Choice> selected)
    {
        _selected = selected;
        _hat = hat;
        _bridge = FindAnyObjectByType<FuturiftBroomBridge>();
        if (_hat != null) _hat.enabled = false;
        Time.timeScale = 0f;
        _open = true;

        _selection = new InputAction("Startup navigation", InputActionType.Value, expectedControlType: "Vector2");
        _selection.AddBinding("<XRController>{LeftHand}/primary2DAxis");
        _selection.AddBinding("<XRController>{RightHand}/primary2DAxis");
        _selection.Enable();
        _confirm = VRPreferences.ConfirmAction("Startup confirm", true);

        _material = new Material(Shader.Find("UI/Default"));
        _material.SetInt("unity_GUIZTestMode", (int)UnityEngine.Rendering.CompareFunction.Always);
        _material.renderQueue = 5000;
        var camera = Camera.main;
        _card = BriefingCard.Create(transform, camera != null ? camera.transform : null,
            "КВИДДИЧ", "СТАРТ", new[]
            {
                "СРАЗУ В МАТЧ С БОТАМИ\nОхотник  /  Демо до 7 минут",
                "НАСТРОИТЬ МАТЧ\nРука, калибровка, режим и роль",
                "ПРОЙТИ ОБУЧЕНИЕ\nСемь уроков от взлёта до игры в команде",
                "FutuRift v2"
            }, "СТИК ИЛИ СТРЕЛКИ  ↑ ↓     /     КУРОК, A, X ИЛИ ENTER");
        var canvas = _card.GetComponent<Canvas>();
        canvas.overrideSorting = true;
        canvas.sortingOrder = 200;
        for (int i = 0; i < _rows.Length; i++)
        {
            var row = _rows[i] = (RectTransform)_card.transform.Find("Content/Rule " + (i + 1));
            _background[i] = row.gameObject.AddComponent<Image>();
            _background[i].raycastTarget = false;
            var label = row.Find("Text").GetComponent<Text>();
            label.fontSize = 39;
            if (i == (int)Choice.Platform) _platform = label;
        }
        _card.transform.Find("Content/Footer").GetComponent<Text>().fontSize = 33;
        foreach (var graphic in _card.GetComponentsInChildren<Graphic>(true)) graphic.material = _material;
        Highlight(0);
    }

    void Highlight(int index)
    {
        _index = (index + _rows.Length) % _rows.Length;
        for (int i = 0; i < _rows.Length; i++)
            _background[i].color = i == _index ? new Color32(42, 105, 38, 255) : new Color32(30, 34, 30, 235);
    }

    void Update()
    {
        if (!_open) return;
        _platform.text = _bridge == null ? "FutuRift v2  /  недоступно" : _bridge.MenuLabel;
        var axis = _selection.ReadValue<Vector2>();
        var kb = Keyboard.current;
        if (!_latched && Mathf.Abs(axis.y) > 0.6f)
        {
            Highlight(_index + (axis.y < 0f ? 1 : -1));
            _latched = true;
        }
        if (axis.sqrMagnitude < 0.1f) _latched = false;
        if (!_confirm.IsPressed()) _armed = true;
        if (kb != null)
        {
            if (kb.upArrowKey.wasPressedThisFrame) Highlight(_index - 1);
            if (kb.downArrowKey.wasPressedThisFrame) Highlight(_index + 1);
            for (int i = 0; i < _rows.Length; i++)
                if (kb[Key.Digit1 + i].wasPressedThisFrame) { Submit(i); return; }
        }
        var mouse = Mouse.current;
        if (mouse != null && mouse.leftButton.wasPressedThisFrame && _card.Age > 0.9f &&
            Camera.main != null && !Camera.main.stereoEnabled)
        {
            for (int i = 0; i < _rows.Length; i++)
                if (RectTransformUtility.RectangleContainsScreenPoint(_rows[i], mouse.position.ReadValue(), Camera.main))
                { Submit(i); return; }
        }
        if (_armed && _confirm.WasPressedThisFrame()) Submit(_index);
    }

    void Submit(int index)
    {
        Highlight(index);
        if (index == (int)Choice.Platform)
        {
            if (_bridge != null) _bridge.ToggleOutput();
            return;
        }
        Close();
        _selected((Choice)index);
        Destroy(this);
    }

    void Close()
    {
        if (!_open) return;
        _open = false;
        if (_card != null)
        {
            _card.gameObject.SetActive(false);
            Destroy(_card.gameObject);
        }
        _selection?.Dispose();
        _confirm?.Dispose();
        if (_material != null) Destroy(_material);
        if (_hat != null) _hat.enabled = true;
        Time.timeScale = 1f;
    }

    void OnDestroy() => Close();
}
