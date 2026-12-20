using System;
using System.Collections;
using System.Collections.Generic;
using HarmonyLib;
using TMPro;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.UI;

namespace BGPTweaks.Patches.Dev;

/// <summary>
/// Adds a 4th "Testing Only" save file slot on the Host screen that always starts
/// a fresh game and never writes save data to disk.
/// </summary>
[HarmonyPatch]
internal static class TestingSaveSlotPatch
{
    public const int TestingSlotFileNum = 3;
    public const string TestingSlotFileName = "BGPTweaks_TestingSlot";

    public static bool IsTestingSaveActive()
    {
        var gnm = GameNetworkManager.Instance;
        if (gnm == null)
            return false;

        return gnm.currentSaveFileName == TestingSlotFileName || gnm.saveFileNum == TestingSlotFileNum;
    }

    private static void EnsureNoDiskFile()
    {
        try
        {
            if (ES3.FileExists(TestingSlotFileName))
            {
                ES3.DeleteFile(TestingSlotFileName);
                Plugin.Log?.LogInfo("[TestingSlot] Deleted leftover testing save file to guarantee a fresh start.");
            }
        }
        catch (Exception ex)
        {
            Plugin.Log?.LogWarning($"[TestingSlot] Failed to remove leftover testing save file: {ex.Message}");
        }
    }

    private static void EnsureFilesCompatibleCapacity(MenuManager menu)
    {
        if (menu.filesCompatible == null)
        {
            menu.filesCompatible = new bool[TestingSlotFileNum + 1];
        }
        else if (menu.filesCompatible.Length <= TestingSlotFileNum)
        {
            Array.Resize(ref menu.filesCompatible, TestingSlotFileNum + 1);
        }

        menu.filesCompatible[TestingSlotFileNum] = true;
    }

    [HarmonyPatch(typeof(MenuManager), nameof(MenuManager.Awake))]
    [HarmonyPostfix]
    private static void OnMenuAwake(MenuManager __instance)
    {
        if (Plugin.ModConfig == null || !Plugin.ModConfig.EnableTestingSaveSlot.Value)
            return;

        EnsureFilesCompatibleCapacity(__instance);
    }

    [HarmonyPatch(typeof(MenuManager), nameof(MenuManager.Start))]
    [HarmonyPostfix]
    private static void OnMenuStart(MenuManager __instance)
    {
        if (__instance.isInitScene)
            return;

        if (Plugin.ModConfig == null || !Plugin.ModConfig.EnableTestingSaveSlot.Value)
            return;

        EnsureFilesCompatibleCapacity(__instance);
        EnsureNoDiskFile();

        var existingSlots = UnityEngine.Object.FindObjectsOfType<SaveFileUISlot>(true);
        SaveFileUISlot? slot1 = null;
        SaveFileUISlot? slot2 = null;
        SaveFileUISlot? fallbackSlot = null;

        foreach (var slot in existingSlots)
        {
            if (slot.fileNum == TestingSlotFileNum)
                return; // Already created.

            if (slot.fileNum == 1)
                slot1 = slot;
            else if (slot.fileNum == 2)
                slot2 = slot;
            else if (slot.fileNum == 0)
                fallbackSlot = slot;
        }

        var templateSlot = slot2 ?? fallbackSlot;
        if (templateSlot == null)
        {
            Plugin.Log?.LogWarning("[TestingSlot] Could not find an existing SaveFileUISlot to clone.");
            return;
        }

        var parent = templateSlot.transform.parent;
        var clone = UnityEngine.Object.Instantiate(templateSlot.gameObject, parent);
        clone.name = "File4_TestingOnly";

        var slot4 = clone.GetComponent<SaveFileUISlot>();
        if (slot4 == null)
        {
            Plugin.Log?.LogWarning("[TestingSlot] Cloned object did not contain SaveFileUISlot.");
            UnityEngine.Object.Destroy(clone);
            return;
        }

        float expandStepY = 0f;
        var slot4Rect = clone.GetComponent<RectTransform>();
        var templateRect = templateSlot.GetComponent<RectTransform>();
        if (slot4Rect != null && templateRect != null)
        {
            slot4Rect.localScale = templateRect.localScale;
            slot4Rect.sizeDelta = templateRect.sizeDelta;

            if (parent.GetComponent<LayoutGroup>() == null)
            {
                // Measure against all sibling SaveFileUISlots (including Challenge Moon fileNum == -1).
                float lowestY = templateRect.anchoredPosition.y;
                foreach (var sibling in existingSlots)
                {
                    if (sibling == null || sibling.transform.parent != parent)
                        continue;

                    var siblingRect = sibling.GetComponent<RectTransform>();
                    if (siblingRect != null && siblingRect.anchoredPosition.y < lowestY)
                    {
                        lowestY = siblingRect.anchoredPosition.y;
                    }
                }

                var slot1Rect = slot1 != null ? slot1.GetComponent<RectTransform>() : null;
                float stepY = (slot1Rect != null && slot2 != null)
                    ? Mathf.Abs(slot1Rect.anchoredPosition.y - templateRect.anchoredPosition.y)
                    : (templateRect.rect.height + 6f);
                stepY = Mathf.Max(stepY, templateRect.rect.height + 4f);
                expandStepY = stepY;

                slot4Rect.anchoredPosition = new Vector2(templateRect.anchoredPosition.x, lowestY - stepY);
                Plugin.Log?.LogInfo(
                    $"[TestingSlot] Positioned 'Testing Only' at anchoredPosition={slot4Rect.anchoredPosition} (below lowestY={lowestY}, stepY={stepY}).");
            }
        }

        // Resolve the clone's own Button so we never accidentally destroy the root slot object.
        var mainButton = slot4.fileButton != null ? slot4.fileButton : clone.GetComponent<Button>();
        slot4.fileButton = mainButton;

        // Remove/hide any DeleteFileButton or strictly-child extra buttons (e.g., the red [X] delete button).
        foreach (var deleteButton in clone.GetComponentsInChildren<DeleteFileButton>(true))
        {
            if (deleteButton.gameObject == clone)
                continue;

            deleteButton.gameObject.SetActive(false);
            UnityEngine.Object.Destroy(deleteButton.gameObject);
        }

        foreach (var btn in clone.GetComponentsInChildren<Button>(true))
        {
            if (btn == mainButton || btn.gameObject == clone)
                continue;

            btn.gameObject.SetActive(false);
            UnityEngine.Object.Destroy(btn.gameObject);
        }

        // On vanilla File 1-3 slots, fileNameText may be unassigned on the prefab while a child TMP holds "File 3".
        if (slot4.fileNameText == null)
        {
            TextMeshProUGUI? candidate = null;
            foreach (var tmp in clone.GetComponentsInChildren<TextMeshProUGUI>(true))
            {
                if (tmp == slot4.fileStatsText || tmp == slot4.fileNotCompatibleAlert || tmp == slot4.specialTipText)
                    continue;

                if (tmp.text != null && tmp.text.TrimStart().StartsWith("File", StringComparison.OrdinalIgnoreCase))
                {
                    candidate = tmp;
                    break;
                }

                candidate ??= tmp;
            }

            if (candidate != null)
            {
                slot4.fileNameText = candidate;
            }
        }

        slot4.fileNum = TestingSlotFileNum;
        slot4.fileString = TestingSlotFileName;

        if (slot4.fileNameText != null)
        {
            slot4.fileNameText.text = "Testing Only";
            slot4.fileNameText.enableWordWrapping = false;
            slot4.fileNameText.fontSizeMin = 7f;
            slot4.fileNameText.fontSizeMax = Mathf.Min(slot4.fileNameText.fontSize, 13f);
            slot4.fileNameText.enableAutoSizing = true;

            if (slot4.fileStatsText != null)
            {
                var nameRect = slot4.fileNameText.rectTransform;
                var statsRect = slot4.fileStatsText.rectTransform;
                float reserveRight = statsRect.rect.width + 6f;
                if (nameRect.offsetMax.x > -reserveRight)
                {
                    nameRect.offsetMax = new Vector2(-reserveRight, nameRect.offsetMax.y);
                }
            }
        }

        if (slot4.fileStatsText != null)
        {
            slot4.fileStatsText.text = "Fresh\nNo Save";
            slot4.fileStatsText.enableWordWrapping = false;
            slot4.fileStatsText.fontSizeMin = 6f;
            slot4.fileStatsText.fontSizeMax = Mathf.Min(slot4.fileStatsText.fontSize, 8f);
            slot4.fileStatsText.enableAutoSizing = true;
        }

        if (slot4.fileNotCompatibleAlert != null)
            slot4.fileNotCompatibleAlert.enabled = false;

        if (mainButton != null)
        {
            mainButton.onClick = new Button.ButtonClickedEvent();
            mainButton.onClick.AddListener(slot4.SetFileToThis);
        }

        // Expand the purple "Save File" bordered panel downward to enclose the new 4th slot.
        if (expandStepY > 0f)
        {
            Transform? boxTransform = null;
            if (parent.GetComponent<Image>() != null)
            {
                boxTransform = parent;
            }
            else if (parent.parent != null && parent.parent.GetComponent<Image>() != null)
            {
                boxTransform = parent.parent;
            }

            if (boxTransform != null)
            {
                var boxRect = boxTransform.GetComponent<RectTransform>();
                if (boxRect != null)
                {
                    float extraHeight = expandStepY + 8f;
                    var childStates = new (Transform Transform, Vector3 WorldPos, bool KeepPos)[boxRect.childCount];
                    for (int i = 0; i < boxRect.childCount; i++)
                    {
                        var child = boxRect.GetChild(i);
                        var childRect = child.GetComponent<RectTransform>();
                        bool isVerticallyStretched = childRect != null && !Mathf.Approximately(childRect.anchorMin.y, childRect.anchorMax.y);
                        childStates[i] = (child, child.position, !isVerticallyStretched);
                    }

                    boxRect.sizeDelta = new Vector2(boxRect.sizeDelta.x, boxRect.sizeDelta.y + extraHeight);
                    boxRect.anchoredPosition = new Vector2(
                        boxRect.anchoredPosition.x,
                        boxRect.anchoredPosition.y - extraHeight * (1f - boxRect.pivot.y));

                    for (int i = 0; i < childStates.Length; i++)
                    {
                        if (childStates[i].KeepPos)
                        {
                            childStates[i].Transform.position = childStates[i].WorldPos;
                        }
                    }

                    Plugin.Log?.LogInfo(
                        $"[TestingSlot] Expanded container '{boxRect.name}' height by +{extraHeight:0.#}.");
                }
            }
        }

        slot4.transform.SetAsLastSibling();
        slot4.SetButtonColor();
        Plugin.Log?.LogInfo("[TestingSlot] Added 4th save slot 'Testing Only' to Host menu.");
    }

    [HarmonyPatch(typeof(MenuManager), nameof(MenuManager.ConfirmHostButton))]
    [HarmonyPrefix]
    private static void OnConfirmHostButton()
    {
        if (IsTestingSaveActive())
        {
            EnsureNoDiskFile();
        }
    }

    [HarmonyPatch(typeof(SaveFileUISlot), nameof(SaveFileUISlot.Awake))]
    [HarmonyPostfix]
    private static void OnSlotAwake(SaveFileUISlot __instance)
    {
        if (__instance.fileNum == TestingSlotFileNum)
        {
            __instance.fileString = TestingSlotFileName;
        }
    }

    [HarmonyPatch(typeof(SaveFileUISlot), nameof(SaveFileUISlot.OnEnable))]
    [HarmonyPrefix]
    private static bool OnSlotEnable(SaveFileUISlot __instance)
    {
        if (__instance.fileNum != TestingSlotFileNum)
            return true;

        __instance.fileString = TestingSlotFileName;

        if (__instance.fileNameText != null)
            __instance.fileNameText.text = "Testing Only";

        if (__instance.fileStatsText != null)
            __instance.fileStatsText.text = "Fresh\nNo Save";

        if (__instance.fileNotCompatibleAlert != null)
            __instance.fileNotCompatibleAlert.enabled = false;

        return false;
    }

    [HarmonyPatch(typeof(SaveFileUISlot), nameof(SaveFileUISlot.SetFileToThis))]
    [HarmonyPostfix]
    private static void OnSlotSelected(SaveFileUISlot __instance)
    {
        if (__instance.fileNum != TestingSlotFileNum)
            return;

        if (__instance.specialTipText != null)
        {
            __instance.specialTipText.text = "Testing slot: always starts fresh and never saves to disk.";
            __instance.specialTipText.enabled = true;
        }
    }

    [HarmonyPatch(typeof(StartOfRound), nameof(StartOfRound.Start))]
    [HarmonyPrefix]
    private static void OnStartOfRoundStart()
    {
        if (IsTestingSaveActive())
        {
            EnsureNoDiskFile();
            Plugin.Log?.LogInfo("[TestingSlot] Starting fresh testing session (saving disabled).");
        }
    }

    [HarmonyPatch(typeof(StartOfRound), nameof(StartOfRound.Start))]
    [HarmonyPostfix]
    private static void SpawnTestScrapOnShip(StartOfRound __instance)
    {
        if (!IsTestingSaveActive() || !__instance.IsServer)
            return;

        int count = Plugin.ModConfig != null ? Plugin.ModConfig.SpawnTestScrapCount.Value : 0;
        if (count <= 0)
            return;

        __instance.StartCoroutine(SpawnTestingScrapCoroutine(__instance, count));
    }

    private static IEnumerator SpawnTestingScrapCoroutine(StartOfRound sor, int count)
    {
        yield return new WaitForSeconds(0.5f);

        if (sor == null || sor.allItemsList == null || sor.allItemsList.itemsList == null)
            yield break;

        var candidates = new List<Item>();
        foreach (var item in sor.allItemsList.itemsList)
        {
            if (item == null || !item.isScrap || item.twoHanded || item.spawnPrefab == null || item.minValue >= item.maxValue)
                continue;

            var prefab = item.spawnPrefab;
            if (prefab.GetComponent<GrabbableObject>() == null || prefab.GetComponent<NetworkObject>() == null)
                continue;

            // Skip volatile or special hazard items.
            if (prefab.GetComponent("ShotgunItem") != null ||
                prefab.GetComponent("StunGrenadeItem") != null ||
                prefab.GetComponent("LungProp") != null ||
                prefab.GetComponent("GiftBoxItem") != null ||
                prefab.GetComponent("HauntedMaskItem") != null)
            {
                continue;
            }

            candidates.Add(item);
        }

        if (candidates.Count == 0)
        {
            Plugin.Log?.LogWarning("[TestingSlot] No safe single-handed scrap candidates found to spawn.");
            yield break;
        }

        Vector3 basePos = sor.playerSpawnPositions != null && sor.playerSpawnPositions.Length > 0 && sor.playerSpawnPositions[0] != null
            ? sor.playerSpawnPositions[0].position
            : sor.transform.position;

        // Place items cleanly in a row down the open ship aisle (X axis).
        Vector3 rowCenter;
        if (sor.shipStrictInnerRoomBounds != null)
        {
            rowCenter = sor.shipStrictInnerRoomBounds.bounds.center;
        }
        else if (sor.shipInnerRoomBounds != null)
        {
            rowCenter = sor.shipInnerRoomBounds.bounds.center;
        }
        else
        {
            rowCenter = basePos + new Vector3(1.5f, 0.8f, 0f);
        }

        var rng = new System.Random();
        int[] presetValues = { 15, 28, 45, 68, 95 };

        int spawned = 0;
        int totalValue = 0;

        for (int i = 0; i < count; i++)
        {
            var item = candidates[rng.Next(candidates.Count)];
            float offsetX = (i - (count - 1) * 0.5f) * 0.55f;
            Vector3 probePos = new Vector3(rowCenter.x + offsetX, rowCenter.y + 0.6f, rowCenter.z);

            Vector3 spawnPos = new Vector3(probePos.x, basePos.y + 0.15f, probePos.z);
            if (Physics.Raycast(probePos, Vector3.down, out var hit, 4f, ~0, QueryTriggerInteraction.Ignore))
            {
                spawnPos = hit.point + Vector3.up * Mathf.Max(0.15f, item.verticalOffset);
            }

            var go = UnityEngine.Object.Instantiate(
                item.spawnPrefab,
                spawnPos,
                Quaternion.Euler(item.restingRotation),
                sor.elevatorTransform);

            var grabbable = go.GetComponent<GrabbableObject>();
            var netObj = go.GetComponent<NetworkObject>();
            if (grabbable == null || netObj == null)
            {
                UnityEngine.Object.Destroy(go);
                continue;
            }

            int value = i < presetValues.Length
                ? presetValues[i] + rng.Next(-2, 3)
                : rng.Next(15, 100);
            value = Mathf.Max(1, value);

            grabbable.SetScrapValue(value);
            grabbable.isInShipRoom = true;
            grabbable.isInElevator = true;
            grabbable.fallTime = 0f;
            netObj.Spawn(false);

            spawned++;
            totalValue += value;
            Plugin.Log?.LogInfo($"[TestingSlot] Test scrap #{spawned}: {item.itemName} (${value}) at {spawnPos}");
        }

        Plugin.Log?.LogInfo($"[TestingSlot] Spawned {spawned} random test scrap item(s) on the ship (total=${totalValue}).");

        // Also spawn 1 safe two-handed scrap item to test Auto-Fill (3 + 1 2H).
        var twoHandedCandidates = new List<Item>();
        foreach (var item in sor.allItemsList.itemsList)
        {
            if (item == null || !item.isScrap || !item.twoHanded || item.spawnPrefab == null || item.minValue >= item.maxValue)
                continue;

            var prefab = item.spawnPrefab;
            if (prefab.GetComponent<GrabbableObject>() == null || prefab.GetComponent<NetworkObject>() == null)
                continue;

            if (prefab.GetComponent("LungProp") != null || prefab.GetComponent("ShotgunItem") != null)
                continue;

            twoHandedCandidates.Add(item);
        }

        if (twoHandedCandidates.Count > 0)
        {
            var twoHItem = twoHandedCandidates[rng.Next(twoHandedCandidates.Count)];
            Vector3 probe2H = new Vector3(rowCenter.x, rowCenter.y + 0.6f, rowCenter.z + 0.85f);
            Vector3 spawn2H = new Vector3(probe2H.x, basePos.y + 0.15f, probe2H.z);
            if (Physics.Raycast(probe2H, Vector3.down, out var hit2H, 4f, ~0, QueryTriggerInteraction.Ignore))
            {
                spawn2H = hit2H.point + Vector3.up * Mathf.Max(0.15f, twoHItem.verticalOffset);
            }

            var go2H = UnityEngine.Object.Instantiate(
                twoHItem.spawnPrefab,
                spawn2H,
                Quaternion.Euler(twoHItem.restingRotation),
                sor.elevatorTransform);

            var grabbable2H = go2H.GetComponent<GrabbableObject>();
            var netObj2H = go2H.GetComponent<NetworkObject>();
            if (grabbable2H != null && netObj2H != null)
            {
                int val2H = 80 + rng.Next(-5, 11);
                grabbable2H.SetScrapValue(val2H);
                grabbable2H.isInShipRoom = true;
                grabbable2H.isInElevator = true;
                grabbable2H.fallTime = 0f;
                netObj2H.Spawn(false);
                Plugin.Log?.LogInfo($"[TestingSlot] Test 2H scrap: {twoHItem.itemName} (${val2H}) at {spawn2H}");
            }
            else
            {
                UnityEngine.Object.Destroy(go2H);
            }
        }
    }

    [HarmonyPatch(typeof(GameNetworkManager), nameof(GameNetworkManager.Start))]
    [HarmonyPostfix]
    private static void OnGameNetworkManagerStart(GameNetworkManager __instance)
    {
        if (Plugin.ModConfig != null &&
            Plugin.ModConfig.EnableTestingSaveSlot.Value &&
            __instance.saveFileNum == TestingSlotFileNum)
        {
            __instance.currentSaveFileName = TestingSlotFileName;
        }
    }

    [HarmonyPatch(typeof(GameNetworkManager), nameof(GameNetworkManager.SaveGameValues))]
    [HarmonyPrefix]
    private static bool BlockSaveGameValues()
    {
        if (!IsTestingSaveActive())
            return true;

        Plugin.Log?.LogInfo("[TestingSlot] Skipped SaveGameValues (testing slot never saves).");
        return false;
    }

    [HarmonyPatch(typeof(GameNetworkManager), nameof(GameNetworkManager.SaveItemsInShip))]
    [HarmonyPrefix]
    private static bool BlockSaveItemsInShip()
    {
        return !IsTestingSaveActive();
    }

    [HarmonyPatch(typeof(GameNetworkManager), nameof(GameNetworkManager.ResetSavedGameValues))]
    [HarmonyPrefix]
    private static bool BlockResetSavedGameValues()
    {
        return !IsTestingSaveActive();
    }

    [HarmonyPatch(typeof(GameNetworkManager), nameof(GameNetworkManager.ConvertUnsellableItemsToCredits))]
    [HarmonyPrefix]
    private static bool BlockConvertUnsellableItemsToCredits()
    {
        return !IsTestingSaveActive();
    }
}
