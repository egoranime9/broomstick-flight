using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

/// <summary>Ручное отбивание без автоматического щита. Движение метлы исключается из взмаха.</summary>
[DefaultExecutionOrder(-30)]
public sealed class QuidditchKeeperControls : MonoBehaviour
{
    struct Sample { public Vector3 world, local; public float time; }
    readonly Dictionary<NearFarInteractor, Sample> _samples = new Dictionary<NearFarInteractor, Sample>();
    QuidditchMatch _match;
    NearFarInteractor[] _hands;
    float _nextDeflect;
    public int Deflections { get; private set; }
    public void Initialize(QuidditchMatch match)
    {
        _match = match;
        _hands = match.Human.GetComponentsInChildren<NearFarInteractor>(true);
    }
    void LateUpdate()
    {
        if (_match == null || _match.Human == null || _match.Human.Role != QRole.Keeper
            || !_match.CanHandleQuaffle(_match.Human) || _match.KeeperRestartPending || Time.deltaTime <= 0f)
        { _samples.Clear(); return; }
        foreach (var hand in _hands)
        {
            if (hand == null) continue;
            if (!hand.isActiveAndEnabled) { _samples.Remove(hand); continue; }
            Vector3 world = hand.transform.position;
            Vector3 local = _match.Human.transform.InverseTransformPoint(world);
            if (_samples.TryGetValue(hand, out var previous))
            {
                float dt = Time.time - previous.time;
                if (!hand.hasSelection && dt > 0.002f && dt < 0.15f && Vector3.Distance(local, previous.local) < 1.2f)
                {
                    Vector3 velocity = _match.Human.transform.TransformVector((local - previous.local) / dt);
                    TryDeflect(previous.world, world, velocity);
                }
            }
            _samples[hand] = new Sample { world = world, local = local, time = Time.time };
        }
    }
    public bool TryDeflect(Vector3 previousHand, Vector3 hand, Vector3 relativeVelocity)
    {
        if (_match == null || _match.Human.Role != QRole.Keeper || !_match.CanHandleQuaffle(_match.Human)
            || _match.KeeperRestartPending || Time.time < _nextDeflect || Time.timeScale <= 0f
            || !QuidditchGoalRules.Finite(previousHand) || !QuidditchGoalRules.Finite(hand)
            || !QuidditchGoalRules.Finite(relativeVelocity) || relativeVelocity.magnitude < 1.2f) return false;
        var ball = _match.Quaffle;
        Vector3 previousBall = ball.PreviousPosition, currentBall = ball.transform.position;
        _match.ResolveQuaffleFlight();
        if (ball.State != Quaffle.QuaffleState.Free || !_match.CanHandleQuaffle(_match.Human)) return false;
        // Относительный путь мяча и руки; не пропускает быстрый пролёт между кадрами.
        Vector3 a = previousBall - previousHand, b = currentBall - hand;
        Vector3 path = b - a;
        float t = path.sqrMagnitude > 0.00001f ? Mathf.Clamp01(-Vector3.Dot(a, path) / path.sqrMagnitude) : 0f;
        if ((a + path * t).magnitude > ball.BallRadius + 0.18f) return false;
        Vector3 velocity = relativeVelocity.normalized * Mathf.Clamp(relativeVelocity.magnitude * 1.5f, 8f, 24f);
        ball.Deflect(velocity, _match.Human);
        if (ball.State != Quaffle.QuaffleState.Free || ball.ThrownBy != _match.Human) return false;
        _nextDeflect = Time.time + 0.25f; Deflections++;
        return true;
    }
}
