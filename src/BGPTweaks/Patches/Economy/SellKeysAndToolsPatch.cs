using System.Collections.Generic;
using BGPTweaks.Patches.Dev;
using BGPTweaks.State;
using HarmonyLib;
using UnityEngine;

namespace BGPTweaks.Patches.Economy;

/// <summary>
/// Tracks exact sale-adjusted terminal purchase prices for tools, persists them per save via ES3,
/// and allows selling keys (default $3) and purchased tools (default 50% of actual price paid)
/// at the Company desk with the daily buying rate applied — without flipping itemProperties.isScrap.
/// </summary>
[HarmonyPatch]
internal static class SellKeysAndToolsPatch
{
    private const int VanillaExtraSellableItemId = 14; // Mirrors vanilla DepositItemsDesk.SellItemsOnServer

    private sealed class DropshipSnapshot
    {
        public readonly List<int> DeliveredIds = new();
        public readonly HashSet<ulong> ExistingNetIds = new();
    }

    [HarmonyPatch(typeof(Terminal), nameof(Terminal.BuyItemsServerRpc))]
    [HarmonyPrefix]
    private static void RecordOrderCountBeforeBuy(Terminal __instance, out int __state)
    {
        __state = __instance.orderedItemsFromTerminal != null
            ? __instance.orderedItemsFromTerminal.Count
            : 0;
    }

    [HarmonyPatch(typeof(Terminal), nameof(Terminal.BuyItemsServerRpc))]
    [HarmonyPostfix]
    private static void RecordPurchasedToolPrices(Terminal __instance, int __state)
    {
        if (!__instance.IsServer || __instance.orderedItemsFromTerminal == null || __instance.buyableItemsList == null)
            return;

        for (int i = __state; i < __instance.orderedItemsFromTerminal.Count; i++)
        {
            int itemId = __instance.orderedItemsFromTerminal[i];
            if (itemId < 0 || itemId >= __instance.buyableItemsList.Length)
                continue;

            var itemAsset = __instance.buyableItemsList[itemId];
            if (itemAsset == null)
                continue;

            int basePrice = itemAsset.creditsWorth;
            int rawSale = (__instance.itemSalesPercentages != null && itemId < __instance.itemSalesPercentages.Length)
                ? __instance.itemSalesPercentages[itemId]
                : 100;

            // In vanilla Terminal.SetItemSales, 100 means full price (0 means uninitialized/full price).
            float saleMult = (rawSale <= 0 || rawSale > 100) ? 1f : (rawSale / 100f);
            int paidPrice = Mathf.RoundToInt(basePrice * saleMult);

            PurchasedToolTracker.EnqueuePurchase(itemId, paidPrice);
            Plugin.Log?.LogInfo(
                $"[Economy] Recorded terminal purchase: itemId={itemId} ({itemAsset.itemName}), paid=${paidPrice} (base=${basePrice}, salePct={rawSale}).");
        }
    }

    [HarmonyPatch(typeof(ItemDropship), nameof(ItemDropship.OpenShipDoorsOnServer))]
    [HarmonyPrefix]
    private static void SnapshotDropshipBeforeSpawn(ItemDropship __instance, out DropshipSnapshot? __state)
    {
        __state = null;
        if (!__instance.IsServer || !__instance.shipLanded || __instance.shipDoorsOpened)
            return;

        if (__instance.itemsToDeliver == null || __instance.itemsToDeliver.Count == 0)
            return;

        var snapshot = new DropshipSnapshot();
        snapshot.DeliveredIds.AddRange(__instance.itemsToDeliver);

        var propsParent = __instance.playersManager != null ? __instance.playersManager.propsContainer : null;
        if (propsParent != null)
        {
            foreach (var obj in propsParent.GetComponentsInChildren<GrabbableObject>(true))
            {
                if (obj != null && obj.NetworkObject != null)
                {
                    snapshot.ExistingNetIds.Add(obj.NetworkObjectId);
                }
            }
        }

        __state = snapshot;
    }

    [HarmonyPatch(typeof(ItemDropship), nameof(ItemDropship.OpenShipDoorsOnServer))]
    [HarmonyPostfix]
    private static void BindSpawnedToolPrices(ItemDropship __instance, DropshipSnapshot? __state)
    {
        if (__state == null || __state.DeliveredIds.Count == 0 || !__instance.IsServer)
            return;

        var terminal = __instance.terminalScript != null
            ? __instance.terminalScript
            : Object.FindObjectOfType<Terminal>();
        var propsParent = __instance.playersManager != null ? __instance.playersManager.propsContainer : null;

        if (terminal == null || terminal.buyableItemsList == null || propsParent == null)
            return;

        var remainingIds = new List<int>(__state.DeliveredIds);
        foreach (var obj in propsParent.GetComponentsInChildren<GrabbableObject>(true))
        {
            if (obj == null || obj.itemProperties == null || obj.NetworkObject == null)
                continue;

            if (__state.ExistingNetIds.Contains(obj.NetworkObjectId))
                continue;

            int matchIndex = -1;
            for (int i = 0; i < remainingIds.Count; i++)
            {
                int id = remainingIds[i];
                if (id >= 0 && id < terminal.buyableItemsList.Length &&
                    terminal.buyableItemsList[id] == obj.itemProperties)
                {
                    matchIndex = i;
                    break;
                }
            }

            if (matchIndex < 0)
                continue;

            int matchedId = remainingIds[matchIndex];
            remainingIds.RemoveAt(matchIndex);

            int paidPrice = PurchasedToolTracker.TryDequeuePurchase(matchedId, out int tracked)
                ? tracked
                : obj.itemProperties.creditsWorth;

            PurchasedToolTracker.RecordSpawnedToolPrice(obj.NetworkObjectId, paidPrice);
            Plugin.Log?.LogInfo(
                $"[Economy] Bound paidPrice=${paidPrice} to delivered tool '{obj.itemProperties.itemName}' (netId={obj.NetworkObjectId}).");
        }
    }

    [HarmonyPatch(typeof(GameNetworkManager), nameof(GameNetworkManager.SaveItemsInShip))]
    [HarmonyPostfix]
    private static void SaveToolPaidPrices(GameNetworkManager __instance)
    {
        if (!__instance.isHostingGame || TestingSaveSlotPatch.IsTestingSaveActive())
            return;

        string saveFile = __instance.currentSaveFileName;
        if (string.IsNullOrEmpty(saveFile))
            return;

        var sor = StartOfRound.Instance;
        if (sor == null || sor.allItemsList == null || sor.allItemsList.itemsList == null)
            return;

        // Collect all items matching GameNetworkManager.SaveItemsInShip's exact filter & iteration order.
        var allProps = Object.FindObjectsByType<GrabbableObject>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
        var prices = new List<int>();
        var itemsList = sor.allItemsList.itemsList;

        for (int i = 0; i < allProps.Length; i++)
        {
            var obj = allProps[i];
            if (obj == null || obj.itemProperties == null || obj.deactivated || obj.itemProperties.spawnPrefab == null || obj.itemUsedUp)
                continue;

            // Only items actually included by SaveItemsInShip.
            if (!obj.isInElevator && !obj.isInShipRoom)
                continue;

            if (!itemsList.Contains(obj.itemProperties))
                continue;

            if (obj.NetworkObject != null && PurchasedToolTracker.TryGetPaidPrice(obj.NetworkObjectId, out int paid))
            {
                prices.Add(paid);
            }
            else
            {
                prices.Add(-1);
            }
        }

        if (ES3.KeyExists("shipGrabbableItemIDs", saveFile))
        {
            var savedIds = ES3.Load<int[]>("shipGrabbableItemIDs", saveFile);
            if (savedIds != null && savedIds.Length != prices.Count)
            {
                Plugin.Log?.LogWarning(
                    $"[Economy] Saved tool price array count ({prices.Count}) did not match shipGrabbableItemIDs ({savedIds.Length}); skipping paid-price persistence for this save.");
                return;
            }
        }

        PurchasedToolTracker.SaveToFile(saveFile, prices.ToArray());
    }

    [HarmonyPatch(typeof(StartOfRound), nameof(StartOfRound.LoadShipGrabbableItems))]
    [HarmonyPrefix]
    private static void SnapshotBeforeLoadShipItems(out HashSet<ulong>? __state)
    {
        __state = null;
        var gnm = GameNetworkManager.Instance;
        if (gnm == null || !gnm.isHostingGame || TestingSaveSlotPatch.IsTestingSaveActive())
            return;

        var existing = new HashSet<ulong>();
        foreach (var obj in Object.FindObjectsByType<GrabbableObject>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
        {
            if (obj != null && obj.NetworkObject != null)
            {
                existing.Add(obj.NetworkObjectId);
            }
        }

        __state = existing;
    }

    [HarmonyPatch(typeof(StartOfRound), nameof(StartOfRound.LoadShipGrabbableItems))]
    [HarmonyPostfix]
    private static void RestoreToolPaidPrices(HashSet<ulong>? __state)
    {
        if (__state == null)
            return;

        var gnm = GameNetworkManager.Instance;
        if (gnm == null || !gnm.isHostingGame)
            return;

        var savedPrices = PurchasedToolTracker.LoadFromFile(gnm.currentSaveFileName);
        if (savedPrices == null || savedPrices.Length == 0)
            return;

        var spawned = new List<GrabbableObject>();
        foreach (var obj in Object.FindObjectsByType<GrabbableObject>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
        {
            if (obj != null && obj.NetworkObject != null && !__state.Contains(obj.NetworkObjectId))
            {
                spawned.Add(obj);
            }
        }

        if (spawned.Count != savedPrices.Length)
        {
            Plugin.Log?.LogWarning(
                $"[Economy] Loaded tool price count ({savedPrices.Length}) did not match spawned ship items ({spawned.Count}); falling back to base creditsWorth.");
            return;
        }

        // FindObjectsByType returns newest last / scene order; match indices conservatively only when counts agree.
        int restoredCount = 0;
        for (int i = 0; i < spawned.Count; i++)
        {
            int paid = savedPrices[i];
            if (paid >= 0 && spawned[i].NetworkObject != null)
            {
                PurchasedToolTracker.RecordSpawnedToolPrice(spawned[i].NetworkObjectId, paid);
                restoredCount++;
            }
        }

        if (restoredCount > 0)
        {
            Plugin.Log?.LogInfo($"[Economy] Restored {restoredCount} tracked tool paid price(s) from save.");
        }
    }

    [HarmonyPatch(typeof(DepositItemsDesk), nameof(DepositItemsDesk.SellItemsOnServer))]
    [HarmonyPrefix]
    private static bool SellItemsWithKeysAndTools(DepositItemsDesk __instance)
    {
        if (!__instance.IsServer || !LobbySettings.Current.EnableKeyAndToolSelling)
            return true;

        __instance.inSellingItemsAnimation = true;

        var terminal = Object.FindObjectOfType<Terminal>();
        float buyingRate = StartOfRound.Instance != null ? StartOfRound.Instance.companyBuyingRate : 1f;

        int totalBase = 0;
        int keysSold = 0;
        int toolsSold = 0;

        if (__instance.itemsOnCounter != null)
        {
            for (int i = 0; i < __instance.itemsOnCounter.Count; i++)
            {
                var item = __instance.itemsOnCounter[i];
                if (item == null || item.itemProperties == null)
                    continue;

                if (item.itemProperties.isScrap || item.itemProperties.itemId == VanillaExtraSellableItemId)
                {
                    totalBase += item.scrapValue;
                }
                else if (item is KeyItem)
                {
                    totalBase += LobbySettings.Current.KeySellValue;
                    keysSold++;
                }
                else if (IsPurchasedTool(item, terminal))
                {
                    int paidPrice = (item.NetworkObject != null &&
                                     PurchasedToolTracker.TryGetPaidPrice(item.NetworkObjectId, out int tracked))
                        ? tracked
                        : item.itemProperties.creditsWorth;

                    int sellBase = Mathf.RoundToInt(paidPrice * LobbySettings.Current.ToolSellValueMultiplier);
                    totalBase += sellBase;
                    toolsSold++;

                    if (item.NetworkObject != null)
                    {
                        PurchasedToolTracker.Remove(item.NetworkObjectId);
                    }
                }
            }
        }

        int profit = (int)(totalBase * buyingRate);

        if (terminal != null)
        {
            terminal.groupCredits += profit;
            __instance.SellItemsClientRpc(profit, terminal.groupCredits, __instance.itemsOnCounterAmount, buyingRate);
            __instance.SellAndDisplayItemProfits(profit, terminal.groupCredits);
        }

        Plugin.Log?.LogInfo(
            $"[Economy] Sold {__instance.itemsOnCounterAmount} item(s) for ${profit} (base=${totalBase}, buyingRate={buyingRate:0.##}, keys={keysSold}, tools={toolsSold}).");

        return false;
    }

    private static bool IsPurchasedTool(GrabbableObject item, Terminal? terminal)
    {
        if (item.itemProperties == null)
            return false;

        if (item.NetworkObject != null && PurchasedToolTracker.TryGetPaidPrice(item.NetworkObjectId, out _))
            return true;

        if (terminal == null || terminal.buyableItemsList == null || item.itemProperties.creditsWorth <= 0)
            return false;

        for (int i = 0; i < terminal.buyableItemsList.Length; i++)
        {
            if (terminal.buyableItemsList[i] == item.itemProperties)
                return true;
        }

        return false;
    }
}
