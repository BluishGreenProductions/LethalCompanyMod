using BGPTweaks.State;
using HarmonyLib;

namespace BGPTweaks.Patches.Difficulty;

/// <summary>
/// Overrides vanilla starting credits and starting profit quota for brand-new saves.
/// Both values are passed as ES3.Load default fallbacks by Lethal Company, so existing
/// saves keep their persisted balance and quota untouched.
/// </summary>
[HarmonyPatch]
internal static class StartingStatsPatch
{
    [HarmonyPatch(typeof(Terminal), nameof(Terminal.Start))]
    [HarmonyPrefix]
    private static void ApplyStartingCredits(Terminal __instance)
    {
        if (!__instance.IsServer)
            return;

        if (StartOfRound.Instance != null && StartOfRound.Instance.isChallengeFile)
            return;

        if (TimeOfDay.Instance == null || TimeOfDay.Instance.quotaVariables == null)
            return;

        int credits = LobbySettings.Current.StartingCredits;
        TimeOfDay.Instance.quotaVariables.startingCredits = credits;
        Plugin.Log?.LogInfo($"[Difficulty] Applied startingCredits=${credits} (applies to new saves only).");
    }

    [HarmonyPatch(typeof(StartOfRound), nameof(StartOfRound.SetTimeAndPlanetToSavedSettings))]
    [HarmonyPrefix]
    private static void ApplyStartingQuota(StartOfRound __instance)
    {
        if (!__instance.IsServer || __instance.isChallengeFile)
            return;

        if (TimeOfDay.Instance == null || TimeOfDay.Instance.quotaVariables == null)
            return;

        int quota = LobbySettings.Current.StartingQuota;
        TimeOfDay.Instance.quotaVariables.startingQuota = quota;
        Plugin.Log?.LogInfo($"[Difficulty] Applied startingQuota=${quota} (applies to new saves only).");
    }
}
