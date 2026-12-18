using System;
using UnityEngine;
using UnityEngine.InputSystem;

public enum DominantHand { Right, Left }
public enum FlightSteering { HoldCourse, FollowHead, Simple }

/// <summary>Настройки игрока. Поза калибруется заново в каждом запуске, рука и управление сохраняются.</summary>
public static class VRPreferences
{
    public const string HandKey = "Broom_DominantHand";
    public const string SteeringKey = "Broom_FlightSteeringV2";
    public static DominantHand Hand { get; private set; }
    public static FlightSteering Steering { get; private set; }
    public static bool SessionConfigured { get; set; }
    public static float SeatOffset { get; set; }
    public static event Action Changed;
    public static bool Simple => Steering == FlightSteering.Simple;
    public static string MountHint => Simple ? "Нажми правый курок R2 для взлёта" : "Возьми метлу обеими руками";
    public static bool IsLeft => Hand == DominantHand.Left;
    public static string MainSide => IsLeft ? "Left" : "Right";
    public static string SupportSide => IsLeft ? "Right" : "Left";
    public static string MainHandLabel => IsLeft ? "ЛЕВАЯ" : "ПРАВАЯ";
    public static string MainButtonLabel => IsLeft ? "X" : "A";

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetSession()
    {
        Hand = PlayerPrefs.GetInt(HandKey, 0) == 1 ? DominantHand.Left : DominantHand.Right;
        var saved = (FlightSteering)PlayerPrefs.GetInt(SteeringKey, (int)FlightSteering.Simple);
        Steering = Enum.IsDefined(typeof(FlightSteering), saved) ? saved : FlightSteering.Simple;
        SessionConfigured = false;
        SeatOffset = 0f;
        Changed = null;
    }

    public static void Apply(DominantHand hand, FlightSteering steering)
    {
        if (!Enum.IsDefined(typeof(DominantHand), hand) || !Enum.IsDefined(typeof(FlightSteering), steering))
            throw new ArgumentOutOfRangeException();
        Hand = hand;
        Steering = steering;
        PlayerPrefs.SetInt(HandKey, (int)hand);
        PlayerPrefs.SetInt(SteeringKey, (int)steering);
        PlayerPrefs.Save();
        Changed?.Invoke();
    }

    public static InputAction HandAction(string name, InputActionType type, bool main, string control)
        => new InputAction(name, type, $"<XRController>{{{(main ? MainSide : SupportSide)}Hand}}/{control}");

    public static InputAction ConfirmAction(string name, bool eitherHand = false)
    {
        var action = HandAction(name, InputActionType.Button, true, "trigger");
        action.AddBinding($"<XRController>{{{MainSide}Hand}}/primaryButton");
        if (eitherHand)
        {
            action.AddBinding($"<XRController>{{{SupportSide}Hand}}/trigger");
            action.AddBinding($"<XRController>{{{SupportSide}Hand}}/primaryButton");
        }
        action.AddBinding("<Keyboard>/enter");
        action.AddBinding("<Keyboard>/numpadEnter");
        action.Enable();
        return action;
    }
}
