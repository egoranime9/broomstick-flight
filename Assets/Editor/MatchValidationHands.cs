#if UNITY_EDITOR
using System;
using System.Linq;
using System.Threading.Tasks;
using UnityEngine.XR.Interaction.Toolkit.Interactors;
using Unity.XR.CoreUtils;

/// <summary>Ждём активные контроллеры после загрузки сцены: XRI меняет режим ввода асинхронно.</summary>
public static class MatchValidationHands
{
    public static NearFarInteractor[] Active(XROrigin rig) => rig.GetComponentsInChildren<NearFarInteractor>(true)
        .Where(h => h.isActiveAndEnabled).ToArray();
    public static async Task Ready(XROrigin rig)
    {
        var deadline = DateTime.UtcNow.AddSeconds(3);
        while (Active(rig).Length < 2 && DateTime.UtcNow < deadline) await Task.Delay(25);
        if (Active(rig).Length < 2) throw new Exception("[XR Fixture] Two active hand interactors are required for hand tests.");
    }
}
#endif
