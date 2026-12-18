using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.XR.Interaction.Toolkit.Inputs;

/// <summary>
/// Четвёртый уровень — «Уворот».
///   1. Памятка с правилами (правый курок или A — понятно).
///   2. Сесть на метлу и влететь в светящуюся зону (цилиндр в небе: кольца сверху и снизу и световые столбы).
///   3. 24 секунды уворачиваться от двух чёрных мячей. Мяч вспыхивает на краю зоны (с любой стороны),
///      через миг летит в тебя. Чем дольше держишься, тем мячи быстрее и чаще.
///   4. Три жизни. Попадание — красная вспышка, толчок, вибрация и полторы секунды неуязвимости.
///   Выстоял — подтверждение следующего урока; жизни кончились — уровень начинается заново.
/// Объект стоит в центре дна зоны.
/// </summary>
public class DodgeLevel : MonoBehaviour
{
    enum Phase { Briefing, Approach, Survive, Won, Lost }
    public bool BlocksTakeoff => _phase == Phase.Briefing || _phase == Phase.Lost;
    public bool TrainingComplete => _phase == Phase.Won;

    [Header("Зона")]
    [SerializeField] private float zoneRadius = 22f;
    [SerializeField] private float zoneHeight = 16f;

    [Header("Испытание")]
    [SerializeField] private float duration = 120f;
    [SerializeField] private int lives = 3;
    [Tooltip("Скорость мяча в начале и в конце, м/с")]
    [SerializeField] private float startSpeed = 9f;
    [SerializeField] private float endSpeed = 25f;
    [Tooltip("Пауза между бросками в начале и в конце, с")]
    [SerializeField] private float startInterval = 4f;
    [SerializeField] private float endInterval = 1.4f;
    [Tooltip("Сколько мяч мигает на краю, прежде чем полететь, с")]
    [SerializeField] private float warnTime = 0.9f;
    [Tooltip("Радиус «тела» игрока для попадания, м")]
    [SerializeField] private float bodyRadius = 0.35f;
    [SerializeField] private float invulnerableTime = 1.5f;

    [Header("Ссылки")]
    [SerializeField] private DodgeBall[] balls;
    [SerializeField] private BroomController broom;
    [SerializeField] private Transform head;
    static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    static readonly Color ZoneIdle = new Color(3f, 2.1f, 0.6f);
    static readonly Color ZoneActive = new Color(4f, 0.6f, 0.25f);
    static readonly Color ZoneWon = new Color(0.8f, 4f, 0.6f);

    Phase _phase = Phase.Briefing;
    BriefingCard _briefing;
    HintPanel _hint;
    PersonaGuide _guide;
    Material _zoneMaterial;
    Volume _flash;
    Vignette _vignette;
    ColorAdjustments _adjust;
    AudioSource _sfx;
    InputAction _primary;
    float _inputReadyAt;
    bool _confirmArmed;

    int _lives;
    float _elapsed;
    float _nextLaunch;
    float _invulnerableUntil;
    float _phaseTime;
    float _hitMessageUntil;
    float _flashAmount;
    float _fade;
    int _launchCount;

    // ───────────────────────── запуск ─────────────────────────

    void Awake()
    {
        _lives = lives;
        VRPreferences.Changed += ConfigureInput;
        ConfigureInput();
    }

    void ConfigureInput()
    {
        _primary?.Dispose();
        _primary = VRPreferences.ConfirmAction("Briefing OK");
        _inputReadyAt = Time.unscaledTime + 0.5f;
        _confirmArmed = false;
    }

    void OnDestroy()
    {
        VRPreferences.Changed -= ConfigureInput;
        _primary?.Dispose();
    }

    void Start()
    {
        if (broom == null) broom = FindAnyObjectByType<BroomController>();
        if (head == null && Camera.main != null) head = Camera.main.transform;
        if (balls == null || balls.Length == 0) balls = FindObjectsByType<DodgeBall>(FindObjectsSortMode.None);

        duration = 24f;
        BuildZone();
        BuildEffects();
        _hint = HintPanel.Create(transform, head);
        _guide = PersonaGuide.Create(transform, head);
        _briefing = BriefingCard.Create(transform, head, "УРОВЕНЬ 3 ИЗ 7", "УВОРОТ", new[]
        {
            "Сядь на метлу и влети в светящуюся зону в небе",
            "С краёв зоны в тебя полетят два чёрных мяча. Мяч вспыхивает красным перед броском — уворачивайся",
            "Продержись в зоне 24 секунды. Используй поворот и смену высоты",
            "У тебя 3 жизни. Потеряешь все — уровень начнётся заново",
        }, "КУРОК ВЕДУЩЕЙ РУКИ / A / X / ENTER — ПОНЯТНО");

        foreach (var b in balls) if (b != null) b.Hide();
    }

    // ───────────────────────── игровой цикл ─────────────────────────

    void Update()
    {
        float dt = Time.deltaTime;
        _phaseTime += Time.unscaledDeltaTime;
        bool paused = Time.timeScale < 0.5f;
        if (_briefing != null) _briefing.gameObject.SetActive(!paused);
        bool mounted = broom != null && broom.IsMounted;
        if (paused) _confirmArmed = false;
        else if (!_primary.IsPressed() && Time.unscaledTime >= _inputReadyAt) _confirmArmed = true;

        switch (_phase)
        {
            case Phase.Briefing:
                bool ok = !paused && _confirmArmed && _phaseTime > 1.2f && _primary.WasPressedThisFrame();
                if (!paused && (ok || mounted)) SetPhase(Phase.Approach);
                break;

            case Phase.Approach:
                if (mounted && InsideZone() && !paused)
                {
                    SetPhase(Phase.Survive);
                    _nextLaunch = 2f;
                }
                break;

            case Phase.Survive:
                if (dt <= 0f) break;
                if (InsideZone()) _elapsed += dt;          // вне зоны время не идёт
                UpdateLaunches(dt);
                CheckHits();
                if (_elapsed >= duration) Win();
                break;

            case Phase.Won:
                break;

            case Phase.Lost:
                if (!paused && _phaseTime > 2.5f) FadeAndReload();
                break;
        }

        UpdateUi(mounted, paused);
        UpdateEffects();
    }

    void SetPhase(Phase phase)
    {
        _phase = phase;
        _phaseTime = 0f;
        if (phase != Phase.Briefing && _briefing != null) _briefing.Hide();
        if (_zoneMaterial != null)
            _zoneMaterial.SetColor(BaseColorId, phase == Phase.Survive ? ZoneActive : phase == Phase.Won ? ZoneWon : ZoneIdle);
    }

    float Progress => Mathf.Clamp01(_elapsed / duration);

    void UpdateLaunches(float dt)
    {
        _nextLaunch -= dt;
        if (_nextLaunch > 0f) return;

        DodgeBall free = null;
        foreach (var b in balls)
            if (b != null && b.State == DodgeBall.BallState.Idle) { free = b; break; }
        if (free == null)
        {
            _nextLaunch = 0.3f;
            return;
        }

        free.Warn(SpawnPoint(), Mathf.Lerp(warnTime, warnTime * 0.7f, Progress), Aim);
        _launchCount++;
        _nextLaunch = Mathf.Lerp(startInterval, endInterval, Progress) * Random.Range(0.8f, 1.2f);
    }

    /// <summary>Точка на боковой стенке зоны. Чаще — в поле зрения, иногда сбоку или сзади.</summary>
    Vector3 SpawnPoint()
    {
        Vector3 center = transform.position;
        Vector3 flat = head.forward;
        flat.y = 0f;
        float headYaw = flat.sqrMagnitude > 1e-4f ? Mathf.Atan2(flat.x, flat.z) * Mathf.Rad2Deg : 0f;
        float spread = Random.value < 0.7f ? 100f : 180f;
        float yaw = headYaw + Random.Range(-spread, spread);

        // берём точку на стенке по направлению от игрока, чтобы мяч летел издалека
        Vector3 dir = Quaternion.Euler(0f, yaw, 0f) * Vector3.forward;
        Vector3 fromPlayer = new Vector3(head.position.x - center.x, 0f, head.position.z - center.z);
        float b = Vector3.Dot(fromPlayer, dir);
        float c = fromPlayer.sqrMagnitude - zoneRadius * zoneRadius;
        float t = -b + Mathf.Sqrt(Mathf.Max(0f, b * b - c));
        Vector3 p = center + fromPlayer + dir * t;
        float y = Mathf.Clamp(head.position.y - center.y + Random.Range(-5f, 5f), 1.5f, zoneHeight - 1.5f);
        return new Vector3(p.x, center.y + y, p.z);
    }

    /// <summary>Скорость броска: в игрока с небольшим упреждением и разбросом.</summary>
    Vector3 Aim(Vector3 from)
    {
        float speed = Mathf.Lerp(startSpeed, endSpeed, Progress);
        Vector3 target = head.position + Vector3.down * 0.25f;
        float time = Vector3.Distance(from, target) / speed;
        if (broom != null) target += broom.Velocity * time * Mathf.Lerp(0.3f, 0.75f, Progress);
        target += Random.insideUnitSphere * 0.5f;
        Vector3 velocity = (target - from).normalized * speed;
        foreach (var b in balls)
            if (b != null && b.State == DodgeBall.BallState.Warning && (b.transform.position - from).sqrMagnitude < 0.01f)
                b.SetMaxTravel(zoneRadius * 2f + 25f);
        return velocity;
    }

    void CheckHits()
    {
        if (Time.time < _invulnerableUntil) return;
        Vector3 top = head.position;
        Vector3 bottom = head.position + Vector3.down * 0.8f;
        foreach (var b in balls)
        {
            if (b == null || b.State != DodgeBall.BallState.Flying) continue;
            float d = SegmentDistance(b.PreviousPosition, b.transform.position, top, bottom);
            if (d > bodyRadius + b.Radius) continue;
            Hit(b);
            break;
        }
    }

    void Hit(DodgeBall ball)
    {
        _lives--;
        _invulnerableUntil = Time.time + invulnerableTime;
        _hitMessageUntil = Time.unscaledTime + 1.6f;
        _flashAmount = 1f;
        if (broom != null)
        {
            broom.Pulse(1f, 0.35f);
            broom.Knock(ball.Velocity.normalized * 7f + Vector3.up * 1.5f);
        }
        ball.Deflect(Vector3.Reflect(ball.Velocity, (ball.transform.position - head.position).normalized) * 0.6f + Vector3.up * 4f);
        _sfx.PlayOneShot(Thud(), 1f);
        if (_lives <= 0) Lose();
    }

    void Win()
    {
        SetPhase(Phase.Won);
        foreach (var b in balls) if (b != null) b.Hide();
        if (broom != null) broom.Pulse(0.5f, 0.6f);
    }

    void Lose()
    {
        SetPhase(Phase.Lost);
        foreach (var b in balls) if (b != null) b.Hide();
    }

    void FadeAndReload()
    {
        _fade = Mathf.MoveTowards(_fade, 1f, Time.unscaledDeltaTime * 1.2f);
        if (_fade < 1f) return;
        SceneManager.LoadScene(SceneManager.GetActiveScene().name);
    }

    bool InsideZone()
    {
        if (head == null) return false;
        Vector3 local = head.position - transform.position;
        float horizontal = new Vector2(local.x, local.z).magnitude;
        return horizontal <= zoneRadius && local.y >= 0f && local.y <= zoneHeight;
    }

    // ───────────────────────── интерфейс ─────────────────────────

    void UpdateUi(bool mounted, bool paused)
    {
        string hearts = "";
        for (int i = 0; i < lives; i++) hearts += i < _lives ? "● " : "○ ";
        string title = "УВОРОТ   " + hearts.Trim();
        string body;
        Vector3? target = null;
        string label = "";
        float lift = 1f;
        bool visible = !paused && _phase != Phase.Briefing;

        switch (_phase)
        {
            case Phase.Approach:
                if (!mounted)
                {
                    body = VRPreferences.MountHint;
                    if (broom != null) target = broom.transform.position;
                    label = "BROOM";
                    lift = 0.7f;
                }
                else
                {
                    body = "Влети в светящуюся зону";
                    target = transform.position + Vector3.up * zoneHeight * 0.5f;
                    label = "ZONE";
                    lift = zoneHeight * 0.5f + 2f;
                }
                break;
            case Phase.Survive:
                string left = Level.FormatTime(Mathf.Max(0f, duration - _elapsed));
                if (Time.unscaledTime < _hitMessageUntil)
                    body = _lives == 1 ? "Попадание! Осталась последняя жизнь" : $"Попадание! Осталось жизней: {_lives}";
                else if (!InsideZone())
                {
                    body = $"Вернись в зону! Время стоит — {left}";
                    target = transform.position + Vector3.up * zoneHeight * 0.5f;
                    label = "ZONE";
                    lift = zoneHeight * 0.5f + 2f;
                }
                else body = $"Уворачивайся! Осталось {left}";
                break;
            case Phase.Won:
                body = "Урок пройден! " + GameFlow.NextHint;
                break;
            case Phase.Lost:
                body = "Жизни кончились. Начинаем заново…";
                break;
            default:
                body = "";
                break;
        }

        _hint.Show(title, body, visible);
        _guide.SetTarget(paused ? null : target, label, lift);
    }

    // ───────────────────────── зона и эффекты ─────────────────────────

    void BuildZone()
    {
        _zoneMaterial = new Material(Shader.Find("Universal Render Pipeline/Unlit")) { name = "DodgeZone" };
        _zoneMaterial.SetFloat("_Cull", 0f);
        _zoneMaterial.SetColor(BaseColorId, ZoneIdle);

        var ring = TorusMesh(zoneRadius, 0.14f, 160, 10);
        AddPart("Zone Bottom Ring", ring, Vector3.zero, Quaternion.Euler(90f, 0f, 0f), Vector3.one);
        AddPart("Zone Top Ring", ring, Vector3.up * zoneHeight, Quaternion.Euler(90f, 0f, 0f), Vector3.one);
        AddPart("Zone Middle Ring", TorusMesh(zoneRadius, 0.05f, 160, 6), Vector3.up * zoneHeight * 0.5f, Quaternion.Euler(90f, 0f, 0f), Vector3.one);

        var temp = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        var pillar = temp.GetComponent<MeshFilter>().sharedMesh;
        Destroy(temp);
        for (int i = 0; i < 12; i++)
        {
            float a = i / 12f * Mathf.PI * 2f;
            Vector3 p = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * zoneRadius + Vector3.up * zoneHeight * 0.5f;
            AddPart("Zone Pillar", pillar, p, Quaternion.identity, new Vector3(0.08f, zoneHeight * 0.5f, 0.08f));
        }
    }

    void AddPart(string name, Mesh mesh, Vector3 localPosition, Quaternion localRotation, Vector3 localScale)
    {
        var go = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer));
        go.transform.SetParent(transform, false);
        go.transform.localPosition = localPosition;
        go.transform.localRotation = localRotation;
        go.transform.localScale = localScale;
        go.GetComponent<MeshFilter>().sharedMesh = mesh;
        var r = go.GetComponent<MeshRenderer>();
        r.sharedMaterial = _zoneMaterial;
        r.shadowCastingMode = ShadowCastingMode.Off;
        r.receiveShadows = false;
    }

    void BuildEffects()
    {
        var profile = ScriptableObject.CreateInstance<VolumeProfile>();
        _vignette = profile.Add<Vignette>(true);
        _vignette.color.Override(new Color(0.9f, 0f, 0f));
        _vignette.intensity.Override(0f);
        _vignette.smoothness.Override(0.6f);
        _adjust = profile.Add<ColorAdjustments>(true);
        _adjust.postExposure.Override(0f);
        _adjust.colorFilter.Override(Color.white);

        var go = new GameObject("Dodge Effects Volume");
        go.transform.SetParent(transform, false);
        _flash = go.AddComponent<Volume>();
        _flash.isGlobal = true;
        _flash.priority = 90;
        _flash.sharedProfile = profile;

        _sfx = gameObject.AddComponent<AudioSource>();
        _sfx.spatialBlend = 0f;
        _sfx.playOnAwake = false;
    }

    void UpdateEffects()
    {
        _flashAmount = Mathf.MoveTowards(_flashAmount, 0f, Time.unscaledDeltaTime * 1.6f);
        float invulnerable = Time.time < _invulnerableUntil ? 0.15f + 0.1f * Mathf.Sin(Time.time * 20f) : 0f;
        _vignette.intensity.Override(Mathf.Clamp01(0.55f * _flashAmount + invulnerable));
        _adjust.colorFilter.Override(Color.Lerp(Color.white, new Color(1f, 0.35f, 0.35f), _flashAmount * 0.8f));
        _adjust.postExposure.Override(Mathf.Lerp(0f, -10f, _fade));
    }

    // ───────────────────────── помощники ─────────────────────────

    static float SegmentDistance(Vector3 p1, Vector3 q1, Vector3 p2, Vector3 q2)
    {
        Vector3 d1 = q1 - p1, d2 = q2 - p2, r = p1 - p2;
        float a = Vector3.Dot(d1, d1), e = Vector3.Dot(d2, d2), f = Vector3.Dot(d2, r);
        float s, t;
        if (a <= 1e-6f && e <= 1e-6f) return r.magnitude;
        if (a <= 1e-6f)
        {
            s = 0f;
            t = Mathf.Clamp01(f / e);
        }
        else
        {
            float c = Vector3.Dot(d1, r);
            if (e <= 1e-6f)
            {
                t = 0f;
                s = Mathf.Clamp01(-c / a);
            }
            else
            {
                float b = Vector3.Dot(d1, d2);
                float denom = a * e - b * b;
                s = denom > 1e-6f ? Mathf.Clamp01((b * f - c * e) / denom) : 0f;
                t = (b * s + f) / e;
                if (t < 0f) { t = 0f; s = Mathf.Clamp01(-c / a); }
                else if (t > 1f) { t = 1f; s = Mathf.Clamp01((b - c) / a); }
            }
        }
        return ((p1 + d1 * s) - (p2 + d2 * t)).magnitude;
    }

    static Mesh TorusMesh(float majorRadius, float minorRadius, int segments, int sides)
    {
        var vertices = new List<Vector3>();
        var triangles = new List<int>();
        for (int i = 0; i <= segments; i++)
        {
            float u = i / (float)segments * Mathf.PI * 2f;
            Vector3 radial = new Vector3(Mathf.Cos(u), Mathf.Sin(u), 0f);
            for (int j = 0; j <= sides; j++)
            {
                float v = j / (float)sides * Mathf.PI * 2f;
                vertices.Add(radial * majorRadius + (radial * Mathf.Cos(v) + Vector3.forward * Mathf.Sin(v)) * minorRadius);
            }
        }
        for (int i = 0; i < segments; i++)
        for (int j = 0; j < sides; j++)
        {
            int a = i * (sides + 1) + j, b = (i + 1) * (sides + 1) + j;
            triangles.AddRange(new[] { a, b, a + 1, a + 1, b, b + 1 });
        }
        var mesh = new Mesh { name = "ZoneRing", indexFormat = IndexFormat.UInt32 };
        mesh.SetVertices(vertices);
        mesh.SetTriangles(triangles, 0);
        mesh.RecalculateBounds();
        return mesh;
    }

    static AudioClip s_thud;

    static AudioClip Thud()
    {
        if (s_thud != null) return s_thud;
        const int rate = 44100;
        int n = (int)(rate * 0.7f);
        var data = new float[n];
        var rnd = new System.Random(9);
        float lp = 0f;
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)rate;
            lp += ((float)(rnd.NextDouble() * 2 - 1) - lp) * 0.2f;
            data[i] = Mathf.Exp(-7f * t) * (0.8f * Mathf.Sin(2f * Mathf.PI * Mathf.Lerp(90f, 45f, t / 0.7f) * t) + 0.6f * lp * Mathf.Exp(-12f * t));
        }
        s_thud = AudioClip.Create("BallHit", n, 1, rate, false);
        s_thud.SetData(data, 0);
        return s_thud;
    }
}
