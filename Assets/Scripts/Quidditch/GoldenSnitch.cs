using System.Linq;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Filtering;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

/// <summary>Один снитч на матч. Цикл полёта не зависит от режима, счёта и оставшегося времени.</summary>
public sealed class GoldenSnitch : MonoBehaviour, IXRSelectFilter
{
    public const float HumanReach = 0.55f;
    public const float BotReach = 0.8f;
    public const float FlightCycle = 14f;
    public const float SlowStart = 10f;
    public bool Released { get; private set; }
    public bool IsFlying => Released && Catcher == null && _match != null && _match.IsLive;
    public QuidditchPlayer Catcher { get; private set; }
    public Vector3 Velocity { get; private set; }
    public float FlightTime => _flightTime;
    public bool IsSlow => _flightTime % FlightCycle >= SlowStart;
    public float TargetSpeed => IsSlow ? 5.5f : 18f;
    public bool canProcess => isActiveAndEnabled;

    QuidditchMatch _match;
    XRSimpleInteractable _interactable;
    Transform _visual, _left, _right, _glow;
    AudioSource _buzz;
    AudioClip _clip;
    Material _gold, _silver, _halo;
    Vector3 _waypoint;
    float _flightTime, _turnAt;

    public static GoldenSnitch Create(QuidditchMatch match)
    {
        var go = new GameObject("Golden Snitch");
        go.transform.SetParent(match.transform, false);
        go.transform.position = match.FieldCenter + Vector3.up * 1.6f;
        var snitch = go.AddComponent<GoldenSnitch>();
        snitch.Initialize(match);
        return snitch;
    }
    void Initialize(QuidditchMatch match)
    {
        _match = match;
        var collider = gameObject.AddComponent<SphereCollider>();
        collider.radius = 0.12f; collider.isTrigger = true;
        var body = gameObject.AddComponent<Rigidbody>();
        body.isKinematic = true; body.useGravity = false;
        _interactable = gameObject.AddComponent<XRSimpleInteractable>();
        _interactable.selectMode = InteractableSelectMode.Single;
        _interactable.selectFilters.Add(this);
        _interactable.selectEntered.AddListener(OnSelected);
        _gold = MakeMaterial(new Color(1f, 0.63f, 0.05f), 0.8f);
        _silver = MakeMaterial(new Color(0.8f, 0.9f, 1f), 0.65f);
        _halo = new Material(Shader.Find("Sprites/Default"));
        _halo.color = new Color(1f, 0.8f, 0.2f, 0.18f);
        _visual = new GameObject("Snitch Model").transform; _visual.SetParent(transform, false);
        Primitive(_visual, "Gold Body", PrimitiveType.Sphere, Vector3.zero, Vector3.one * 0.14f, _gold);
        _left = Wing(-1f); _right = Wing(1f);
        _glow = Primitive(_visual, "Visibility Halo", PrimitiveType.Sphere, Vector3.zero, Vector3.one * 0.32f, _halo);
        _buzz = gameObject.AddComponent<AudioSource>();
        _buzz.spatialBlend = 1f; _buzz.minDistance = 1.5f; _buzz.maxDistance = 28f;
        _buzz.rolloffMode = AudioRolloffMode.Linear; _buzz.volume = 0.22f; _buzz.loop = true; _buzz.playOnAwake = false;
        const int rate = 22050;
        var samples = new float[rate];
        for (int i = 0; i < samples.Length; i++)
        {
            float t = i / (float)rate;
            samples[i] = (Mathf.Sin(t * 2f * Mathf.PI * 440f) * 0.5f + Mathf.Sin(t * 2f * Mathf.PI * 880f) * 0.2f)
                * (0.65f + 0.35f * Mathf.Sin(t * 2f * Mathf.PI * 24f));
        }
        _clip = AudioClip.Create("Snitch Wings", samples.Length, 1, rate, false);
        _clip.SetData(samples, 0); _buzz.clip = _clip;
        _visual.gameObject.SetActive(false);
    }
    static Material MakeMaterial(Color color, float metallic)
    {
        var mat = new Material(Shader.Find("Universal Render Pipeline/Lit"));
        mat.color = color; mat.SetFloat("_Metallic", metallic); mat.SetFloat("_Smoothness", 0.8f);
        mat.EnableKeyword("_EMISSION"); mat.SetColor("_EmissionColor", color * 0.35f);
        return mat;
    }
    static Transform Primitive(Transform parent, string name, PrimitiveType type, Vector3 position, Vector3 scale, Material material)
    {
        var go = GameObject.CreatePrimitive(type); go.name = name;
        go.transform.SetParent(parent, false); go.transform.localPosition = position; go.transform.localScale = scale;
        var collider = go.GetComponent<Collider>(); collider.enabled = false; Destroy(collider);
        var renderer = go.GetComponent<Renderer>(); renderer.sharedMaterial = material;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        return go.transform;
    }
    Transform Wing(float side)
    {
        var pivot = new GameObject(side < 0 ? "Left Wing" : "Right Wing").transform;
        pivot.SetParent(_visual, false); pivot.localPosition = Vector3.right * side * 0.055f;
        for (int i = 0; i < 4; i++)
        {
            var feather = Primitive(pivot, "Silver Feather", PrimitiveType.Cube,
                new Vector3(side * (0.1f + i * 0.012f), 0f, (i - 1.5f) * 0.024f),
                new Vector3(0.22f - i * 0.025f, 0.009f, 0.022f), _silver);
            feather.localRotation = Quaternion.Euler(0f, side * (i - 1.5f) * 9f, 0f);
        }
        return pivot;
    }
    public void Release()
    {
        if (Released || _match == null || !_match.IsLive) return;
        Released = true; _flightTime = 0f; Velocity = Vector3.zero;
        transform.position = _match.FieldCenter + new Vector3(0f, 17f, 0f);
        PickWaypoint(); _turnAt = 2f;
        _visual.gameObject.SetActive(true);
    }
    public void Park()
    {
        Released = false;
        Velocity = Vector3.zero;
        if (_buzz != null) _buzz.Stop();
        if (_visual != null) _visual.gameObject.SetActive(false);
    }
    void PickWaypoint()
    {
        // Независимый маршрут внутри стадиона; ни предпочтения команды, ни привязки к игроку.
        float a = Random.value * Mathf.PI * 2f;
        float r = Mathf.Sqrt(Random.Range(0.12f, 1f));
        _waypoint = _match.FieldCenter + new Vector3(Mathf.Cos(a) * 61f * r, Random.Range(12f, 32f), Mathf.Sin(a) * 21f * r);
    }
    void Update()
    {
        bool running = IsFlying && Time.timeScale > 0f;
        if (!running) { if (_buzz.isPlaying) _buzz.Pause(); return; }
        if (!_buzz.isPlaying) _buzz.Play();
        float dt = Time.deltaTime;
        _flightTime += dt;
        if (_flightTime >= _turnAt || Vector3.Distance(transform.position, _waypoint) < 2f)
        {
            PickWaypoint(); _turnAt = _flightTime + Random.Range(2.5f, 4f);
        }
        Vector3 desired = (_waypoint - transform.position).normalized * TargetSpeed;
        Velocity = Vector3.MoveTowards(Velocity, desired, 24f * dt);
        Vector3 local = transform.position + Velocity * dt - _match.FieldCenter;
        float edge = new Vector2(local.x / 65f, local.z / 24f).magnitude;
        if (edge > 1f) { local.x /= edge; local.z /= edge; }
        local.y = Mathf.Clamp(local.y, 10f, 35f);
        transform.position = _match.FieldCenter + local;
        if (Velocity.sqrMagnitude > 0.1f) _visual.rotation = Quaternion.LookRotation(Velocity.normalized);
        float flap = Mathf.Sin(_flightTime * Mathf.PI * 48f) * 38f;
        _left.localRotation = Quaternion.Euler(0f, 0f, flap);
        _right.localRotation = Quaternion.Euler(0f, 0f, -flap);
        _glow.localScale = Vector3.one * (0.32f + Mathf.Sin(_flightTime * 8f) * 0.025f);
        _buzz.pitch = IsSlow ? 0.9f : 1.1f;
    }
    bool Eligible(QuidditchPlayer player) => IsFlying && Time.timeScale > 0f && player != null
        && player.Role == QRole.Seeker && !player.IsStunned && _match.Players.Contains(player);

    public bool CanHumanCatch(Vector3 hand) => Eligible(_match.Human) && _match.Human.IsHuman
        && QuidditchGoalRules.Finite(hand) && Vector3.Distance(hand, transform.position) <= HumanReach;

    public bool Process(IXRSelectInteractor interactor, IXRSelectInteractable interactable)
    {
        if (interactor == null || _match.Human == null) return false;
        var component = interactor as Component;
        return component != null && component.transform.IsChildOf(_match.Human.transform)
            && CanHumanCatch(interactor.transform.position);
    }
    void OnSelected(SelectEnterEventArgs args)
    {
        if (!Process(args.interactorObject, args.interactableObject)) return;
        Catch(_match.Human);
    }
    public bool TryCatchBot(QuidditchPlayer player)
    {
        if (!Eligible(player) || player.IsHuman) return false;
        var ai = player.GetComponent<QuidditchBot>();
        if (ai == null || !ai.isActiveAndEnabled || Vector3.Distance(ai.HandPoint, transform.position) > BotReach) return false;
        return Catch(player);
    }
    bool Catch(QuidditchPlayer player)
    {
        Catcher = player;
        if (!_match.CompleteSnitchCatch(player)) { Catcher = null; return false; }
        Park();
        return true;
    }
    void OnDestroy()
    {
        if (_interactable != null) { _interactable.selectEntered.RemoveListener(OnSelected); _interactable.selectFilters.Remove(this); }
        if (_gold != null) Destroy(_gold); if (_silver != null) Destroy(_silver); if (_halo != null) Destroy(_halo);
        if (_clip != null) Destroy(_clip);
    }
}
