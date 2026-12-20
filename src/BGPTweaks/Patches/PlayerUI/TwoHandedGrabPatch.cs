using System.Collections;
using GameNetcodeStuff;
using HarmonyLib;
using UnityEngine;

namespace BGPTweaks.Patches.PlayerUI;

/// <summary>
/// Allows players who are already holding a two-handed item to still pick up
/// one-handed items from the ground if they have an empty inventory slot,
/// then automatically re-equips the held two-handed item and restores the
/// two-handed state so hands remain properly occupied.
/// </summary>
[HarmonyPatch(typeof(PlayerControllerB))]
internal static class TwoHandedGrabPatch
{
    private sealed class GrabWhileTwoHandedState
    {
        public int PrevSlot;
        public GrabbableObject? PrevItem;
    }

    [HarmonyPatch(nameof(PlayerControllerB.BeginGrabObject))]
    [HarmonyPrefix]
    private static void AllowOneHandedGrabPrefix(PlayerControllerB __instance, out GrabWhileTwoHandedState? __state)
    {
        __state = null;

        if (!__instance.IsOwner || !__instance.twoHanded || __instance.isGrabbingObjectAnimation)
            return;

        var hovered = AutoSwapHelper.GetHoveredGrabbable(__instance);
        if (hovered == null || hovered.itemProperties == null || hovered.itemProperties.twoHanded)
            return;

        if (__instance.FirstEmptyItemSlot(hovered) == -1)
            return;

        int prevSlot = __instance.currentItemSlot;
        var slots = __instance.ItemSlots;
        var prevItem = __instance.currentlyHeldObjectServer;
        if (slots == null ||
            prevSlot < 0 ||
            prevSlot >= slots.Length ||
            prevItem == null ||
            slots[prevSlot] != prevItem ||
            prevItem.itemProperties == null ||
            !prevItem.itemProperties.twoHanded)
        {
            return;
        }

        __instance.twoHanded = false;
        __state = new GrabWhileTwoHandedState
        {
            PrevSlot = prevSlot,
            PrevItem = prevItem
        };
    }

    [HarmonyPatch(nameof(PlayerControllerB.BeginGrabObject))]
    [HarmonyPostfix]
    private static void RestoreTwoHandedPostfix(PlayerControllerB __instance, GrabWhileTwoHandedState? __state)
    {
        if (__state == null)
            return;

        if (__instance.isGrabbingObjectAnimation && __instance.currentlyGrabbingObject != null)
        {
            __instance.StartCoroutine(RestoreTwoHandedAfterGrab(__instance, __state.PrevSlot, __state.PrevItem));
        }
        else
        {
            __instance.twoHanded = true;
        }
    }

    private static IEnumerator RestoreTwoHandedAfterGrab(
        PlayerControllerB player,
        int prevSlot,
        GrabbableObject? prevItem)
    {
        float elapsed = 0f;
        const float timeoutSeconds = 1.2f;
        while (elapsed < timeoutSeconds && player != null && !player.isPlayerDead && player.isGrabbingObjectAnimation)
        {
            elapsed += Time.deltaTime;
            yield return null;
        }

        if (player == null ||
            player.isPlayerDead ||
            prevItem == null ||
            player.ItemSlots == null ||
            prevSlot < 0 ||
            prevSlot >= player.ItemSlots.Length ||
            player.ItemSlots[prevSlot] != prevItem)
        {
            yield break;
        }

        if (player.currentItemSlot != prevSlot)
        {
            player.SwitchToItemSlot(prevSlot);
            player.SwitchToSlotServerRpc(prevSlot);
        }

        player.twoHanded = true;
        player.twoHandedAnimation = prevItem.itemProperties != null && prevItem.itemProperties.twoHandedAnimation;

        var hud = HUDManager.Instance;
        if (hud != null)
        {
            if (hud.holdingTwoHandedItem != null)
            {
                hud.holdingTwoHandedItem.enabled = true;
            }

            if (hud.Inventory != null)
            {
                hud.PingHUDElement(hud.Inventory, 0.1f, 0.13f, 0.13f);
            }
        }
    }

    [HarmonyPatch(nameof(PlayerControllerB.SetHoverTipAndCurrentInteractTrigger))]
    [HarmonyPostfix]
    private static void ShowSecondTwoHandedTip(PlayerControllerB __instance)
    {
        if (!__instance.IsOwner || !__instance.twoHanded || __instance.inSpecialMenu || __instance.cursorTip == null)
            return;

        var hovered = AutoSwapHelper.GetHoveredGrabbable(__instance);
        if (hovered != null &&
            hovered.itemProperties != null &&
            hovered.itemProperties.twoHanded &&
            __instance.FirstEmptyItemSlot(hovered) != -1)
        {
            __instance.cursorTip.text = "Hands full (holding 2H)";
        }
    }
}
