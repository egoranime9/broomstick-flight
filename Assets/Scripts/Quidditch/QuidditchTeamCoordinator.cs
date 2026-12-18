using System.Collections.Generic;
using UnityEngine;

/// <summary>Общие задачи команды. Меняет решения игроков, но не счёт и не результат бросков.</summary>
public class QuidditchTeamCoordinator : MonoBehaviour
{
    QuidditchMatch _match;
    readonly QuidditchPlayer[] _retrievers = new QuidditchPlayer[2];
    readonly QuidditchPlayer[] _pressers = new QuidditchPlayer[2];
    readonly float[] _leaseUntil = new float[2];
    readonly Dictionary<QuidditchPlayer, Bludger> _bludgers = new Dictionary<QuidditchPlayer, Bludger>();
    QTeam? _attackTeam;
    QuidditchPlayer _lastPasser;
    float _attackStarted, _lastAdvance, _bestAdvance;
    float _nextPlan;
    int _passes;
    Vector3 _freeAnchor;
    float _freeSince, _freeMovedAt;
    bool _trackingFree;
    public int Recoveries { get; private set; }
    public int Escapes { get; private set; }
    public int PassChain => _passes;
    public const int PassesBeforeShot = 3;

    public void Initialize(QuidditchMatch match)
    {
        _match = match;
        _match.Quaffle.Controlled += OnControlled;
        _match.Quaffle.Thrown += OnThrown;
    }
    void OnDestroy()
    {
        if (_match == null || _match.Quaffle == null) return;
        _match.Quaffle.Controlled -= OnControlled;
        _match.Quaffle.Thrown -= OnThrown;
    }
    void OnControlled(QuidditchPlayer player)
    {
        if (player == null) return;
        if (_attackTeam != player.Team) BeginAttack(player.Team, player.BodyPoint);
        _trackingFree = false;
        _nextPlan = 0f;
    }
    void OnThrown(QuidditchPlayer by, QuidditchPlayer receiver)
    {
        if (by == null) { _attackTeam = null; _passes = 0; return; }
        if (_attackTeam != by.Team) BeginAttack(by.Team, by.BodyPoint);
        if (receiver != null) { _passes++; _lastPasser = by; }
        _trackingFree = false;
        _nextPlan = 0f;
    }
    void BeginAttack(QTeam team, Vector3 position)
    {
        _attackTeam = team;
        _attackStarted = _lastAdvance = Time.time;
        _bestAdvance = Advance(team, position);
        _passes = 0;
        _lastPasser = null;
    }
    float Advance(QTeam team, Vector3 position) => Vector3.Dot(position - _match.HoopCenter(team), _match.AttackDirection(team));
    public bool NeedShot(QTeam team) => _attackTeam == team
        && (_passes >= PassesBeforeShot || Time.time - _lastAdvance > 10f || Time.time - _attackStarted > 22f);
    public bool IsReturnPass(QuidditchPlayer player) => player == _lastPasser;
    public void RecordEscape() => Escapes++;

    static bool BotAvailable(QuidditchPlayer player, QRole role)
    {
        if (player == null || player.IsHuman || player.Role != role || player.IsStunned) return false;
        var ai = player.GetComponent<QuidditchBot>();
        return ai != null && ai.isActiveAndEnabled;
    }
    void Update()
    {
        if (_match == null || Time.deltaTime <= 0f) return;
        if (!_match.IsQuaffleInPlay) { _trackingFree = false; return; }
        var ball = _match.Quaffle;
        if (_attackTeam.HasValue)
        {
            float progress = Advance(_attackTeam.Value, ball.transform.position);
            if (progress > _bestAdvance + 4f) { _bestAdvance = progress; _lastAdvance = Time.time; }
        }
        EnsurePlan();
        if (ball.State != Quaffle.QuaffleState.Free) { _trackingFree = false; return; }
        if (!_trackingFree)
        {
            _trackingFree = true;
            _freeAnchor = ball.transform.position;
            _freeSince = _freeMovedAt = Time.time;
        }
        if (Vector3.Distance(ball.transform.position, _freeAnchor) > 4f)
        {
            _freeAnchor = ball.transform.position;
            _freeMovedAt = Time.time;
        }
        bool humanNear = _match.Human != null && _match.Human.IsHuman
            && Vector3.Distance(_match.Human.BodyPoint, ball.transform.position) < 8f;
        if (!humanNear && (Time.time - _freeMovedAt > 10f || Time.time - _freeSince > 24f))
        {
            if (_match.RecoverStalledQuaffle()) { Recoveries++; _trackingFree = false; }
        }
    }

    public void RefreshPlans() { _nextPlan = 0f; EnsurePlan(); }
    void EnsurePlan()
    {
        if (_match == null || Time.time < _nextPlan) return;
        _nextPlan = Time.time + 0.25f;
        var ball = _match.Quaffle;
        for (int t = 0; t < 2; t++)
        {
            QTeam team = (QTeam)t;
            QuidditchPlayer nearest = null;
            float best = float.MaxValue;
            foreach (var player in _match.Players)
            {
                if (!BotAvailable(player, QRole.Chaser) || player.Team != team) continue;
                float cost = Vector3.Distance(player.BodyPoint, ball.transform.position);
                if (ball.PassTarget == player && Time.time - ball.ThrowTime < 3f) cost -= 15f;
                if (cost < best) { best = cost; nearest = player; }
            }
            var previous = _retrievers[t];
            bool keep = BotAvailable(previous, QRole.Chaser) && Time.time < _leaseUntil[t]
                && Vector3.Distance(previous.BodyPoint, ball.transform.position) < best + 8f;
            if (!keep || ball.PassTarget == nearest)
            {
                _retrievers[t] = nearest;
                _leaseUntil[t] = Time.time + 0.8f;
            }
            _pressers[t] = _retrievers[t];
        }
        _bludgers.Clear();
        for (int t = 0; t < 2; t++)
        {
            var used = new HashSet<Bludger>();
            // Два уникальных назначения: второй загонщик прикрывает другую угрозу.
            for (int assignment = 0; assignment < 2; assignment++)
            {
                QuidditchPlayer owner = null; Bludger target = null; float best = float.MaxValue;
                foreach (var beater in _match.Players)
                {
                    if (!BotAvailable(beater, QRole.Beater) || (int)beater.Team != t || _bludgers.ContainsKey(beater)) continue;
                    foreach (var bludger in _match.Bludgers)
                    {
                        if (bludger == null || !bludger.Active || used.Contains(bludger)) continue;
                        float distance = Vector3.Distance(beater.BodyPoint, bludger.transform.position);
                        if (distance > 60f) continue;
                        bool threat = bludger.Target != null && bludger.Target.Team == beater.Team;
                        float score = distance + (threat ? -25f : 0f);
                        if (score < best) { best = score; owner = beater; target = bludger; }
                    }
                }
                if (owner == null) break;
                _bludgers[owner] = target; used.Add(target);
            }
        }
    }
    public QuidditchPlayer Retriever(QTeam team) { EnsurePlan(); return _retrievers[(int)team]; }
    public QuidditchPlayer Presser(QTeam team) { EnsurePlan(); return _pressers[(int)team]; }
    public Bludger BludgerFor(QuidditchPlayer player)
    {
        EnsurePlan(); return _bludgers.TryGetValue(player, out var result) ? result : null;
    }
    public float Lane(QuidditchPlayer player, QRole role = QRole.Chaser)
    {
        int index = 0, count = 0;
        foreach (var p in _match.Players)
            if (p != null && p.Team == player.Team && p.Role == role)
            {
                if (p == player) index = count;
                count++;
            }
        return (index - (count - 1) * 0.5f) * (role == QRole.Beater ? 16f : 11f);
    }
    public Vector3 SupportPosition(QuidditchPlayer player, bool defend)
    {
        var ball = _match.Quaffle;
        Vector3 direction = _match.AttackDirection(player.Team);
        Vector3 side = Vector3.Cross(Vector3.up, direction);
        Vector3 anchor = ball.Holder != null ? ball.Holder.BodyPoint : ball.transform.position;
        Vector3 point = defend
            ? Vector3.Lerp(anchor, _match.HoopCenter(player.Team), 0.42f) + side * Lane(player)
            : anchor + direction * 12f + side * Lane(player) + Vector3.up * 1.5f;
        if (!defend)
        {
            float gap = Vector3.Dot(_match.HoopCenter(player.Team == QTeam.Red ? QTeam.Green : QTeam.Red) - point, direction);
            if (gap < 26f) point -= direction * (26f - gap);
        }
        return ClampToField(point);
    }
    public Vector3 ClampToField(Vector3 point)
    {
        var local = point - _match.FieldCenter;
        float edge = new Vector2(local.x / 79f, local.z / 31f).magnitude;
        if (edge > 1f) { local.x /= edge; local.z /= edge; }
        local.y = Mathf.Clamp(local.y, 5f, 42f);
        return _match.FieldCenter + local;
    }

    public float PassSafety(QuidditchPlayer from, QuidditchPlayer receiver)
    {
        Vector3 a = from.BodyPoint, b = receiver.BodyPoint;
        float closest = 20f;
        Vector3 path = b - a;
        foreach (var opponent in _match.Players)
        {
            if (opponent == null || opponent.Team == from.Team || opponent.IsStunned
                || (opponent.Role != QRole.Chaser && opponent.Role != QRole.Keeper)) continue;
            float t = path.sqrMagnitude > 0.01f ? Mathf.Clamp01(Vector3.Dot(opponent.BodyPoint - a, path) / path.sqrMagnitude) : 0f;
            if (t < 0.12f) continue;
            closest = Mathf.Min(closest, Vector3.Distance(opponent.BodyPoint, a + path * t));
        }
        return closest;
    }
}
