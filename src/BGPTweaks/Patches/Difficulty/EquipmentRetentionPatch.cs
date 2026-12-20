using System.Collections.Generic;
using BGPTweaks.State;
using GameNetcodeStuff;
using HarmonyLib;
using UnityEngine;

namespace BGPTweaks.Patches.Difficulty;

/// <summary>
/// Keeps non-scrap equipment (tools, keys, utility belt items, etc.) across player death
/// and restores them cleanly on revive when <see cref="LobbySettings.LoseEquipmentOnDeath"/> is false.
/// Scrap items continue to drop normally on death.
/// </summary>
[HarmonyPatch]
internal static class EquipmentRetentionPatch
{
    private sealed class RetainedState
    {
        public readonly List<(int SlotIndex, GrabbableObject Item)> KeptSlots = new();
        public GrabbableObject? KeptUtilityItem;
    }

    private static bool IsEquipment(GrabbableObject? item)
    {
        return item != null && item.itemProperties != null && !item.itemProperties.isScrap;
    }

    private static void MarkRetainedInShip(GrabbableObject item)
    {
        item.PocketItem();
        item.EnableItemMeshes(false);
        item.isInShipRoom = true;
        item.isInElevator = true;

        if (item is BeltBagItem bag && bag.objectsInBag != null)
        {
            for (int i = 0; i < bag.objectsInBag.Count; i++)
            {
                var nested = bag.objectsInBag[i];
                if (nested != null)
                {
                    nested.isInShipRoom = true;
                    nested.isInElevator = true;
                }
            }
        }
    }

    [HarmonyPatch(typeof(PlayerControllerB), nameof(PlayerControllerB.DropAllHeldItems))]
    [HarmonyPrefix]
    private static void ProtectEquipmentBeforeDrop(
        PlayerControllerB __instance,
        bool disconnecting,
        out RetainedState? __state)
    {
        __state = null;

        if (LobbySettings.Current.LoseEquipmentOnDeath || disconnecting || !__instance.isPlayerDead)
            return;

        if (__instance.ItemSlots == null)
            return;

        RetainedState? state = null;

        for (int i = 0; i < __instance.ItemSlots.Length; i++)
        {
            var item = __instance.ItemSlots[i];
            if (!IsEquipment(item))
                continue;

            state ??= new RetainedState();
            state.KeptSlots.Add((i, item));

            __instance.ItemSlots[i] = null;
            if (__instance.currentlyHeldObjectServer == item)
                __instance.currentlyHeldObjectServer = null;
            if (__instance.currentlyHeldObject == item)
                __instance.currentlyHeldObject = null;

            MarkRetainedInShip(item);
        }

        if (IsEquipment(__instance.ItemOnlySlot))
        {
            state ??= new RetainedState();
            state.KeptUtilityItem = __instance.ItemOnlySlot;
            if (__instance.currentlyHeldObjectServer == __instance.ItemOnlySlot)
                __instance.currentlyHeldObjectServer = null;
            if (__instance.currentlyHeldObject == __instance.ItemOnlySlot)
                __instance.currentlyHeldObject = null;

            MarkRetainedInShip(__instance.ItemOnlySlot);
            __instance.ItemOnlySlot = null;
        }

        __state = state;
    }

    [HarmonyPatch(typeof(PlayerControllerB), nameof(PlayerControllerB.DropAllHeldItems))]
    [HarmonyPostfix]
    private static void RestoreProtectedEquipmentAfterDrop(
        PlayerControllerB __instance,
        RetainedState? __state)
    {
        if (__state == null || __instance.ItemSlots == null)
            return;

        var hud = HUDManager.Instance;
        int restoredCount = 0;

        for (int i = 0; i < __state.KeptSlots.Count; i++)
        {
            var (slotIndex, item) = __state.KeptSlots[i];
            if (item == null || slotIndex < 0 || slotIndex >= __instance.ItemSlots.Length)
                continue;

            __instance.ItemSlots[slotIndex] = item;
            item.isHeld = true;
            item.isPocketed = true;
            item.playerHeldBy = __instance;
            item.EnableItemMeshes(false);
            item.isInShipRoom = true;
            item.isInElevator = true;

            if (__instance.IsOwner && hud != null && hud.itemSlotIcons != null && slotIndex < hud.itemSlotIcons.Length)
            {
                var icon = hud.itemSlotIcons[slotIndex];
                if (icon != null && item.itemProperties != null)
                {
                    icon.sprite = item.itemProperties.itemIcon;
                    icon.enabled = true;
                }
            }

            restoredCount++;
        }

        if (__state.KeptUtilityItem != null)
        {
            var util = __state.KeptUtilityItem;
            __instance.ItemOnlySlot = util;
            util.isHeld = true;
            util.isPocketed = true;
            util.playerHeldBy = __instance;
            util.EnableItemMeshes(false);
            util.isInShipRoom = true;
            util.isInElevator = true;

            if (__instance.IsOwner && hud != null && hud.itemOnlySlotIcon != null && util.itemProperties != null)
            {
                hud.itemOnlySlotIcon.sprite = util.itemProperties.itemIcon;
                hud.itemOnlySlotIcon.enabled = true;
            }

            restoredCount++;
        }

        if (restoredCount > 0)
        {
            Plugin.Log?.LogInfo(
                $"[Difficulty] Retained {restoredCount} equipment item(s) on death for player '{__instance.playerUsername}'.");
        }
    }

    [HarmonyPatch(typeof(StartOfRound), nameof(StartOfRound.ReviveDeadPlayers))]
    [HarmonyPrefix]
    private static void SnapshotDeadPlayers(StartOfRound __instance, out List<PlayerControllerB>? __state)
    {
        __state = null;
        if (LobbySettings.Current.LoseEquipmentOnDeath || __instance.allPlayerScripts == null)
            return;

        var deadPlayers = new List<PlayerControllerB>();
        for (int i = 0; i < __instance.allPlayerScripts.Length; i++)
        {
            var p = __instance.allPlayerScripts[i];
            if (p != null && p.isPlayerDead)
            {
                deadPlayers.Add(p);
            }
        }

        if (deadPlayers.Count > 0)
            __state = deadPlayers;
    }

    [HarmonyPatch(typeof(StartOfRound), nameof(StartOfRound.ReviveDeadPlayers))]
    [HarmonyPostfix]
    private static void RestoreEquipmentUIOnRevive(List<PlayerControllerB>? __state)
    {
        if (LobbySettings.Current.LoseEquipmentOnDeath || __state == null || __state.Count == 0)
            return;

        var hud = HUDManager.Instance;

        for (int pIdx = 0; pIdx < __state.Count; pIdx++)
        {
            var player = __state[pIdx];
            if (player == null || player.ItemSlots == null)
                continue;

            float weight = 1f;
            int firstOccupiedSlot = -1;

            for (int s = 0; s < player.ItemSlots.Length; s++)
            {
                var item = player.ItemSlots[s];
                if (item != null && item.itemProperties != null)
                {
                    if (firstOccupiedSlot == -1)
                        firstOccupiedSlot = s;

                    item.isHeld = true;
                    item.playerHeldBy = player;
                    item.isInShipRoom = true;
                    item.isInElevator = true;
                    weight += Mathf.Clamp(item.itemProperties.weight - 1f, 0f, 100f);
                }

                if (player.IsOwner && hud != null && hud.itemSlotIcons != null && s < hud.itemSlotIcons.Length)
                {
                    var icon = hud.itemSlotIcons[s];
                    if (icon != null)
                    {
                        if (item != null && item.itemProperties != null)
                        {
                            icon.sprite = item.itemProperties.itemIcon;
                            icon.enabled = true;
                        }
                        else
                        {
                            icon.enabled = false;
                        }
                    }
                }
            }

            if (player.ItemOnlySlot != null && player.ItemOnlySlot.itemProperties != null)
            {
                var util = player.ItemOnlySlot;
                util.isHeld = true;
                util.playerHeldBy = player;
                util.isInShipRoom = true;
                util.isInElevator = true;
                weight += Mathf.Clamp(util.itemProperties.weight - 1f, 0f, 100f);

                if (player.IsOwner && hud != null && hud.itemOnlySlotIcon != null)
                {
                    hud.itemOnlySlotIcon.sprite = util.itemProperties.itemIcon;
                    hud.itemOnlySlotIcon.enabled = true;
                }
            }

            player.carryWeight = Mathf.Clamp(weight, 1f, 10f);

            if (player.IsOwner)
            {
                int cur = player.currentItemSlot;
                bool currentHasItem = cur >= 0 && cur < player.ItemSlots.Length && player.ItemSlots[cur] != null;

                if (currentHasItem)
                {
                    player.SwitchToItemSlot(cur);
                }
                else if (firstOccupiedSlot != -1)
                {
                    player.SwitchToItemSlot(firstOccupiedSlot);
                    player.SwitchToSlotServerRpc(firstOccupiedSlot);
                }

                hud?.UpdateWeightCounter();
            }
        }
    }
}
