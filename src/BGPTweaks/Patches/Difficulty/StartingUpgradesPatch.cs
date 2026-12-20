using System;
using System.Collections.Generic;
using BGPTweaks.Patches.Dev;
using BGPTweaks.State;
using HarmonyLib;

namespace BGPTweaks.Patches.Difficulty;

/// <summary>
/// Grants host-selected functional ship upgrades (never decorative furniture or suits)
/// when starting a brand-new save or the 'Testing Only' slot.
/// </summary>
[HarmonyPatch(typeof(StartOfRound), nameof(StartOfRound.LoadUnlockables))]
internal static class StartingUpgradesPatch
{
    [HarmonyPostfix]
    private static void GrantStartingUpgrades(StartOfRound __instance)
    {
        if (!__instance.IsServer || __instance.isChallengeFile)
            return;

        if (__instance.unlockablesList == null || __instance.unlockablesList.unlockables == null)
            return;

        string saveFile = GameNetworkManager.Instance != null
            ? GameNetworkManager.Instance.currentSaveFileName ?? string.Empty
            : string.Empty;

        bool isNewSave =
            TestingSaveSlotPatch.IsTestingSaveActive() ||
            (!string.IsNullOrEmpty(saveFile) &&
             !ES3.KeyExists("UnlockedShipObjects", saveFile) &&
             !ES3.KeyExists("GroupCredits", saveFile));

        if (!isNewSave)
            return;

        var requested = LobbySettings.Current.StartingShipUpgrades;
        if (requested == null || requested.Count == 0)
            return;

        var allowed = new HashSet<string>(LobbySettings.FunctionalShipUpgrades, StringComparer.OrdinalIgnoreCase);
        var unlockables = __instance.unlockablesList.unlockables;
        var granted = new List<string>();

        for (int i = 0; i < requested.Count; i++)
        {
            string name = requested[i];
            if (string.IsNullOrWhiteSpace(name) || !allowed.Contains(name.Trim()))
                continue;

            for (int id = 0; id < unlockables.Count; id++)
            {
                var item = unlockables[id];
                if (item == null || string.IsNullOrEmpty(item.unlockableName))
                    continue;

                if (!string.Equals(item.unlockableName.Trim(), name.Trim(), StringComparison.OrdinalIgnoreCase))
                    continue;

                if (!item.hasBeenUnlockedByPlayer && !item.alreadyUnlocked)
                {
                    __instance.UnlockShipObject(id);
                    granted.Add(item.unlockableName);
                }
                break;
            }
        }

        if (granted.Count > 0)
        {
            Plugin.Log?.LogInfo($"[Difficulty] Granted {granted.Count} starting ship upgrade(s): {string.Join(", ", granted)}.");
        }
    }
}
