using System;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Чёрный чугунный мяч четвёртого уровня. Им управляет DodgeLevel:
///   Warn   — мяч появляется на краю зоны, вокруг него пульсирует красное кольцо и звенит сигнал (время среагировать);
///   Flying — летит по прямой в игрока со свистом (звук объёмный — слышно, откуда летит);
///   Idle   — спрятан до следующего запуска.
/// Столкновения считает DodgeLevel по расстоянию, физика мячу не нужна.
/// </summary>
public class DodgeBall : MonoBehaviour
{
    public enum BallState { Idle, Warning, Flying }

    [SerializeField] private float radius = 0.13f;
    [ColorUsage(false, true)] [SerializeField] private Color warnColor = new Color(4f, 0.5f, 0.2f);

    public BallState State { get; private set; } = BallState.Idle;
    public float Radius => radius;
    public Vector3 Velocity { get; private set; }
    public Vector3 PreviousPosition { get; private set; }

    static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    static AudioClip s_whoosh, s_warn;

    Renderer[] _renderers;
    Light _light;
    TrailRenderer _trail;
    AudioSource _whoosh;
    AudioSource _warnAudio;
    Transform _marker;
    Material _markerMaterial;
    Func<Vector3, Vector3> _aim;
    float _stateTime;
    float _warnTime;
    float _travel;
    float _maxTravel;
    Vector3 _spinAxis;

    void Awake()
    {
        _renderers = GetComponentsInChildren<Renderer>();

        var lightGo = new GameObject("Ball Light");
        lightGo.transform.SetParent(transform, false);
        _light = lightGo.AddComponent<Light>();
        _light.type = LightType.Point;
        _light.color = new Color(1f, 0.3f, 0.12f);
        _light.range = 7f;
        _light.intensity = 3f;
        _light.shadows = LightShadows.None;

        _trail = gameObject.AddComponent<TrailRenderer>();
        _trail.time = 0.35f;
        _trail.startWidth = 0.24f;
        _trail.endWidth = 0f;
        _trail.minVertexDistance = 0.1f;
        _trail.material = new Material(Shader.Find("Sprites/Default"));
        var gradient = new Gradient();
        gradient.SetKeys(
            new[] { new GradientColorKey(new Color(1f, 0.35f, 0.1f), 0f), new GradientColorKey(new Color(0.15f, 0.02f, 0.02f), 1f) },
            new[] { new GradientAlphaKey(0.7f, 0f), new GradientAlphaKey(0f, 1f) });
        _trail.colorGradient = gradient;
        _trail.shadowCastingMode = ShadowCastingMode.Off;

        _whoosh = gameObject.AddComponent<AudioSource>();
        _whoosh.clip = Whoosh();
        _whoosh.loop = true;
        _whoosh.spatialBlend = 1f;
        _whoosh.minDistance = 2.5f;
        _whoosh.maxDistance = 70f;
        _whoosh.rolloffMode = AudioRolloffMode.Linear;
        _whoosh.playOnAwake = false;

        _warnAudio = gameObject.AddComponent<AudioSource>();
        _warnAudio.spatialBlend = 1f;
        _warnAudio.minDistance = 6f;
        _warnAudio.maxDistance = 120f;
        _warnAudio.playOnAwake = false;

        // Кольцо-предупреждение вокруг мяча
        var marker = new GameObject("Warning Ring", typeof(MeshFilter), typeof(MeshRenderer));
        _marker = marker.transform;
        _marker.SetParent(transform, false);
        marker.GetComponent<MeshFilter>().sharedMesh = BuildTorus(0.75f, 0.05f, 48, 8);
        _markerMaterial = new Material(Shader.Find("Universal Render Pipeline/Unlit")) { name = "BallWarning" };
        _markerMaterial.SetFloat("_Cull", 0f);
        var mr = marker.GetComponent<MeshRenderer>();
        mr.sharedMaterial = _markerMaterial;
        mr.shadowCastingMode = ShadowCastingMode.Off;

        _spinAxis = UnityEngine.Random.onUnitSphere;
        Hide();
    }

    /// <summary>Спрятать мяч до следующего запуска.</summary>
    public void Hide()
    {
        State = BallState.Idle;
        SetVisible(false);
        _marker.gameObject.SetActive(false);
        _trail.emitting = false;
        _trail.Clear();
        _whoosh.Stop();
        Velocity = Vector3.zero;
    }

    /// <summary>Показать мяч в точке старта и через warnTime запустить. aim(откуда) → скорость полёта.</summary>
    public void Warn(Vector3 from, float warnTime, Func<Vector3, Vector3> aim)
    {
        transform.position = from;
        PreviousPosition = from;
        _aim = aim;
        _warnTime = warnTime;
        _stateTime = 0f;
        State = BallState.Warning;
        SetVisible(true);
        _marker.gameObject.SetActive(true);
        _trail.Clear();
        _trail.emitting = false;
        _warnAudio.pitch = 1f;
        _warnAudio.PlayOneShot(Warning(), 0.9f);
    }

    /// <summary>Отбросить мяч после попадания: летит дальше в другую сторону и больше не опасен.</summary>
    public void Deflect(Vector3 velocity)
    {
        Velocity = velocity;
        _maxTravel = _travel + 25f;
    }

    void Update()
    {
        float dt = Time.deltaTime;
        if (dt <= 0f) return;
        _stateTime += dt;
        PreviousPosition = transform.position;

        switch (State)
        {
            case BallState.Warning:
            {
                float pulse = 0.5f + 0.5f * Mathf.Sin(_stateTime * 22f);
                _markerMaterial.SetColor(BaseColorId, warnColor * (0.4f + 0.8f * pulse));
                float shrink = Mathf.Lerp(2.2f, 0.6f, _stateTime / _warnTime);
                _marker.localScale = Vector3.one * shrink;
                var cam = Camera.main;
                if (cam != null) _marker.rotation = Quaternion.LookRotation(cam.transform.position - transform.position);
                _light.intensity = 2f + 4f * pulse;
                if (_stateTime >= _warnTime) Launch();
                break;
            }
            case BallState.Flying:
            {
                transform.position += Velocity * dt;
                transform.Rotate(_spinAxis, 900f * dt, Space.World);
                _travel += Velocity.magnitude * dt;
                _whoosh.pitch = Mathf.Lerp(0.7f, 1.6f, Mathf.InverseLerp(8f, 28f, Velocity.magnitude));
                if (_travel > _maxTravel) Hide();
                break;
            }
        }
    }

    void Launch()
    {
        _travel = 0f;
        _maxTravel = 120f;
        Velocity = _aim != null ? _aim(transform.position) : Vector3.zero;   // aim может сам уменьшить дальность
        State = BallState.Flying;
        _marker.gameObject.SetActive(false);
        _light.intensity = 3f;
        _trail.emitting = true;
        _whoosh.Play();
    }

    /// <summary>Ограничить дальность полёта (DodgeLevel задаёт, когда мяч вылетит из зоны).</summary>
    public void SetMaxTravel(float meters) => _maxTravel = meters;

    void SetVisible(bool visible)
    {
        foreach (var r in _renderers) if (r != null) r.enabled = visible;
        _light.enabled = visible;
    }

    // ───────────────────────── процедурные звуки и меш ─────────────────────────

    static AudioClip Whoosh()
    {
        if (s_whoosh != null) return s_whoosh;
        const int rate = 44100;
        int n = rate;
        var data = new float[n];
        var rnd = new System.Random(5);
        float lp = 0f, lp2 = 0f;
        for (int i = 0; i < n; i++)
        {
            float white = (float)(rnd.NextDouble() * 2 - 1);
            lp += (white - lp) * 0.08f;
            lp2 += (lp - lp2) * 0.15f;
            float t = i / (float)rate;
            float wobble = 0.75f + 0.25f * Mathf.Sin(2f * Mathf.PI * 3f * t);   // ровно 3 периода — петля без щелчка
            data[i] = lp2 * 3.2f * wobble;
        }
        s_whoosh = AudioClip.Create("BallWhoosh", n, 1, rate, false);
        s_whoosh.SetData(data, 0);
        return s_whoosh;
    }

    static AudioClip Warning()
    {
        if (s_warn != null) return s_warn;
        const int rate = 44100;
        int n = (int)(rate * 0.6f);
        var data = new float[n];
        float phase = 0f;
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)rate;
            float freq = Mathf.Lerp(420f, 1250f, t / 0.6f);
            phase += 2f * Mathf.PI * freq / rate;
            float env = Mathf.Min(1f, t / 0.01f) * Mathf.Exp(-2.2f * t);
            data[i] = env * (0.5f * Mathf.Sin(phase) + 0.2f * Mathf.Sin(phase * 2.01f)) * (0.6f + 0.4f * Mathf.Sign(Mathf.Sin(t * 60f)));
        }
        s_warn = AudioClip.Create("BallWarning", n, 1, rate, false);
        s_warn.SetData(data, 0);
        return s_warn;
    }

    static Mesh BuildTorus(float majorRadius, float minorRadius, int segments, int sides)
    {
        var vertices = new Vector3[(segments + 1) * (sides + 1)];
        var triangles = new int[segments * sides * 6];
        for (int i = 0; i <= segments; i++)
        {
            float u = i / (float)segments * Mathf.PI * 2f;
            Vector3 radial = new Vector3(Mathf.Cos(u), Mathf.Sin(u), 0f);
            for (int j = 0; j <= sides; j++)
            {
                float v = j / (float)sides * Mathf.PI * 2f;
                vertices[i * (sides + 1) + j] = radial * majorRadius + (radial * Mathf.Cos(v) + Vector3.forward * Mathf.Sin(v)) * minorRadius;
            }
        }
        int k = 0;
        for (int i = 0; i < segments; i++)
        for (int j = 0; j < sides; j++)
        {
            int a = i * (sides + 1) + j, b = (i + 1) * (sides + 1) + j;
            triangles[k++] = a; triangles[k++] = b; triangles[k++] = a + 1;
            triangles[k++] = a + 1; triangles[k++] = b; triangles[k++] = b + 1;
        }
        var mesh = new Mesh { name = "WarningRing", vertices = vertices, triangles = triangles };
        mesh.RecalculateBounds();
        return mesh;
    }
}
