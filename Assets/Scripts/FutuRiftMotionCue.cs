using System;

internal sealed class FutuRiftMotionCue
{
    // Conservative commissioning profile, in degrees and degrees per second.
    const float AngleLimit = 3f;
    const float RateLimit = 5f;
    float _speedBaseline;
    bool _sampled;

    public float Pitch { get; private set; }
    public float Roll { get; private set; }

    public void Step(bool flying, float speed, float flightPitch, float yawRate, float dt)
    {
        if (!Finite(dt) || dt <= 0f) return;
        if (dt > 0.25f) { Reset(); return; }
        float pitchTarget = 0f, rollTarget = 0f;
        if (flying && Finite(speed) && Finite(flightPitch) && Finite(yawRate))
        {
            if (!_sampled) _speedBaseline = speed;
            _sampled = true;
            _speedBaseline += (speed - _speedBaseline) * (1f - (float)Math.Exp(-dt / 0.55f));
            pitchTarget = Limit((speed - _speedBaseline) * 0.45f - flightPitch * 0.055f);
            rollTarget = Limit(-yawRate * 0.043f);
        }
        else _sampled = false;

        Pitch = Move(Pitch, pitchTarget, dt);
        Roll = Move(Roll, rollTarget, dt);
    }

    public void Reset()
    {
        _sampled = false;
        Pitch = Roll = 0f;
    }

    static float Move(float current, float target, float dt)
    {
        float filteredDelta = (target - current) * (1f - (float)Math.Exp(-dt / 0.14f));
        float max = RateLimit * dt;
        return current + Math.Max(-max, Math.Min(max, filteredDelta));
    }

    static float Limit(float value) => Math.Max(-AngleLimit, Math.Min(AngleLimit, value));
    static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
}
