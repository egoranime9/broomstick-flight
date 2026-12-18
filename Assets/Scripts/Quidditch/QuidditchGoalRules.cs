using UnityEngine;

/// <summary>Строгая геометрия мяча для матча; учебные кольца сохраняют свою погрешность.</summary>
public static class QuidditchGoalRules
{
    public static bool Crossed(FlightRing ring, Vector3 from, Vector3 to, float ballRadius)
    {
        if (ring == null || !Finite(from) || !Finite(to) || !float.IsFinite(ballRadius) || ballRadius < 0f) return false;
        var a = ring.transform.InverseTransformPoint(from);
        var b = ring.transform.InverseTransformPoint(to);
        if (Mathf.Abs(a.z) < 0.00001f || (a.z > 0f) == (b.z > 0f)) return false;
        float denominator = a.z - b.z;
        if (Mathf.Abs(denominator) < 0.00001f) return false;
        var scale = ring.transform.lossyScale;
        float sx = Mathf.Abs(scale.x), sy = Mathf.Abs(scale.y);
        if (Mathf.Min(sx, sy) < 0.00001f) return false;
        float opening = ring.WorldOpening / Mathf.Max(sx, sy);
        float clearance = opening - ballRadius / Mathf.Min(sx, sy);
        if (clearance <= 0f) return false;
        var hit = Vector3.LerpUnclamped(a, b, a.z / denominator);
        return hit.x * hit.x + hit.y * hit.y <= clearance * clearance;
    }
    public static bool Finite(Vector3 v) => float.IsFinite(v.x) && float.IsFinite(v.y) && float.IsFinite(v.z);
}
