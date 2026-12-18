using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using Unity.XR.CoreUtils;

/// <summary>
/// Матч по квиддичу (финальный уровень, этап 3 — ядро).
///   Перед матчем — сесть на метлу и подняться в воздух. Свисток, отсчёт, судья выпускает мячи из сундука в центре.
///   Гол — квоффл, БРОШЕННЫЙ сквозь кольцо соперника: +10. Пронёс в руке — нарушение («хаверсак»), гол не засчитан.
///   Бладжеры гоняются за всеми: попадание оглушает, мяч выпадает из рук.
///   Квоффл упал на землю или улетел за трибуны — судья возвращает его в центр.
///   Режим выбирается до старта: канон без таймера, демо максимум 7 минут; снитч доступен с начала игры.
/// Кольца — FlightRing внутри «Set A» (кольца красных) и «Set B» (кольца зелёных).
/// </summary>
public partial class QuidditchMatch : MonoBehaviour
{
    enum Phase { SelectingMode, WaitingForPlayer, Countdown, Playing, AfterGoal, PenaltySetup, PenaltyShot, Finished }

    [Header("Правила")]
    [Tooltip("Сколько бладжеров в игре (0–2)")]
    [SerializeField] private int bludgersInPlay = 2;
    [Tooltip("Сила ботов: 0 — новички, 1 — профи")]
    [Range(0f, 1f)] [SerializeField] private float botSkill = 0.6f;

    [Header("Игрок")]
    [SerializeField] private QTeam humanTeam = QTeam.Red;
    [SerializeField] private QRole humanRole = QRole.Chaser;

    [Header("Ссылки (находятся сами)")]
    [SerializeField] private Quaffle quaffle;
    [SerializeField] private Bludger[] bludgers;
    [SerializeField] private ScoreBoard scoreBoard;
    [SerializeField] private Transform setA;     // кольца красных (защищают красные)
    [SerializeField] private Transform setB;     // кольца зелёных

    public static QuidditchMatch Instance { get; private set; }
    public Quaffle Quaffle => quaffle;
    public GoldenSnitch Snitch { get; private set; }
    public IReadOnlyList<QuidditchPlayer> Players => _players;
    public Vector3 FieldCenter => transform.position;
    public int RedScore => _score[0];
    public int GreenScore => _score[1];
    public QuidditchPlayer Human => _human;
    public IReadOnlyList<Bludger> Bludgers => bludgers;
    public MatchMode? Mode => _rules?.Mode;
    public bool IsFinished => _phase == Phase.Finished;
    public float Elapsed => _clock;
    public event System.Action<MatchMode> ModeSelected;
    public QuidditchTeamCoordinator Tactics { get; private set; }
    public bool IsQuaffleInPlay => _phase == Phase.Playing && !_keeperRestartPending;
    public bool RecoverStalledQuaffle()
    {
        if (!IsQuaffleInPlay || Time.timeScale <= 0f || quaffle == null || quaffle.State != Quaffle.QuaffleState.Free) return false;
        ReturnDeadBall(null, "Квоффл застрял — судья возобновляет розыгрыш из центра");
        return true;
    }
    public bool IsLive => _phase == Phase.Playing || _phase == Phase.AfterGoal || IsPenalty;
    QuidditchChaserControls _chaserControls;

    /// <summary>Куда атакует команда: красные — к кольцам зелёных (Set B), зелёные — к кольцам красных.</summary>
    public Vector3 AttackDirection(QTeam team)
    {
        Vector3 d = HoopCenter(team == QTeam.Red ? QTeam.Green : QTeam.Red) - HoopCenter(team);
        d.y = 0f;
        return d.sqrMagnitude > 1f ? d.normalized : (team == QTeam.Red ? Vector3.right : Vector3.left);
    }

    /// <summary>Центр колец, которые защищает команда.</summary>
    public Vector3 HoopCenter(QTeam owner)
    {
        Vector3 sum = Vector3.zero;
        int n = 0;
        foreach (var h in _hoops) if (h.owner == owner && h.ring != null) { sum += h.ring.transform.position; n++; }
        return n > 0 ? sum / n : transform.position + (owner == QTeam.Red ? Vector3.left : Vector3.right) * 68f + Vector3.up * 13f;
    }

    public IEnumerable<FlightRing> HoopsOf(QTeam owner)
    {
        foreach (var h in _hoops) if (h.owner == owner && h.ring != null) yield return h.ring;
    }

    public IEnumerable<FlightRing> AllHoops
    {
        get { foreach (var h in _hoops) yield return h.ring; }
    }

    public QuidditchPlayer KeeperOf(QTeam team)
    {
        foreach (var p in _players) if (p != null && p.Team == team && p.Role == QRole.Keeper) return p;
        return null;
    }

    /// <summary>Короткое сообщение о действии бота («Зелёный охотник отбирает мяч»).</summary>
    public void Announce(QuidditchPlayer who, string action)
    {
        if (who == null || _human == null) return;
        // о далёких эпизодах не болтаем — только то, что рядом или касается мяча у тебя
        bool near = _head != null && Vector3.Distance(who.BodyPoint, _head.position) < 30f;
        if (!near && !action.Contains("тебя")) return;
        string team = who.Team == QTeam.Red ? "Красный" : "Зелёный";
        string role = who.Role == QRole.Keeper ? "вратарь" : who.Role == QRole.Chaser ? "охотник" : who.Role == QRole.Beater ? "загонщик" : "ловец";
        Say($"{team} {role} {action}", 1.8f);
    }

    readonly List<QuidditchPlayer> _players = new List<QuidditchPlayer>();
    readonly List<(FlightRing ring, QTeam owner)> _hoops = new List<(FlightRing, QTeam)>();
    readonly int[] _score = new int[2];

    Phase _phase = Phase.SelectingMode;
    MatchRules _rules;
    MatchModeMenu _modeMenu;
    string _finishReason = "Матч завершён";
    float _phaseTime;
    float _clock;
    float _messageUntil;
    string _message = "";
    QuidditchPlayer _human;
    BroomController _broom;
    Transform _head;
    HintPanel _hint;
    PersonaGuide _guide;
    BriefingCard _results;
    AudioSource _sfx;
    AudioSource _crowd;
    Vignette _vignette;
    float _flash;
    InputAction _restart;

    static AudioClip s_whistle, s_roar, s_murmur;

    // ───────────────────────── запуск ─────────────────────────

    void Awake()
    {
        Instance = this;
        VRPreferences.Changed += ConfigureRestart;
        ConfigureRestart();
    }

    void ConfigureRestart()
    {
        _restart?.Dispose();
        _restart = VRPreferences.HandAction("Match Restart", InputActionType.Button, true, "primaryButton");
        _restart.Enable();
    }

    void OnDestroy()
    {
        VRPreferences.Changed -= ConfigureRestart;
        if (Instance == this) Instance = null;
        _restart?.Dispose();
    }

    void Start()
    {
        _broom = FindAnyObjectByType<BroomController>();
        var origin = FindAnyObjectByType<XROrigin>();
        _head = origin != null && origin.Camera != null ? origin.Camera.transform : (Camera.main != null ? Camera.main.transform : null);
        if (quaffle == null) quaffle = FindAnyObjectByType<Quaffle>();
        if (bludgers == null || bludgers.Length == 0) bludgers = FindObjectsByType<Bludger>(FindObjectsSortMode.None);
        if (scoreBoard == null) scoreBoard = FindAnyObjectByType<ScoreBoard>();

        // Игрок-человек
        if (origin != null)
        {
            _human = origin.GetComponent<QuidditchPlayer>();
            if (_human == null) _human = origin.gameObject.AddComponent<QuidditchPlayer>();
            _human.SetupHuman(humanTeam, humanRole, _head, _broom);
        }
        _players.AddRange(FindObjectsByType<QuidditchPlayer>(FindObjectsSortMode.None));
        foreach (var p in _players)
        {
            if (p == null || p.IsHuman) continue;
            var bot = p.GetComponent<QuidditchBot>();
            if (bot == null) bot = p.gameObject.AddComponent<QuidditchBot>();
            bot.Skill = botSkill;
        }

        // Кольца
        CollectHoops(setA != null ? setA : FindDeep("Set A"), QTeam.Red);
        CollectHoops(setB != null ? setB : FindDeep("Set B"), QTeam.Green);

        InitializeRoles();
        Snitch = GoldenSnitch.Create(this);
        Tactics = gameObject.AddComponent<QuidditchTeamCoordinator>();
        Tactics.Initialize(this);
        _chaserControls = gameObject.AddComponent<QuidditchChaserControls>();
        _chaserControls.Initialize(this, _head);
        _hint = HintPanel.Create(transform, _head);
        _guide = PersonaGuide.Create(transform, _head);
        BuildAudioAndEffects();

        if (quaffle != null) quaffle.Park(BallSpot(0f));
        for (int i = 0; i < bludgers.Length; i++)
            if (bludgers[i] != null) bludgers[i].Park(BallSpot(i == 0 ? -0.45f : 0.45f));
        if (GameFlow.ArenaLesson >= 3)
        {
            BeginPractice(GameFlow.ArenaLesson);
            return;
        }
        if (GameFlow.ConsumeQuickMatch() && SelectHumanRole(QRole.Chaser))
        {
            _broom?.BringBroomWithinReach();
            SelectMode(MatchMode.Demo);
            return;
        }
        var menu = new GameObject("Match Mode Selection");
        menu.transform.SetParent(transform, false);
        _modeMenu = menu.AddComponent<MatchModeMenu>();
        _modeMenu.Initialize(this, _head);
        UpdateBoard();
    }

    public bool SelectMode(MatchMode mode)
    {
        if (_phase != Phase.SelectingMode || !System.Enum.IsDefined(typeof(MatchMode), mode)) return false;
        _rules = new MatchRules(mode);
        _clock = 0f;
        if (_modeMenu != null) Destroy(_modeMenu.gameObject);
        SetPhase(Phase.WaitingForPlayer);
        ModeSelected?.Invoke(mode);
        UpdateBoard();
        Debug.Log("[Match Modes] Selected " + mode);
        return true;
    }

    /// <summary>Выбор доступной роли до старта с обменом места с соответствующим ботом.</summary>
    public bool SelectHumanRole(QRole role)
    {
        if (_phase != Phase.SelectingMode || _human == null || !System.Enum.IsDefined(typeof(QRole), role)) return false;
        if (_human.Role == role) return true;
        var replacement = _players.Find(p => p != null && !p.IsHuman && p.Team == _human.Team && p.Role == role);
        if (replacement == null) return false;
        QRole old = _human.Role;
        Vector3 home = RoleHome(old, _human.Team);
        replacement.SetupBot(_human.Team, old, home);
        replacement.transform.position = home;
        ReplaceRoleModel(replacement, old);
        BeaterBat?.ResetToHolster();
        humanRole = role;
        _human.SetupHuman(_human.Team, role, _head, _broom);
        Tactics?.RefreshPlans();
        return true;
    }

    /// <summary>Бот должен физически дотянуться до настоящего снитча.</summary>
    public bool TryCatchSnitch(QuidditchPlayer catcher) => Snitch != null && Snitch.TryCatchBot(catcher);

    internal bool CompleteSnitchCatch(QuidditchPlayer catcher)
    {
        if (!IsLive || Time.timeScale <= 0f || catcher == null || !_players.Contains(catcher)
            || catcher.Role != QRole.Seeker || catcher.IsStunned || Snitch == null || Snitch.Catcher != catcher) return false;
        if (IsPractice)
        {
            if (catcher != _human) return false;
            FinishPractice();
            return true;
        }
        _score[(int)catcher.Team] += MatchRules.SnitchPoints;
        _finishReason = "Снитч пойман: +150 " + (catcher.Team == QTeam.Red ? "красным" : "зелёным");
        Finish();
        return true;
    }

    public bool EndByAgreement()
    {
        if (!IsLive || Mode != MatchMode.Canonical) return false;
        _finishReason = "Матч завершён по соглашению капитанов";
        Finish();
        return true;
    }

    void CollectHoops(Transform set, QTeam owner)
    {
        if (set == null) return;
        foreach (var ring in set.GetComponentsInChildren<FlightRing>(true)) _hoops.Add((ring, owner));
    }

    Transform FindDeep(string name)
    {
        foreach (var t in FindObjectsByType<Transform>(FindObjectsSortMode.None))
            if (t.name == name) return t;
        return null;
    }

    Vector3 BallSpot(float side) => transform.position + new Vector3(side, 1.05f, 0f);

    // ───────────────────────── игровой цикл ─────────────────────────

    void Update()
    {
        if (IsPractice) { UpdatePractice(); return; }
        float dt = Time.deltaTime;
        _phaseTime += dt;
        bool mounted = _broom != null && _broom.IsMounted;

        switch (_phase)
        {
            case Phase.WaitingForPlayer:
                if (mounted && _head != null && _head.position.y - transform.position.y > 3.5f
                    && (_human == null || _human.Role != QRole.Keeper || Vector3.Distance(_human.BodyPoint, KeeperRestartSpot) < 12f)) SetPhase(Phase.Countdown);
                break;

            case Phase.Countdown:
                if (_phaseTime >= 3f) StartPlay();
                break;

            case Phase.Playing:
            case Phase.AfterGoal:
            case Phase.PenaltySetup:
            case Phase.PenaltyShot:
                if (dt <= 0f) break;
                _clock += dt;
                if (_rules.TimeExpired(_clock))
                {
                    _clock = MatchRules.DemoDuration;
                    _finishReason = "Истекли 7 минут";
                    Finish();
                    break;
                }
                if (_phase == Phase.AfterGoal && _phaseTime > 2.5f) Restart();
                if (IsPenalty) UpdatePenalty();
                UpdateKeeperRestart();
                break;

            case Phase.Finished:
                if (_phaseTime > 2f && Time.timeScale > 0f && _restart.WasPressedThisFrame())
                    SceneManager.LoadScene(SceneManager.GetActiveScene().buildIndex);
                break;
        }

        UpdateBoard();
        UpdateHud(mounted);
        _flash = Mathf.MoveTowards(_flash, 0f, Time.unscaledDeltaTime * 1.5f);
        if (_vignette != null) _vignette.intensity.Override(0.55f * _flash);
        _crowd.volume = Mathf.MoveTowards(_crowd.volume, 0.35f, Time.unscaledDeltaTime * 0.3f);
    }

    void SetPhase(Phase p)
    {
        _phase = p;
        _phaseTime = 0f;
        if (p == Phase.Countdown) _sfx.PlayOneShot(Whistle(), 0.8f);
    }

    void StartPlay()
    {
        if (_rules == null || _phase != Phase.Countdown) return;
        SetPhase(Phase.Playing);
        _sfx.PlayOneShot(Whistle(), 1f);
        Roar(0.6f);
        TossQuaffle();
        Snitch?.Release();
        for (int i = 0; i < bludgers.Length; i++)
        {
            if (bludgers[i] == null) continue;
            if (i < bludgersInPlay)
                bludgers[i].Release(BallSpot(i == 0 ? -0.45f : 0.45f), new Vector3(i == 0 ? -4f : 4f, 18f, Random.Range(-3f, 3f)));
        }
        Say(_human != null && _human.Role == QRole.Seeker ? "Матч начался! Найди снитч по блеску и жужжанию" : "Матч начался! Лови квоффл", 3f);
    }

    QTeam? _concededBy;

    /// <summary>После гола мяч вводит вратарь пропустившей команды (если он бот), иначе — судья из центра.</summary>
    void Restart()
    {
        SetPhase(Phase.Playing);
        var keeper = _concededBy.HasValue ? KeeperOf(_concededBy.Value) : null;
        if (keeper != null && keeper.IsHuman && keeper.Role == QRole.Keeper && quaffle != null)
            BeginKeeperRestart();
        else if (keeper != null && !keeper.IsHuman && !keeper.IsStunned && quaffle != null)
        {
            quaffle.Throw(keeper.BodyPoint, Vector3.zero, null, null);
            quaffle.Carry(keeper);
        }
        else TossQuaffle();
        _concededBy = null;
    }

    void TossQuaffle()
    {
        if (quaffle == null) return;
        quaffle.Toss(BallSpot(0f) + Vector3.up * 0.3f, new Vector3(Random.Range(-1.5f, 1.5f), 17f, Random.Range(-1.5f, 1.5f)));
    }

    public void ResolveQuaffleFlight()
    {
        if (Time.timeScale > 0f && (_phase == Phase.Playing || _phase == Phase.PenaltyShot)) CheckQuaffle();
    }

    void LateUpdate()
    {
        if (Time.timeScale > 0f && (_phase == Phase.Playing || _phase == Phase.PenaltyShot)) CheckQuaffle();
        else if (quaffle != null) quaffle.CommitPosition();
    }

    /// <summary>Только свободный мяч приносит гол. Смена владения начинает новый отрезок пути.</summary>
    void CheckQuaffle()
    {
        if (Time.timeScale <= 0f || (_phase != Phase.Playing && _phase != Phase.PenaltyShot)
            || _keeperRestartPending || quaffle == null || quaffle.State == Quaffle.QuaffleState.Waiting) return;
        if (IsPractice) { CheckPracticeQuaffle(); return; }
        Vector3 from = quaffle.PreviousPosition, to = quaffle.transform.position;
        if (!QuidditchGoalRules.Finite(to)) { ReturnDeadBall(null, "Квоффл возвращён судьёй в центр"); return; }
        foreach (var hoop in _hoops)
        {
            if (!QuidditchGoalRules.Crossed(hoop.ring, from, to, quaffle.BallRadius)) continue;
            QTeam scorer = hoop.owner == QTeam.Red ? QTeam.Green : QTeam.Red;
            if (quaffle.IsInHand)
            {
                var holder = quaffle.Holder;
                if (holder != null && (holder.Role == QRole.Chaser || holder.Role == QRole.Keeper) && holder.Team != hoop.owner)
                {
                    AwardPenalty(holder.Team);
                    return;
                }
                continue; // Пронос в своих кольцах не является голом соперника.
            }
            if (quaffle.LastTeam.HasValue)
            {
                Goal(scorer, hoop.ring);
                return;
            }
        }
        quaffle.CommitPosition();
        Vector3 local = to - transform.position;
        bool outside = new Vector2(local.x / 135f, local.z / 85f).sqrMagnitude > 1f || local.y > 120f || local.y < -5f;
        if (outside || (!quaffle.IsInHand && quaffle.GroundTime > 2f))
        {
            if (IsPenalty) { EndPenaltyMiss(); return; }
            QTeam? receiver = outside && quaffle.LastTeam.HasValue
                ? (quaffle.LastTeam == QTeam.Red ? QTeam.Green : QTeam.Red) : (QTeam?)null;
            ReturnDeadBall(receiver, outside ? "Квоффл вне поля — ввод соперника" : "Квоффл на земле — судья вбрасывает из центра");
        }
    }

    void ReturnDeadBall(QTeam? receiver, string message)
    {
        quaffle.Park(BallSpot(0f));
        _concededBy = receiver;
        SetPhase(Phase.AfterGoal);
        Say(message, 3f);
    }

    void Goal(QTeam scorer, FlightRing ring)
    {
        if (_phase != Phase.Playing && _phase != Phase.PenaltyShot) return;
        bool ownGoal = quaffle.LastTeam.HasValue && quaffle.LastTeam.Value != scorer;
        ClearPenalty();
        _score[(int)scorer] += MatchRules.GoalPoints;
        if (scoreBoard != null) scoreBoard.Punch(scorer);
        Roar(1f);
        _sfx.PlayOneShot(Whistle(), 0.6f);
        bool ours = _human != null && scorer == _human.Team;
        Say(ownGoal ? $"АВТОГОЛ! +{MatchRules.GoalPoints} " + (scorer == QTeam.Red ? "красным" : "зелёным")
            : ours ? $"ГОЛ! +{MatchRules.GoalPoints} нашей команде" : $"Гол в наши кольца… +{MatchRules.GoalPoints} соперникам", 3f);
        if (ours && _broom != null) _broom.Pulse(0.6f, 0.4f);
        quaffle.Park(BallSpot(0f));
        _concededBy = scorer == QTeam.Red ? QTeam.Green : QTeam.Red;
        SetPhase(Phase.AfterGoal);
    }

    void Finish()
    {
        if (IsFinished) return;
        ClearPenalty();
        _keeperRestartPending = _keeperRestartDelivered = false;
        BeaterBat?.ResetToHolster();
        SetPhase(Phase.Finished);
        Snitch?.Park();
        _sfx.PlayOneShot(Whistle(), 1f);
        Roar(1f);
        if (quaffle != null) quaffle.Park(BallSpot(0f));
        foreach (var b in bludgers) if (b != null) b.Park(BallSpot(0f) + Vector3.right * 0.9f);

        string title = _score[0] == _score[1] ? "НИЧЬЯ" : (_score[0] > _score[1] ? "ПОБЕДА КРАСНЫХ" : "ПОБЕДА ЗЕЛЁНЫХ");
        _results = BriefingCard.Create(transform, _head, "МАТЧ ОКОНЧЕН", title, new[]
        {
            $"Счёт: красные {_score[0]} — зелёные {_score[1]}",
            Mode == MatchMode.Demo ? "Демо — максимум 7 минут" : "Канонический режим — без лимита времени",
            _finishReason,
            _score[0] == _score[1] ? "Команды набрали одинаковое количество очков" :
                _human != null && ((_human.Team == QTeam.Red && _score[0] > _score[1]) || (_human.Team == QTeam.Green && _score[1] > _score[0]))
                    ? "Твоя команда победила!" : "В следующий раз повезёт больше",
        }, VRPreferences.MainButtonLabel + " — ЕЩЁ МАТЧ");
    }

    /// <summary>Бладжер попал в игрока.</summary>
    public void OnPlayerHit(QuidditchPlayer player, Bludger bludger)
    {
        player.Hit(bludger.Velocity, 2.5f);
        if (player == _human)
        {
            _flash = 1f;
            if (quaffle != null && quaffle.IsHeld) quaffle.ForceDrop();
            Say("Бладжер! Мяч выбит из рук", 2f);
        }
    }

    // ───────────────────────── интерфейс ─────────────────────────

    void UpdateBoard()
    {
        if (scoreBoard == null) return;
        scoreBoard.SetScore(_score[0], _score[1]);
        float shown = _rules != null ? _rules.DisplayTime(_clock) : 0f;
        int seconds = Mode == MatchMode.Demo ? Mathf.CeilToInt(shown) : Mathf.FloorToInt(shown);
        scoreBoard.SetTime(_rules == null ? "--:--" : $"{seconds / 60:00}:{seconds % 60:00}");
        scoreBoard.SetCaption(_phase == Phase.SelectingMode ? "ВЫБЕРИ РЕЖИМ" :
                              _phase == Phase.WaitingForPlayer ? "ЖДЁМ ИГРОКОВ" :
                              _phase == Phase.Countdown ? $"НАЧАЛО ЧЕРЕЗ {Mathf.CeilToInt(3f - _phaseTime)}" :
                              _phase == Phase.Finished ? "МАТЧ ОКОНЧЕН" : IsPenalty ? "ШТРАФНОЙ" : Mode == MatchMode.Demo ? "ДЕМО" : "КАНОН · ВРЕМЯ ИГРЫ");
    }

    void UpdateHud(bool mounted)
    {
        bool paused = Time.timeScale < 0.5f;
        string title = $"КРАСНЫЕ {_score[0]} : {_score[1]} ЗЕЛЁНЫЕ";
        string body;
        Vector3? target = null;
        string label = "";
        float lift = 1f;

        if (Time.unscaledTime < _messageUntil) body = _message;
        else switch (_phase)
        {
            case Phase.WaitingForPlayer:
                body = mounted ? "Поднимись в воздух — матч начнётся" : VRPreferences.MountHint;
                if (mounted && _human != null && _human.Role == QRole.Keeper)
                { body = "Лети к своим кольцам — оттуда начнётся матч"; target = KeeperRestartSpot; label = "DEFEND"; }
                if (!mounted && _broom != null) { target = _broom.transform.position; label = "BROOM"; lift = 0.7f; }
                break;
            case Phase.PenaltySetup when _human != null && _human.Role == QRole.Keeper:
            case Phase.PenaltyShot when _human != null && _human.Role == QRole.Keeper:
                KeeperHint(out body, out target, out label);
                break;
            case Phase.PenaltySetup when _human != null && _human.Role == QRole.Beater:
            case Phase.PenaltyShot when _human != null && _human.Role == QRole.Beater:
                BeaterHint(out body, out target, out label);
                break;
            case Phase.PenaltySetup when _human != null && _human.Role == QRole.Seeker:
            case Phase.PenaltyShot when _human != null && _human.Role == QRole.Seeker:
            case Phase.AfterGoal when _human != null && _human.Role == QRole.Seeker:
                SeekerHint(out body, out target, out label);
                break;
            case Phase.PenaltySetup:
                bool yours = _penaltyTaker == _human;
                body = yours ? "Твой штрафной: подлети к отметке в центре поля" : "Штрафной соперника: освободи коридор к кольцам";
                if (yours) { target = PenaltyCenter; label = "PENALTY"; }
                break;
            case Phase.PenaltyShot:
                body = _penaltyTaker == _human ? "Штрафной: возьми квоффл и брось в кольцо. Пас запрещён" : "Штрафной: охотник против вратаря";
                if (_penaltyTaker == _human) { target = quaffle.IsHeld && _penaltyHoop != null ? _penaltyHoop.transform.position : quaffle.transform.position; label = quaffle.IsHeld ? "GOAL" : "QUAFFLE"; }
                break;
            case Phase.AfterGoal:
                body = "Свисток. Судья готовит ввод квоффла";
                break;
            case Phase.Countdown:
                body = $"Приготовься… {Mathf.CeilToInt(3f - _phaseTime)}";
                break;
            case Phase.Finished:
                body = "Матч окончен";
                break;
            default:
                if (_human != null && _human.Role == QRole.Keeper)
                {
                    KeeperHint(out body, out target, out label); break;
                }
                if (_human != null && _human.Role == QRole.Beater)
                {
                    BeaterHint(out body, out target, out label); break;
                }
                if (_human != null && _human.Role == QRole.Seeker)
                {
                    SeekerHint(out body, out target, out label);
                    break;
                }
                if (quaffle != null && quaffle.IsHeld)
                {
                    body = "Бросок — взмахни и отпусти хват. Пас — смотри на своего и нажми стик (F)";
                    var hoop = NearestOpponentHoop();
                    var teammate = _chaserControls != null ? _chaserControls.Target : null;
                    if (teammate != null) { target = teammate.BodyPoint; label = "PASS"; lift = 1f; }
                    else if (hoop != null) { target = hoop.transform.position; label = "GOAL"; lift = hoop.MarkerLift; }
                }
                else
                {
                    var holder = quaffle != null ? quaffle.Holder : null;
                    if (quaffle != null && quaffle.State == Quaffle.QuaffleState.Carried && holder != null)
                        body = _human != null && holder.Team == _human.Team
                            ? (quaffle.PassTarget == _human ? "Тебе пас — лови!" : "Мяч у своих — открывайся впереди для паса")
                            : "Мяч у соперника: подлети, дотянись до квоффла и нажми хват";
                    else
                        body = quaffle != null && quaffle.PassTarget == _human ? "Тебе пас — лови!" : "Лови квоффл хватом. Луч помогает только вблизи (до 3,5 м)";
                    if (quaffle != null && quaffle.State != Quaffle.QuaffleState.Waiting)
                    {
                        target = quaffle.transform.position; label = "QUAFFLE"; lift = 0.8f;
                    }
                }
                break;
        }

        _hint.Show(title, body, !paused && _phase != Phase.SelectingMode && _phase != Phase.Finished);
        _guide.SetTarget(paused || _phase == Phase.SelectingMode || _phase == Phase.Finished ? null : target, label, lift);
    }

    void SeekerHint(out string body, out Vector3? target, out string label)
    {
        target = null; label = "";
        body = "Ищи золотой блеск и слушай крылья. Подлети и поймай снитч хватом любой руки";
        if (Snitch == null || !Snitch.IsFlying || _head == null) return;
        Vector3 offset = Snitch.transform.position - _head.position;
        if (offset.magnitude < 40f && Vector3.Angle(_head.forward, offset) < 40f)
        {
            target = Snitch.transform.position; label = "SNITCH";
            body = offset.magnitude < 3f ? "Снитч рядом! Дотянись и нажми хват. Дальний луч не ловит" : "Вижу снитч! Догони; на плавном участке проще дотянуться рукой";
        }
        else if (offset.magnitude < 28f)
        {
            Vector3 local = _head.InverseTransformDirection(offset);
            body = "Крылья " + (local.z < 0f ? "сзади" : local.x < 0f ? "слева" : "справа")
                + (local.y > 3f ? ", выше" : local.y < -3f ? ", ниже" : "") + ". Оглянись и найди золотой блеск";
        }
    }

    FlightRing NearestOpponentHoop()
    {
        if (_human == null || _head == null) return null;
        FlightRing best = null;
        float bestD = float.MaxValue;
        foreach (var hoop in _hoops)
        {
            var ring = hoop.ring;
            if (ring == null || hoop.owner == _human.Team) continue;
            float d = Vector3.Distance(ring.transform.position, _head.position);
            if (d < bestD) { bestD = d; best = ring; }
        }
        return best;
    }

    void Say(string text, float seconds)
    {
        _message = text;
        _messageUntil = Time.unscaledTime + seconds;
    }

    // ───────────────────────── звук и эффекты ─────────────────────────

    void BuildAudioAndEffects()
    {
        _sfx = gameObject.AddComponent<AudioSource>();
        _sfx.spatialBlend = 0f;
        _crowd = gameObject.AddComponent<AudioSource>();
        _crowd.clip = Murmur();
        _crowd.loop = true;
        _crowd.volume = 0.35f;
        _crowd.spatialBlend = 0f;
        _crowd.Play();

        var profile = ScriptableObject.CreateInstance<VolumeProfile>();
        _vignette = profile.Add<Vignette>(true);
        _vignette.color.Override(new Color(0.9f, 0f, 0f));
        _vignette.intensity.Override(0f);
        var go = new GameObject("Match Effects Volume");
        go.transform.SetParent(transform, false);
        var v = go.AddComponent<Volume>();
        v.isGlobal = true;
        v.priority = 90;
        v.sharedProfile = profile;
    }

    void Roar(float strength)
    {
        _sfx.PlayOneShot(RoarClip(), strength);
        _crowd.volume = 0.6f;
    }

    static AudioClip Whistle()
    {
        if (s_whistle != null) return s_whistle;
        const int rate = 44100;
        int n = (int)(rate * 0.9f);
        var data = new float[n];
        float phase = 0f;
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)rate;
            float freq = 2900f + 160f * Mathf.Sin(2f * Mathf.PI * 32f * t);     // трель свистка
            phase += 2f * Mathf.PI * freq / rate;
            float env = Mathf.Min(1f, t / 0.02f) * Mathf.Min(1f, (0.9f - t) / 0.08f);
            data[i] = env * 0.35f * Mathf.Sin(phase);
        }
        s_whistle = AudioClip.Create("Whistle", n, 1, rate, false);
        s_whistle.SetData(data, 0);
        return s_whistle;
    }

    static AudioClip RoarClip()
    {
        if (s_roar != null) return s_roar;
        const int rate = 44100;
        int n = rate * 3;
        var data = new float[n];
        var rnd = new System.Random(8);
        float lp = 0f, lp2 = 0f;
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)rate;
            lp += ((float)(rnd.NextDouble() * 2 - 1) - lp) * 0.25f;
            lp2 += (lp - lp2) * 0.3f;
            float env = Mathf.Min(1f, t / 0.25f) * Mathf.Exp(-0.9f * Mathf.Max(0f, t - 0.6f));
            data[i] = env * lp2 * 2.2f * (0.8f + 0.2f * Mathf.Sin(t * 13f));
        }
        s_roar = AudioClip.Create("CrowdRoar", n, 1, rate, false);
        s_roar.SetData(data, 0);
        return s_roar;
    }

    static AudioClip Murmur()
    {
        if (s_murmur != null) return s_murmur;
        const int rate = 22050;
        int n = rate * 4;
        var data = new float[n];
        var rnd = new System.Random(4);
        float lp = 0f, lp2 = 0f;
        for (int i = 0; i < n; i++)
        {
            lp += ((float)(rnd.NextDouble() * 2 - 1) - lp) * 0.12f;
            lp2 += (lp - lp2) * 0.2f;
            float t = i / (float)rate;
            data[i] = lp2 * 1.4f * (0.85f + 0.15f * Mathf.Sin(2f * Mathf.PI * 0.5f * t));    // целое число периодов — петля без щелчка
        }
        s_murmur = AudioClip.Create("CrowdMurmur", n, 1, rate, false);
        s_murmur.SetData(data, 0);
        return s_murmur;
    }
}
