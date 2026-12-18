public enum MatchMode { Canonical, Demo }

/// <summary>Правила матча. Не управляет движением мячей или сложностью ботов.</summary>
public sealed class MatchRules
{
    public const int GoalPoints = 10;
    public const int SnitchPoints = 150;
    public const float DemoDuration = 7f * 60f;

    public MatchMode Mode { get; }
    public bool HasTimeLimit => Mode == MatchMode.Demo;
    public MatchRules(MatchMode mode) { Mode = mode; }
    public bool TimeExpired(float elapsed) => HasTimeLimit && elapsed >= DemoDuration;
    public float DisplayTime(float elapsed) => HasTimeLimit
        ? UnityEngine.Mathf.Max(0f, DemoDuration - elapsed)
        : UnityEngine.Mathf.Max(0f, elapsed);
}
