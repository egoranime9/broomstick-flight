using UnityEngine;

/// <summary>Short drills in the stadium using the same balls, inputs and contact checks as a match.</summary>
public partial class QuidditchMatch
{
    enum Drill { Mount, Steal, Pass, Shot, Save, Restart, Outlet, Bat, Snitch, Complete }

    public bool IsPractice { get; private set; }
    public bool PracticeComplete => IsPractice && _drill == Drill.Complete;

    int _lessonNumber;
    Drill _drill;
    float _nextAttempt;
    QuidditchPlayer _practicePartner, _practiceOpponent, _practicePassTarget;
    FlightRing _practiceHoop;
    QuidditchKeeperControls _practiceKeeper;
    Bludger _practiceBludger;

    void BeginPractice(int lesson)
    {
        _lessonNumber = lesson + 1;
        var role = lesson == 3 ? QRole.Chaser : lesson == 4 ? QRole.Keeper : lesson == 5 ? QRole.Beater : QRole.Seeker;
        if (!SelectHumanRole(role))
        {
            Debug.LogError("[Training] Cannot assign " + role);
            return;
        }

        IsPractice = true;
        Tactics.enabled = false;
        foreach (var player in _players)
        {
            if (player.IsHuman) continue;
            var bot = player.GetComponent<QuidditchBot>();
            if (bot != null) bot.enabled = false;
            if (player.Role == QRole.Chaser && player.Team == _human.Team && _practicePartner == null)
                _practicePartner = player;
            else if (player.Role == QRole.Chaser && player.Team != _human.Team && _practiceOpponent == null)
                _practiceOpponent = player;
            else player.gameObject.SetActive(false);
        }

        QTeam other = OtherTeam(_human.Team);
        var hoopTeam = role == QRole.Keeper ? _human.Team : other;
        foreach (var hoop in HoopsOf(hoopTeam))
            if (_practiceHoop == null || Mathf.Abs(hoop.transform.position.y - FieldCenter.y - 13f) <
                Mathf.Abs(_practiceHoop.transform.position.y - FieldCenter.y - 13f)) _practiceHoop = hoop;

        _practiceKeeper = GetComponent<QuidditchKeeperControls>();
        foreach (var ball in bludgers)
            if (ball != null) { _practiceBludger = ball; break; }
        if (_practicePartner != null) _practicePartner.gameObject.SetActive(false);
        if (_practiceOpponent != null) _practiceOpponent.gameObject.SetActive(false);
        if (scoreBoard != null)
        {
            scoreBoard.SetCaption("ТРЕНИРОВКА · " + RoleName(role));
            scoreBoard.SetTime("--:--");
        }
        SetPhase(Phase.WaitingForPlayer);
    }

    static QTeam OtherTeam(QTeam team) => team == QTeam.Red ? QTeam.Green : QTeam.Red;

    Vector3 Forward()
    {
        Vector3 flat = Vector3.ProjectOnPlane(_head.forward, Vector3.up);
        return flat.sqrMagnitude > 0.01f ? flat.normalized : AttackDirection(_human.Team);
    }

    Vector3 ReachableBall => _head.position - Vector3.up * 0.32f + Forward() * 0.53f;
    Vector3 DefensePoint => _practiceHoop.transform.position + AttackDirection(_human.Team) * 5f;

    void UpdatePractice()
    {
        if (_head == null || _human == null) return;
        bool paused = Time.timeScale <= 0f || VRSetupMenu.IsOpen;
        bool mounted = _broom != null && _broom.IsMounted;
        if (!paused && mounted && !PracticeComplete && !_human.IsStunned) AdvanceDrill();
        ShowDrill(mounted, paused);
    }

    void AdvanceDrill()
    {
        switch (_drill)
        {
            case Drill.Mount:
                if (_human.Role == QRole.Keeper)
                {
                    if (Vector3.Distance(_human.BodyPoint, DefensePoint) > 5f) return;
                }
                else if (_head.position.y < FieldCenter.y + 4f) return;
                SetPhase(Phase.Playing);
                switch (_human.Role)
                {
                    case QRole.Chaser:
                        PlaceBot(_practiceOpponent, _human.BodyPoint + Forward() * 6f, -Forward());
                        quaffle.Carry(_practiceOpponent);
                        _drill = Drill.Steal;
                        break;
                    case QRole.Keeper: _drill = Drill.Save; break;
                    case QRole.Beater: _drill = Drill.Bat; break;
                    case QRole.Seeker:
                        _drill = Drill.Snitch;
                        Snitch.Release();
                        break;
                }
                break;
            case Drill.Steal:
                if (quaffle.IsHeld)
                {
                    PreparePass();
                    _drill = Drill.Pass;
                }
                else if (quaffle.Holder != _practiceOpponent && Time.time - quaffle.ThrowTime > 3f)
                    quaffle.Carry(_practiceOpponent);
                break;
            case Drill.Pass:
            case Drill.Outlet:
                if (_practicePassTarget != null &&
                    Vector3.Distance(quaffle.transform.position, _practicePassTarget.BodyPoint) < 1.15f)
                {
                    var receiver = _practicePassTarget;
                    _practicePassTarget = null;
                    quaffle.Carry(receiver);
                    if (_drill == Drill.Outlet) FinishPractice();
                    else
                    {
                        quaffle.Throw(receiver.BodyPoint, (_human.BodyPoint - receiver.BodyPoint).normalized * 9f, receiver, _human);
                        receiver.gameObject.SetActive(false);
                        _drill = Drill.Shot;
                        _nextAttempt = Time.time + 3f;
                    }
                }
                else if (!quaffle.IsHeld && Time.time >= _nextAttempt && Time.time - quaffle.ThrowTime > 2.5f)
                {
                    _practicePassTarget = null;
                    quaffle.Throw(ReachableBall, Vector3.zero, null, _human);
                    _nextAttempt = Time.time + 2.5f;
                }
                break;
            case Drill.Shot:
                if (!quaffle.IsHeld && Time.time >= _nextAttempt && Time.time - quaffle.ThrowTime > 3f)
                {
                    quaffle.Throw(ReachableBall, Vector3.zero, null, _human);
                    _nextAttempt = Time.time + 3f;
                }
                break;
            case Drill.Save:
                if (quaffle.IsHeld || _practiceKeeper.Deflections > 0)
                {
                    BeginKeeperRestart();
                    _drill = Drill.Restart;
                }
                else if (Time.time >= _nextAttempt && Vector3.Distance(_human.BodyPoint, DefensePoint) < 7f)
                {
                    Vector3 from = DefensePoint + AttackDirection(_human.Team) * 7f;
                    const float travel = 1.15f;
                    Vector3 velocity = (ReachableBall - from) / travel - Physics.gravity * quaffle.GravityScale * (travel * 0.5f);
                    quaffle.Throw(from, velocity, null, null);
                    _nextAttempt = Time.time + 4f;
                }
                break;
            case Drill.Restart:
                UpdateKeeperRestart();
                if (quaffle.IsHeld && !_keeperRestartPending)
                {
                    PreparePass();
                    _drill = Drill.Outlet;
                }
                break;
            case Drill.Bat:
                if (BeaterBat.Strikes > 0) FinishPractice();
                else if (BeaterBat.IsHeld && Time.time >= _nextAttempt)
                {
                    // Show an approaching ball at hand height, with a pause between attempts.
                    Vector3 from = ReachableBall + Forward() * 8f;
                    _practiceBludger.Release(from, -Forward() * 8f);
                    _nextAttempt = Time.time + 4f;
                }
                break;
        }
    }

    void PreparePass()
    {
        if (_practiceOpponent != null) _practiceOpponent.gameObject.SetActive(false);
        Vector3 direction = Forward();
        PlaceBot(_practicePartner, _human.BodyPoint + direction * 7f + Vector3.Cross(Vector3.up, direction) * 2f, -direction);
        _nextAttempt = Time.time + 2.5f;
    }

    static void PlaceBot(QuidditchPlayer player, Vector3 bodyPoint, Vector3 facing)
    {
        player.transform.SetPositionAndRotation(bodyPoint - Vector3.up * 0.55f, Quaternion.LookRotation(facing));
        player.gameObject.SetActive(true);
    }

    void CheckPracticeQuaffle()
    {
        Vector3 from = quaffle.PreviousPosition;
        Vector3 to = quaffle.transform.position;
        quaffle.CommitPosition();
        if (_drill != Drill.Shot || !QuidditchGoalRules.Crossed(_practiceHoop, from, to, quaffle.BallRadius)) return;
        if (quaffle.IsHeld)
        {
            quaffle.Park(BallSpot(0f));
            Say("Хаверсак: пронос в руке не считается. В матче соперник получит штрафной", 4f);
            _nextAttempt = Time.time + 2f;
        }
        else if (quaffle.State == Quaffle.QuaffleState.Free && quaffle.ThrownBy == _human)
            FinishPractice();
    }

    void FinishPractice()
    {
        _drill = Drill.Complete;
        ClearPenalty();
        SetPhase(Phase.Finished);
        BeaterBat.ResetToHolster();
        Snitch.Park();
        quaffle.Park(BallSpot(0f));
        foreach (var b in bludgers) if (b != null) b.Park(BallSpot(0.9f));
        _sfx.PlayOneShot(Whistle(), 0.6f);
    }

    void ShowDrill(bool mounted, bool paused)
    {
        string body;
        Vector3? target = null;
        switch (_drill)
        {
            case Drill.Complete:
                body = "Урок пройден! " + (_lessonNumber == 7 ? "Курок / Enter — выбрать режим и роль для матча" : GameFlow.NextHint);
                break;
            case Drill.Mount:
                if (!mounted) { body = VRPreferences.MountHint; target = _broom.transform.position; }
                else if (_human.Role == QRole.Keeper) { body = "Подлети к отметке перед своими кольцами"; target = DefensePoint; }
                else body = "Поднимись над полем, чтобы начать упражнение";
                break;
            case Drill.Steal:
                body = "Подлети к сопернику и перехвати квоффл хватом вблизи";
                target = quaffle.transform.position;
                break;
            case Drill.Pass:
            case Drill.Outlet:
                body = quaffle.IsHeld ? "Посмотри на своего охотника и нажми стик ведущей руки (F)" :
                    _practicePassTarget != null ? "Мяч летит к партнёру" : "Подбери квоффл и повтори пас";
                target = quaffle.IsHeld ? _practicePartner.BodyPoint : quaffle.transform.position;
                break;
            case Drill.Shot:
                body = Time.unscaledTime < _messageUntil ? _message :
                    quaffle.IsHeld ? "Прицелься в отмеченное кольцо. Взмахни и отпусти хват. Гол — 10 очков" : "Возьми квоффл для броска в кольцо";
                target = quaffle.IsHeld ? _practiceHoop.transform.position : quaffle.transform.position;
                break;
            case Drill.Save:
                body = "Поймай летящий квоффл хватом или отбей взмахом свободной руки";
                target = Vector3.Distance(_human.BodyPoint, DefensePoint) > 7f ? DefensePoint :
                    quaffle.State == Quaffle.QuaffleState.Free ? quaffle.transform.position : DefensePoint;
                break;
            case Drill.Restart:
                body = "Теперь ввод после гола. У своих колец поймай квоффл от судьи";
                target = _keeperRestartDelivered ? quaffle.transform.position : KeeperRestartSpot;
                break;
            case Drill.Bat:
                BeaterHint(out body, out target, out _);
                break;
            default:
                SeekerHint(out body, out target, out _);
                body += "\nПоимка даёт 150 очков и завершает матч";
                break;
        }
        if (!mounted && _drill != Drill.Mount && !PracticeComplete)
        {
            body = VRPreferences.MountHint;
            target = _broom.transform.position;
        }
        _hint.Show($"УРОК {_lessonNumber}/7 · {RoleName(_human.Role)}", body, !paused);
        _guide.SetTarget(paused ? null : target, "", 0.75f);
    }
}
