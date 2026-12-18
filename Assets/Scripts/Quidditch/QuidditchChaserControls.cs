using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>Помощь пасу по явному нажатию. Обычный взмах и отпускание хвата сохраняются.</summary>
public class QuidditchChaserControls : MonoBehaviour
{
    QuidditchMatch _match;
    Transform _head;
    InputAction _pass;
    public QuidditchPlayer Target { get; private set; }

    public void Initialize(QuidditchMatch match, Transform head)
    {
        _match = match; _head = head;
        VRPreferences.Changed += ConfigureInput;
        ConfigureInput();
    }
    void ConfigureInput()
    {
        _pass?.Dispose();
        _pass = VRPreferences.HandAction("Chaser Pass", InputActionType.Button, true, "primary2DAxisClick");
        _pass.AddBinding("<Keyboard>/f");
        _pass.Enable();
    }
    void OnDestroy() { VRPreferences.Changed -= ConfigureInput; _pass?.Dispose(); }
    void Update()
    {
        Target = FindTarget();
        if (_pass != null && _pass.WasPressedThisFrame()) TryPass();
    }

    public QuidditchPlayer FindTarget()
    {
        if (_head == null || _match == null || !_match.CanHandleQuaffle(_match.Human)
            || !_match.Quaffle.IsHeld || _match.IsPenalty) return null;
        QuidditchPlayer best = null;
        float bestScore = float.MaxValue;
        foreach (var player in _match.Players)
        {
            if (player == null || !player.isActiveAndEnabled || player.IsHuman || player.Team != _match.Human.Team || player.IsStunned
                || (player.Role != QRole.Chaser && player.Role != QRole.Keeper)) continue;
            var direction = player.BodyPoint - _head.position;
            float distance = direction.magnitude;
            if (distance < 2f || distance > 45f) continue;
            float angle = Vector3.Angle(_head.forward, direction);
            if (angle > 30f) continue;
            float score = angle * 2f + distance * 0.1f;
            if (score < bestScore) { best = player; bestScore = score; }
        }
        return best;
    }

    public bool TryPass()
    {
        _match?.ResolveQuaffleFlight();
        var target = FindTarget();
        if (target == null) return false;
        var ball = _match.Quaffle;
        Vector3 from = ball.transform.position;
        float flightTime = Mathf.Clamp(Vector3.Distance(from, target.BodyPoint) / 18f, 0.3f, 2.2f);
        Vector3 aim = target.BodyPoint + target.Velocity * Mathf.Min(flightTime, 0.6f);
        Vector3 worldVelocity = (aim - from) / flightTime - 0.5f * Physics.gravity * ball.GravityScale * flightTime;
        ball.Throw(from, worldVelocity, _match.Human, target);
        _match.AnnounceHumanPass(target);
        return true;
    }
}
