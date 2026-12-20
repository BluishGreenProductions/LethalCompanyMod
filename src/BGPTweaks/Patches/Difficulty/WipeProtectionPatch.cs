using System.Collections.Generic;
using System.Reflection.Emit;
using BGPTweaks.State;
using HarmonyLib;

namespace BGPTweaks.Patches.Difficulty;

/// <summary>
/// Prevents ship scrap from being despawned on a full party wipe when
/// <see cref="LobbySettings.LoseScrapOnWipe"/> is false.
/// </summary>
[HarmonyPatch(typeof(RoundManager), nameof(RoundManager.DespawnPropsAtEndOfRound))]
internal static class WipeProtectionPatch
{
    public static bool ShouldLoseScrapOnWipe(StartOfRound? instance)
    {
        return instance != null && instance.allPlayersDead && LobbySettings.Current.LoseScrapOnWipe;
    }

    [HarmonyTranspiler]
    private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
    {
        var allPlayersDeadField = AccessTools.Field(typeof(StartOfRound), nameof(StartOfRound.allPlayersDead));
        var helperMethod = AccessTools.Method(typeof(WipeProtectionPatch), nameof(ShouldLoseScrapOnWipe));

        int replaced = 0;
        foreach (var instruction in instructions)
        {
            if (instruction.opcode == OpCodes.Ldfld && Equals(instruction.operand, allPlayersDeadField))
            {
                yield return new CodeInstruction(OpCodes.Call, helperMethod);
                replaced++;
            }
            else
            {
                yield return instruction;
            }
        }

        if (replaced == 0)
        {
            Plugin.Log?.LogWarning(
                "[Difficulty] WipeProtectionPatch did not find StartOfRound.allPlayersDead in RoundManager.DespawnPropsAtEndOfRound!");
        }
    }
}
