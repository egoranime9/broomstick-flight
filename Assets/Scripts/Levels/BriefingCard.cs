using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Памятка в начале уровня в стиле меню игры (Persona): большая скошенная чёрная карточка,
/// зелёная плашка с названием, пункты правил «лесенкой» с зелёными номерами, мигающая подсказка внизу.
/// Влетает с подскоком, пункты выезжают по очереди, текст подрагивает. Висит перед глазами и лениво следует за взглядом.
/// </summary>
public class BriefingCard : MonoBehaviour
{
    const float CanvasWidth = 1400f, CanvasHeight = 1000f, WorldWidth = 0.95f;
    static readonly Vector3 Offset = new Vector3(0f, -0.08f, 1.45f);

    static readonly Color Plate = new Color32(10, 10, 10, 240);
    static readonly Color Green = new Color32(55, 126, 33, 255);
    static readonly Color White = new Color32(246, 244, 228, 255);
    static readonly string[] TitleFonts = { "Copperplate Gothic Bold", "Copperplate", "Arial" };
    static readonly string[] BodyFonts = { "Segoe UI", "Helvetica Neue", "Arial" };

    Transform _head;
    CanvasGroup _group;
    RectTransform _content;
    readonly List<(RectTransform rect, CanvasGroup group, Vector2 home)> _rows = new List<(RectTransform, CanvasGroup, Vector2)>();
    Text _title, _titleEcho, _footer;
    Vector2 _titleHome, _echoHome;
    float _age;
    float _hideAt = -1f;
    float _yaw;
    bool _yawReady, _following;
    float _jitter;

    public bool IsShowing => _hideAt < 0f;
    public float Age => _age;

    public static BriefingCard Create(Transform parent, Transform head, string kicker, string title, string[] rules, string footer)
    {
        var go = new GameObject("Briefing Card", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(CanvasGroup));
        go.transform.SetParent(parent, false);
        var card = go.AddComponent<BriefingCard>();
        card._head = head;
        card.Build(kicker, title, rules, footer);
        return card;
    }

    public void Hide()
    {
        if (_hideAt < 0f) _hideAt = _age;
    }

    void Build(string kicker, string title, string[] rules, string footer)
    {
        var canvas = GetComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        GetComponent<CanvasScaler>().dynamicPixelsPerUnit = 4f;
        _group = GetComponent<CanvasGroup>();
        var rt = (RectTransform)transform;
        rt.sizeDelta = new Vector2(CanvasWidth, CanvasHeight);

        _content = new GameObject("Content", typeof(RectTransform)).GetComponent<RectTransform>();
        _content.SetParent(rt, false);
        Stretch(_content);

        Font titleFont = LoadFont(TitleFonts);
        Font bodyFont = LoadFont(BodyFonts);

        var plate = Quad("Plate", _content, Plate, 90f);
        Stretch(plate);
        var edge = Quad("Edge", _content, Green, 90f);
        edge.anchorMin = new Vector2(0f, 0f);
        edge.anchorMax = new Vector2(1f, 0f);
        edge.sizeDelta = new Vector2(0f, 22f);
        edge.anchoredPosition = new Vector2(0f, 11f);

        // Зелёная плашка с названием, чуть наклонена
        var band = Quad("Title Band", _content, Green, 60f);
        band.anchorMin = band.anchorMax = new Vector2(0f, 1f);
        band.pivot = new Vector2(0f, 1f);
        band.sizeDelta = new Vector2(900f, 230f);
        band.anchoredPosition = new Vector2(40f, -40f);
        band.localRotation = Quaternion.Euler(0f, 0f, 3f);

        var kick = Label("Kicker", band, titleFont, 46, Plate, TextAnchor.UpperLeft, kicker);
        kick.rectTransform.offsetMin = new Vector2(70f, 0f);
        kick.rectTransform.offsetMax = new Vector2(0f, -18f);
        _titleEcho = Label("Title Echo", band, titleFont, 130, Plate, TextAnchor.LowerLeft, title);
        _title = Label("Title", band, titleFont, 130, White, TextAnchor.LowerLeft, title);
        foreach (var t in new[] { _titleEcho, _title })
        {
            t.rectTransform.offsetMin = new Vector2(70f, 14f);
            t.rectTransform.offsetMax = Vector2.zero;
        }
        _titleHome = _title.rectTransform.anchoredPosition;
        _echoHome = _titleEcho.rectTransform.anchoredPosition + new Vector2(10f, -8f);

        // Правила «лесенкой»
        for (int i = 0; i < rules.Length; i++)
        {
            var row = new GameObject($"Rule {i + 1}", typeof(RectTransform), typeof(CanvasGroup)).GetComponent<RectTransform>();
            row.SetParent(_content, false);
            row.anchorMin = row.anchorMax = new Vector2(0f, 1f);
            row.pivot = new Vector2(0f, 1f);
            row.sizeDelta = new Vector2(1240f, 120f);
            var home = new Vector2(60f + (i % 2) * 34f, -310f - i * 135f);
            row.anchoredPosition = home;

            var num = Quad("Number", row, Green, 30f);
            num.anchorMin = num.anchorMax = new Vector2(0f, 0.5f);
            num.pivot = new Vector2(0f, 0.5f);
            num.sizeDelta = new Vector2(110f, 104f);
            num.anchoredPosition = Vector2.zero;
            num.localRotation = Quaternion.Euler(0f, 0f, i % 2 == 0 ? -4f : 4f);
            var numText = Label("N", num, titleFont, 72, White, TextAnchor.MiddleCenter, (i + 1).ToString());
            numText.rectTransform.anchoredPosition = new Vector2(4f, 0f);

            var text = Label("Text", row, bodyFont, 46, White, TextAnchor.MiddleLeft, rules[i]);
            text.rectTransform.offsetMin = new Vector2(150f, 0f);
            text.rectTransform.offsetMax = Vector2.zero;
            text.horizontalOverflow = HorizontalWrapMode.Wrap;

            var g = row.GetComponent<CanvasGroup>();
            g.alpha = 0f;
            _rows.Add((row, g, home));
        }

        _footer = Label("Footer", _content, titleFont, 44, Green, TextAnchor.LowerRight, footer);
        _footer.rectTransform.offsetMin = new Vector2(60f, 48f);
        _footer.rectTransform.offsetMax = new Vector2(-70f, 0f);

        transform.localScale = Vector3.zero;
    }

    void LateUpdate()
    {
        float dt = Time.unscaledDeltaTime;
        _age += dt;

        // Появление с подскоком и исчезновение с закруткой, как у карточек меню-шляпы
        float scale, spin;
        if (_hideAt < 0f)
        {
            float t = Mathf.Clamp01(_age / 0.35f);
            scale = 1f + Mathf.Sin(t * Mathf.PI) * 0.12f * (1f - t);
            scale *= Mathf.SmoothStep(0f, 1f, t);
            spin = Mathf.Lerp(-10f, 0f, Mathf.SmoothStep(0f, 1f, t));
            _group.alpha = Mathf.Clamp01(t * 2f);
        }
        else
        {
            float t = Mathf.Clamp01((_age - _hideAt) / 0.25f);
            scale = 1f - t;
            spin = 120f * t;
            _group.alpha = 1f - t;
            if (t >= 1f)
            {
                Destroy(gameObject);
                return;
            }
        }

        if (_head != null)
        {
            float headYaw = _head.eulerAngles.y;
            if (!_yawReady) { _yaw = headYaw; _yawReady = true; }
            float delta = Mathf.DeltaAngle(_yaw, headYaw);
            if (Mathf.Abs(delta) > 25f) _following = true;
            else if (Mathf.Abs(delta) < 3f) _following = false;
            if (_following) _yaw += delta * (1f - Mathf.Exp(-4f * dt));
            Vector3 position = _head.position + Quaternion.Euler(0f, _yaw, 0f) * Offset;
            transform.SetPositionAndRotation(position, Quaternion.LookRotation(position - _head.position, Vector3.up));
        }
        transform.localScale = Vector3.one * (WorldWidth / CanvasWidth * scale);
        _content.localRotation = Quaternion.Euler(0f, 0f, spin);

        // Пункты выезжают слева по очереди
        for (int i = 0; i < _rows.Count; i++)
        {
            float t = Mathf.Clamp01((_age - 0.3f - i * 0.12f) / 0.22f);
            var (rect, group, home) = _rows[i];
            group.alpha = t;
            rect.anchoredPosition = home + new Vector2(-160f * (1f - Mathf.SmoothStep(0f, 1f, t)), 0f);
        }

        // Дрожание заголовка и мигание подсказки
        _jitter -= dt;
        if (_jitter <= 0f)
        {
            _jitter = 0.07f;
            _title.rectTransform.anchoredPosition = _titleHome + UnityEngine.Random.insideUnitCircle * 2.5f;
            _titleEcho.rectTransform.anchoredPosition = _echoHome + UnityEngine.Random.insideUnitCircle * 5f;
        }
        var c = _footer.color;
        c.a = _age < 1.5f ? 0f : 0.55f + 0.45f * Mathf.Abs(Mathf.Sin(_age * 3f));
        _footer.color = c;
    }

    static RectTransform Quad(string name, RectTransform parent, Color color, float skew)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(SlantedQuad));
        go.transform.SetParent(parent, false);
        var q = go.GetComponent<SlantedQuad>();
        q.color = color;
        q.Skew = skew;
        q.raycastTarget = false;
        return q.rectTransform;
    }

    static Text Label(string name, RectTransform parent, Font font, int size, Color color, TextAnchor anchor, string text)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Text));
        go.transform.SetParent(parent, false);
        var t = go.GetComponent<Text>();
        t.font = font;
        t.fontStyle = FontStyle.Bold;
        t.fontSize = size;
        t.alignment = anchor;
        t.horizontalOverflow = HorizontalWrapMode.Overflow;
        t.verticalOverflow = VerticalWrapMode.Overflow;
        t.color = color;
        t.text = text;
        t.raycastTarget = false;
        Stretch(t.rectTransform);
        return t;
    }

    static void Stretch(RectTransform r)
    {
        r.anchorMin = Vector2.zero;
        r.anchorMax = Vector2.one;
        r.offsetMin = Vector2.zero;
        r.offsetMax = Vector2.zero;
    }

    static Font LoadFont(string[] wanted)
    {
        var found = new List<string>();
        try
        {
            string[] installed = Font.GetOSInstalledFontNames();
            foreach (var name in wanted)
                foreach (var os in installed)
                    if (string.Equals(os, name, StringComparison.OrdinalIgnoreCase)) { found.Add(os); break; }
        }
        catch (Exception) { }
        return found.Count > 0
            ? Font.CreateDynamicFontFromOSFont(found.ToArray(), 64)
            : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
    }
}
