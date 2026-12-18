using System;
using System.Text;
using System.Net.WebSockets;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

// Local bHaptics Player v2, per-frame feedback on VestFront (201).
// Only this game's wind key is stopped. No global stop, Bluetooth or FutuRift control.
public sealed class VestWind : MonoBehaviour
{
    const string Player = "ws://127.0.0.1:15881/v2/feedbacks?app_id=edu.broom.flight&app_name=BroomFlightVR";
    const string WindKey = "BroomFlightVR_Wind";
    const float Interval = 0.09f;
    const int PulseMs = 140;
    public static VestWind Instance { get; private set; }
    public string Indicator { get; private set; } = "Жилет · поиск Player";
    public bool VestPresent => _link != null && _link.State == LinkState.Vest;
    public int Strength { get; private set; } = 1;
    public bool Testing => _testUntil > Time.unscaledTime;
    public bool ApplyingWind { get; private set; }
    BroomController _broom;
    StartupMenu _menu;
    InputAction _strength;
    Link _link;
    bool _paused;
    float _next, _testUntil, _phase, _nextTest;
    string _lastState;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void Clear() => Instance = null;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Create()
    {
        if (Instance != null) return;
        var go = new GameObject("bHaptics • Flight wind");
        DontDestroyOnLoad(go);
        go.AddComponent<VestWind>();
    }

    void OnEnable()
    {
        Instance = this;
        SceneManager.sceneLoaded += OnLoad;
        SceneManager.activeSceneChanged += OnChange;
        VRPreferences.Changed += Bind;
        Bind();
        OnLoad(SceneManager.GetActiveScene(), LoadSceneMode.Single);
        if (Application.platform == RuntimePlatform.WindowsPlayer) Connect(Player);
    }

    void Connect(string endpoint)
    {
        _link?.Dispose();
        _link = new Link(new Uri(endpoint));
    }

    void Bind()
    {
        _strength?.Dispose();
        _strength = VRPreferences.HandAction("Vest wind", InputActionType.Button, false, "primary2DAxisClick");
        _strength.AddBinding("<Keyboard>/f6");
        _strength.Enable();
    }

    void OnLoad(Scene scene, LoadSceneMode mode)
    {
        _broom = FindAnyObjectByType<BroomController>();
        _menu = null;
    }

    void OnChange(Scene previous, Scene next) => StopWind();

    void OnDisable()
    {
        SceneManager.sceneLoaded -= OnLoad;
        SceneManager.activeSceneChanged -= OnChange;
        VRPreferences.Changed -= Bind;
        _strength?.Dispose();
        _strength = null;
        StopWind();
        _link?.Dispose();
        _link = null;
        if (Instance == this) Instance = null;
    }

    void OnApplicationPause(bool paused) { _paused = paused; if (paused) StopWind(); }
    void OnApplicationFocus(bool focused) { if (!focused) StopWind(); }
    void OnApplicationQuit() => StopWind();

    void Update()
    {
        if (_strength.WasPressedThisFrame())
        {
            Strength = (Strength + 1) % 3;
            if (Strength == 0) StopWind();
        }
        if (Keyboard.current != null && Keyboard.current.f7Key.wasPressedThisFrame &&
            Time.unscaledTime >= _nextTest && Strength > 0 && VestPresent)
        {
            _menu = FindAnyObjectByType<StartupMenu>();
            if (_menu != null)
            {
                _testUntil = Time.unscaledTime + 0.65f;
                _nextTest = Time.unscaledTime + 1.5f;
                _next = 0;
            }
        }
    }

    void LateUpdate()
    {
        UpdateOutput(Application.isFocused && !_paused, Time.unscaledTime);
        var state = _link == null ? LinkState.Editor : _link.State;
        if (_lastState != state.ToString())
        {
            _lastState = state.ToString();
            Debug.Log("[Vest] " + _lastState + (_link?.Error ?? ""));
        }
        if (Strength == 0) Indicator = "Жилет · выкл.   F6";
        else if (state == LinkState.Vest)
            Indicator = (Testing ? "Жилет · тест" : ApplyingWind ? "Жилет · ветер" : "Жилет · готов") +
                (Strength == 1 ? "  /  мягко" : "  /  сильнее");
        else if (state == LinkState.NoVest) Indicator = "Player · жилет не найден";
        else if (state == LinkState.Unknown) Indicator = "Player · нет статуса жилета";
        else if (state == LinkState.Editor) Indicator = "Жилет · редактор";
        else Indicator = "Жилет · нет связи с Player";
    }

    void UpdateOutput(bool focused, float now)
    {
        bool test = now < _testUntil && _menu != null && _menu.isActiveAndEnabled;
        var match = QuidditchMatch.Instance;
        bool flying = Time.timeScale > 0 && !VRSetupMenu.IsOpen && _broom != null &&
            _broom.isActiveAndEnabled && _broom.State == BroomController.FlightState.Flying &&
            (match == null || (!match.IsFinished && (match.IsPractice ? !match.PracticeComplete : match.Mode.HasValue)));
        float speed = test ? 9f : flying ? _broom.Velocity.magnitude : 0f;
        if (!focused || !VestPresent || Strength == 0 || !float.IsFinite(speed) || speed <= 0.65f)
        {
            StopWind();
            return;
        }
        if (now < _next) return;
        _next = now + Interval;
        float ratio = Mathf.InverseLerp(0.65f, 16f, speed);
        _phase += 0.48f + ratio * 0.46f;
        float turn = test ? 0f : _broom.YawRateNow;
        _link.Post(Frame(ratio, float.IsFinite(turn) ? turn : 0f, _phase, Strength == 2));
        ApplyingWind = true;
    }

    void StopWind()
    {
        _testUntil = 0;
        _phase = _next = 0f;
        if (ApplyingWind) _link?.Post(StopPacket);
        ApplyingWind = false;
    }

    const string StopPacket = "{\"Register\":[],\"Submit\":[{\"Type\":\"turnOff\",\"Key\":\"" + WindKey + "\"}]}";

    // A soft wave down the chest. Paired rows keep a similar pattern on lower-density vests.
    static string Frame(float speed, float yaw, float phase, bool strong)
    {
        float peak = Mathf.Lerp(6f, strong ? 45f : 28f, Mathf.Clamp01(speed));
        float bias = Mathf.Clamp(yaw / 100f, -1f, 1f) * 0.17f;
        var json = new StringBuilder(620);
        json.Append("{\"Register\":[],\"Submit\":[{\"Type\":\"frame\",\"Key\":\"").Append(WindKey)
            .Append("\",\"Frame\":{\"Position\":201,\"DurationMillis\":").Append(PulseMs)
            .Append(",\"Texture\":0,\"PathPoints\":[],\"DotPoints\":[");
        for (int i = 0; i < 16; i++)
        {
            int row = i / 4, col = i % 4;
            float wave = 0.78f + 0.22f * Mathf.Sin(phase - 1.12f * row + 0.65f * col);
            float weight = (1f - 0.13f * row) * (col == 0 || col == 3 ? 0.83f : 1f);
            int level = Mathf.Clamp(Mathf.RoundToInt(peak * wave * weight * (1f + (col < 2 ? -bias : bias))), 0, strong ? 45 : 28);
            if (i > 0) json.Append(',');
            json.Append("{\"Index\":").Append(i).Append(",\"Intensity\":").Append(level).Append('}');
        }
        return json.Append("]}}]}").ToString();
    }

    enum LinkState { Offline, Unknown, NoVest, Vest, Editor }
    [Serializable] sealed class Reply
    {
        public string[] ConnectedPositions = null;
        public string[] connectedPositions = null;
    }

    // One writer, one reader. A short-lived latest frame replaces any pending frame.
    sealed class Link : IDisposable
    {
        readonly CancellationTokenSource _quit = new CancellationTokenSource();
        readonly Uri _endpoint;
        readonly Task _worker;
        volatile bool _stopping;
        public volatile LinkState State;
        public volatile string Error;
        string _pending;
        long _posted;

        public Link(Uri endpoint)
        {
            _endpoint = endpoint;
            _worker = Task.Run(Run);
        }

        public void Post(string json)
        {
            Interlocked.Exchange(ref _posted, Environment.TickCount);
            Interlocked.Exchange(ref _pending, json);
        }

        public void Dispose()
        {
            _stopping = true;
            if (State == LinkState.Offline) _quit.Cancel();
            // The receive task must remain live while CloseOutput sends the close frame.
            if (!_worker.Wait(150)) _quit.Cancel();
        }

        async Task Run()
        {
            var quit = _quit.Token;
            while (!_stopping && !quit.IsCancellationRequested)
            {
                try
                {
                    using var socket = new ClientWebSocket();
                    socket.Options.Proxy = null;
                    using var session = CancellationTokenSource.CreateLinkedTokenSource(quit);
                    session.CancelAfter(2200);
                    await socket.ConnectAsync(_endpoint, session.Token).ConfigureAwait(false);
                    session.CancelAfter(Timeout.Infinite);
                    Interlocked.Exchange(ref _pending, null);
                    Error = null;
                    State = LinkState.Unknown;
                    var read = Read(socket, session.Token);
                    try
                    {
                        while (!_stopping && !read.IsCompleted && socket.State == WebSocketState.Open)
                        {
                            var packet = Interlocked.Exchange(ref _pending, null);
                            if (packet != null && (packet == StopPacket || (State == LinkState.Vest &&
                                unchecked(Environment.TickCount - (int)Interlocked.Read(ref _posted)) <= 150)))
                            {
                                var bytes = new ArraySegment<byte>(Encoding.UTF8.GetBytes(packet));
                                session.CancelAfter(500);
                                await socket.SendAsync(bytes, WebSocketMessageType.Text, true, session.Token).ConfigureAwait(false);
                                session.CancelAfter(Timeout.Infinite);
                            }
                            await Task.Delay(15, session.Token).ConfigureAwait(false);
                        }
                    }
                    finally
                    {
                        try
                        {
                            session.CancelAfter(110);
                            if (socket.State == WebSocketState.Open || socket.State == WebSocketState.CloseReceived)
                            {
                                if (socket.State == WebSocketState.Open && State == LinkState.Vest)
                                {
                                    var stop = new ArraySegment<byte>(Encoding.UTF8.GetBytes(StopPacket));
                                    await socket.SendAsync(stop, WebSocketMessageType.Text, true, session.Token).ConfigureAwait(false);
                                }
                                await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "", session.Token).ConfigureAwait(false);
                            }
                            await read.ConfigureAwait(false);
                        }
                        finally { session.Cancel(); }
                    }
                }
                catch (Exception e) { Error = " · " + e.GetType().Name + " " + e.Message; }
                finally { State = LinkState.Offline; }
                if (_stopping) break;
                try { await Task.Delay(2500, quit).ConfigureAwait(false); }
                catch (OperationCanceledException) { break; }
            }

        }

        async Task Read(ClientWebSocket socket, CancellationToken token)
        {
            var buffer = new byte[65536];
            while (socket.State == WebSocketState.Open)
            {
                int used = 0;
                WebSocketReceiveResult result;
                do
                {
                    if (used == buffer.Length) return;
                    result = await socket.ReceiveAsync(new ArraySegment<byte>(buffer, used, buffer.Length - used), token).ConfigureAwait(false);
                    if (result.MessageType == WebSocketMessageType.Close) return;
                    used += result.Count;
                } while (!result.EndOfMessage);
                if (result.MessageType != WebSocketMessageType.Text || used == 0) continue;
                var reply = JsonUtility.FromJson<Reply>(Encoding.UTF8.GetString(buffer, 0, used));
                var devices = reply?.ConnectedPositions ?? reply?.connectedPositions;
                if (devices == null) continue;
                State = Array.Exists(devices, x => x == "Vest" || x == "VestFront" || x == "3" || x == "201")
                    ? LinkState.Vest : LinkState.NoVest;
            }
        }
    }
}
