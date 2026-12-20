using BGPTweaks.UI;
using HarmonyLib;

namespace BGPTweaks.Patches.PlayerUI;

/// <summary>
/// Attaches BGPTweaks' HUD overlays whenever the game HUD initializes, keeps the
/// clock visible while the local player is inside the ship, and refreshes the
/// Deadline monitor's "On Ship" line whenever quota text updates.
/// </summary>
[HarmonyPatch]
internal static class HudInitPatch
{
    [HarmonyPatch(typeof(HUDManager), nameof(HUDManager.Start))]
    [HarmonyPostfix]
    private static void OnHudStart(HUDManager __instance)
    {
        CenterDotUI.Attach(__instance);
        InventoryValueUI.Attach(__instance);
        ShipScrapHudUI.Attach(__instance);
        ShipStorageUI.Attach(__instance);
        BunkSleepOverlayUI.Attach(__instance);

        Plugin.Log?.LogInfo("[PlayerUI] Attached CenterDotUI, InventoryValueUI, ShipScrapHudUI, ShipStorageUI, and BunkSleepOverlayUI.");
    }

    [HarmonyPatch(typeof(HUDManager), nameof(HUDManager.SetClockVisible))]
    [HarmonyPrefix]
    private static void KeepClockVisibleInShip(ref bool visible)
    {
        if (visible || Plugin.ModConfig == null || !Plugin.ModConfig.ShowShipScrapByClock.Value)
            return;

        var player = GameNetworkManager.Instance?.localPlayerController;
        if (player != null && player.isInHangarShipRoom && !player.isPlayerDead)
        {
            visible = true;
        }
    }

    [HarmonyPatch(typeof(TimeOfDay), nameof(TimeOfDay.UpdateProfitQuotaCurrentTime))]
    [HarmonyPostfix]
    private static void OnDeadlineMonitorUpdated()
    {
        ShipScrapHudUI.RefreshMonitorNow();
    }
}
