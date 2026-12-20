using System.Collections;
using GameNetcodeStuff;
using HarmonyLib;
using UnityEngine;

namespace BGPTweaks.Patches.PlayerUI;

/// <summary>
/// Shared raycast and auto-swap eligibility logic used by both <see cref="AutoSwapScrapPatch"/>
/// and <see cref="BGPTweaks.UI.CenterDotUI"/> so the swap icon and grab behavior always match.
/// </summary>
internal static class AutoSwapHelper
{
    private const int PhysicsPropLayer = 8;
    private const int LinecastMask = 1073741824;

    public static GrabbableObject? GetHoveredGrabbable(PlayerControllerB? player)
    {
        if (player == null ||
            player.gameplayCamera == null ||
            player.isPlayerDead ||
            player.inSpecialInteractAnimation ||
            player.inTerminalMenu ||
            player.inSpecialMenu ||
            player.isGrabbingObjectAnimation)
        {
            return null;
        }

        var camTransform = player.gameplayCamera.transform;
        var ray = new Ray(camTransform.position, camTransform.forward);
        if (!Physics.Raycast(ray, out var hit, player.grabDistance, player.interactableObjectsMask))
            return null;

        var collider = hit.collider;
        if (collider == null)
            return null;

        if (collider.gameObject.layer != PhysicsPropLayer && !collider.CompareTag("PhysicsProp"))
            return null;

        if (player.sinkingValue >= 0.73f)
            return null;

        if (Physics.Linecast(
                camTransform.position,
                collider.transform.position + Vector3.up * 0.16f,
                LinecastMask,
                QueryTriggerInteraction.Ignore))
        {
            return null;
        }

        var obj = collider.transform.gameObject.GetComponent<GrabbableObject>();
        if (obj == null ||
            !obj.grabbable ||
            obj.isHeld ||
            obj.isPocketed ||
            obj.NetworkObject == null ||
            !obj.NetworkObject.IsSpawned)
        {
            return null;
        }

        if (GameNetworkManager.Instance != null &&
            !GameNetworkManager.Instance.gameHasStarted &&
            obj.itemProperties != null &&
            !obj.itemProperties.canBeGrabbedBeforeGameStart &&
            (StartOfRound.Instance == null || StartOfRound.Instance.testRoom == null))
        {
            return null;
        }

        return obj;
    }

    public static bool TryFindAutoSwapTarget(
        PlayerControllerB? player,
        out GrabbableObject? hoveredScrap,
        out int swapSlot)
    {
        hoveredScrap = null;
        swapSlot = -1;

        if (player == null || Plugin.ModConfig == null || !Plugin.ModConfig.AutoSwapLowestScrap.Value)
            return false;

        var hovered = GetHoveredGrabbable(player);
        if (hovered == null || hovered.itemProperties == null || !hovered.itemProperties.isScrap)
            return false;

        // Only auto-swap when there is no empty slot available for this item.
        if (player.FirstEmptyItemSlot(hovered) != -1)
            return false;

        var slots = player.ItemSlots;
        if (slots == null || slots.Length == 0)
            return false;

        if (player.twoHanded)
        {
            int curSlot = player.currentItemSlot;
            if (curSlot < 0 || curSlot >= slots.Length)
                return false;

            var held = slots[curSlot];
            if (held == null || held.itemProperties == null || !held.itemProperties.isScrap)
                return false;

            if (hovered.scrapValue <= held.scrapValue)
                return false;

            hoveredScrap = hovered;
            swapSlot = curSlot;
            return true;
        }

        int bestSlot = -1;
        int lowestValue = int.MaxValue;

        for (int i = 0; i < slots.Length; i++)
        {
            var item = slots[i];
            if (item == null || item.itemProperties == null || !item.itemProperties.isScrap)
                continue;

            if (item.scrapValue < lowestValue)
            {
                lowestValue = item.scrapValue;
                bestSlot = i;
            }
        }

        if (bestSlot == -1 || hovered.scrapValue <= lowestValue)
            return false;

        hoveredScrap = hovered;
        swapSlot = bestSlot;
        return true;
    }
}

/// <summary>
/// When the player's inventory is full and they attempt to pick up a strictly higher-value
/// scrap item, swaps out the lowest-value held scrap item automatically.
/// </summary>
[HarmonyPatch(typeof(PlayerControllerB), nameof(PlayerControllerB.BeginGrabObject))]
internal static class AutoSwapScrapPatch
{
    private static bool _isSwapping;

    [HarmonyPrefix]
    private static bool Prefix(PlayerControllerB __instance)
    {
        if (_isSwapping || !__instance.IsOwner)
            return true;

        if (!AutoSwapHelper.TryFindAutoSwapTarget(__instance, out var targetScrap, out int swapSlot))
            return true;

        __instance.StartCoroutine(PerformAutoSwap(__instance, targetScrap!, swapSlot));
        return false;
    }

    private static IEnumerator PerformAutoSwap(PlayerControllerB player, GrabbableObject targetScrap, int swapSlot)
    {
        _isSwapping = true;
        try
        {
            if (player.currentItemSlot != swapSlot)
            {
                player.SwitchToItemSlot(swapSlot);
                player.SwitchToSlotServerRpc(swapSlot);
            }

            player.DiscardHeldObject();

            float elapsed = 0f;
            const float timeoutSeconds = 0.35f;
            while (elapsed < timeoutSeconds &&
                   player != null &&
                   !player.isPlayerDead &&
                   swapSlot >= 0 &&
                   swapSlot < player.ItemSlots.Length &&
                   (player.ItemSlots[swapSlot] != null || player.isGrabbingObjectAnimation))
            {
                elapsed += Time.deltaTime;
                yield return null;
            }

            if (player != null &&
                !player.isPlayerDead &&
                targetScrap != null &&
                !targetScrap.isHeld &&
                player.FirstEmptyItemSlot(targetScrap) != -1)
            {
                player.BeginGrabObject();
            }
        }
        finally
        {
            _isSwapping = false;
        }
    }
}
