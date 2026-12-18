using System;
using System.Net;
using System.Net.Sockets;
using System.Net.NetworkInformation;
using UnityEngine.InputSystem;
using FutuRIFT;
using UnityEngine;
using UnityEngine.SceneManagement;

public sealed class FuturiftBroomBridge : MonoBehaviour
{
    const float SendInterval = 0.1f;

    [SerializeField] float previewPitch;
    [SerializeField] float previewRoll;
    [SerializeField] string status = "Preview only";
    readonly FutuRiftMotionCue _cue = new FutuRiftMotionCue();
    BroomController _broom;
    FutuRIFTController _controller;
    LocalSender _sender;
    float _nextSend, _nextCheck;
    int _port = 6065;
    bool _fault, _probeFailed;
    bool? _listener;
    int _sent;
    public bool OutputEnabled => _controller != null;
    public string MenuLabel { get; private set; } = "FutuRift v2";
    public string Indicator { get; private set; } = "FutuRift  /  выкл.";
    public string Telemetry { get; private set; } = "";


    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Create()
    {
        if (FindAnyObjectByType<FuturiftBroomBridge>() != null) return;
        var go = new GameObject("FutuRift v2");
        DontDestroyOnLoad(go);
        go.AddComponent<FuturiftBroomBridge>();
    }

    void OnEnable()
    {
        SceneManager.sceneLoaded += OnSceneLoaded;
        SceneManager.activeSceneChanged += OnSceneChanged;
        _broom = FindAnyObjectByType<BroomController>();
        var args = Environment.GetCommandLineArgs();
        int i = Array.IndexOf(args, "-futurift-port");
        if (i >= 0 && (i + 1 >= args.Length || !int.TryParse(args[i + 1], out _port) || _port < 1 || _port > 65535))
        {
            _port = 0;
            Debug.LogWarning("[FutuRift] Invalid UDP port, disabled");
        }
        RefreshLabels();
        if (Array.IndexOf(args, "-futurift") >= 0) ToggleOutput();
    }

    public void ToggleOutput()
    {
        if (OutputEnabled) { StopOutput(); return; }
        if (Application.platform != RuntimePlatform.WindowsPlayer || _port == 0) return;
        StartOutput();
    }

    void StartOutput()
    {
        _fault = false;
        _sent = 0;
        _listener = null;
        _cue.Reset();
        try
        {
            _sender = new LocalSender(_port);
            _controller = new FutuRIFTController(_sender);
            status = $"UDP output 127.0.0.1:{_port} (no device feedback)";
            Debug.Log("[FutuRift] " + status);
            SendNeutral();
            RefreshLabels();
            CheckReceiver();
        }
        catch (SocketException e) { DisableOutput(e); }
    }

    void StopOutput()
    {
        SendNeutral();
        _sender?.Dispose();
        _sender = null;
        _controller = null;
        if (!_fault) status = "Output off";
        RefreshLabels();
    }

    // Checking a local listening port is diagnostic only. It cannot verify the COM link.
    void CheckReceiver()
    {
        _nextCheck = Time.unscaledTime + 2f;
        if (!OutputEnabled || _probeFailed) return;
        try
        {
            bool found = Array.Exists(IPGlobalProperties.GetIPGlobalProperties().GetActiveUdpListeners(),
                ep => ep.Port == _port && (ep.Address.Equals(IPAddress.Any) || ep.Address.Equals(IPAddress.Loopback)));
            if (found != _listener)
                Debug.Log($"[FutuRift] Local UDP receiver on {_port}: {found}");
            _listener = found;
        }
        catch (Exception e)
        {
            _listener = null;
            _probeFailed = true;
            Debug.LogWarning("[FutuRift] Cannot query local UDP listeners: " + e.Message);
        }
        RefreshLabels();
    }

    void RefreshLabels()
    {
        if (!OutputEnabled)
        {
            string reason = _port == 0 ? "Ошибка порта" : _fault ? "Ошибка UDP" : "ВЫКЛ.";
            Indicator = "FutuRift  /  " + reason;
            MenuLabel = Application.platform != RuntimePlatform.WindowsPlayer
                ? "FutuRift v2  /  предпросмотр в редакторе"
                : Indicator + "\n" + (_port == 0 ? "Проверь -futurift-port" : $"Включить UDP на 127.0.0.1:{_port}");
            Telemetry = "";
            return;
        }
        Indicator = $"UDP {_port}  /  " + (_listener == false ? "нет приёмника" : "отправка");
        MenuLabel = $"FutuRift v2  /  UDP {_port} ВКЛ.\n" +
            (_listener == false ? "Нет приёмника. Запусти Controller" :
             _listener == true ? "Есть приёмник. Проверь COM в Controller" : "Проверь приём в Controller");
    }

    void OnSceneLoaded(Scene scene, LoadSceneMode mode) => _broom = FindAnyObjectByType<BroomController>();

    void OnSceneChanged(Scene previous, Scene next) => SendNeutral();

    void LateUpdate()
    {
        if (OutputEnabled && Keyboard.current != null && Keyboard.current.f8Key.wasPressedThisFrame)
        {
            StopOutput();
            Debug.Log("[FutuRift] Output stopped with F8");
            return;
        }
        if (OutputEnabled && Time.unscaledTime >= _nextCheck) CheckReceiver();
        bool flying = Application.isFocused && Time.timeScale > 0f && !VRSetupMenu.IsOpen &&
            _broom != null && _broom.isActiveAndEnabled && _broom.State == BroomController.FlightState.Flying;
        _cue.Step(flying, _broom != null ? _broom.CurrentSpeed : 0f,
            _broom != null ? _broom.PitchAngle : 0f, _broom != null ? _broom.YawRateNow : 0f,
            Time.unscaledDeltaTime);
        previewPitch = _cue.Pitch;
        previewRoll = _cue.Roll;

        if (_controller == null || Time.unscaledTime < _nextSend) return;
        _nextSend = Time.unscaledTime + SendInterval;
        SendPose(previewPitch, previewRoll);
        if (OutputEnabled)
        {
            Telemetry = !Application.isFocused ? "Окно без фокуса" : !flying ? "Нейтраль" :
                $"Наклон {previewPitch:F1}°   Крен {previewRoll:F1}°";
            if (_sent % 100 == 0) Debug.Log($"[FutuRift] sent={_sent} focused={Application.isFocused} flying={flying} pitch={previewPitch:F2} roll={previewRoll:F2}");
        }
    }

    void OnApplicationFocus(bool focused) { if (!focused) SendNeutral(); }
    void OnApplicationPause(bool paused) { if (paused) SendNeutral(); }
    void OnApplicationQuit() => SendNeutral();

    void OnDisable()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.activeSceneChanged -= OnSceneChanged;
        StopOutput();
    }

    void SendNeutral()
    {
        _cue.Reset();
        previewPitch = previewRoll = 0f;
        SendPose(0f, 0f);
    }

    void SendPose(float pitch, float roll)
    {
        if (_controller == null) return;
        try
        {
            _controller.Pitch = pitch;
            _controller.Roll = roll;
            _controller.SendCurrentPose();
            _sent++;
        }
        catch (SocketException e) { DisableOutput(e); }
    }

    void DisableOutput(SocketException error)
    {
        _controller = null;
        _sender?.Dispose();
        _sender = null;
        _fault = true;
        RefreshLabels();
        status = "UDP output disabled after socket error";
        Debug.LogWarning("[FutuRift] " + status + ": " + error.Message);
    }

    sealed class LocalSender : ISender, IDisposable
    {
        readonly UdpClient _udp = new UdpClient(AddressFamily.InterNetwork);
        readonly IPEndPoint _destination;
        public LocalSender(int port) => _destination = new IPEndPoint(IPAddress.Loopback, port);
        public void Send(byte[] data) => _udp.Send(data, data.Length, _destination);
        public void Dispose() => _udp.Dispose();
    }
}
