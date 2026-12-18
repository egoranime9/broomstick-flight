using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Бладжер — чугунный мяч, который сам гоняется за игроками обеих команд и сбивает их с метлы.
/// Выбирает цель (чаще ближайшую, человека — охотнее), разгоняется к ней, отскакивает от трибун,
/// башен, колец и земли. Попал — игрок оглушён, бладжер отлетает и через пару секунд ищет новую жертву.
/// Загонщики отбивают его методом Strike; человеческая бита проверяется перед попаданием в тело.
/// </summary>
public class Bludger : MonoBehaviour
{
    [SerializeField] private float radius = 0.13f;
    [SerializeField] private float maxSpeed = 15f;
    [SerializeField] private float acceleration = 9f;
    [Tooltip("Сколько секунд преследует одну цель")]
    [SerializeField] private float chaseTime = 7f;
    [Tooltip("Пауза после удара, прежде чем выбрать новую цель")]
    [SerializeField] private float restTime = 2.2f;
    [SerializeField] private float stunTime = 2.5f;
    [Tooltip("Насколько охотнее бладжер выбирает человека, чем бота")]
    [SerializeField] private float humanBias = 1.8f;

    public Vector3 Velocity => _velocity;
    public float Radius => radius;
    public bool Active { get; private set; }
    public QuidditchPlayer Target { get; private set; }

    static AudioClip s_whoosh, s_clang;

    Vector3 _velocity;
    float _chaseUntil;
    float _restUntil;
    AudioSource _whoosh;
    AudioSource _sfx;
    TrailRenderer _trail;
    Vector3 _spin;

    void Awake()
    {
        var light = new GameObject("Bludger Light").AddComponent<Light>();
        light.transform.SetParent(transform, false);
        light.type = LightType.Point;
        light.color = new Color(1f, 0.3f, 0.12f);
        light.range = 6f;
        light.intensity = 2.5f;
        light.shadows = LightShadows.None;

        _trail = gameObject.AddComponent<TrailRenderer>();
        _trail.time = 0.3f;
        _trail.startWidth = 0.22f;
        _trail.endWidth = 0f;
        _trail.material = new Material(Shader.Find("Sprites/Default"));
        var g = new Gradient();
        g.SetKeys(new[] { new GradientColorKey(new Color(1f, 0.35f, 0.1f), 0f), new GradientColorKey(new Color(0.15f, 0.02f, 0.02f), 1f) },
                  new[] { new GradientAlphaKey(0.6f, 0f), new GradientAlphaKey(0f, 1f) });
        _trail.colorGradient = g;
        _trail.shadowCastingMode = ShadowCastingMode.Off;
        _trail.emitting = false;

        _whoosh = gameObject.AddComponent<AudioSource>();
        _whoosh.clip = Whoosh();
        _whoosh.loop = true;
        _whoosh.spatialBlend = 1f;
        _whoosh.minDistance = 2.5f;
        _whoosh.maxDistance = 60f;
        _whoosh.rolloffMode = AudioRolloffMode.Linear;
        _whoosh.volume = 0f;
        _sfx = gameObject.AddComponent<AudioSource>();
        _sfx.spatialBlend = 1f;
        _sfx.minDistance = 4f;
        _sfx.maxDistance = 90f;
        _spin = Random.onUnitSphere * 700f;
    }

    /// <summary>Выпустить бладжер в игру: подбросить из точки.</summary>
    public void Release(Vector3 from, Vector3 velocity)
    {
        transform.position = from;
        _velocity = velocity;
        Active = true;
        Target = null;
        _restUntil = Time.time + 2f;
        _trail.Clear();
        _trail.emitting = true;
        _whoosh.Play();
    }

    /// <summary>Убрать бладжер из игры и положить в точку.</summary>
    public void Park(Vector3 position)
    {
        Active = false;
        Target = null;
        _velocity = Vector3.zero;
        transform.position = position;
        _trail.emitting = false;
        _trail.Clear();
        _whoosh.Stop();
    }

    /// <summary>Удар биты загонщика: бладжер летит с заданной скоростью; если указана цель — дальше гонится за ней.
    /// Ударившего бладжер полсекунды не задевает.</summary>
    public void Strike(Vector3 velocity, QuidditchPlayer aimAt = null, QuidditchPlayer striker = null)
    {
        _velocity = velocity;
        Target = aimAt;
        _chaseUntil = Time.time + chaseTime;
        _restUntil = Time.time + (aimAt != null ? 0.35f : 1.2f);
        _ignore = striker;
        _ignoreUntil = Time.time + 0.6f;
        _sfx.PlayOneShot(Clang(), 1f);
    }

    QuidditchPlayer _ignore;
    float _ignoreUntil;

    void Update()
    {
        if (!Active) return;
        float dt = Time.deltaTime;
        if (dt <= 0f) return;
        var match = QuidditchMatch.Instance;

        // Выбор и смена цели
        if (Time.time > _restUntil && (Target == null || Time.time > _chaseUntil || Target.IsStunned))
            PickTarget(match);

        // Разгон к цели или плавное «рысканье» без цели
        Vector3 desired;
        if (Target != null && Time.time > _restUntil)
        {
            Vector3 aim = Target.BodyPoint + Target.Velocity * 0.25f;
            desired = (aim - transform.position).normalized * maxSpeed;
        }
        else
        {
            desired = _velocity.sqrMagnitude > 0.01f ? _velocity.normalized * maxSpeed * 0.5f : Vector3.up;
            if (match != null) desired += (match.FieldCenter + Vector3.up * 15f - transform.position) * 0.05f;
        }
        _velocity = Vector3.MoveTowards(_velocity, desired, acceleration * dt);

        // Движение с отскоком от трибун, башен, колец и земли
        Vector3 step = _velocity * dt;
        if (Physics.SphereCast(transform.position, radius, step.normalized, out RaycastHit hit, step.magnitude + 0.01f,
                ~0, QueryTriggerInteraction.Ignore) && !IsPlayerCollider(hit.collider))
        {
            _velocity = Vector3.Reflect(_velocity, hit.normal) * 0.85f;
            transform.position = hit.point + hit.normal * (radius + 0.02f);
            _sfx.PlayOneShot(Clang(), Mathf.Clamp01(_velocity.magnitude / maxSpeed) * 0.6f);
        }
        else
        {
            Vector3 previous = transform.position;
            transform.position += step;
            bool intercepted = match != null && match.BeaterBat != null && match.BeaterBat.TryIntercept(this, previous);
            if (!intercepted) CheckHits(match, previous);
        }

        transform.Rotate(_spin * dt, Space.World);
        _whoosh.volume = Mathf.Clamp01(_velocity.magnitude / maxSpeed);
        _whoosh.pitch = Mathf.Lerp(0.7f, 1.4f, _whoosh.volume);
    }

    void PickTarget(QuidditchMatch match)
    {
        if (match == null) return;
        QuidditchPlayer best = null;
        float bestScore = float.MaxValue;
        foreach (var p in match.Players)
        {
            if (p == null || !p.isActiveAndEnabled || p.IsStunned || !p.CanBeHit) continue;
            float d = Vector3.Distance(p.BodyPoint, transform.position);
            float score = d * Random.Range(0.7f, 1.3f) / (p.IsHuman ? humanBias : 1f);
            if (p == Target) score *= 1.6f;        // не преследовать одного и того же бесконечно
            if (score < bestScore) { bestScore = score; best = p; }
        }
        Target = best;
        _chaseUntil = Time.time + chaseTime;
    }

    void CheckHits(QuidditchMatch match, Vector3 previous)
    {
        if (match == null) return;
        foreach (var p in match.Players)
        {
            if (p == null || !p.isActiveAndEnabled || !p.CanBeHit) continue;
            if (p == _ignore && Time.time < _ignoreUntil) continue;
            Vector3 body = p.BodyPoint;
            if (DistanceToSegment(body, previous, transform.position) > p.BodyRadius + radius) continue;

            match.OnPlayerHit(p, this);
            _sfx.PlayOneShot(Clang(), 1f);
            Vector3 away = (transform.position - body).normalized;
            _velocity = (away + Vector3.up * 0.6f).normalized * maxSpeed * 0.7f;
            Target = null;
            _restUntil = Time.time + restTime;
            break;
        }
    }

    static bool IsPlayerCollider(Collider c) => c.GetComponentInParent<QuidditchPlayer>() != null || c is CharacterController
                                                 || c.GetComponentInParent<Quaffle>() != null
                                                 || c.GetComponentInParent<BroomController>() != null;

    static float DistanceToSegment(Vector3 p, Vector3 a, Vector3 b)
    {
        Vector3 ab = b - a;
        float t = ab.sqrMagnitude > 1e-6f ? Mathf.Clamp01(Vector3.Dot(p - a, ab) / ab.sqrMagnitude) : 0f;
        return Vector3.Distance(p, a + ab * t);
    }

    static AudioClip Whoosh()
    {
        if (s_whoosh != null) return s_whoosh;
        const int rate = 44100;
        var data = new float[rate];
        var rnd = new System.Random(3);
        float lp = 0f, lp2 = 0f;
        for (int i = 0; i < data.Length; i++)
        {
            lp += ((float)(rnd.NextDouble() * 2 - 1) - lp) * 0.08f;
            lp2 += (lp - lp2) * 0.15f;
            data[i] = lp2 * 3f * (0.75f + 0.25f * Mathf.Sin(2f * Mathf.PI * 4f * i / rate));
        }
        s_whoosh = AudioClip.Create("BludgerWhoosh", data.Length, 1, rate, false);
        s_whoosh.SetData(data, 0);
        return s_whoosh;
    }

    static AudioClip Clang()
    {
        if (s_clang != null) return s_clang;
        const int rate = 44100;
        int n = (int)(rate * 0.5f);
        var data = new float[n];
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)rate;
            data[i] = Mathf.Exp(-9f * t) * (0.5f * Mathf.Sin(2f * Mathf.PI * 180f * t) + 0.3f * Mathf.Sin(2f * Mathf.PI * 467f * t)
                                             + 0.15f * Mathf.Sin(2f * Mathf.PI * 1210f * t) * Mathf.Exp(-20f * t));
        }
        s_clang = AudioClip.Create("BludgerClang", n, 1, rate, false);
        s_clang.SetData(data, 0);
        return s_clang;
    }
}
