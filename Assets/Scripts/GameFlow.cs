using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.InputSystem;

public class GameFlow : MonoBehaviour
{
    const string ProgressKey = "Broom_TrainingCompletedV1";
    const string Arena = "Level5";
    static readonly string[] Names = { "Первый полёт", "Манёвры", "Уворот", "Охотник", "Вратарь", "Загонщик", "Ловец" };
    static readonly string[] Scenes = { "SampleScene", "Level2", "Level4", Arena, Arena, Arena, Arena };
    static int _pendingLesson = -1;
    static bool _startupShown;
    public static bool QuickMatchPending { get; private set; }
    public static int ArenaLesson => _pendingLesson;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetSession()
    {
        _pendingLesson = -1;
        _startupShown = false;
        QuickMatchPending = false;
    }

    HatMenu _hat;
    LevelManager _levels;
    DodgeLevel _dodge;
    QuidditchMatch _match;
    VRSetupMenu _setup;
    InputAction _continue;
    int _lesson = -1;
    bool _loading, _hatWasOpen, _choosing, _confirmReady, _recorded;

    public bool BlocksTakeoff => Complete || (_dodge != null && _dodge.BlocksTakeoff) ||
        (_match != null && !_match.IsPractice && (!_match.Mode.HasValue || _match.IsFinished));

    bool Complete => _lesson >= 0 && (_lesson < 2
        ? _levels != null && _levels.Current != null && _levels.Current.IsFinished
        : _lesson == 2 ? _dodge != null && _dodge.TrainingComplete
        : _match != null && _match.PracticeComplete);

    void Start()
    {
        _hat = FindAnyObjectByType<HatMenu>();
        _levels = FindAnyObjectByType<LevelManager>();
        _dodge = FindAnyObjectByType<DodgeLevel>();
        _match = FindAnyObjectByType<QuidditchMatch>();
        string scene = SceneManager.GetActiveScene().name;
        _lesson = scene == Arena ? ArenaLesson : System.Array.IndexOf(Scenes, scene);
        if (_hat != null) { _hat.ItemSubmitted += OnMenu; RefreshMenu(); }
        VRPreferences.Changed += BindContinue;
        BindContinue();
        gameObject.AddComponent<ControlsGuide>();
        _setup = gameObject.AddComponent<VRSetupMenu>();
        if (scene == Scenes[0] && !_startupShown)
        {
            _startupShown = true;
            gameObject.AddComponent<StartupMenu>().Open(_hat, OnStartupSelected);
        }
        else if (!VRPreferences.SessionConfigured) _setup.Open();
    }

    void OnStartupSelected(StartupMenu.Choice choice)
    {
        if (choice == StartupMenu.Choice.Quick)
        {
            // Keep the saved handedness and steering. The hat still opens calibration.
            VRPreferences.SessionConfigured = true;
            QuickMatchPending = true;
            Load(Arena, -1);
        }
        else if (choice == StartupMenu.Choice.Custom) Load(Arena, -1);
        else if (!VRPreferences.SessionConfigured) _setup.Open();
    }

    public static bool ConsumeQuickMatch()
    {
        bool quick = QuickMatchPending;
        QuickMatchPending = false;
        return quick;
    }

    void BindContinue()
    {
        _continue?.Dispose();
        _continue = VRPreferences.ConfirmAction("Next training lesson");
        _confirmReady = false;
    }

    void OnDestroy()
    {
        if (_hat != null) _hat.ItemSubmitted -= OnMenu;
        VRPreferences.Changed -= BindContinue;
        _continue?.Dispose();
    }

    void Update()
    {
        bool open = _hat != null && _hat.IsOpen;
        if (open != _hatWasOpen)
        {
            _choosing = false;
            if (open) RefreshMenu();
            _hatWasOpen = open;
        }
        if (!Complete || open || Time.timeScale <= 0f || VRSetupMenu.IsOpen)
        {
            _confirmReady = false;
            return;
        }
        if (!_recorded)
        {
            PlayerPrefs.SetInt(ProgressKey, PlayerPrefs.GetInt(ProgressKey) | (1 << _lesson));
            PlayerPrefs.Save();
            _recorded = true;
        }
        if (!_continue.IsPressed()) _confirmReady = true;
        if (_confirmReady && _continue.WasPressedThisFrame()) Next();
    }

    public static string NextHint => "Курок ведущей руки / Enter — дальше";

    void RefreshMenu()
    {
        if (_choosing)
        {
            int progress = PlayerPrefs.GetInt(ProgressKey);
            var labels = new string[Names.Length + 1];
            for (int i = 0; i < Names.Length; i++)
                labels[i] = $"{i + 1}. {Names[i]}" + ((progress & (1 << i)) != 0 ? " · пройден" : "");
            labels[Names.Length] = "Назад";
            _hat.ConfigureEntries(labels);
            return;
        }

        string next = Complete ? "Следующий урок" : "Сначала закончи урок";
        if (_lesson < 0 && _match != null)
            next = _match.IsLive && _match.Mode == MatchMode.Canonical ? "Завершить по соглашению" : "Выбрать режим";
        _hat.ConfigureEntries(new[] { "Продолжить", "Начать заново", next, "Выбрать урок", "Играть в квиддич", "Ведущая рука и полёт" });
    }

    void OnMenu(int index, string label)
    {
        if (_loading) return;
        if (_choosing)
        {
            if (index >= 0 && index < Names.Length) OpenLesson(index);
            else { _choosing = false; RefreshMenu(); }
            return;
        }
        switch (index)
        {
            case 0: _hat.Resume(); break;
            case 1:
                if (_lesson >= 0) OpenLesson(_lesson);
                else Load(SceneManager.GetActiveScene().name, -1);
                break;
            case 2:
                if (_lesson >= 0) { if (Complete) Next(); }
                else if (_match != null)
                {
                    if (_match.IsLive && _match.Mode == MatchMode.Canonical)
                    { _match.EndByAgreement(); _hat.Resume(); }
                    else Load(Arena, -1);
                }
                else OpenLesson(3);
                break;
            case 3: _choosing = true; RefreshMenu(); break;
            case 4: Load(Arena, -1); break;
            case 5: _setup.Open(); break;
        }
    }

    void Next()
    {
        if (_lesson + 1 < Names.Length) OpenLesson(_lesson + 1);
        else Load(Arena, -1);
    }

    void OpenLesson(int index) => Load(Scenes[index], index >= 3 ? index : -1);

    void Load(string scene, int lesson)
    {
        if (_loading || !Application.CanStreamedLevelBeLoaded(scene)) return;
        _loading = true;
        if (_hat != null) _hat.CloseImmediately();
        LoadScene(scene, lesson);
    }

    static void LoadScene(string scene, int lesson)
    {
        _pendingLesson = lesson;
        Time.timeScale = 1f;
        SceneManager.LoadScene(scene);
    }
}
