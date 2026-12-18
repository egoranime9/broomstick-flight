using UnityEngine;

public partial class QuidditchMatch
{
    QuidditchPlayer _penaltyTaker, _penaltyKeeper;
    QTeam _penaltyTeam;
    bool _penaltyReleased;
    float _penaltyReleaseAt;
    FlightRing _penaltyHoop;
    public bool IsPenalty => _phase == Phase.PenaltySetup || _phase == Phase.PenaltyShot;
    public QuidditchPlayer PenaltyTaker => _penaltyTaker;
    Vector3 PenaltyCenter => transform.position + Vector3.up * 13f;
    Vector3 PenaltyShotPoint => _penaltyHoop != null
        ? _penaltyHoop.transform.position - AttackDirection(_penaltyTeam) * 20f : PenaltyCenter;

    public bool CanHandleQuaffle(QuidditchPlayer player)
    {
        if (Time.timeScale <= 0f || player == null || !_players.Contains(player) || player.IsStunned
            || (player.Role != QRole.Chaser && player.Role != QRole.Keeper)) return false;
        if (_keeperRestartPending) return player == _human && player.Role == QRole.Keeper;
        if (_phase == Phase.Playing) return true;
        if (_phase != Phase.PenaltyShot) return false;
        if (player == _penaltyTaker) return !_penaltyReleased;
        return player == _penaltyKeeper && Vector3.Distance(player.BodyPoint, HoopCenter(player.Team)) < 12f;
    }

    public void OnQuaffleControlled(QuidditchPlayer player)
    {
        if (_keeperRestartPending && player == _human)
        { _keeperRestartPending = _keeperRestartDelivered = false; Say("Квоффл введён — игра продолжается", 2f); }
        if (IsPenalty && player != null && player == _penaltyKeeper)
        {
            ClearPenalty();
            SetPhase(Phase.Playing);
            Say("Вратарь забрал штрафной — игра продолжается", 3f);
        }
    }

    public void AnnounceHumanPass(QuidditchPlayer target)
    {
        if (IsPractice) _practicePassTarget = target;
        Say(target.Role == QRole.Keeper ? "Пас своему вратарю" : "Пас своему охотнику", 2f);
    }

    void AwardPenalty(QTeam offendingTeam)
    {
        _penaltyTeam = offendingTeam == QTeam.Red ? QTeam.Green : QTeam.Red;
        _penaltyTaker = null;
        // Игрок сам выполняет штрафной своей команды. Если он оглушён, исполняет бот.
        if (_human != null && _human.Team == _penaltyTeam && _human.Role == QRole.Chaser && !_human.IsStunned)
            _penaltyTaker = _human;
        foreach (var player in _players)
            if (_penaltyTaker == null && player != null && player.Team == _penaltyTeam
                && player.Role == QRole.Chaser && !player.IsStunned) _penaltyTaker = player;
        _penaltyKeeper = KeeperOf(offendingTeam);
        _penaltyHoop = null;
        foreach (var hoop in HoopsOf(offendingTeam))
            if (_penaltyHoop == null || Mathf.Abs(hoop.transform.position.y - PenaltyCenter.y)
                < Mathf.Abs(_penaltyHoop.transform.position.y - PenaltyCenter.y)) _penaltyHoop = hoop;
        _penaltyReleased = false;
        quaffle.Park(PenaltyCenter);
        _concededBy = null;
        SetPhase(Phase.PenaltySetup);
        _sfx.PlayOneShot(Whistle(), 0.8f);
        Say("Хаверсак! Гол отменён. Штрафной " + (_penaltyTeam == QTeam.Red ? "красных" : "зелёных"), 4f);
    }

    /// <summary>Позиции остальных ботов не позволяют им вмешаться в розыгрыш один на один.</summary>
    public Vector3 PenaltyPosition(QuidditchPlayer player)
    {
        if (player == _penaltyTaker)
            return (_phase == Phase.PenaltySetup ? PenaltyCenter : PenaltyShotPoint) - Vector3.up * 0.55f;
        if (player == _penaltyKeeper) return HoopCenter(player.Team) + AttackDirection(player.Team) * 2f - Vector3.up * 0.55f;
        Vector3 side = Vector3.Cross(Vector3.up, AttackDirection(_penaltyTeam));
        Vector3 home = player.Home;
        Vector3 relative = home - PenaltyCenter;
        // Охотники и загонщики отводятся от коридора штрафного.
        if (Mathf.Abs(Vector3.Dot(relative, side)) < 16f)
            home += side * (player.Team == QTeam.Red ? 22f : -22f);
        return home;
    }

    void UpdatePenalty()
    {
        if (_penaltyTaker == null || _penaltyHoop == null) { EndPenaltyMiss(); return; }
        if (_phase == Phase.PenaltySetup)
        {
            if (_penaltyTaker.IsStunned) return;
            bool ready = Vector3.Distance(_penaltyTaker.BodyPoint, PenaltyCenter) < 3f;
            if (_phaseTime < 2.5f || !ready)
            {
                // Страховка от застрявшего бота, без изменения счёта.
                if (!_penaltyTaker.IsHuman && _phaseTime > 25f) EndPenaltyMiss();
                return;
            }
            SetPhase(Phase.PenaltyShot);
            if (_penaltyTaker.IsHuman)
            {
                var position = _head.position + Vector3.down * 0.35f + _head.forward * 0.5f;
                quaffle.Throw(position, Vector3.zero, null, _penaltyTaker);
            }
            else quaffle.Carry(_penaltyTaker);
            Say(_penaltyTaker.IsHuman ? "Твой штрафной. Лови мяч и бросай в кольца: только ты и вратарь" : "Штрафной: охотник против вратаря", 4f);
            return;
        }
        if (quaffle.State == Quaffle.QuaffleState.Free && quaffle.ThrownBy == _penaltyTaker && !_penaltyReleased)
        {
            _penaltyReleased = true;
            _penaltyReleaseAt = Time.time;
        }
        if (!_penaltyTaker.IsHuman && !_penaltyReleased && quaffle.Holder == _penaltyTaker
            && !_penaltyTaker.IsStunned && (Vector3.Distance(_penaltyTaker.BodyPoint, PenaltyShotPoint) < 5f || _phaseTime > 12f))
        {
            var bot = _penaltyTaker.GetComponent<QuidditchBot>();
            Vector3 from = bot != null ? bot.HandPoint : _penaltyTaker.BodyPoint;
            Vector3 aim = _penaltyHoop.transform.position;
            float t = Mathf.Clamp(Vector3.Distance(from, aim) / 20f, 0.4f, 2f);
            Vector3 velocity = (aim - from) / t - 0.5f * Physics.gravity * quaffle.GravityScale * t;
            quaffle.Throw(from, velocity, _penaltyTaker, null);
            _penaltyReleased = true; _penaltyReleaseAt = Time.time;
        }
        if ((_penaltyReleased && Time.time - _penaltyReleaseAt > 6f)
            || (!_penaltyTaker.IsHuman && _phaseTime > 25f)) EndPenaltyMiss();
    }

    void EndPenaltyMiss()
    {
        QTeam defenders = _penaltyTeam == QTeam.Red ? QTeam.Green : QTeam.Red;
        ClearPenalty();
        quaffle.Park(BallSpot(0f));
        _concededBy = defenders;
        SetPhase(Phase.AfterGoal);
        Say("Штрафной не забит. Мяч вводит защищавшаяся команда", 3f);
    }
    void ClearPenalty()
    {
        _penaltyTaker = _penaltyKeeper = null;
        _penaltyHoop = null;
        _penaltyReleased = false;
    }
}
