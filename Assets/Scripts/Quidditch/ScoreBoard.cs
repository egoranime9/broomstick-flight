using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Огромное табло над центром поля в стиле Persona: красный и зелёный скошенные блоки со счётом,
/// посередине время матча. Две стороны — видно с обеих длинных трибун. При голе счёт команды «подпрыгивает».
/// Создаёт интерфейс сам при запуске.
/// </summary>
public class ScoreBoard : MonoBehaviour
{
    const float CanvasWidth = 2400f, CanvasHeight = 700f;
    [SerializeField] private float worldWidth = 34f;

    static readonly Color Black = new Color32(10, 10, 10, 235);
    static readonly Color Red = new Color32(170, 24, 20, 255);
    static readonly Color Green = new Color32(55, 126, 33, 255);
    static readonly Color White = new Color32(246, 244, 228, 255);
    static readonly string[] Fonts = { "Copperplate Gothic Bold", "Copperplate", "Arial" };

    class Face
    {
        public Text red, green, time, caption;
        public RectTransform redBlock, greenBlock;
    }

    readonly List<Face> _faces = new List<Face>();
    float _redPunch, _greenPunch;
    float _jitter;

    void Awake()
    {
        Font font = LoadFont();
        for (int side = 0; side < 2; side++)
            _faces.Add(BuildFace(side, font));
    }

    public void SetScore(int red, int green)
    {
        foreach (var f in _faces)
        {
            f.red.text = red.ToString();
            f.green.text = green.ToString();
        }
    }

    public void SetTime(string time) { foreach (var f in _faces) f.time.text = time; }
    public void SetCaption(string caption) { foreach (var f in _faces) f.caption.text = caption; }

    public void Punch(QTeam team)
    {
        if (team == QTeam.Red) _redPunch = 1f; else _greenPunch = 1f;
    }

    void Update()
    {
        float dt = Time.unscaledDeltaTime;
        _redPunch = Mathf.MoveTowards(_redPunch, 0f, dt * 1.2f);
        _greenPunch = Mathf.MoveTowards(_greenPunch, 0f, dt * 1.2f);
        _jitter -= dt;
        bool jitter = _jitter <= 0f;
        if (jitter) _jitter = 0.08f;
        foreach (var f in _faces)
        {
            f.redBlock.localScale = Vector3.one * (1f + 0.18f * Mathf.Sin(_redPunch * Mathf.PI) );
            f.greenBlock.localScale = Vector3.one * (1f + 0.18f * Mathf.Sin(_greenPunch * Mathf.PI));
            if (jitter)
            {
                f.red.rectTransform.anchoredPosition = UnityEngine.Random.insideUnitCircle * (2f + 10f * _redPunch);
                f.green.rectTransform.anchoredPosition = UnityEngine.Random.insideUnitCircle * (2f + 10f * _greenPunch);
            }
        }
    }

    Face BuildFace(int side, Font font)
    {
        var go = new GameObject(side == 0 ? "Face Front" : "Face Back", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
        go.transform.SetParent(transform, false);
        go.transform.localRotation = Quaternion.Euler(0f, side == 0 ? 0f : 180f, 0f);
        go.transform.localPosition = new Vector3(0f, 0f, side == 0 ? -0.05f : 0.05f);
        var canvas = go.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        go.GetComponent<CanvasScaler>().dynamicPixelsPerUnit = 2f;
        var rt = (RectTransform)go.transform;
        rt.sizeDelta = new Vector2(CanvasWidth, CanvasHeight);
        rt.localScale = Vector3.one * (worldWidth / CanvasWidth);

        var face = new Face();
        var plate = Quad("Plate", rt, Black, 120f);
        Stretch(plate);

        face.redBlock = Block("Red", rt, Red, new Vector2(-640f, 40f), -3f);
        face.greenBlock = Block("Green", rt, Green, new Vector2(640f, 40f), 3f);
        Label("Red Name", face.redBlock, font, 90, White, TextAnchor.UpperCenter, "КРАСНЫЕ", new Vector2(0f, -20f));
        Label("Green Name", face.greenBlock, font, 90, White, TextAnchor.UpperCenter, "ЗЕЛЁНЫЕ", new Vector2(0f, -20f));
        face.red = Label("Red Score", face.redBlock, font, 300, White, TextAnchor.LowerCenter, "0", new Vector2(0f, 0f));
        face.green = Label("Green Score", face.greenBlock, font, 300, White, TextAnchor.LowerCenter, "0", new Vector2(0f, 0f));

        var timeBox = Quad("Time Box", rt, White, 40f);
        timeBox.anchorMin = timeBox.anchorMax = new Vector2(0.5f, 0.5f);
        timeBox.sizeDelta = new Vector2(560f, 220f);
        timeBox.anchoredPosition = new Vector2(0f, 60f);
        face.time = Label("Time", timeBox, font, 150, Black, TextAnchor.MiddleCenter, "00:00", Vector2.zero);
        face.caption = Label("Caption", rt, font, 70, White, TextAnchor.LowerCenter, "", new Vector2(0f, 40f));
        return face;
    }

    static RectTransform Block(string name, RectTransform parent, Color color, Vector2 position, float tilt)
    {
        var r = Quad(name, parent, color, 70f);
        r.anchorMin = r.anchorMax = new Vector2(0.5f, 0.5f);
        r.sizeDelta = new Vector2(900f, 560f);
        r.anchoredPosition = position;
        r.localRotation = Quaternion.Euler(0f, 0f, tilt);
        return r;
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

    static Text Label(string name, RectTransform parent, Font font, int size, Color color, TextAnchor anchor, string text, Vector2 offset)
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
        t.rectTransform.offsetMin += offset;
        t.rectTransform.offsetMax += offset;
        return t;
    }

    static void Stretch(RectTransform r)
    {
        r.anchorMin = Vector2.zero;
        r.anchorMax = Vector2.one;
        r.offsetMin = Vector2.zero;
        r.offsetMax = Vector2.zero;
    }

    static Font LoadFont()
    {
        var found = new List<string>();
        try
        {
            string[] installed = Font.GetOSInstalledFontNames();
            foreach (var name in Fonts)
                foreach (var os in installed)
                    if (string.Equals(os, name, StringComparison.OrdinalIgnoreCase)) { found.Add(os); break; }
        }
        catch (Exception) { }
        return found.Count > 0 ? Font.CreateDynamicFontFromOSFont(found.ToArray(), 64) : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
    }
}
