using HarmonyLib;

namespace BGPTweaks.Patches;

/// <summary>
/// Minimal smoke-test Harmony patch confirming that publicized Assembly-CSharp types
/// and runtime patching work without changing any game behavior yet.
/// </summary>
[HarmonyPatch(typeof(MenuManager), nameof(MenuManager.Start))]
internal static class MenuStartupPatch
{
    [HarmonyPostfix]
    private static void Postfix(MenuManager __instance)
    {
        if (__instance.isInitScene)
            return;

        Plugin.Log.LogInfo("Main menu loaded (MenuManager.Start).");
    }
}
