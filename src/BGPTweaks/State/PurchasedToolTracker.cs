using System.Collections.Generic;
using UnityEngine;

namespace BGPTweaks.State;

/// <summary>
/// Tracks the exact sale-adjusted credit price paid for tools ordered through the Terminal
/// so Company desk refunds pay half of what was actually spent (persisted per save via ES3).
/// </summary>
public static class PurchasedToolTracker
{
    public const string SaveKey = "BGPTweaks_ToolPaidPrices";

    private static readonly Dictionary<int, Queue<int>> PendingOrders = new();
    private static readonly Dictionary<ulong, int> PaidPricesByNetId = new();

    public static void EnqueuePurchase(int buyableItemId, int paidPrice)
    {
        if (!PendingOrders.TryGetValue(buyableItemId, out var queue))
        {
            queue = new Queue<int>();
            PendingOrders[buyableItemId] = queue;
        }

        queue.Enqueue(Mathf.Max(0, paidPrice));
    }

    public static bool TryDequeuePurchase(int buyableItemId, out int paidPrice)
    {
        if (PendingOrders.TryGetValue(buyableItemId, out var queue) && queue.Count > 0)
        {
            paidPrice = queue.Dequeue();
            return true;
        }

        paidPrice = 0;
        return false;
    }

    public static void RecordSpawnedToolPrice(ulong networkObjectId, int paidPrice)
    {
        PaidPricesByNetId[networkObjectId] = Mathf.Max(0, paidPrice);
    }

    public static bool TryGetPaidPrice(ulong networkObjectId, out int paidPrice)
    {
        return PaidPricesByNetId.TryGetValue(networkObjectId, out paidPrice);
    }

    public static void Remove(ulong networkObjectId)
    {
        PaidPricesByNetId.Remove(networkObjectId);
    }

    public static void Clear()
    {
        PendingOrders.Clear();
        PaidPricesByNetId.Clear();
    }

    public static void SaveToFile(string saveFileName, int[] paidPricesBySavedItemIndex)
    {
        if (string.IsNullOrEmpty(saveFileName))
            return;

        bool hasAnyTrackedPrice = false;
        for (int i = 0; i < paidPricesBySavedItemIndex.Length; i++)
        {
            if (paidPricesBySavedItemIndex[i] >= 0)
            {
                hasAnyTrackedPrice = true;
                break;
            }
        }

        if (!hasAnyTrackedPrice)
        {
            if (ES3.KeyExists(SaveKey, saveFileName))
            {
                ES3.DeleteKey(SaveKey, saveFileName);
            }
            return;
        }

        ES3.Save(SaveKey, paidPricesBySavedItemIndex, saveFileName);
    }

    public static int[]? LoadFromFile(string saveFileName)
    {
        if (string.IsNullOrEmpty(saveFileName) || !ES3.KeyExists(SaveKey, saveFileName))
            return null;

        return ES3.Load<int[]>(SaveKey, saveFileName);
    }
}
