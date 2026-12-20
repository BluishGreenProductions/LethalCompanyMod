using System;
using System.Collections;
using System.Collections.Generic;
using BGPTweaks.Patches.Dev;
using BGPTweaks.State;
using BGPTweaks.UI;
using GameNetcodeStuff;
using HarmonyLib;
using UnityEngine;
using UnityEngine.InputSystem;

namespace BGPTweaks.Patches.Ship;

/// <summary>
/// Implements Ship Layout tweaks:
/// 1. Repurposes the File Cabinet into the interactive Ship Scrap Storage container.
/// 2. Persists stored-scrap flags via ES3 and prunes despawned items after round end.
/// </summary>
[HarmonyPatch]
internal static class ShipLayoutPatch
{
    private const string FileCabinetName = "File Cabinet";
    private const float HoldDumpDuration = 0.65f;

    internal static InteractTrigger? FileCabinetTrigger { get; private set; }
    private static bool _isHoldingCabinetRmb;
    private static bool _requireRmbRelease;

    [HarmonyPatch(typeof(StartOfRound), nameof(StartOfRound.Start))]
    [HarmonyPostfix]
    private static void InitializeShipStorage(StartOfRound __instance)
    {
        FileCabinetTrigger = null;
        _isHoldingCabinetRmb = false;
        _requireRmbRelease = false;
        ShipStorageManager.InitializeForSession();
        __instance.StartCoroutine(AttachFileCabinetTriggerCoroutine(__instance));
    }

    private static IEnumerator AttachFileCabinetTriggerCoroutine(StartOfRound sor)
    {
        yield return null;

        if (sor == null || sor.unlockablesList == null || sor.unlockablesList.unlockables == null)
            yield break;

        var unlockables = sor.unlockablesList.unlockables;
        PlaceableShipObject? cabinet = null;

        var placeables = UnityEngine.Object.FindObjectsOfType<PlaceableShipObject>(true);
        for (int i = 0; i < placeables.Length; i++)
        {
            var p = placeables[i];
            if (p == null)
                continue;

            bool idMatches = p.unlockableID >= 0 &&
                             p.unlockableID < unlockables.Count &&
                             unlockables[p.unlockableID] != null &&
                             string.Equals(unlockables[p.unlockableID].unlockableName, FileCabinetName, StringComparison.OrdinalIgnoreCase);

            bool nameMatches = p.gameObject.name.IndexOf("FileCabinet", StringComparison.OrdinalIgnoreCase) >= 0;
            if (idMatches || nameMatches)
            {
                cabinet = p;
                break;
            }
        }

        if (cabinet == null)
        {
            Plugin.Log?.LogWarning("[ShipLayout] Could not locate File Cabinet PlaceableShipObject in ship.");
            yield break;
        }

        Transform attachRoot = cabinet.parentObject != null
            ? cabinet.parentObject.transform
            : cabinet.transform;

        ShipStorageManager.CabinetTransform = attachRoot;

        if (attachRoot.Find("BGPTweaks_StorageTrigger") != null)
            yield break;

        int interactLayer = LayerMask.NameToLayer("InteractableObject");
        if (interactLayer < 0)
            interactLayer = 9;

        var triggerGo = new GameObject("BGPTweaks_StorageTrigger", typeof(BoxCollider), typeof(InteractTrigger));
        triggerGo.layer = interactLayer;
        triggerGo.tag = "InteractTrigger";
        triggerGo.transform.SetParent(attachRoot, false);
        triggerGo.transform.localPosition = Vector3.zero;
        triggerGo.transform.localRotation = Quaternion.identity;
        triggerGo.transform.localScale = Vector3.one;

        var box = triggerGo.GetComponent<BoxCollider>();
        box.isTrigger = true;
        ComputeLocalBoxBounds(attachRoot, triggerGo, out Vector3 boxCenter, out Vector3 boxSize);
        box.center = boxCenter;
        box.size = boxSize;

        var trigger = triggerGo.GetComponent<InteractTrigger>();
        trigger.hoverTip = "Open Scrap Storage : [E]\nDump All Scrap : [RMB] (Hold)";
        trigger.hoverIcon = ResolveDefaultHoverIcon(triggerGo);
        trigger.interactable = true;
        trigger.disableTriggerMesh = false;
        trigger.holdInteraction = false;
        trigger.oneHandedItemAllowed = true;
        trigger.twoHandedItemAllowed = true;
        trigger.interactCooldown = true;
        trigger.cooldownTime = 0.25f;
        trigger.currentCooldownValue = -1f;
        trigger.onInteract = new InteractEvent();
        trigger.onStopInteract = new InteractEvent();
        trigger.onInteract.AddListener(OnCabinetInteract);
        FileCabinetTrigger = trigger;

        Plugin.Log?.LogInfo(
            $"[ShipLayout] Attached Scrap Storage InteractTrigger to '{attachRoot.name}' " +
            $"(center={box.center}, size={box.size}, worldBounds={box.bounds}, " +
            $"lossyScale={attachRoot.lossyScale}, hasHoverIcon={trigger.hoverIcon != null}).");
    }

    private static void ComputeLocalBoxBounds(Transform attachRoot, GameObject excludeGo, out Vector3 center, out Vector3 size)
    {
        bool hasBounds = false;
        Bounds worldBounds = default;

        var renderers = attachRoot.GetComponentsInChildren<Renderer>(true);
        for (int i = 0; i < renderers.Length; i++)
        {
            var r = renderers[i];
            if (r == null || r.gameObject == excludeGo || r.transform.IsChildOf(excludeGo.transform))
                continue;

            if (!hasBounds)
            {
                worldBounds = r.bounds;
                hasBounds = true;
            }
            else
            {
                worldBounds.Encapsulate(r.bounds);
            }
        }

        if (!hasBounds)
        {
            var colliders = attachRoot.GetComponentsInChildren<Collider>(true);
            for (int i = 0; i < colliders.Length; i++)
            {
                var c = colliders[i];
                if (c == null || c.gameObject == excludeGo || c.transform.IsChildOf(excludeGo.transform))
                    continue;

                if (!hasBounds)
                {
                    worldBounds = c.bounds;
                    hasBounds = true;
                }
                else
                {
                    worldBounds.Encapsulate(c.bounds);
                }
            }
        }

        if (!hasBounds)
        {
            center = new Vector3(0f, 0.7f, 0f);
            size = new Vector3(0.95f, 1.45f, 0.95f);
            return;
        }

        Vector3 min = worldBounds.min;
        Vector3 max = worldBounds.max;

        Vector3 localMin = new Vector3(float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity);
        Vector3 localMax = new Vector3(float.NegativeInfinity, float.NegativeInfinity, float.NegativeInfinity);

        for (int xi = 0; xi <= 1; xi++)
        {
            for (int yi = 0; yi <= 1; yi++)
            {
                for (int zi = 0; zi <= 1; zi++)
                {
                    var corner = new Vector3(
                        xi == 0 ? min.x : max.x,
                        yi == 0 ? min.y : max.y,
                        zi == 0 ? min.z : max.z);

                    Vector3 localCorner = attachRoot.InverseTransformPoint(corner);
                    localMin = Vector3.Min(localMin, localCorner);
                    localMax = Vector3.Max(localMax, localCorner);
                }
            }
        }

        Vector3 lossy = attachRoot.lossyScale;
        const float worldPaddingTotal = 0.16f; // 0.08m margin per side
        var localPadding = new Vector3(
            worldPaddingTotal / Mathf.Max(0.001f, Mathf.Abs(lossy.x)),
            worldPaddingTotal / Mathf.Max(0.001f, Mathf.Abs(lossy.y)),
            worldPaddingTotal / Mathf.Max(0.001f, Mathf.Abs(lossy.z)));

        center = (localMin + localMax) * 0.5f;
        size = (localMax - localMin) + localPadding;
    }

    private static Sprite? ResolveDefaultHoverIcon(GameObject excludeGo)
    {
        var triggers = UnityEngine.Object.FindObjectsOfType<InteractTrigger>(true);
        for (int i = 0; i < triggers.Length; i++)
        {
            var t = triggers[i];
            if (t == null || t.gameObject == excludeGo || t.hoverIcon == null)
                continue;

            return t.hoverIcon;
        }

        return GameNetworkManager.Instance?.localPlayerController?.grabItemIcon;
    }

    private static void OnCabinetInteract(PlayerControllerB player)
    {
        if (player == null || player != GameNetworkManager.Instance?.localPlayerController)
            return;

        ShipStorageUI.Open();
    }

    private static bool IsHoveringFileCabinet(PlayerControllerB? player)
    {
        return player != null &&
               FileCabinetTrigger != null &&
               player.hoveringOverTrigger == FileCabinetTrigger &&
               !ShipStorageUI.IsOpen &&
               !BunkSleepManager.IsLocalPlayerSleeping &&
               !player.inSpecialMenu &&
               !player.inTerminalMenu &&
               !player.isPlayerDead &&
               !player.isTypingChat &&
               (player.quickMenuManager == null || !player.quickMenuManager.isMenuOpen);
    }

    private static bool HasAnyScrap(PlayerControllerB player)
    {
        if (player.ItemSlots == null)
            return false;

        for (int i = 0; i < player.ItemSlots.Length; i++)
        {
            var item = player.ItemSlots[i];
            if (item != null && item.itemProperties != null && item.itemProperties.isScrap && item.NetworkObject != null)
            {
                return true;
            }
        }

        return false;
    }

    private static void CancelCabinetRmbHold()
    {
        _isHoldingCabinetRmb = false;
        var hud = HUDManager.Instance;
        if (hud != null)
        {
            hud.holdFillAmount = 0f;
            if (hud.holdInteractionFillAmount != null)
            {
                hud.holdInteractionFillAmount.fillAmount = 0f;
            }
        }
    }

    [HarmonyPatch(typeof(HUDManager), nameof(HUDManager.PingScan_performed))]
    [HarmonyPrefix]
    private static bool SuppressScanWhileOnCabinet()
    {
        return !IsHoveringFileCabinet(GameNetworkManager.Instance?.localPlayerController);
    }

    [HarmonyPatch(typeof(PlayerControllerB), nameof(PlayerControllerB.StopHoldInteractionOnTrigger))]
    [HarmonyPrefix]
    private static bool PreserveCabinetRmbHoldRing(PlayerControllerB __instance)
    {
        if (_isHoldingCabinetRmb && __instance == GameNetworkManager.Instance?.localPlayerController)
            return false;

        return true;
    }

    [HarmonyPatch(typeof(PlayerControllerB), nameof(PlayerControllerB.ClickHoldInteraction))]
    [HarmonyPostfix]
    private static void UpdateCabinetRmbHold(PlayerControllerB __instance)
    {
        if (__instance != GameNetworkManager.Instance?.localPlayerController)
            return;

        bool rmbHeld =
            (Mouse.current != null && Mouse.current.rightButton.isPressed) ||
            (IngamePlayerSettings.Instance?.playerInput?.actions?.FindAction("PingScan", false)?.IsPressed() == true);

        if (!rmbHeld)
        {
            _requireRmbRelease = false;
        }

        if (IsHoveringFileCabinet(__instance) && rmbHeld && !_requireRmbRelease && !ShipStorageUI.IsBusy)
        {
            if (!HasAnyScrap(__instance))
            {
                if (_isHoldingCabinetRmb)
                    CancelCabinetRmbHold();

                if (__instance.cursorTip != null)
                    __instance.cursorTip.text = "No scrap to dump";
                return;
            }

            _isHoldingCabinetRmb = true;
            if (__instance.cursorTip != null)
                __instance.cursorTip.text = "Dumping Scrap...";

            var hud = HUDManager.Instance;
            if (hud != null && hud.HoldInteractionFill(HoldDumpDuration, 1f))
            {
                _requireRmbRelease = true;
                CancelCabinetRmbHold();
                ShipStorageUI.DumpAllScrapQuick();
            }
        }
        else if (_isHoldingCabinetRmb)
        {
            CancelCabinetRmbHold();
        }
    }

    [HarmonyPatch(typeof(PlayerControllerB), nameof(PlayerControllerB.OpenMenu_performed))]
    [HarmonyPrefix]
    private static bool CloseStorageOnOpenMenu()
    {
        if (!ShipStorageUI.IsOpen)
            return true;

        ShipStorageUI.Close();
        return false;
    }

    [HarmonyPatch(typeof(PlayerControllerB), nameof(PlayerControllerB.Jump_performed))]
    [HarmonyPrefix]
    private static bool BlockJumpWhileStorageOpen() => !ShipStorageUI.IsOpen;

    [HarmonyPatch(typeof(PlayerControllerB), nameof(PlayerControllerB.Crouch_performed))]
    [HarmonyPrefix]
    private static bool BlockCrouchWhileStorageOpen() => !ShipStorageUI.IsOpen;

    [HarmonyPatch(typeof(PlayerControllerB), nameof(PlayerControllerB.ScrollMouse_performed))]
    [HarmonyPrefix]
    private static bool BlockScrollWhileStorageOpen() => !ShipStorageUI.IsOpen;

    [HarmonyPatch(typeof(PlayerControllerB), nameof(PlayerControllerB.Discard_performed))]
    [HarmonyPrefix]
    private static bool BlockDiscardWhileStorageOpen() => !ShipStorageUI.IsOpen;

    [HarmonyPatch(typeof(GameNetworkManager), nameof(GameNetworkManager.SaveItemsInShip))]
    [HarmonyPostfix]
    private static void SaveStoredScrapFlags(GameNetworkManager __instance)
    {
        if (!__instance.isHostingGame || TestingSaveSlotPatch.IsTestingSaveActive())
            return;

        string saveFile = __instance.currentSaveFileName;
        if (string.IsNullOrEmpty(saveFile))
            return;

        var sor = StartOfRound.Instance;
        if (sor == null || sor.allItemsList == null || sor.allItemsList.itemsList == null)
            return;

        var allProps = UnityEngine.Object.FindObjectsByType<GrabbableObject>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
        var itemsList = sor.allItemsList.itemsList;
        var flags = new List<bool>();

        for (int i = 0; i < allProps.Length; i++)
        {
            var obj = allProps[i];
            if (obj == null || obj.itemProperties == null || obj.deactivated || obj.itemProperties.spawnPrefab == null || obj.itemUsedUp)
                continue;

            if (!obj.isInElevator && !obj.isInShipRoom)
                continue;

            if (!itemsList.Contains(obj.itemProperties))
                continue;

            flags.Add(obj.NetworkObject != null && ShipStorageManager.IsStored(obj.NetworkObjectId));
        }

        if (ES3.KeyExists("shipGrabbableItemIDs", saveFile))
        {
            var savedIds = ES3.Load<int[]>("shipGrabbableItemIDs", saveFile);
            if (savedIds != null && savedIds.Length != flags.Count)
            {
                Plugin.Log?.LogWarning(
                    $"[ShipStorage] Stored flag count ({flags.Count}) did not match shipGrabbableItemIDs ({savedIds.Length}); skipping storage flag save.");
                return;
            }
        }

        ShipStorageManager.SaveFlagsToFile(saveFile, flags.ToArray());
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
        foreach (var obj in UnityEngine.Object.FindObjectsByType<GrabbableObject>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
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
    private static void RestoreStoredScrapFlags(HashSet<ulong>? __state)
    {
        if (__state == null)
            return;

        var gnm = GameNetworkManager.Instance;
        if (gnm == null || !gnm.isHostingGame)
            return;

        var flags = ShipStorageManager.LoadFlagsFromFile(gnm.currentSaveFileName);
        if (flags == null || flags.Length == 0)
            return;

        var spawned = new List<GrabbableObject>();
        foreach (var obj in UnityEngine.Object.FindObjectsByType<GrabbableObject>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
        {
            if (obj != null && obj.NetworkObject != null && !__state.Contains(obj.NetworkObjectId))
            {
                spawned.Add(obj);
            }
        }

        if (spawned.Count != flags.Length)
        {
            Plugin.Log?.LogWarning(
                $"[ShipStorage] Loaded stored flag count ({flags.Length}) did not match spawned ship items ({spawned.Count}); items left unstored.");
            return;
        }

        var toRestore = new List<ulong>();
        for (int i = 0; i < spawned.Count; i++)
        {
            if (flags[i] && spawned[i].NetworkObject != null)
            {
                toRestore.Add(spawned[i].NetworkObjectId);
            }
        }

        if (toRestore.Count > 0)
        {
            ShipStorageManager.RestoreLoadedStoredIds(toRestore);
        }
    }

    [HarmonyPatch(typeof(RoundManager), nameof(RoundManager.DespawnPropsAtEndOfRound))]
    [HarmonyPostfix]
    private static void PruneStorageAfterRoundEnd(RoundManager __instance)
    {
        if (__instance.IsServer)
        {
            ShipStorageManager.PruneInvalidAndBroadcast();
        }
    }

    [HarmonyPatch(typeof(QuickMenuManager), nameof(QuickMenuManager.OpenQuickMenu))]
    [HarmonyPrefix]
    private static bool CloseStorageInsteadOfPauseMenu()
    {
        if (!ShipStorageUI.IsOpen)
            return true;

        ShipStorageUI.Close();
        return false;
    }
}
