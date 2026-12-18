#if UNITY_EDITOR
using System;
using System.Collections.Generic;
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

/// <summary>Игровые сценарии охотника с настоящими компонентами сцены и событиями XRI.</summary>
public static class ChaserValidation
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    static bool _running;
    static T Get<T>(object obj, string name) => (T)obj.GetType().GetField(name, Private).GetValue(obj);
    static void Put(object obj, string name, object value) => obj.GetType().GetField(name, Private).SetValue(obj, value);
    static object Call(object obj, string name, params object[] values) => obj.GetType().GetMethod(name, Private).Invoke(obj, values);
    static void Check(bool ok, string message) { if (!ok) throw new Exception("[Chaser] " + message); }
    static void Phase(QuidditchMatch match, string name)
    {
        var phase = typeof(QuidditchMatch).GetNestedType("Phase", BindingFlags.NonPublic);
        Call(match, "SetPhase", Enum.Parse(phase, name));
    }
    static void Scores(QuidditchMatch match) { var scores = Get<int[]>(match, "_score"); scores[0] = scores[1] = 0; }
    static void At(Quaffle ball, Vector3 position) { ball.transform.position = position; ball.Body.position = position; }
    static void Segment(QuidditchMatch match, FlightRing ring, QuidditchPlayer thrower)
    {
        Vector3 from = ring.transform.position - ring.transform.forward * 1f;
        Vector3 to = ring.transform.position + ring.transform.forward * 1f;
        match.Quaffle.Throw(from, Vector3.zero, thrower, null);
        At(match.Quaffle, to);
        Call(match, "CheckQuaffle");
    }
    static async Task<QuidditchMatch> Fresh()
    {
        var setup = UnityEngine.Object.FindAnyObjectByType<VRSetupMenu>();
        if (VRSetupMenu.IsOpen && setup != null) setup.Complete();
        Time.timeScale = 1f;
        var load = SceneManager.LoadSceneAsync("Level5");
        while (!load.isDone) await Task.Delay(50);
        await Task.Delay(250);
        if (!EditorApplication.isPlaying) throw new Exception("Play mode stopped");
        await MatchValidationHands.Ready(UnityEngine.Object.FindAnyObjectByType<XROrigin>());
        var match = UnityEngine.Object.FindAnyObjectByType<QuidditchMatch>();
        Check(match != null && match.Players.Count == 14, "Match/roster initialization");
        return match;
    }
    static void Begin(QuidditchMatch match)
    {
        match.SelectMode(MatchMode.Demo);
        Phase(match, "Countdown");
        Call(match, "StartPlay");
        Check(match.IsLive, "Match did not start");
        match.Snitch.Park(); // Изолированная проверка квоффла и штрафных, без завершения другим мячом.
    }
    static void ParkBludgers(QuidditchMatch match)
    {
        foreach (var ball in match.Bludgers) ball.Park(match.FieldCenter + Vector3.up);
    }

    [MenuItem("Broom/Validate Chaser Match (Play Mode)")]
    public static async void Run()
    {
        if (_running || !EditorApplication.isPlaying) { Debug.LogWarning("[Chaser] Enter Play Mode first."); return; }
        _running = true;
        float oldSeat = VRPreferences.SeatOffset;
        try
        {
            var match = await Fresh();
            Begin(match);
            match.enabled = false;
            foreach (var bot in UnityEngine.Object.FindObjectsByType<QuidditchBot>()) bot.enabled = false;
            ParkBludgers(match);
            var ball = match.Quaffle;
            var rig = UnityEngine.Object.FindAnyObjectByType<XROrigin>();
            var broom = UnityEngine.Object.FindAnyObjectByType<BroomController>();
            broom.enabled = false;
            var head = rig.Camera.transform;
            var manager = UnityEngine.Object.FindAnyObjectByType<XRInteractionManager>();
            var hands = MatchValidationHands.Active(rig);
            Check(hands.Length >= 2, "Expected two real XRI hand interactors");
            var grab = ball.GetComponent<XRGrabInteractable>();
            var redBot = match.Players.First(p => !p.IsHuman && p.Team == QTeam.Red && p.Role == QRole.Chaser);
            var greenBot = match.Players.First(p => !p.IsHuman && p.Team == QTeam.Green && p.Role == QRole.Chaser);
            var redRing = match.HoopsOf(QTeam.Red).First();
            var greenRing = match.HoopsOf(QTeam.Green).First();

            Vector3 center = greenRing.transform.position;
            Vector3 normal = greenRing.transform.forward;
            Check(QuidditchGoalRules.Crossed(greenRing, center - normal, center + normal, ball.BallRadius), "Fast segment missed a clear goal");
            Check(QuidditchGoalRules.Crossed(greenRing, center + normal, center - normal, ball.BallRadius), "Reverse crossing missed");
            var edge = center + greenRing.transform.right * (greenRing.WorldOpening - ball.BallRadius * 0.5f);
            Check(!QuidditchGoalRules.Crossed(greenRing, edge - normal, edge + normal, ball.BallRadius), "Ball clipping hoop edge scored");
            Check(!QuidditchGoalRules.Crossed(greenRing, center, center, ball.BallRadius), "Zero segment scored");
            Check(!QuidditchGoalRules.Crossed(greenRing, new Vector3(float.NaN, 0, 0), center, ball.BallRadius), "NaN accepted");
            Scores(match);
            Segment(match, greenRing, match.Human);
            Check(match.RedScore == 10 && match.GreenScore == 0 && ball.State == Quaffle.QuaffleState.Waiting, "Goal/ball cleanup");
            Call(match, "CheckQuaffle");
            Check(match.RedScore == 10, "Goal awarded twice");
            Call(match, "Restart");
            Check(ball.Holder == match.KeeperOf(QTeam.Green), "Conceding keeper did not restart");
            Segment(match, redRing, match.Human);
            Check(match.GreenScore == 10 && match.RedScore == 10, "Own goal credited wrong team");
            Call(match, "Restart");
            Scores(match);
            Segment(match, greenRing, null);
            Check(match.RedScore == 0 && match.GreenScore == 0, "Neutral referee ball scored");
            Time.timeScale = 0f;
            Segment(match, greenRing, match.Human);
            Check(match.RedScore == 0, "Paused goal counted");
            Time.timeScale = 1f;
            Debug.Log("[Chaser] PASS: strict goal geometry, both directions, fast segment, ball radius, duplicate protection, own goal, neutral ball, pause and keeper restart.");

            Phase(match, "Playing");
            foreach (var hand in hands.Take(2))
            {
                ball.Throw(hand.transform.position + Vector3.forward * 0.3f, Vector3.zero, greenBot, null);
                Check(ball.CanHumanCatch(hand.transform.position), "Nearby hand rejected");
                manager.SelectEnter((IXRSelectInteractor)hand, (IXRSelectInteractable)grab);
                Check(ball.IsHeld && ball.Holder == match.Human, "XRI catch did not set possession");
                Put(broom, "_state", BroomController.FlightState.Flying);
                Put(broom, "<Velocity>k__BackingField", Vector3.forward * 10f);
                var samples = Get<Queue<(float time, Vector3 position)>>(ball, "_handSamples");
                samples.Clear();
                samples.Enqueue((Time.time - 0.1f, match.Human.transform.InverseTransformPoint(hand.transform.position) - Vector3.right * 0.1f));
                manager.SelectExit((IXRSelectInteractor)hand, (IXRSelectInteractable)grab);
                Check(ball.State == Quaffle.QuaffleState.Free && ball.ThrownBy == match.Human, "Release ownership/state");
                var expected = match.Human.transform.TransformVector(Vector3.right) * 1.4f + Vector3.forward * 10f;
                Check(Vector3.Distance(ball.Velocity, expected) < 0.05f, "Broom velocity missing or added twice");
                Check(!ball.CanHumanCatch(hand.transform.position), "Immediate self-recatch permitted");
                Put(broom, "_state", BroomController.FlightState.OnFoot);
            }
            var firstHand = hands[0];
            ball.Throw(firstHand.transform.position + Vector3.forward * 0.3f, Vector3.zero, greenBot, null);
            manager.SelectEnter((IXRSelectInteractor)firstHand, (IXRSelectInteractable)grab);
            ball.Park(match.FieldCenter + Vector3.up);
            await Task.Delay(100);
            Check(ball.State == Quaffle.QuaffleState.Waiting && ball.Body.isKinematic && !grab.isSelected, "Late XRI detach undid referee park");
            Phase(match, "Playing");
            ball.Throw(firstHand.transform.position + Vector3.forward * 0.3f, Vector3.zero, greenBot, null);
            manager.SelectEnter((IXRSelectInteractor)firstHand, (IXRSelectInteractable)grab);
            ball.Throw(match.FieldCenter + Vector3.up * 20f, Vector3.right * 12f, match.Human, redBot);
            await Task.Delay(100);
            Check(ball.State == Quaffle.QuaffleState.Free && ball.PassTarget == redBot && ball.Velocity.x > 11f,
                "Late XRI detach overwrote scripted pass");
            ball.Throw(match.FieldCenter + Vector3.up * 13f, Vector3.zero, null, null);
            ball.Carry(greenBot);
            Check(!ball.CanHumanCatch(ball.transform.position + Vector3.right * 2f), "Remote steal allowed");
            Check(ball.CanHumanCatch(ball.transform.position + Vector3.right * 0.5f), "Reachable steal rejected");
            Debug.Log("[Chaser] PASS: both XRI hands, relative hand throw plus broom velocity once, self-recatch cooldown, forced park/pass survives late detach, reachable steals only.");

            // A catch behind a goal must not erase the preceding free-flight segment.
            Phase(match, "Playing"); Scores(match);
            rig.transform.position += greenRing.transform.position + greenRing.transform.forward - firstHand.transform.position;
            ball.Throw(greenRing.transform.position - greenRing.transform.forward, Vector3.zero, redBot, null);
            At(ball, greenRing.transform.position + greenRing.transform.forward);
            manager.SelectEnter((IXRSelectInteractor)firstHand, (IXRSelectInteractable)grab);
            Check(match.RedScore == 10 && ball.State == Quaffle.QuaffleState.Waiting && !grab.isSelected,
                "Catch erased a goal that happened before possession changed: score=" + match.RedScore + ", state=" + ball.State + ", selected=" + grab.isSelected);
            Phase(match, "Playing"); Scores(match);
            ball.Throw(firstHand.transform.position + Vector3.forward * 0.3f, Vector3.zero, greenBot, null);
            manager.SelectEnter((IXRSelectInteractor)firstHand, (IXRSelectInteractable)grab);
            Put(ball, "<PreviousPosition>k__BackingField", greenRing.transform.position - greenRing.transform.forward);
            At(ball, greenRing.transform.position + greenRing.transform.forward);
            manager.SelectExit((IXRSelectInteractor)firstHand, (IXRSelectInteractable)grab);
            Check(match.IsPenalty && match.RedScore == 0 && ball.State == Quaffle.QuaffleState.Waiting,
                "Releasing after crossing hid haversacking");
            Call(match, "ClearPenalty");
            Debug.Log("[Chaser] PASS: catching beyond hoop preserves goal; releasing after held crossing preserves foul and referee possession.");

            // Explicit pass to a visible teammate, excluding opponents and stunned players.
            Phase(match, "Playing");
            ball.Throw(firstHand.transform.position + Vector3.forward * 0.3f, Vector3.zero, greenBot, null);
            manager.SelectEnter((IXRSelectInteractor)firstHand, (IXRSelectInteractable)grab);
            foreach (var p in match.Players.Where(p => !p.IsHuman)) p.transform.position = head.position - head.forward * 20f;
            redBot.transform.position = head.position + head.forward * 12f - Vector3.up * 0.55f;
            var controls = UnityEngine.Object.FindAnyObjectByType<QuidditchChaserControls>();
            Check(controls.FindTarget() == redBot && controls.TryPass(), "Look-target pass failed");
            Check(ball.PassTarget == redBot && ball.ThrownBy == match.Human && !grab.isSelected, "Pass metadata or hand release failed");
            Debug.Log("[Chaser] PASS: player chooses teammate by look, assisted pass releases hand and preserves thrower/receiver.");

            Phase(match, "Playing");
            Scores(match);
            ball.Throw(greenRing.transform.position - greenRing.transform.forward, Vector3.zero, null, null);
            ball.Carry(redBot);
            At(ball, greenRing.transform.position + greenRing.transform.forward);
            Call(match, "CheckQuaffle");
            Check(match.IsPenalty && match.RedScore == 0 && match.GreenScore == 0 && ball.State == Quaffle.QuaffleState.Waiting,
                "Haversack did not cancel goal/park ball/award penalty");
            Check(match.PenaltyTaker != null && match.PenaltyTaker.Team == QTeam.Green, "Penalty awarded wrong team");
            match.PenaltyTaker.transform.position = match.FieldCenter + Vector3.up * 12.45f;
            Put(match, "_phaseTime", 3f);
            Call(match, "UpdatePenalty");
            Check(ball.Holder == match.PenaltyTaker, "Bot penalty did not begin at center");
            Check(!match.CanHandleQuaffle(match.Human) && match.CanHandleQuaffle(match.PenaltyTaker), "Others may interfere in penalty");
            Segment(match, redRing, match.PenaltyTaker);
            Check(!match.IsPenalty && match.GreenScore == 10, "Penalty goal did not resume cleanly");
            Call(match, "Restart");
            ball.Throw(redRing.transform.position - redRing.transform.forward, Vector3.zero, null, null);
            ball.Carry(greenBot);
            At(ball, redRing.transform.position + redRing.transform.forward);
            Call(match, "CheckQuaffle");
            Check(match.PenaltyTaker == match.Human, "Human not chosen for own penalty");
            rig.transform.position += match.FieldCenter + Vector3.up * 13f - match.Human.BodyPoint;
            Put(match, "_phaseTime", 3f);
            Call(match, "UpdatePenalty");
            Check(ball.PassTarget == match.Human && ball.State == Quaffle.QuaffleState.Free && ball.LastTeam == null,
                "Human penalty delivery is not a neutral catchable ball");
            Call(match, "EndPenaltyMiss");
            Call(match, "Restart");
            Check(!match.IsPenalty && ball.Holder == match.KeeperOf(QTeam.Green), "Missed human penalty did not restore defending possession");
            ball.Throw(match.FieldCenter + new Vector3(80f, 13f, 40f), Vector3.zero, null, null);
            ball.Carry(redBot);
            At(ball, match.FieldCenter + new Vector3(160f, 13f, 90f));
            Call(match, "CheckQuaffle");
            Check(ball.State == Quaffle.QuaffleState.Waiting, "Held out-of-bounds ball not stopped");
            Call(match, "Restart");
            Check(ball.Holder != null && ball.Holder.Team == QTeam.Green, "Boundary turnover awarded wrong team");
            Debug.Log("[Chaser] PASS: human/bot haversacks, no illegal goal, opposing penalty, one-on-one restrictions, penalty goal/miss and held boundary turnover.");

            // Verify that the pass reaches a live teammate, rather than only checking metadata.
            match = await Fresh(); Begin(match); ParkBludgers(match);
            broom = UnityEngine.Object.FindAnyObjectByType<BroomController>(); broom.enabled = false;
            rig = UnityEngine.Object.FindAnyObjectByType<XROrigin>(); head = rig.Camera.transform;
            rig.transform.position += Vector3.up * (match.FieldCenter.y + 13f - head.position.y);
            redBot = match.Players.First(p => !p.IsHuman && p.Team == QTeam.Red && p.Role == QRole.Chaser);
            foreach (var ai in UnityEngine.Object.FindObjectsByType<QuidditchBot>())
                if (ai.GetComponent<QuidditchPlayer>() != redBot) ai.enabled = false;
            foreach (var player in match.Players.Where(p => !p.IsHuman && p != redBot))
                player.transform.position = head.position - head.forward * 25f;
            redBot.transform.position = head.position + head.forward * 12f - Vector3.up * 0.55f;
            ball = match.Quaffle; grab = ball.GetComponent<XRGrabInteractable>();
            manager = UnityEngine.Object.FindAnyObjectByType<XRInteractionManager>();
            firstHand = MatchValidationHands.Active(rig)[0];
            ball.Throw(firstHand.transform.position + Vector3.forward * 0.3f, Vector3.zero, null, null);
            manager.SelectEnter((IXRSelectInteractor)firstHand, (IXRSelectInteractable)grab);
            controls = UnityEngine.Object.FindAnyObjectByType<QuidditchChaserControls>();
            Check(controls.FindTarget() == redBot && controls.TryPass(), "Live teammate pass did not launch");
            var passDeadline = DateTime.UtcNow.AddSeconds(5);
            while (ball.Holder != redBot && DateTime.UtcNow < passDeadline) await Task.Delay(25);
            Check(ball.Holder == redBot, "Live teammate could not receive player pass");
            Debug.Log("[Chaser] PASS: real teammate caught the player's assisted pass in live physics.");

            // Let the real bot finish an actual penalty without injected transitions.
            match = await Fresh();
            Begin(match);
            ParkBludgers(match);
            ball = match.Quaffle;
            redBot = match.Players.First(p => !p.IsHuman && p.Team == QTeam.Red && p.Role == QRole.Chaser);
            greenRing = match.HoopsOf(QTeam.Green).First();
            ball.Throw(greenRing.transform.position - greenRing.transform.forward, Vector3.zero, null, null);
            ball.Carry(redBot);
            At(ball, greenRing.transform.position + greenRing.transform.forward);
            Call(match, "CheckQuaffle");
            Check(match.IsPenalty, "Live bot penalty not entered");
            Time.timeScale = 3f;
            var deadline = DateTime.UtcNow.AddSeconds(18);
            while (match != null && match.IsPenalty && DateTime.UtcNow < deadline)
                await Task.Delay(150);
            Time.timeScale = 1f;
            Check(match != null && !match.IsPenalty && !match.IsFinished, "Live bot penalty stalled");
            Check(match.Players.All(p => QuidditchGoalRules.Finite(p.BodyPoint)), "Invalid bot positions");
            Debug.Log("[Chaser] PASS ALL: real bot penalty completed autonomously; deterministic rules, XRI possession, passes and restarts passed.");
        }
        catch (Exception e) { Debug.LogException(e); }
        finally
        {
            Time.timeScale = 1f;
            VRPreferences.SeatOffset = oldSeat;
            if (EditorApplication.isPlaying)
            {
                var setup = UnityEngine.Object.FindAnyObjectByType<VRSetupMenu>();
                if (VRSetupMenu.IsOpen && setup != null) setup.Complete();
                var load = SceneManager.LoadSceneAsync("Level5");
                while (!load.isDone) await Task.Delay(50);
            }
            _running = false;
        }
    }
}
#endif
