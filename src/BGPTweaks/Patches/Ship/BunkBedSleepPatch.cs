using System;
using System.Collections;
using BGPTweaks.State;
using BGPTweaks.UI;
using GameNetcodeStuff;
using HarmonyLib;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;

namespace BGPTweaks.Patches.Ship;

/// <summary>
/// Makes the ship's Bunkbeds interactive so players can hold [E] to sleep, recover HP
/// (1 HP/s with lights on, 2 HP/s with lights off), look around within a Terminal-like
/// cone aimed at their feet, hear faintly muffled nearby audio with darkened vision,
/// get kicked out if an enemy boards the ship, and exit at distributed positions playing
/// the vanilla spawn "getting up" animation.
/// </summary>
[HarmonyPatch]
internal static class BunkBedSleepPatch
{
    private const string BunkbedsName = "Bunkbeds";
    private const float EnterHoldDuration = 0.7f;
    private const float WakeHoldDuration = 0.6f;

    [HarmonyPatch(typeof(StartOfRound), nameof(StartOfRound.Start))]
    [HarmonyPostfix]
    private static void InitializeBunkbeds(StartOfRound __instance)
    {
        BunkSleepManager.InitializeForSession();
        if (__instance.GetComponent<BunkSleepController>() == null)
        {
            __instance.gameObject.AddComponent<BunkSleepController>();
        }

        __instance.StartCoroutine(AttachBunkbedTriggerCoroutine(__instance));
    }

    private static IEnumerator AttachBunkbedTriggerCoroutine(StartOfRound sor)
    {
        yield return null;

        if (sor == null || sor.unlockablesList == null || sor.unlockablesList.unlockables == null)
            yield break;

        var unlockables = sor.unlockablesList.unlockables;
        PlaceableShipObject? bunkbeds = null;

        var placeables = UnityEngine.Object.FindObjectsOfType<PlaceableShipObject>(true);
        for (int i = 0; i < placeables.Length; i++)
        {
            var p = placeables[i];
            if (p == null)
                continue;

            bool idMatches = p.unlockableID >= 0 &&
                             p.unlockableID < unlockables.Count &&
                             unlockables[p.unlockableID] != null &&
                             string.Equals(unlockables[p.unlockableID].unlockableName, BunkbedsName, StringComparison.OrdinalIgnoreCase);

            bool nameMatches = p.gameObject.name.IndexOf("Bunkbeds", StringComparison.OrdinalIgnoreCase) >= 0 ||
                               (p.parentObject != null && p.parentObject.gameObject.name.IndexOf("Bunkbeds", StringComparison.OrdinalIgnoreCase) >= 0);

            if (idMatches || nameMatches)
            {
                bunkbeds = p;
                break;
            }
        }

        if (bunkbeds == null)
        {
            Plugin.Log?.LogWarning("[BunkSleep] Could not locate Bunkbeds PlaceableShipObject in ship.");
            yield break;
        }

        Transform attachRoot = bunkbeds.parentObject != null
            ? bunkbeds.parentObject.transform
            : bunkbeds.transform;

        BunkSleepManager.ConfigureBunkbed(attachRoot);

        if (attachRoot.Find("BGPTweaks_BunkbedTrigger") != null)
            yield break;

        int interactLayer = LayerMask.NameToLayer("InteractableObject");
        if (interactLayer < 0)
            interactLayer = 9;

        var triggerGo = new GameObject("BGPTweaks_BunkbedTrigger", typeof(BoxCollider), typeof(InteractTrigger));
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
        trigger.hoverTip = "Sleep : [E] (Hold)";
        trigger.holdTip = "Getting into bed...";
        trigger.hoverIcon = ResolveDefaultHoverIcon(triggerGo);
        trigger.interactable = true;
        trigger.disableTriggerMesh = false;
        trigger.holdInteraction = true;
        trigger.timeToHold = EnterHoldDuration;
        trigger.timeToHoldSpeedMultiplier = 1f;
        trigger.oneHandedItemAllowed = true;
        trigger.twoHandedItemAllowed = true;
        trigger.interactCooldown = true;
        trigger.cooldownTime = 0.35f;
        trigger.currentCooldownValue = -1f;
        trigger.onInteract = new InteractEvent();
        trigger.onStopInteract = new InteractEvent();
        trigger.onInteract.AddListener(OnBunkbedInteract);

        Plugin.Log?.LogInfo(
            $"[BunkSleep] Attached Sleep InteractTrigger to '{attachRoot.name}' " +
            $"(center={box.center}, size={box.size}, hasHoverIcon={trigger.hoverIcon != null}).");
    }

    private static void OnBunkbedInteract(PlayerControllerB player)
    {
        var localPlayer = GameNetworkManager.Instance?.localPlayerController;
        if (player == null || player != localPlayer)
            return;

        if (player.isPlayerDead ||
            player.inSpecialMenu ||
            player.inTerminalMenu ||
            ShipStorageUI.IsOpen ||
            BunkSleepManager.IsLocalPlayerSleeping)
        {
            return;
        }

        if (BunkSleepManager.IsAnyEnemyInShip())
        {
            BunkSleepOverlayUI.ShowNotice("Cannot sleep while an enemy is in the ship!", 3.5f);
            return;
        }

        BunkSleepManager.RequestStartSleep();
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
            center = new Vector3(0f, 1.1f, 0f);
            size = new Vector3(1.2f, 2.2f, 2.1f);
            return;
        }

        Vector3 min = worldBounds.min;
        Vector3 max = worldBounds.max;
        var localMin = new Vector3(float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity);
        var localMax = new Vector3(float.NegativeInfinity, float.NegativeInfinity, float.NegativeInfinity);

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
                    Vector3 lc = attachRoot.InverseTransformPoint(corner);
                    localMin = Vector3.Min(localMin, lc);
                    localMax = Vector3.Max(localMax, lc);
                }
            }
        }

        Vector3 lossy = attachRoot.lossyScale;
        const float worldPaddingTotal = 0.16f;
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

    [HarmonyPatch(typeof(PlayerControllerB), nameof(PlayerControllerB.StopHoldInteractionOnTrigger))]
    [HarmonyPrefix]
    private static bool PreserveWakeHoldRing(PlayerControllerB __instance)
    {
        if (BunkSleepController.IsHoldingWakeE && __instance == GameNetworkManager.Instance?.localPlayerController)
            return false;

        return true;
    }

    [HarmonyPatch(typeof(StartOfRound), nameof(StartOfRound.UpdatePlayerVoiceEffects))]
    [HarmonyPostfix]
    private static void MuffleVoicesWhileSleeping(StartOfRound __instance)
    {
        if (!BunkSleepManager.IsLocalPlayerSleeping || __instance == null || __instance.allPlayerScripts == null)
            return;

        var localPlayer = GameNetworkManager.Instance?.localPlayerController;
        for (int i = 0; i < __instance.allPlayerScripts.Length; i++)
        {
            var other = __instance.allPlayerScripts[i];
            if (other == null || other == localPlayer || other.currentVoiceChatAudioSource == null)
                continue;

            var src = other.currentVoiceChatAudioSource;
            src.spatialBlend = 1f;
            src.volume = 0.25f;

            var lpf = src.GetComponent<AudioLowPassFilter>();
            if (lpf != null)
            {
                lpf.enabled = true;
                lpf.cutoffFrequency = 650f;
            }
        }
    }

    [HarmonyPatch(typeof(SoundManager), nameof(SoundManager.SetPlayerVoiceFilters))]
    [HarmonyPostfix]
    private static void AttenuateVoiceMixerWhileSleeping(SoundManager __instance)
    {
        if (!BunkSleepManager.IsLocalPlayerSleeping || __instance == null || __instance.diageticMixer == null || __instance.volumeFilterNames == null)
            return;

        var sor = StartOfRound.Instance;
        var localPlayer = GameNetworkManager.Instance?.localPlayerController;
        if (sor == null || sor.allPlayerScripts == null)
            return;

        int count = Mathf.Min(sor.allPlayerScripts.Length, __instance.volumeFilterNames.Length);
        for (int i = 0; i < count; i++)
        {
            var p = sor.allPlayerScripts[i];
            if (p == null || p == localPlayer)
                continue;

            string filterName = __instance.volumeFilterNames[i];
            if (!string.IsNullOrEmpty(filterName))
            {
                __instance.diageticMixer.SetFloat(filterName, -10f);
            }
        }
    }

    [HarmonyPatch(typeof(PlayerControllerB), nameof(PlayerControllerB.DamagePlayer))]
    [HarmonyPostfix]
    private static void WakeOnDamage(PlayerControllerB __instance)
    {
        if (__instance == GameNetworkManager.Instance?.localPlayerController && BunkSleepManager.IsLocalPlayerSleeping)
        {
            BunkSleepManager.RequestWakeUp();
        }
    }

    [HarmonyPatch(typeof(PlayerControllerB), nameof(PlayerControllerB.SetHoverTipAndCurrentInteractTrigger))]
    [HarmonyPrefix]
    private static bool SuppressHoverWhileSleeping(PlayerControllerB __instance)
    {
        if (!BunkSleepManager.IsLocalPlayerSleeping || __instance != GameNetworkManager.Instance?.localPlayerController)
            return true;

        __instance.hoveringOverTrigger = null;
        if (__instance.cursorIcon != null)
            __instance.cursorIcon.enabled = false;
        if (__instance.cursorTip != null)
            __instance.cursorTip.text = string.Empty;
        return false;
    }

    [HarmonyPatch(typeof(PlayerControllerB), nameof(PlayerControllerB.ClickHoldInteraction))]
    [HarmonyPrefix]
    private static bool BlockClickHoldWhileSleeping(PlayerControllerB __instance)
    {
        if (BunkSleepManager.IsLocalPlayerSleeping && __instance == GameNetworkManager.Instance?.localPlayerController)
            return false;

        return true;
    }

    [HarmonyPatch(typeof(PlayerControllerB), nameof(PlayerControllerB.BeginGrabObject))]
    [HarmonyPrefix]
    private static bool BlockGrabWhileSleeping() => !BunkSleepManager.IsLocalPlayerSleeping;

    [HarmonyPatch(typeof(HUDManager), nameof(HUDManager.PingScan_performed))]
    [HarmonyPrefix]
    private static bool BlockScanWhileSleeping() => !BunkSleepManager.IsLocalPlayerSleeping;

    [HarmonyPatch(typeof(PlayerControllerB), nameof(PlayerControllerB.Jump_performed))]
    [HarmonyPrefix]
    private static bool BlockJumpWhileSleeping() => !BunkSleepManager.IsLocalPlayerSleeping;

    [HarmonyPatch(typeof(PlayerControllerB), nameof(PlayerControllerB.Crouch_performed))]
    [HarmonyPrefix]
    private static bool BlockCrouchWhileSleeping() => !BunkSleepManager.IsLocalPlayerSleeping;

    [HarmonyPatch(typeof(PlayerControllerB), nameof(PlayerControllerB.Interact_performed))]
    [HarmonyPrefix]
    private static bool BlockInteractWhileSleeping() => !BunkSleepManager.IsLocalPlayerSleeping;

    [HarmonyPatch(typeof(PlayerControllerB), nameof(PlayerControllerB.ActivateItem_performed))]
    [HarmonyPrefix]
    private static bool BlockActivateWhileSleeping() => !BunkSleepManager.IsLocalPlayerSleeping;

    [HarmonyPatch(typeof(PlayerControllerB), nameof(PlayerControllerB.ScrollMouse_performed))]
    [HarmonyPrefix]
    private static bool BlockScrollWhileSleeping() => !BunkSleepManager.IsLocalPlayerSleeping;

    [HarmonyPatch(typeof(PlayerControllerB), nameof(PlayerControllerB.Discard_performed))]
    [HarmonyPrefix]
    private static bool BlockDiscardWhileSleeping() => !BunkSleepManager.IsLocalPlayerSleeping;

    internal sealed class BunkSleepController : MonoBehaviour
    {
        public static bool IsHoldingWakeE { get; private set; }

        private bool _camPoseSaved;
        private Vector3 _savedCamLocalPos;
        private Quaternion _savedCamLocalRot;

        private bool _audioVolumeSaved;
        private float _savedAudioVolume = 1f;

        private float _sleepYaw;
        private float _sleepPitch;
        private float _healAccumulator;
        private bool _requireERelease;
        private float _nextEnemyCheckTime;

        private void OnEnable()
        {
            BunkSleepManager.LocalSleepStarted += OnLocalSleepStarted;
            BunkSleepManager.LocalSleepEnded += OnLocalSleepEnded;
        }

        private void OnDisable()
        {
            BunkSleepManager.LocalSleepStarted -= OnLocalSleepStarted;
            BunkSleepManager.LocalSleepEnded -= OnLocalSleepEnded;
        }

        private void OnDestroy()
        {
            CancelWakeHold();
            if (_audioVolumeSaved)
            {
                AudioListener.volume = _savedAudioVolume;
                _audioVolumeSaved = false;
            }

            if (_camPoseSaved)
            {
                var player = GameNetworkManager.Instance?.localPlayerController;
                if (player != null)
                {
                    player.disableMoveInput = false;
                    player.disableLookInput = false;
                    player.disableInteract = false;
                    if (player.gameplayCamera != null)
                    {
                        player.gameplayCamera.transform.localPosition = _savedCamLocalPos;
                        player.gameplayCamera.transform.localRotation = _savedCamLocalRot;
                    }
                }
                _camPoseSaved = false;
            }
        }

        private void OnLocalSleepStarted(int bunkIndex)
        {
            var player = GameNetworkManager.Instance?.localPlayerController;
            if (player == null)
                return;

            if (player.gameplayCamera != null && !_camPoseSaved)
            {
                _savedCamLocalPos = player.gameplayCamera.transform.localPosition;
                _savedCamLocalRot = player.gameplayCamera.transform.localRotation;
                _camPoseSaved = true;
            }

            if (!_audioVolumeSaved)
            {
                _savedAudioVolume = AudioListener.volume;
                _audioVolumeSaved = true;
            }

            _sleepYaw = 0f;
            _sleepPitch = 0f;
            _healAccumulator = 0f;
            _requireERelease = true;

            player.disableMoveInput = true;
            player.disableLookInput = true;
            player.disableInteract = true;
            player.hoveringOverTrigger = null;
            player.moveInputVector = Vector2.zero;

            if (player.cursorIcon != null)
                player.cursorIcon.enabled = false;
            if (player.cursorTip != null)
                player.cursorTip.text = string.Empty;

            StartOfRound.Instance?.UpdatePlayerVoiceEffects();
        }

        private void OnLocalSleepEnded(int prevBunkIndex, bool kickedByEnemy)
        {
            CancelWakeHold();

            if (_audioVolumeSaved)
            {
                AudioListener.volume = _savedAudioVolume;
                _audioVolumeSaved = false;
            }

            var sor = StartOfRound.Instance;
            var player = GameNetworkManager.Instance?.localPlayerController;
            if (sor != null && sor.allPlayerScripts != null)
            {
                for (int i = 0; i < sor.allPlayerScripts.Length; i++)
                {
                    var other = sor.allPlayerScripts[i];
                    if (other != null && other != player && other.currentVoiceChatAudioSource != null)
                    {
                        other.currentVoiceChatAudioSource.volume = 1f;
                    }
                }
                sor.UpdatePlayerVoiceEffects();
            }

            if (player != null)
            {
                if (_camPoseSaved && player.gameplayCamera != null)
                {
                    player.gameplayCamera.transform.localPosition = _savedCamLocalPos;
                    player.gameplayCamera.transform.localRotation = _savedCamLocalRot;
                }
                _camPoseSaved = false;

                player.disableMoveInput = false;
                player.disableLookInput = false;
                player.disableInteract = false;

                if (!player.isPlayerDead)
                {
                    BunkSleepManager.GetDistributedExitPose(
                        prevBunkIndex,
                        (int)player.playerClientId,
                        out Vector3 exitPos,
                        out float exitYaw);

                    player.TeleportPlayer(exitPos, withRotation: true, rot: exitYaw);
                    player.SpawnPlayerAnimation();
                }
            }
            else
            {
                _camPoseSaved = false;
            }

            if (kickedByEnemy)
            {
                BunkSleepOverlayUI.ShowNotice("Kicked out of bed — an enemy entered the ship!", 4f);
            }
        }

        private void Update()
        {
            var nm = NetworkManager.Singleton;
            if (Time.unscaledTime >= _nextEnemyCheckTime && BunkSleepManager.AnyPlayerSleeping)
            {
                _nextEnemyCheckTime = Time.unscaledTime + 0.25f;
                if (nm != null && nm.IsServer && BunkSleepManager.IsAnyEnemyInShip())
                {
                    BunkSleepManager.KickAllPlayersForEnemy();
                    return;
                }
            }

            bool sleeping = BunkSleepManager.IsLocalPlayerSleeping;
            if (_audioVolumeSaved)
            {
                float targetVol = sleeping ? _savedAudioVolume * 0.28f : _savedAudioVolume;
                AudioListener.volume = Mathf.Lerp(AudioListener.volume, targetVol, Time.unscaledDeltaTime * 5f);
            }

            if (!sleeping)
                return;

            var player = GameNetworkManager.Instance?.localPlayerController;
            if (player == null || player.isPlayerDead)
            {
                BunkSleepManager.RequestWakeUp();
                return;
            }

            // Failsafe if the Bunkbeds were moved into ship storage while sleeping.
            if (BunkSleepManager.BunkbedTransform != null)
            {
                var ap = BunkSleepManager.BunkbedTransform.GetComponent<AutoParentToShip>();
                if (ap != null && ap.disableObject)
                {
                    BunkSleepManager.RequestWakeUp();
                    return;
                }
            }

            player.disableMoveInput = true;
            player.disableLookInput = true;
            player.disableInteract = true;
            player.moveInputVector = Vector2.zero;

            // HP restoration: 1 HP/s lights on, 2 HP/s lights off.
            var sor = StartOfRound.Instance;
            float rate = (sor?.shipRoomLights != null && !sor.shipRoomLights.areLightsOn) ? 2f : 1f;
            if (player.health < 100)
            {
                _healAccumulator += rate * Time.deltaTime;
                if (_healAccumulator >= 1f)
                {
                    int delta = Mathf.FloorToInt(_healAccumulator);
                    _healAccumulator -= delta;
                    player.health = Mathf.Min(100, player.health + delta);

                    if (player.health >= 20 && (player.criticallyInjured || player.bleedingHeavily))
                    {
                        player.MakeCriticallyInjured(false);
                    }

                    HUDManager.Instance?.UpdateHealthUI(player.health, hurtPlayer: false);
                }
            }
            else
            {
                _healAccumulator = 0f;
            }

            BunkSleepOverlayUI.UpdateSleepStatus(player.health, rate);

            // Hold [E] to wake up (with vanilla circular progress ring).
            bool eHeld =
                (Keyboard.current != null && Keyboard.current.eKey.isPressed) ||
                (IngamePlayerSettings.Instance?.playerInput?.actions?.FindAction("Interact", false)?.IsPressed() == true);

            if (!eHeld)
            {
                _requireERelease = false;
                if (IsHoldingWakeE)
                    CancelWakeHold();
                return;
            }

            if (_requireERelease || (player.quickMenuManager != null && player.quickMenuManager.isMenuOpen))
                return;

            IsHoldingWakeE = true;
            var hud = HUDManager.Instance;
            if (hud != null && hud.HoldInteractionFill(WakeHoldDuration, 1f))
            {
                CancelWakeHold();
                BunkSleepManager.RequestWakeUp();
            }
        }

        private void LateUpdate()
        {
            if (!BunkSleepManager.IsLocalPlayerSleeping)
                return;

            var player = GameNetworkManager.Instance?.localPlayerController;
            if (player == null || player.gameplayCamera == null)
                return;

            if (player.quickMenuManager == null || !player.quickMenuManager.isMenuOpen)
            {
                Vector2 raw = player.playerActions.Movement.Look.ReadValue<Vector2>();
                var settings = IngamePlayerSettings.Instance;
                float sens = settings?.settings != null ? settings.settings.lookSensitivity : 10f;
                Vector2 scaled = raw * (0.008f * sens * 2f);
                if (settings != null && settings.flipCamera)
                    scaled.x = -scaled.x;
                if (settings?.settings != null && settings.settings.invertYAxis)
                    scaled.y = -scaled.y;

                _sleepYaw = Mathf.Clamp(_sleepYaw + scaled.x, -40f, 40f);
                _sleepPitch = Mathf.Clamp(_sleepPitch - scaled.y, -18f, 28f);
            }

            if (BunkSleepManager.TryGetBunkCameraPose(BunkSleepManager.LocalBunkIndex, out Vector3 eyeWorldPos, out Quaternion baseLookRot))
            {
                player.gameplayCamera.transform.position = eyeWorldPos;
                player.gameplayCamera.transform.rotation = baseLookRot * Quaternion.Euler(_sleepPitch, _sleepYaw, 0f);
            }
        }

        private static void CancelWakeHold()
        {
            IsHoldingWakeE = false;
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
    }
}
