using System;
using UnityEngine;

public enum QTeam { Red, Green }
public enum QRole { Chaser, Keeper, Beater, Seeker }

/// <summary>
/// Участник матча — игрок в шлеме или бот. Знает свою команду и роль, принимает удары бладжеров.
/// Ботом управляет QuidditchBot (ИИ роли); без него бот просто парит у своей позиции.
/// </summary>
public class QuidditchPlayer : MonoBehaviour
{
    [SerializeField] private QTeam team = QTeam.Red;
    [SerializeField] private QRole role = QRole.Chaser;
    [SerializeField] private bool isHuman;
    [Tooltip("Где бот держится, пока у него нет ИИ (мировые координаты)")]
    [SerializeField] private Vector3 home;
    [SerializeField] private float bodyRadius = 0.45f;

    public QTeam Team => team;
    public QRole Role => role;
    public bool IsHuman => isHuman;
    public float BodyRadius => bodyRadius;
    public Vector3 Velocity { get; private set; }
    public bool IsStunned => Time.time < _stunnedUntil;
    public bool CanBeHit => Time.time > _invulnerableUntil;
    public Vector3 Home { get => home; set => home = value; }

    /// <summary>Центр тела: у человека — под головой, у бота — середина фигуры.</summary>
    public Vector3 BodyPoint => isHuman && _head != null ? _head.position + Vector3.down * 0.4f : transform.position + Vector3.up * 0.55f;

    public event Action<QuidditchPlayer> WasHit;

    Transform _head;
    BroomController _broom;
    float _stunnedUntil;
    float _invulnerableUntil;
    Vector3 _lastPosition;
    float _seed;
    Quaternion _baseRotation;

    /// <summary>Сделать этот компонент игроком-человеком (вешается на XR Origin в начале матча).</summary>
    public void SetupHuman(QTeam newTeam, QRole newRole, Transform head, BroomController broom)
    {
        isHuman = true;
        team = newTeam;
        role = newRole;
        _head = head;
        _broom = broom;
    }

    public void SetupBot(QTeam newTeam, QRole newRole, Vector3 homePosition)
    {
        isHuman = false;
        team = newTeam;
        role = newRole;
        home = homePosition;
    }

    void Start()
    {
        _seed = UnityEngine.Random.value * 100f;
        _lastPosition = isHuman ? BodyPoint : transform.position;
        _baseRotation = transform.rotation;
        if (!isHuman && home == Vector3.zero) home = transform.position;
    }

    /// <summary>Скорость толчка от последнего удара бладжера (её отрабатывает ИИ бота).</summary>
    public Vector3 KnockVelocity => _knock;

    void Update()
    {
        float dt = Time.deltaTime;
        if (dt <= 0f) return;
        if (_brain == null) _brain = GetComponent<QuidditchBot>();
        if (!isHuman && _brain == null) UpdateDummy(dt);      // у бота с ИИ движением управляет QuidditchBot

        Vector3 now = isHuman ? BodyPoint : transform.position;
        Velocity = (now - _lastPosition) / dt;
        _lastPosition = now;
    }

    /// <summary>Удар бладжера: оглушение, толчок; у человека — вспышку и вибрацию делает матч.</summary>
    public void Hit(Vector3 bludgerVelocity, float stunTime)
    {
        _stunnedUntil = Time.time + stunTime;
        _invulnerableUntil = Time.time + stunTime + 1.0f;
        if (isHuman && _broom != null)
        {
            _broom.Knock(bludgerVelocity.normalized * 7f + Vector3.up * 1.5f);
            _broom.Pulse(1f, 0.35f);
        }
        _knock = bludgerVelocity.normalized * 6f;
        WasHit?.Invoke(this);
    }

    Vector3 _knock;
    QuidditchBot _brain;

    // ───────────────────── поведение заглушки (до ИИ этапа 4) ─────────────────────

    void UpdateDummy(float dt)
    {
        Vector3 target = home;
        float t = Time.time + _seed;
        target += new Vector3(Mathf.Sin(t * 0.31f) * 3f, Mathf.Sin(t * 0.47f) * 1.2f, Mathf.Cos(t * 0.23f) * 3f);

        var match = QuidditchMatch.Instance;
        if (role == QRole.Keeper && match != null && match.Quaffle != null)
        {
            // Вратарь смещается к квоффлу в пределах колец
            Vector3 q = match.Quaffle.transform.position;
            if (Mathf.Abs(q.x - home.x) < 45f)
            {
                target.z = Mathf.Clamp(q.z, home.z - 10f, home.z + 10f);
                target.y = Mathf.Clamp(q.y, home.y - 5f, home.y + 4f);
            }
        }

        if (IsStunned)
        {
            // оглушённый кувыркается и проседает
            transform.position += (_knock + Vector3.down * 2.5f) * dt;
            _knock = Vector3.MoveTowards(_knock, Vector3.zero, 6f * dt);
            transform.Rotate(Vector3.forward, 540f * dt, Space.Self);
            return;
        }

        float speed = role == QRole.Keeper ? 7f : 4f;
        transform.position = Vector3.MoveTowards(transform.position, target, speed * dt);
        transform.rotation = Quaternion.Slerp(transform.rotation, _baseRotation, 1f - Mathf.Exp(-4f * dt));
    }
}
