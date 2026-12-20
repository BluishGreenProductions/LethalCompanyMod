using BGPTweaks.State;
using HarmonyLib;
using UnityEngine;

namespace BGPTweaks.Patches.Difficulty;

/// <summary>
/// Replaces vanilla death penalty calculation with separate configurable percentages
/// for unrecovered vs. recovered bodies (both allowing 0%).
/// </summary>
[HarmonyPatch(typeof(HUDManager), nameof(HUDManager.ApplyPenalty))]
internal static class DeathPenaltyPatch
{
    [HarmonyPrefix]
    private static bool Prefix(HUDManager __instance, int playersDead, int bodiesInsured)
    {
        var terminal = Object.FindObjectOfType<Terminal>();
        if (terminal == null)
            return true;

        int deadCount = Mathf.Max(0, playersDead);
        int recovered = Mathf.Clamp(bodiesInsured, 0, deadCount);
        int unrecovered = Mathf.Max(0, deadCount - recovered);

        float unrecPct = Mathf.Clamp(LobbySettings.Current.DeathPenaltyUnrecoveredPercent, 0f, 100f);
        float recPct = Mathf.Clamp(LobbySettings.Current.DeathPenaltyRecoveredPercent, 0f, 100f);
        float totalPct = Mathf.Clamp(unrecovered * unrecPct + recovered * recPct, 0f, 100f);

        int creditsBefore = terminal.groupCredits;
        int deduction = totalPct <= 0f ? 0 : Mathf.RoundToInt(creditsBefore * (totalPct / 100f));
        terminal.groupCredits = Mathf.Clamp(creditsBefore - deduction, 0, 10_000_000);
        int actualDue = Mathf.Max(0, creditsBefore - terminal.groupCredits);

        if (__instance.statsUIElements != null)
        {
            if (__instance.statsUIElements.penaltyAddition != null)
            {
                __instance.statsUIElements.penaltyAddition.text =
                    $"{deadCount} casualties: -{totalPct:0.#}%\n({recovered} bodies recovered)";
            }

            if (__instance.statsUIElements.penaltyTotal != null)
            {
                __instance.statsUIElements.penaltyTotal.text = $"DUE: ${actualDue}";
            }
        }

        Plugin.Log?.LogInfo(
            $"[Difficulty] Applied death penalty: dead={deadCount}, recovered={recovered}, " +
            $"unrecPct={unrecPct:0.#}%, recPct={recPct:0.#}%, totalPct={totalPct:0.#}%, " +
            $"due=${actualDue}, remaining=${terminal.groupCredits}.");

        return false;
    }
}
