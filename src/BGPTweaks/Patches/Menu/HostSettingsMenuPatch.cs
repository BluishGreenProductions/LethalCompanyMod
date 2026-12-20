using BGPTweaks.UI;
using HarmonyLib;

namespace BGPTweaks.Patches.Menu;

/// <summary>
/// Attaches and manages the BGPTweaks difficulty &amp; preset panel on the Main Menu Host screen.
/// </summary>
[HarmonyPatch(typeof(MenuManager))]
internal static class HostSettingsMenuPatch
{
    [HarmonyPatch(nameof(MenuManager.Start))]
    [HarmonyPostfix]
    private static void OnMenuStart(MenuManager __instance)
    {
        if (__instance.isInitScene)
            return;

        HostSettingsUI.Attach(__instance);
    }

    [HarmonyPatch(nameof(MenuManager.ClickHostButton))]
    [HarmonyPostfix]
    private static void OnClickHostButton()
    {
        HostSettingsUI.CurrentInstance?.ReloadFromConfig();
    }

    [HarmonyPatch(nameof(MenuManager.ConfirmHostButton))]
    [HarmonyPrefix]
    private static void OnConfirmHostButton()
    {
        if (HostSettingsUI.CurrentInstance == null)
            return;

        var committed = HostSettingsUI.CurrentInstance.CommitDraftToHostSettings();
        Plugin.Log?.LogInfo($"[HostMenu] Committed lobby settings: {committed.ToSummaryString()}");
    }
}
