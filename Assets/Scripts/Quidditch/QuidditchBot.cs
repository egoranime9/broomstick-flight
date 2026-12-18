using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// ИИ бота в матче по квиддичу. Вешается на игрока-бота (QuidditchPlayer) автоматически в начале матча.
///
/// Полёт: разгон к цели, торможение у неё, расталкивание с соседями, облёт колонн колец, рамки поля,
/// крен в поворотах. Решение «куда лететь и что делать» принимается 10 раз в секунду.
///
/// Роли:
///   Охотник — подбирает свободный квоффл; с мячом летит к кольцам соперника и бросает в то,
///             что дальше от вратаря; под прессингом отдаёт пас открытому партнёру (и тебе — «волшебным» пасом);
///             без мяча открывается под пас или прессингует владельца и отбирает мяч.
///   Вратарь — держится у своих колец, просчитывает траекторию броска и ловит или отбивает мяч,
///             затем отдаёт пас вперёд своему охотнику.
///   Загонщик — перехватывает бладжеры, летящие в своих, и отбивает их в соперников (чаще всего — в того, кто с мячом).
///   Ловец   — ищет снитч, запоминает увиденную траекторию и догоняет его.
/// Сила бота — skill от 0 до 1: скорость, точность бросков, реакция, шанс поймать и отобрать.
/// </summary>
[RequireComponent(typeof(QuidditchPlayer))]
public class QuidditchBot : MonoBehaviour
{
    [Range(0f, 1f)] [SerializeField] private float skill = 0.6f;

    public float Skill { get => skill; set => skill = Mathf.Clamp01(value); }
    public Vector3 Velocity => _velocity;
    public Vector3 HandPoint => transform.position + transform.up * 0.85f + transform.forward * 0.35f + transform.right * 0.28f;

    QuidditchPlayer _me;
    Vector3 _velocity;
    Vector3 _target;
    float _speed;
    float _think;
    float _holdSince = -1f;
    float _nextTackle;
    float _nextStrike;
    float _nextCatch;
    float _passDelay;
    Vector3 _patrol;
    float _patrolUntil;
    float _bank;
    float _lateralSign;
    Vector3 _knock;
    bool _wasStunned;
    Vector3 _progressAnchor, _escapeTarget;
    float _progressAt, _escapeUntil;
    int _escapeAttempts;
    float _seenShot = -100f, _keeperReadyAt, _nextObservation;
    Vector3 _observedBall, _observedVelocity;
    FlightRing _shotHoop;
    float _shotChoiceUntil;
    Vector3 _seekerSeen, _seekerVelocity;
    float _seekerSeenAt, _seekerMemoryUntil, _seekerObserveAt, _seekerReadyAt, _seekerContactAt = -1f;
    bool _seekerTracking;

    static readonly Dictionary<QRole, float> BaseSpeed = new Dictionary<QRole, float>
    {
        { QRole.Chaser, 13f }, { QRole.Keeper, 10f }, { QRole.Beater, 12.5f }, { QRole.Seeker, 16f },
    };

    void Start()
    {
        _me = GetComponent<QuidditchPlayer>();
        _target = transform.position;
        _lateralSign = Random.value < 0.5f ? -1f : 1f;
        _think = Random.value * 0.1f;
        _progressAnchor = transform.position;
        _progressAt = Time.time;
    }

    void Update()
    {
        float dt = Time.deltaTime;
        var m = QuidditchMatch.Instance;
        if (dt <= 0f || m == null || _me == null) return;

        if (_me.IsStunned)
        {
            _seekerContactAt = -1f;
            if (!_wasStunned) { _knock = _me.KnockVelocity + _velocity * 0.3f; _wasStunned = true; }
            if (m.Quaffle != null && m.Quaffle.Holder == _me)
                m.Quaffle.Throw(HandPoint, _velocity * 0.5f + Random.insideUnitSphere * 2f, _me, null);
            _knock = Vector3.MoveTowards(_knock, Vector3.down * 2.5f, 5f * dt);
            _velocity = _knock;
            Move(m, dt, tumble: true);
            return;
        }
        _wasStunned = false;

        _think -= dt;
        if (_think <= 0f)
        {
            _think = Mathf.Lerp(0.18f, 0.08f, skill);      // слабые боты реагируют медленнее
            if (_me.Role == QRole.Seeker && m.IsLive)
                ThinkSeeker(m);
            else if (m.IsPenalty)
            {
                if (_me == m.KeeperOf(m.PenaltyTaker != null && m.PenaltyTaker.Team == QTeam.Red ? QTeam.Green : QTeam.Red))
                    ThinkKeeper(m);
                else { _target = m.PenaltyPosition(_me); _speed = Speed(); }
            }
            else if (!m.IsQuaffleInPlay)
            {
                _target = _me.Home + new Vector3(0f, Mathf.Sin(Time.time * 0.5f + _lateralSign) * 0.6f, 0f);
                _speed = 5f;
            }
            else
            {
                switch (_me.Role)
                {
                    case QRole.Chaser: ThinkChaser(m); break;
                    case QRole.Keeper: ThinkKeeper(m); break;
                    case QRole.Beater: ThinkBeater(m); break;
                    case QRole.Seeker: ThinkSeeker(m); break;
                }
            }
        }

        if (_me.Role == QRole.Seeker && m.IsLive) CatchSnitch(m);

        // Действия, требующие быстрой реакции, — каждый кадр
        if (m.IsLive && (m.CanHandleQuaffle(_me) || (!m.IsPenalty && _me.Role == QRole.Beater))) Act(m);

        if (_me.Role == QRole.Seeker && _seekerTracking && m.Snitch != null && m.Snitch.IsFlying && Time.time < _seekerMemoryUntil)
            _target = _seekerSeen + _seekerVelocity * Mathf.Clamp(Time.time - _seekerSeenAt + 0.08f, 0.08f, 0.65f)
                - (HandPoint - transform.position);
        RecoverMovement(m);
        if (Time.time < _escapeUntil) _target = _escapeTarget;
        Vector3 to = _target - transform.position;
        float distance = to.magnitude;
        float wanted = Mathf.Min(_speed, distance * 1.4f + 0.5f);
        Vector3 desired = distance > 0.01f ? to / distance * wanted : Vector3.zero;
        // На близкой погоне выравниваем скорость: обычное прибытие оставляет руку позади движущейся цели.
        if (_me.Role == QRole.Seeker && _seekerTracking && m.Snitch != null && m.Snitch.IsFlying
            && Time.time - _seekerSeenAt < 0.8f && distance < 12f)
            desired = Vector3.ClampMagnitude(_seekerVelocity + to * 2.5f, _speed);
        desired += Separation(m) + HoopAvoidance(m);
        float accel = Mathf.Lerp(9f, 15f, skill);
        _velocity = Vector3.MoveTowards(_velocity, desired, accel * dt);
        Move(m, dt, tumble: false);
    }

    float Speed(float factor = 1f) => BaseSpeed[_me.Role] * Mathf.Lerp(0.8f, 1.1f, skill) * factor;

    // ───────────────────────── охотник ─────────────────────────

    void ThinkChaser(QuidditchMatch m)
    {
        var q = m.Quaffle;
        if (q == null) return;
        Vector3 goalDir = m.AttackDirection(_me.Team);
        var tactics = m.Tactics;
        if (q.Holder == _me)
        {
            if (_holdSince < 0f) _holdSince = Time.time;
            var hoop = BestHoopToShoot(m);
            if (hoop == null) { _target = _me.Home; return; }
            Vector3 hp = hoop.transform.position;
            Vector3 lateral = Vector3.Cross(Vector3.up, goalDir) * Mathf.Sin(Time.time * 0.6f + _lateralSign) * 2f;
            _target = hp - goalDir * 15f + lateral;
            _speed = Speed();
            float distance = Vector3.Distance(HandPoint, hp);
            float held = Time.time - _holdSince;
            bool pressed = NearestOpponentDistance(m) < 4f;
            bool finishAttack = tactics != null && tactics.NeedShot(_me.Team);
            if (held > 8f)
            {
                var outlet = !finishAttack ? BestPassTarget(m, goalDir) : null;
                if (outlet != null) Pass(m, outlet);
                else if (distance < 45f && Vector3.Angle(goalDir, hp - transform.position) < 80f) Shoot(m, hoop);
                else
                {
                    q.Throw(HandPoint, goalDir * 18f + Vector3.up * 6f, _me, null);
                    _nextCatch = Time.time + 0.8f;
                    _holdSince = -1f;
                }
                return;
            }
            if (held > 0.3f && distance < (finishAttack ? 36f : 25f)
                && Vector3.Angle(goalDir, hp - transform.position) < 75f)
                Shoot(m, hoop);
            else if (held > 0.65f && !finishAttack)
            {
                var open = BestPassTarget(m, goalDir);
                if (open != null && (pressed || Vector3.Dot(open.BodyPoint - _me.BodyPoint, goalDir) > 7f)
                    && (pressed || held > 2f)) Pass(m, open);
            }
            return;
        }
        _holdSince = -1f;
        _shotHoop = null;
        if (q.State == Quaffle.QuaffleState.Free)
        {
            bool retrieve = tactics == null ? IsAmongNearestChasers(m, q.transform.position, 1) : tactics.Retriever(_me.Team) == _me;
            if (retrieve)
            {
                _target = PredictBall(q, Vector3.Distance(transform.position, q.transform.position) / Speed());
                if (tactics != null) _target = tactics.ClampToField(_target);
                _speed = Speed(1.05f);
            }
            else
            {
                _target = tactics != null ? tactics.SupportPosition(_me, false) : _me.Home;
                _speed = Speed(0.85f);
            }
        }
        else if (q.IsInHand && q.Holder != null)
        {
            var holder = q.Holder;
            if (holder.Team == _me.Team)
                _target = tactics != null ? tactics.SupportPosition(_me, false) : holder.BodyPoint + goalDir * 10f + SideOffset(m, 8f);
            else if (tactics != null ? tactics.Presser(_me.Team) == _me : IsAmongNearestChasers(m, holder.BodyPoint, 1))
                _target = q.transform.position + holder.Velocity * 0.2f - Vector3.up * 0.6f;
            else
                _target = tactics != null ? tactics.SupportPosition(_me, true) : _me.Home;
            _speed = Speed();
        }
        else { _target = _me.Home; _speed = Speed(0.6f); }
    }

    FlightRing BestHoopToShoot(QuidditchMatch m)
    {
        if (_shotHoop != null && Time.time < _shotChoiceUntil) return _shotHoop;
        QTeam enemy = Other(_me.Team);
        var keeper = m.KeeperOf(enemy);
        FlightRing best = null;
        float bestScore = float.MinValue;
        foreach (var ring in m.HoopsOf(enemy))
        {
            float score = keeper != null ? Vector3.Distance(keeper.BodyPoint, ring.transform.position) : 0f;
            score -= Vector3.Distance(transform.position, ring.transform.position) * 0.3f;
            if (score > bestScore) { bestScore = score; best = ring; }
        }
        _shotHoop = best;
        _shotChoiceUntil = Time.time + 1.5f;
        return best;
    }

    void Shoot(QuidditchMatch m, FlightRing hoop)
    {
        var q = m.Quaffle;
        Vector3 from = HandPoint + transform.forward * 0.4f;
        float error = Mathf.Lerp(1.6f, 0.35f, skill);
        Vector3 aim = hoop.transform.position + Random.insideUnitSphere * error;
        float speed = Mathf.Lerp(15f, 21f, skill);
        q.Throw(from, Ballistic(from, aim, speed, q.GravityScale), _me, null);
        _nextCatch = Time.time + 0.8f;
        _holdSince = -1f;
    }

    void Pass(QuidditchMatch m, QuidditchPlayer receiver)
    {
        var q = m.Quaffle;
        Vector3 from = HandPoint + transform.forward * 0.4f;
        float speed = Mathf.Lerp(12f, 17f, skill);
        float t = Vector3.Distance(from, receiver.BodyPoint) / speed;
        Vector3 aim = receiver.BodyPoint + receiver.Velocity * t + Random.insideUnitSphere * Mathf.Lerp(1.2f, 0.2f, skill);
        q.Throw(from, Ballistic(from, aim, speed, q.GravityScale), _me, receiver);
        _nextCatch = Time.time + 0.8f;
        _holdSince = -1f;
    }

    /// <summary>Партнёр-охотник, которому можно отдать пас: впереди и без соперника рядом.</summary>
    QuidditchPlayer BestPassTarget(QuidditchMatch m, Vector3 goalDir)
    {
        QuidditchPlayer best = null;
        float bestScore = float.MinValue;
        foreach (var p in m.Players)
        {
            if (p == null || p == _me || p.Team != _me.Team || p.Role != QRole.Chaser || p.IsStunned) continue;
            if (p.IsHuman && (p.BodyPoint.y - m.FieldCenter.y < 4f || Vector3.Distance(p.BodyPoint, m.FieldCenter) > 120f)) continue;
            float distance = Vector3.Distance(p.BodyPoint, _me.BodyPoint);
            if (distance < 6f || distance > 38f) continue;
            float forward = Vector3.Dot(p.BodyPoint - _me.BodyPoint, goalDir);
            float pressure = 20f;
            foreach (var opponent in m.Players)
                if (opponent != null && opponent.Team != _me.Team && !opponent.IsStunned)
                    pressure = Mathf.Min(pressure, Vector3.Distance(opponent.BodyPoint, p.BodyPoint));
            float safety = m.Tactics != null ? m.Tactics.PassSafety(_me, p) : pressure;
            if (pressure < 3f || safety < 2.8f) continue;
            if (_me.Role != QRole.Keeper && forward < 2f) continue;
            if (m.Tactics != null && m.Tactics.IsReturnPass(p) && forward < 7f) continue;
            float score = forward + Mathf.Min(pressure, 12f) * 0.5f + Mathf.Min(safety, 10f) - distance * 0.12f + (p.IsHuman ? 2f : 0f);
            if (score > bestScore) { bestScore = score; best = p; }
        }
        return best;
    }

    // ───────────────────────── вратарь ─────────────────────────

    void ThinkKeeper(QuidditchMatch m)
    {
        var q = m.Quaffle;
        Vector3 hoops = m.HoopCenter(_me.Team);
        Vector3 field = m.AttackDirection(_me.Team);
        Vector3 guard = hoops + field * 3f;
        _speed = Speed();

        if (q == null) { _target = guard; return; }

        if (q.Holder == _me)
        {
            // поймал — отдать пас вперёд
            _target = guard + field * 2f;
            if (_holdSince < 0f) { _holdSince = Time.time; _passDelay = Random.Range(0.8f, 1.6f); }
            if (Time.time - _holdSince > _passDelay)
            {
                var receiver = BestPassTarget(m, field);
                if (receiver != null) Pass(m, receiver);
                else
                {
                    Vector3 from = HandPoint + transform.forward * 0.4f;
                    q.Throw(from, field * 16f + Vector3.up * 7f, _me, null);
                    _nextCatch = Time.time + 0.8f;
                    _holdSince = -1f;
                }
            }
            return;
        }
        _holdSince = -1f;

        if (Time.time >= _nextObservation)
        {
            _observedBall = q.transform.position;
            _observedVelocity = q.Velocity;
            _nextObservation = Time.time + Mathf.Lerp(0.35f, 0.12f, skill);
        }
        Vector3 qp = _observedBall;
        if (q.State == Quaffle.QuaffleState.Free && KeeperReady(q))
        {
            // мяч летит к кольцам — встать в точку, где он пересечёт плоскость колец
            float vx = Vector3.Dot(_observedVelocity, -field);
            float gap = Vector3.Dot(qp - hoops, field);
            if (vx > 2f && gap > 0f && gap < 40f)
            {
                float t = gap / vx;
                Vector3 hit = qp + _observedVelocity * t + 0.5f * Physics.gravity * q.GravityScale * t * t;
                _target = ClampToGoal(m, hit, hoops, field);
                _speed = Speed(1.05f);
                return;
            }
        }
        Vector3 threat = qp;
        Vector3 line = Vector3.Lerp(hoops, threat, 0.12f);
        _target = ClampToGoal(m, line + field * 3f, hoops, field);
    }

    bool KeeperReady(Quaffle ball)
    {
        if (ball.ThrowTime != _seenShot)
        {
            _seenShot = ball.ThrowTime;
            _keeperReadyAt = Time.time + Mathf.Lerp(0.45f, 0.16f, skill);
        }
        return Time.time >= _keeperReadyAt;
    }

    static Vector3 ClampToGoal(QuidditchMatch m, Vector3 p, Vector3 hoops, Vector3 field)
    {
        Vector3 side = Vector3.Cross(Vector3.up, field);
        float lateral = Mathf.Clamp(Vector3.Dot(p - hoops, side), -12f, 12f);
        float depth = Mathf.Clamp(Vector3.Dot(p - hoops, field), 1f, 8f);
        float height = Mathf.Clamp(p.y, hoops.y - 7f, hoops.y + 5f);
        Vector3 r = hoops + side * lateral + field * depth;
        r.y = height;
        return r;
    }

    // ───────────────────────── загонщик ─────────────────────────

    Bludger _bludger;

    void ThinkBeater(QuidditchMatch m)
    {
        _speed = Speed();
        _bludger = m.Tactics != null ? m.Tactics.BludgerFor(_me) : null;
        if (_bludger != null)
        {
            float t = Vector3.Distance(_bludger.transform.position, transform.position) / Speed();
            _target = _bludger.transform.position + _bludger.Velocity * Mathf.Min(t, 0.6f);
            _speed = Speed(1.1f);
        }
        else
        {
            // держаться рядом со своим, у кого мяч, или над серединой
            var q = m.Quaffle;
            Vector3 anchor = q != null && q.IsInHand && q.Holder != null && q.Holder.Team == _me.Team ? q.Holder.BodyPoint : m.FieldCenter + Vector3.up * 14f;
            _target = anchor + Vector3.Cross(Vector3.up, m.AttackDirection(_me.Team))
                * (m.Tactics != null ? m.Tactics.Lane(_me, QRole.Beater) : _lateralSign * 6f) + Vector3.up * 4f;
            _speed = Speed(0.7f);
        }
    }

    void StrikeIfClose(QuidditchMatch m)
    {
        if (Time.time < _nextStrike) return;
        foreach (var b in m.Bludgers)
        {
            if (b == null || !b.Active || (m.Tactics != null && b != _bludger)) continue;
            if (Vector3.Distance(b.transform.position, HandPoint) > 1.6f) continue;
            var victim = BestVictim(m, b.transform.position);
            float power = Mathf.Lerp(17f, 24f, skill);
            Vector3 velocity;
            if (victim != null)
            {
                float t = Vector3.Distance(victim.BodyPoint, b.transform.position) / power;
                Vector3 aim = victim.BodyPoint + victim.Velocity * t + Random.insideUnitSphere * Mathf.Lerp(2f, 0.4f, skill);
                velocity = (aim - b.transform.position).normalized * power;
            }
            else velocity = (m.AttackDirection(_me.Team) + Vector3.up * 0.3f).normalized * power;
            b.Strike(velocity, victim, _me);
            _nextStrike = Time.time + 1.2f;
            break;
        }
    }

    QuidditchPlayer BestVictim(QuidditchMatch m, Vector3 from)
    {
        QuidditchPlayer best = null;
        float bestScore = float.MaxValue;
        var q = m.Quaffle;
        foreach (var p in m.Players)
        {
            if (p == null || p.Team == _me.Team || p.IsStunned || !p.CanBeHit) continue;
            float d = Vector3.Distance(p.BodyPoint, from);
            if (d > 45f) continue;
            float score = d;
            if (q != null && q.Holder == p) score *= 0.4f;            // в первую очередь — того, кто с мячом
            if (p.Role == QRole.Keeper || p.Role == QRole.Seeker) score *= 0.8f;
            if (score < bestScore) { bestScore = score; best = p; }
        }
        return best;
    }

    // ───────────────────────── ловец ─────────────────────────

    void ThinkSeeker(QuidditchMatch m)
    {
        var snitch = m.Snitch;
        if (snitch != null && snitch.IsFlying)
        {
            Vector3 offset = snitch.transform.position - HandPoint;
            bool sees = offset.magnitude < 10f || (offset.magnitude < 38f && Vector3.Angle(transform.forward, offset) < 100f);
            if (sees && Time.time >= _seekerObserveAt)
            {
                if (!_seekerTracking) _seekerReadyAt = Time.time + Mathf.Lerp(0.65f, 0.2f, skill);
                _seekerTracking = true;
                _seekerSeen = snitch.transform.position; _seekerVelocity = snitch.Velocity; _seekerSeenAt = Time.time;
                _seekerMemoryUntil = Time.time + 4f;
                _seekerObserveAt = Time.time + Mathf.Lerp(0.4f, 0.15f, skill);
            }
            if (_seekerTracking && Time.time < _seekerMemoryUntil)
            {
                // Прогноз только последнего наблюдения; не всеведущее слежение за скрывшейся целью.
                _target = _seekerSeen + Vector3.ClampMagnitude(_seekerVelocity * 0.3f, 4f)
                    - (HandPoint - transform.position);
                _speed = Speed(1.05f);
                return;
            }
        }
        _seekerTracking = false;
        if (Time.time > _patrolUntil || Vector3.Distance(transform.position, _patrol) < 3f)
        {
            float a = Random.value * Mathf.PI * 2f;
            float r = Random.Range(0f, 1f);
            _patrol = m.FieldCenter + new Vector3(Mathf.Cos(a) * 60f * r, Random.Range(18f, 36f), Mathf.Sin(a) * 20f * r);
            _patrolUntil = Time.time + Random.Range(5f, 9f);
        }
        _target = _patrol;
        _speed = Speed(0.7f);
    }

    void CatchSnitch(QuidditchMatch match)
    {
        var snitch = match.Snitch;
        if (snitch == null || !snitch.IsFlying || !_seekerTracking || Time.time < _seekerReadyAt
            || Time.time >= _seekerMemoryUntil || Vector3.Distance(HandPoint, snitch.transform.position) > GoldenSnitch.BotReach)
        { _seekerContactAt = -1f; return; }
        if (_seekerContactAt < 0f) _seekerContactAt = Time.time;
        if (Time.time - _seekerContactAt >= Mathf.Lerp(0.3f, 0.16f, skill)) match.TryCatchSnitch(_me);
    }

    // ───────────────────────── мгновенные действия ─────────────────────────

    void Act(QuidditchMatch m)
    {
        var q = m.Quaffle;
        if (_me.Role == QRole.Beater) StrikeIfClose(m);
        if (q == null) return;

        // Поймать свободный мяч
        if (q.State == Quaffle.QuaffleState.Free && Time.time > _nextCatch && (_me.Role == QRole.Chaser || _me.Role == QRole.Keeper))
        {
            bool ownThrow = q.ThrownBy == _me && Time.time - q.ThrowTime < 0.8f;
            float reach = _me.Role == QRole.Keeper ? 1.8f : 1.4f;
            bool shotAtUs = _me.Role == QRole.Keeper && q.LastTeam.HasValue && q.LastTeam.Value != _me.Team;
            Vector3 path = q.transform.position - q.PreviousPosition;
            float fraction = path.sqrMagnitude > 0.001f ? Mathf.Clamp01(Vector3.Dot(HandPoint - q.PreviousPosition, path) / path.sqrMagnitude) : 1f;
            float reachDistance = Vector3.Distance(HandPoint, q.PreviousPosition + path * fraction);
            if (!ownThrow && (!shotAtUs || KeeperReady(q)) && reachDistance < reach)
            {
                if (shotAtUs && Random.value > Mathf.Lerp(0.35f, 0.8f, skill))
                {
                    // не удержал — отбил в поле
                    Vector3 away = m.AttackDirection(_me.Team);
                    q.Deflect(away * 10f + Vector3.up * 5f + Random.insideUnitSphere * 3f, _me);
                    m.Announce(_me, "отбивает бросок");
                }
                else
                {
                    q.Carry(_me);
                    if (shotAtUs && q.Holder == _me) m.Announce(_me, "ловит бросок");
                }
                _nextCatch = Time.time + 0.5f;
                return;
            }
        }

        // Отбор: вплотную к сопернику с мячом
        if (_me.Role == QRole.Chaser && q.IsInHand && q.Holder != null && q.Holder.Team != _me.Team && Time.time > _nextTackle)
        {
            float d = Vector3.Distance(q.transform.position, HandPoint);
            if (d < 1.5f)
            {
                _nextTackle = Time.time + 1.2f;
                if (q.Holder.IsHuman)
                {
                    if (Random.value < Mathf.Lerp(0.2f, 0.45f, skill)) { q.ForceDrop(); m.Announce(_me, "выбивает мяч у тебя"); }
                }
                else if (Random.value < Mathf.Lerp(0.3f, 0.6f, skill))
                {
                    q.Carry(_me);
                    if (q.Holder == _me) m.Announce(_me, "отбирает мяч");
                }
            }
        }
    }

    void RecoverMovement(QuidditchMatch match)
    {
        if (!match.IsQuaffleInPlay || Time.time < _progressAt + 1.5f) return;
        float moved = Vector3.Distance(transform.position, _progressAnchor);
        float remaining = Vector3.Distance(transform.position, _target);
        _progressAnchor = transform.position;
        _progressAt = Time.time;
        if (moved > 1.2f || remaining < 4f) { _escapeAttempts = 0; return; }
        if (_me.Role == QRole.Keeper || _me.Role == QRole.Seeker) return;
        Vector3 side = Vector3.Cross(Vector3.up, match.AttackDirection(_me.Team));
        _escapeTarget = transform.position + side * (_escapeAttempts % 2 == 0 ? 7f : -7f) + Vector3.up * 3f;
        if (match.Tactics != null) _escapeTarget = match.Tactics.ClampToField(_escapeTarget);
        _escapeUntil = Time.time + 1.25f;
        _escapeAttempts++;
        match.Tactics?.RecordEscape();
        if (_escapeAttempts >= 3 && match.Quaffle.Holder == _me)
        {
            var receiver = BestPassTarget(match, match.AttackDirection(_me.Team));
            if (receiver != null) Pass(match, receiver);
            else match.Quaffle.Throw(HandPoint, match.AttackDirection(_me.Team) * 12f + Vector3.up * 5f, _me, null);
            _escapeAttempts = 0;
        }
    }

    // ───────────────────────── полёт ─────────────────────────

    void Move(QuidditchMatch m, float dt, bool tumble)
    {
        Vector3 pos = transform.position + _velocity * dt;
        // рамки поля: внутри овала чуть шире разметки, не ниже 2.5 м и не выше 50 м
        Vector3 local = pos - m.FieldCenter;
        float e = new Vector2(local.x / 84f, local.z / 36f).magnitude;
        if (e > 1f)
        {
            local.x /= e;
            local.z /= e;
            _velocity -= new Vector3(local.x, 0f, local.z).normalized * Vector3.Dot(_velocity, new Vector3(local.x, 0f, local.z).normalized) * 0.8f;
        }
        local.y = Mathf.Clamp(local.y, 2.5f, 50f);
        pos = m.FieldCenter + local;
        transform.position = pos;

        if (tumble)
        {
            transform.Rotate(Vector3.forward, 500f * dt, Space.Self);
            return;
        }

        // смотреть по ходу движения, крениться в повороте
        Vector3 flat = new Vector3(_velocity.x, 0f, _velocity.z);
        Vector3 facing = flat.sqrMagnitude > 1f ? flat.normalized : m.AttackDirection(_me.Team);
        Quaternion look = Quaternion.LookRotation(facing, Vector3.up);
        float turn = Vector3.SignedAngle(transform.forward, facing, Vector3.up);
        _bank = Mathf.Lerp(_bank, Mathf.Clamp(-turn * 0.6f, -35f, 35f), 1f - Mathf.Exp(-3f * dt));
        float pitch = Mathf.Clamp(-Mathf.Atan2(_velocity.y, flat.magnitude + 0.1f) * Mathf.Rad2Deg, -25f, 25f);
        transform.rotation = Quaternion.Slerp(transform.rotation, look * Quaternion.Euler(pitch, 0f, _bank), 1f - Mathf.Exp(-5f * dt));
    }

    Vector3 Separation(QuidditchMatch m)
    {
        Vector3 push = Vector3.zero;
        Vector3 me = transform.position + Vector3.up * 0.55f;
        foreach (var p in m.Players)
        {
            if (p == null || p == _me) continue;
            Vector3 d = me - p.BodyPoint;
            float dist = d.magnitude;
            if (dist < 2.5f && dist > 0.01f) push += d / dist * (2.5f - dist) * 3f;
        }
        return push;
    }

    Vector3 HoopAvoidance(QuidditchMatch m)
    {
        Vector3 push = Vector3.zero;
        foreach (var ring in m.AllHoops)
        {
            if (ring == null) continue;
            Vector3 d = transform.position - ring.transform.position;
            float horizontal = new Vector2(d.x, d.z).magnitude;
            // колонна под кольцом и сам каменный обод
            if (d.y < -2.8f && horizontal < 2.5f) push += new Vector3(d.x, 0f, d.z).normalized * (2.5f - horizontal) * 4f;
            float ringDist = Mathf.Abs(new Vector2(d.y, d.z).magnitude - 2.5f);
            if (Mathf.Abs(d.x) < 1.2f && ringDist < 0.8f) push += Vector3.up * 3f;
        }
        return push;
    }

    // ───────────────────────── помощники ─────────────────────────

    Vector3 PredictBall(Quaffle q, float t)
    {
        t = Mathf.Clamp(t, 0f, 0.65f);
        return q.transform.position + q.Velocity * t + 0.5f * Physics.gravity * q.GravityScale * t * t;
    }

    static Vector3 Ballistic(Vector3 from, Vector3 to, float speed, float gravityScale)
    {
        float t = Mathf.Max(0.25f, Vector3.Distance(from, to) / speed);
        Vector3 g = Physics.gravity * gravityScale;
        return (to - from) / t - 0.5f * g * t;
    }

    bool IsAmongNearestChasers(QuidditchMatch m, Vector3 point, int count)
    {
        float mine = Vector3.Distance(transform.position, point);
        int closer = 0;
        foreach (var p in m.Players)
        {
            if (p == null || p == _me || p.Team != _me.Team || p.Role != QRole.Chaser || p.IsStunned) continue;
            if (Vector3.Distance(p.BodyPoint, point) < mine) closer++;
        }
        return closer < count;
    }

    float NearestOpponentDistance(QuidditchMatch m)
    {
        float best = float.MaxValue;
        foreach (var p in m.Players)
            if (p != null && p.Team != _me.Team) best = Mathf.Min(best, Vector3.Distance(p.BodyPoint, transform.position));
        return best;
    }

    Vector3 SideOffset(QuidditchMatch m, float amount)
    {
        Vector3 side = Vector3.Cross(Vector3.up, m.AttackDirection(_me.Team));
        return side * _lateralSign * amount;
    }

    static QTeam Other(QTeam t) => t == QTeam.Red ? QTeam.Green : QTeam.Red;
}
