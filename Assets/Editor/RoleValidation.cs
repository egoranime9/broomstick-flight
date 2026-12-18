#if UNITY_EDITOR
using System;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;
using Unity.XR.CoreUtils;

/// <summary>Проверки четырёх ролей с настоящими компонентами сцены и событиями XRI.</summary>
public static class RoleValidation
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    static bool _running;
    static void Check(bool ok, string text) { if (!ok) throw new Exception("[Roles] " + text); }
    static void Set(object o, string field, object value) => o.GetType().GetField(field, Private).SetValue(o, value);
    static void Call(object o, string method) => o.GetType().GetMethod(method, Private).Invoke(o, null);
    static void Phase(QuidditchMatch m, string value)
    {
        var type = typeof(QuidditchMatch).GetNestedType("Phase", BindingFlags.NonPublic);
        typeof(QuidditchMatch).GetMethod("SetPhase", Private).Invoke(m, new[] { Enum.Parse(type, value) });
    }
    static async Task<QuidditchMatch> Fresh(QRole role)
    {
        var setup = UnityEngine.Object.FindAnyObjectByType<VRSetupMenu>();
        if (VRSetupMenu.IsOpen && setup != null) setup.Complete();
        Time.timeScale = 1f;
        var load = SceneManager.LoadSceneAsync("Level5");
        while (!load.isDone) await Task.Delay(40);
        await Task.Delay(450);
        Check(EditorApplication.isPlaying, "Play stopped");
        await MatchValidationHands.Ready(UnityEngine.Object.FindAnyObjectByType<XROrigin>());
        var m = QuidditchMatch.Instance;
        Check(m != null && m.SelectHumanRole(role), "Role selection failed");
        return m;
    }
    static void Begin(QuidditchMatch m)
    {
        Check(m.SelectMode(MatchMode.Demo), "Mode selection");
        Phase(m, "Countdown"); Call(m, "StartPlay");
        m.Snitch.Park();
        foreach (var b in m.Bludgers) b.Park(m.FieldCenter);
        foreach (var ai in UnityEngine.Object.FindObjectsByType<QuidditchBot>(FindObjectsSortMode.None)) ai.enabled = false;
        UnityEngine.Object.FindAnyObjectByType<BroomController>().enabled = false;
        m.enabled = false;
    }
    static void Roster(QuidditchMatch m)
    {
        Check(m.Players.Count == 14 && m.Players.Count(p => p.IsHuman) == 1, "14 players/one human");
        foreach (QTeam team in Enum.GetValues(typeof(QTeam)))
        foreach (QRole role in Enum.GetValues(typeof(QRole)))
            Check(m.Players.Count(p => p.Team == team && p.Role == role) == (role == QRole.Chaser ? 3 : role == QRole.Beater ? 2 : 1), "Role count " + team + role);
        foreach (var p in m.Players.Where(p => !p.IsHuman))
        {
            var look = p.GetComponent<RiderLook>();
            Check(look != null && look.body != null, "Missing rider model");
            Check(p.Role != QRole.Beater || look.bat != null, "Beater has no bat model");
            Check(p.Role != QRole.Keeper || (look.armLeft != null && look.armLeft.name.Contains("Keeper")), "Keeper appearance not restored");
        }
    }
    static void At(Quaffle q, Vector3 point) { q.transform.position = point; q.Body.position = point; }
    [MenuItem("Broom/Validate All Player Roles (Play Mode)")]
    public static async void Run()
    {
        if (_running || !EditorApplication.isPlaying) return;
        _running = true;
        var oldHand = VRPreferences.Hand; var oldSteering = VRPreferences.Steering;
        try
        {
            var m = await Fresh(QRole.Chaser);
            foreach (QRole role in new[] { QRole.Keeper, QRole.Beater, QRole.Seeker, QRole.Chaser, QRole.Beater, QRole.Keeper, QRole.Chaser })
            { Check(m.SelectHumanRole(role), "Repeated role swap " + role); Roster(m); }
            Check(!m.SelectHumanRole((QRole)99), "Invalid role");
            Begin(m); Check(!m.SelectHumanRole(QRole.Keeper), "Mid-match role switch");
            Debug.Log("[Roles] PASS: all four roles, repeated swaps, 3/2/1/1 roster, one human, bot equipment and selection lock.");

            m = await Fresh(QRole.Keeper); Begin(m);
            var rig = UnityEngine.Object.FindAnyObjectByType<XROrigin>();
            var hands = MatchValidationHands.Active(rig);
            var manager = UnityEngine.Object.FindAnyObjectByType<XRInteractionManager>();
            var q = m.Quaffle; var grab = q.GetComponent<XRGrabInteractable>();
            var enemy = m.Players.First(p => p.Team != m.Human.Team && p.Role == QRole.Chaser);
            var keeper = m.GetComponent<QuidditchKeeperControls>(); keeper.enabled = false;
            foreach (var hand in hands.Take(2))
            {
                q.Throw(hand.transform.position + Vector3.forward * 2f, Vector3.zero, enemy, null);
                Check(!q.CanHumanCatch(hand.transform.position), "Remote keeper catch");
                q.Throw(hand.transform.position + Vector3.forward * 0.2f, Vector3.zero, enemy, null);
                manager.SelectEnter((IXRSelectInteractor)hand, (IXRSelectInteractable)grab);
                Check(q.IsHeld && q.Holder == m.Human, "Keeper XRI catch");
                manager.SelectExit((IXRSelectInteractor)hand, (IXRSelectInteractable)grab);
                Check(q.State == Quaffle.QuaffleState.Free && q.ThrownBy == m.Human, "Keeper natural release");
            }
            Vector3 h = hands[0].transform.position;
            Call(keeper, "LateUpdate");
            await Task.Delay(40);
            hands[0].transform.position = h + Vector3.forward * 0.2f;
            q.Throw(h + Vector3.forward * 0.1f, Vector3.zero, enemy, null);
            int saves = keeper.Deflections; Set(keeper, "_nextDeflect", -1f);
            Call(keeper, "LateUpdate");
            Check(keeper.Deflections == saves + 1, "Actual hand movement did not produce keeper save");
            hands[0].transform.position = h;
            Set(keeper, "_nextDeflect", -1f);
            q.Throw(h - Vector3.right, Vector3.right * 10f, enemy, null); At(q, h + Vector3.right);
            Check(keeper.TryDeflect(h, h, Vector3.forward * 3f) && q.ThrownBy == m.Human && q.Velocity.z > 7f, "Swept keeper deflection");
            Time.timeScale = 0f;
            Check(!keeper.TryDeflect(h, h, Vector3.forward * 3f), "Paused deflection"); Time.timeScale = 1f;
            Set(m.Human, "_stunnedUntil", Time.time + 1f);
            Check(!keeper.TryDeflect(h, h, Vector3.forward * 3f), "Stunned deflection"); Set(m.Human, "_stunnedUntil", -1f);
            Set(keeper, "_nextDeflect", -1f);
            q.Throw(h, Vector3.zero, enemy, null);
            Check(!keeper.TryDeflect(h, h, Vector3.zero), "Stationary hand auto-blocked");
            var ring = m.HoopsOf(m.Human.Team).First();
            q.Throw(ring.transform.position - ring.transform.forward, Vector3.zero, enemy, null);
            At(q, ring.transform.position + ring.transform.forward);
            Check(!keeper.TryDeflect(h, q.transform.position, Vector3.forward * 3f) && m.GreenScore == 10, "Late block erased goal");
            Debug.Log("[Roles] PASS: keeper catches/releases with both XRI hands; real ball swept deflection, pause/stun/rest guards and already-crossed goal preserved.");

            Call(m, "Restart");
            Check(m.KeeperRestartPending && !m.IsQuaffleInPlay && q.State == Quaffle.QuaffleState.Waiting, "Human keeper restart not pending");
            Check(!m.CanHandleQuaffle(enemy), "Opponent interferes with keeper restart");
            rig.transform.position += m.KeeperRestartSpot - m.Human.BodyPoint;
            Call(m, "UpdateKeeperRestart");
            Check(q.PassTarget == m.Human && q.LastTeam == null && q.State == Quaffle.QuaffleState.Free, "Keeper restart not delivered as neutral ball");
            At(q, hands[0].transform.position);
            manager.SelectEnter((IXRSelectInteractor)hands[0], (IXRSelectInteractable)grab);
            Check(q.IsHeld && !m.KeeperRestartPending && m.IsQuaffleInPlay && m.CanHandleQuaffle(enemy), "Keeper catch did not resume play");
            var head = rig.Camera.transform;
            var teammate = m.Players.First(p => !p.IsHuman && p.Team == m.Human.Team && p.Role == QRole.Chaser);
            foreach (var p in m.Players.Where(p => !p.IsHuman)) p.transform.position = head.position - head.forward * 30f;
            teammate.transform.position = head.position + head.forward * 10f - Vector3.up * 0.55f;
            Check(m.GetComponent<QuidditchChaserControls>().TryPass() && q.PassTarget == teammate, "Keeper forward pass");
            Phase(m, "PenaltyShot"); Set(m, "_penaltyKeeper", m.Human); Set(m, "_penaltyTaker", enemy);
            q.Throw(hands[0].transform.position, Vector3.zero, enemy, null);
            Set(keeper, "_nextDeflect", -1f);
            Check(keeper.TryDeflect(hands[0].transform.position, hands[0].transform.position, Vector3.forward * 3f) && !m.IsPenalty,
                "Human keeper block did not resume penalty");
            Debug.Log("[Roles] PASS: human keeper restart, neutral delivery, protected possession, catch resumes live play, forward pass and penalty block.");

            m = await Fresh(QRole.Beater); Begin(m);
            rig = UnityEngine.Object.FindAnyObjectByType<XROrigin>(); hands = MatchValidationHands.Active(rig);
            manager = UnityEngine.Object.FindAnyObjectByType<XRInteractionManager>();
            var bat = m.BeaterBat; var batGrab = bat.GetComponent<XRGrabInteractable>();
            Check(bat.UsesExistingModel, "Player bat did not reuse existing Rider bat mesh");
            var ball = m.Bludgers[0]; Call(bat, "Update");
            foreach (var hand in hands.Take(2))
            {
                bat.ResetToHolster();
                bat.transform.position = hand.transform.position + Vector3.forward * 3f;
                Check(!bat.Process(hand, batGrab), "Remote bat grab");
                bat.transform.position = hand.transform.position;
                Check(bat.Process(hand, batGrab), "Near bat grab");
                manager.SelectEnter((IXRSelectInteractor)hand, (IXRSelectInteractable)batGrab);
                Check(bat.IsHeld, "Bat XRI grab failed");
                Vector3 heldPosition = bat.transform.position;
                bat.transform.position += Vector3.right;
                Check(bat.Process(hand, batGrab), "Held bat lost grip during a fast swing");
                bat.transform.position = heldPosition;
                Call(bat, "Update");
                // Перемещение настоящей биты с сохранением рамки XR; проверяем измеренный взмах.
                Set(bat, "_sampleAt", Time.time - 0.04f);
                Set(bat, "_lastLocalTip", m.Human.transform.InverseTransformPoint(bat.BladeTip) - Vector3.right * 0.2f);
                Call(bat, "Update");
                Check(bat.SwingVelocity.magnitude > 4f, "Swing measurement: velocity=" + bat.SwingVelocity + ", held=" + bat.IsHeld + ", dt=" + Time.deltaTime + ", stunned=" + m.Human.IsStunned);
                Vector3 middle = (bat.BladeStart + bat.BladeTip) * 0.5f;
                ball.Release(middle, Vector3.forward * 8f);
                Set(bat, "_nextStrike", -1f);
                Check(bat.TryIntercept(ball, middle) && Vector3.Dot(ball.Velocity, m.Human.transform.TransformDirection(Vector3.right)) > 9f && ball.Active, "Physical held bat did not redirect ball");
                Check(!bat.TryIntercept(ball, middle), "Repeated contact struck twice");
                int strikes = bat.Strikes;
                ball.Release(middle - Vector3.right * 0.2f, Vector3.right * 8f);
                Set(bat, "_nextStrike", -1f);
                Call(ball, "Update");
                Check(bat.Strikes == strikes + 1 && !m.Human.IsStunned, "Live bludger update did not intercept with held bat");
                manager.SelectExit((IXRSelectInteractor)hand, (IXRSelectInteractable)batGrab);
                Check(!bat.IsHeld, "Bat release");
                bat.ResetToHolster();
                Check(Vector3.Distance(bat.transform.position, rig.Camera.transform.position) < 1f, "Bat lost after release");
            }
            Check(QuidditchBeaterBat.SweptContact(Vector3.zero, Vector3.forward, Vector3.zero, Vector3.forward,
                Vector3.left * 2f + Vector3.forward * 0.5f, Vector3.right * 2f + Vector3.forward * 0.5f, 0.15f, out _), "Fast ball missed blade sweep");
            Check(!QuidditchBeaterBat.SweptContact(Vector3.zero, Vector3.forward, Vector3.zero, Vector3.forward,
                Vector3.left * 2f + Vector3.up * 3f, Vector3.right * 2f + Vector3.up * 3f, 0.15f, out _), "Distant ball false hit");
            Debug.Log("[Roles] PASS: both XRI bat grips, measured swing, directional strike, duplicate cooldown, release/recovery and fast relative sweep.");

            var main = hands[0]; bat.transform.position = main.transform.position;
            manager.SelectEnter((IXRSelectInteractor)main, (IXRSelectInteractable)batGrab);
            Call(bat, "Update");
            Vector3 tipLocal = m.Human.transform.InverseTransformPoint(bat.BladeTip);
            Set(bat, "_sampleAt", Time.time - 0.04f); Set(bat, "_lastLocalTip", tipLocal);
            rig.transform.position += Vector3.right * 0.2f; bat.transform.position += Vector3.right * 0.2f;
            Call(bat, "Update");
            Check(bat.SwingVelocity.magnitude < 0.01f, "Broom movement counted as swing");
            ball.Release((bat.BladeStart + bat.BladeTip) * 0.5f, Vector3.zero); Set(bat, "_nextStrike", -1f);
            Check(!bat.TryIntercept(ball, ball.transform.position), "Stationary held bat struck");
            Set(bat, "_swingVelocity", Vector3.right * 5f);
            Time.timeScale = 0f; Check(!bat.TryIntercept(ball, ball.transform.position), "Paused bat strike"); Time.timeScale = 1f;
            Set(m.Human, "_stunnedUntil", Time.time + 1f); Check(!bat.TryIntercept(ball, ball.transform.position), "Stunned bat strike"); Set(m.Human, "_stunnedUntil", -1f);
            Phase(m, "PenaltyShot"); Check(!bat.TryIntercept(ball, ball.transform.position), "Beater interferes with penalty"); Phase(m, "Playing");
            Check(!m.CanHandleQuaffle(m.Human) && !m.Snitch.CanHumanCatch(main.transform.position), "Beater handles wrong ball");
            bat.ResetToHolster();
            foreach (var hand in new[] { DominantHand.Left, DominantHand.Right })
            {
                VRPreferences.Apply(hand, oldSteering); bat.ResetToHolster();
                float side = rig.Camera.transform.InverseTransformPoint(bat.transform.position).x;
                Check(hand == DominantHand.Left ? side < -0.1f : side > 0.1f, "Bat holster did not mirror");
            }
            Call(m, "Finish"); Call(bat, "Update");
            Check(!bat.IsHeld && !batGrab.enabled, "Finished match leaves active bat");
            Debug.Log("[Roles] PASS ALL: movement alone cannot strike; pause, stun, penalty and wrong-ball guards; handed holster, clean finish.");
        }
        catch (Exception e) { Debug.LogException(e); }
        finally
        {
            Time.timeScale = 1f; VRPreferences.Apply(oldHand, oldSteering);
            if (EditorApplication.isPlaying) await Fresh(QRole.Chaser);
            _running = false;
        }
    }
}
#endif
