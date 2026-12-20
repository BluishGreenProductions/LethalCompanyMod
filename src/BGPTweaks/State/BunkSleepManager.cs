using System;
using System.Collections.Generic;
using GameNetcodeStuff;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

namespace BGPTweaks.State;

/// <summary>
/// Server-authoritative 4-bunk occupancy manager for sleeping on the ship's Bunkbeds.
/// Handles self-calibrating bunkbed geometry (supports moving/rotating the bunk bed in
/// Ship Build Mode), visual ragdoll clones matching each sleeper's suit, hiding standing
/// player models while asleep, enemy-in-ship detection, and NGO synchronization.
/// </summary>
public static class BunkSleepManager
{
    public const int MaxBunks = 4;
    public const ulong EmptySlot = ulong.MaxValue;

    public const string SleepReqMessage = "BGPTweaks.BunkSleepReq";
    public const string WakeReqMessage = "BGPTweaks.BunkWakeReq";
    public const string SyncMessage = "BGPTweaks.BunkSleepSync";

    private static readonly float[] TierFractions = { 0.14f, 0.38f, 0.62f, 0.86f };
    private static readonly float[] ExitAlongFractions = { 0.15f, 0.38f, 0.62f, 0.85f };

    private static readonly ulong[] Occupants = { EmptySlot, EmptySlot, EmptySlot, EmptySlot };
    private static readonly GameObject?[] RagdollClones = new GameObject?[MaxBunks];
    private static readonly ulong[] RagdollOwnerIds = { EmptySlot, EmptySlot, EmptySlot, EmptySlot };
    private static readonly Dictionary<ulong, bool> HiddenPlayerStates = new();

    private static bool _handlersRegistered;
    private static bool _callbacksSubscribed;

    public static Transform? BunkbedTransform { get; private set; }
    public static int LocalBunkIndex { get; private set; } = -1;
    public static bool IsLocalPlayerSleeping => LocalBunkIndex >= 0;

    // Calibrated local-space bunk geometry (relative to BunkbedTransform).
    private static bool _geometryCalibrated;
    private static Vector3 _localMin;
    private static Vector3 _localMax;
    private static int _localUpAxis = 1;
    private static float _localUpSign = 1f;
    private static int _localLengthAxis = 2;
    private static int _localDepthAxis;
    private static float _localFrontSign = 1f;
    private static float _localHeadSign = 1f;

    public static event Action<int>? LocalSleepStarted;
    public static event Action<int, bool>? LocalSleepEnded;
    public static event Action<string, float>? NoticeRequested;

    public static bool AnyPlayerSleeping
    {
        get
        {
            for (int i = 0; i < MaxBunks; i++)
            {
                if (Occupants[i] != EmptySlot)
                    return true;
            }
            return false;
        }
    }

    public static void InitializeForSession()
    {
        var nm = NetworkManager.Singleton;
        if (nm == null || !nm.IsListening)
            return;

        if (nm.CustomMessagingManager != null && !_handlersRegistered)
        {
            nm.CustomMessagingManager.RegisterNamedMessageHandler(SleepReqMessage, OnReceiveSleepRequest);
            nm.CustomMessagingManager.RegisterNamedMessageHandler(WakeReqMessage, OnReceiveWakeRequest);
            nm.CustomMessagingManager.RegisterNamedMessageHandler(SyncMessage, OnReceiveSync);
            _handlersRegistered = true;
        }

        if (nm.IsServer && !_callbacksSubscribed)
        {
            nm.OnClientConnectedCallback += OnClientConnected;
            nm.OnClientDisconnectCallback += OnClientDisconnected;
            _callbacksSubscribed = true;
        }
    }

    public static void Shutdown()
    {
        var nm = NetworkManager.Singleton;
        if (nm != null)
        {
            if (_handlersRegistered && nm.CustomMessagingManager != null)
            {
                try
                {
                    nm.CustomMessagingManager.UnregisterNamedMessageHandler(SleepReqMessage);
                    nm.CustomMessagingManager.UnregisterNamedMessageHandler(WakeReqMessage);
                    nm.CustomMessagingManager.UnregisterNamedMessageHandler(SyncMessage);
                }
                catch (Exception ex)
                {
                    Plugin.Log?.LogDebug($"[BunkSleep] Unregister during shutdown ignored: {ex.Message}");
                }
            }

            if (_callbacksSubscribed)
            {
                nm.OnClientConnectedCallback -= OnClientConnected;
                nm.OnClientDisconnectCallback -= OnClientDisconnected;
            }
        }

        _handlersRegistered = false;
        _callbacksSubscribed = false;
    }

    public static void ResetSession()
    {
        Shutdown();

        for (int i = 0; i < MaxBunks; i++)
        {
            DestroyRagdollAt(i);
            Occupants[i] = EmptySlot;
        }

        RestoreAllHiddenPlayers();
        LocalBunkIndex = -1;
        BunkbedTransform = null;
        _geometryCalibrated = false;
    }

    public static void ConfigureBunkbed(Transform bunkRoot)
    {
        BunkbedTransform = bunkRoot;
        _geometryCalibrated = false;

        if (bunkRoot == null)
            return;

        bool hasBounds = false;
        Bounds worldBounds = default;

        var renderers = bunkRoot.GetComponentsInChildren<MeshRenderer>(true);
        for (int i = 0; i < renderers.Length; i++)
        {
            var r = renderers[i];
            if (r == null || r.gameObject.name.IndexOf("BGPTweaks_", StringComparison.OrdinalIgnoreCase) >= 0)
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
            _localMin = new Vector3(-0.55f, 0f, -1.0f);
            _localMax = new Vector3(0.55f, 2.2f, 1.0f);
        }
        else
        {
            Vector3 min = worldBounds.min;
            Vector3 max = worldBounds.max;
            var lMin = new Vector3(float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity);
            var lMax = new Vector3(float.NegativeInfinity, float.NegativeInfinity, float.NegativeInfinity);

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
                        Vector3 lc = bunkRoot.InverseTransformPoint(corner);
                        lMin = Vector3.Min(lMin, lc);
                        lMax = Vector3.Max(lMax, lc);
                    }
                }
            }

            _localMin = lMin;
            _localMax = lMax;
        }

        // Determine local axis most aligned with world up.
        Vector3[] localAxes = { Vector3.right, Vector3.up, Vector3.forward };
        float bestUpDot = -1f;
        _localUpAxis = 1;
        _localUpSign = 1f;
        for (int a = 0; a < 3; a++)
        {
            Vector3 worldDir = bunkRoot.TransformDirection(localAxes[a]).normalized;
            float dot = Vector3.Dot(worldDir, Vector3.up);
            if (Mathf.Abs(dot) > bestUpDot)
            {
                bestUpDot = Mathf.Abs(dot);
                _localUpAxis = a;
                _localUpSign = dot >= 0f ? 1f : -1f;
            }
        }

        // Between the two horizontal axes, the longer span is mattress length, shorter is depth.
        int hA = (_localUpAxis + 1) % 3;
        int hB = (_localUpAxis + 2) % 3;
        Vector3 lossy = bunkRoot.lossyScale;
        float spanA = Mathf.Abs(_localMax[hA] - _localMin[hA]) * Mathf.Max(0.001f, Mathf.Abs(lossy[hA]));
        float spanB = Mathf.Abs(_localMax[hB] - _localMin[hB]) * Mathf.Max(0.001f, Mathf.Abs(lossy[hB]));

        if (spanA >= spanB)
        {
            _localLengthAxis = hA;
            _localDepthAxis = hB;
        }
        else
        {
            _localLengthAxis = hB;
            _localDepthAxis = hA;
        }

        // Choose depth sign pointing toward the ship's open interior center.
        Vector3 worldDepthPos = bunkRoot.TransformDirection(localAxes[_localDepthAxis]).normalized;
        Vector3 bunkCenterWorld = bunkRoot.TransformPoint((_localMin + _localMax) * 0.5f);
        var sor = StartOfRound.Instance;
        if (sor != null && sor.shipStrictInnerRoomBounds != null)
        {
            Vector3 toShipCenter = sor.shipStrictInnerRoomBounds.bounds.center - bunkCenterWorld;
            toShipCenter.y = 0f;
            _localFrontSign = Vector3.Dot(worldDepthPos, toShipCenter) >= 0f ? 1f : -1f;
        }
        else
        {
            _localFrontSign = 1f;
        }

        // Pillow end sits on the viewer's RIGHT when looking at the open front of the bunk.
        Vector3 worldFront = worldDepthPos * _localFrontSign;
        Vector3 worldHeadDesired = Vector3.Cross(Vector3.up, -worldFront).normalized;
        Vector3 worldLengthPos = bunkRoot.TransformDirection(localAxes[_localLengthAxis]).normalized;
        _localHeadSign = Vector3.Dot(worldLengthPos, worldHeadDesired) >= 0f ? 1f : -1f;

        _geometryCalibrated = true;

        var tierLog = new string[MaxBunks];
        for (int i = 0; i < MaxBunks; i++)
        {
            TryGetBunkRagdollPose(i, out Vector3 wp, out _);
            tierLog[i] = $"#{i}:{wp}";
        }

        Plugin.Log?.LogInfo(
            $"[BunkSleep] Calibrated '{bunkRoot.name}' localMin={_localMin}, localMax={_localMax}, " +
            $"upAxis={_localUpAxis}({_localUpSign:+;-}), lengthAxis={_localLengthAxis}(head={_localHeadSign:+;-}), " +
            $"depthAxis={_localDepthAxis}(front={_localFrontSign:+;-}), tiers=[{string.Join(", ", tierLog)}].");

        RefreshVisuals();
    }

    public static bool TryGetBunkRagdollPose(int bunkIndex, out Vector3 worldPos, out Quaternion worldRot)
    {
        worldPos = Vector3.zero;
        worldRot = Quaternion.identity;

        if (!_geometryCalibrated || BunkbedTransform == null || bunkIndex < 0 || bunkIndex >= MaxBunks)
            return false;

        Vector3 localCenter = (_localMin + _localMax) * 0.5f;
        float upMin = _localUpSign >= 0f ? _localMin[_localUpAxis] : _localMax[_localUpAxis];
        float upMax = _localUpSign >= 0f ? _localMax[_localUpAxis] : _localMin[_localUpAxis];
        float tierFrac = TierFractions[bunkIndex];
        float localUpPos = Mathf.Lerp(upMin, upMax, tierFrac);

        float upScale = Mathf.Max(0.001f, Mathf.Abs(BunkbedTransform.lossyScale[_localUpAxis]));
        localCenter[_localUpAxis] = localUpPos + _localUpSign * (0.14f / upScale);

        Vector3 worldUp = GetWorldUpDir();
        Vector3 worldHead = GetWorldHeadDir();

        worldPos = BunkbedTransform.TransformPoint(localCenter);
        worldRot = Quaternion.LookRotation(worldUp, worldHead);
        return true;
    }

    public static bool TryGetBunkCameraPose(int bunkIndex, out Vector3 eyeWorldPos, out Quaternion baseLookRot)
    {
        eyeWorldPos = Vector3.zero;
        baseLookRot = Quaternion.identity;

        if (!_geometryCalibrated || BunkbedTransform == null || bunkIndex < 0 || bunkIndex >= MaxBunks)
            return false;

        Vector3 localCenter = (_localMin + _localMax) * 0.5f;

        float upMin = _localUpSign >= 0f ? _localMin[_localUpAxis] : _localMax[_localUpAxis];
        float upMax = _localUpSign >= 0f ? _localMax[_localUpAxis] : _localMin[_localUpAxis];
        float upScale = Mathf.Max(0.001f, Mathf.Abs(BunkbedTransform.lossyScale[_localUpAxis]));
        localCenter[_localUpAxis] = Mathf.Lerp(upMin, upMax, TierFractions[bunkIndex]) + _localUpSign * (0.28f / upScale);

        float lenMin = _localHeadSign >= 0f ? _localMin[_localLengthAxis] : _localMax[_localLengthAxis];
        float lenMax = _localHeadSign >= 0f ? _localMax[_localLengthAxis] : _localMin[_localLengthAxis];
        localCenter[_localLengthAxis] = Mathf.Lerp(lenMin, lenMax, 0.72f);

        eyeWorldPos = BunkbedTransform.TransformPoint(localCenter);

        Vector3 worldFeetDir = -GetWorldHeadDir();
        baseLookRot = Quaternion.LookRotation(worldFeetDir, Vector3.up) * Quaternion.Euler(12f, 0f, 0f);
        return true;
    }

    public static void GetDistributedExitPose(int bunkIndex, int playerIndex, out Vector3 exitWorldPos, out float exitYaw)
    {
        var sor = StartOfRound.Instance;
        int slotIdx = bunkIndex >= 0 && bunkIndex < MaxBunks
            ? bunkIndex
            : Mathf.Abs(playerIndex) % MaxBunks;

        if (_geometryCalibrated && BunkbedTransform != null)
        {
            Vector3 localExit = (_localMin + _localMax) * 0.5f;

            float upMin = _localUpSign >= 0f ? _localMin[_localUpAxis] : _localMax[_localUpAxis];
            float upScale = Mathf.Max(0.001f, Mathf.Abs(BunkbedTransform.lossyScale[_localUpAxis]));
            localExit[_localUpAxis] = upMin + _localUpSign * (0.05f / upScale);

            float lenMin = _localMin[_localLengthAxis];
            float lenMax = _localMax[_localLengthAxis];
            localExit[_localLengthAxis] = Mathf.Lerp(lenMin, lenMax, ExitAlongFractions[slotIdx]);

            float frontEdge = _localFrontSign >= 0f ? _localMax[_localDepthAxis] : _localMin[_localDepthAxis];
            float depthScale = Mathf.Max(0.001f, Mathf.Abs(BunkbedTransform.lossyScale[_localDepthAxis]));
            localExit[_localDepthAxis] = frontEdge + _localFrontSign * (0.95f / depthScale);

            Vector3 worldCandidate = BunkbedTransform.TransformPoint(localExit);
            Vector3 worldFront = GetWorldFrontDir();
            exitYaw = Quaternion.LookRotation(worldFront, Vector3.up).eulerAngles.y;

            if (sor != null && sor.shipStrictInnerRoomBounds != null)
            {
                Bounds sb = sor.shipStrictInnerRoomBounds.bounds;
                const float margin = 0.45f;
                worldCandidate.x = Mathf.Clamp(worldCandidate.x, sb.min.x + margin, sb.max.x - margin);
                worldCandidate.z = Mathf.Clamp(worldCandidate.z, sb.min.z + margin, sb.max.z - margin);
                exitWorldPos = worldCandidate;
                return;
            }

            exitWorldPos = worldCandidate;
            return;
        }

        if (sor != null && sor.playerSpawnPositions != null && sor.playerSpawnPositions.Length > 0)
        {
            Transform sp = sor.playerSpawnPositions[Mathf.Abs(playerIndex) % sor.playerSpawnPositions.Length];
            if (sp != null)
            {
                exitWorldPos = sp.position;
                exitYaw = sp.eulerAngles.y;
                return;
            }
        }

        exitWorldPos = Vector3.zero;
        exitYaw = 0f;
    }

    private static Vector3 GetWorldUpDir()
    {
        if (BunkbedTransform == null)
            return Vector3.up;

        Vector3[] axes = { Vector3.right, Vector3.up, Vector3.forward };
        return BunkbedTransform.TransformDirection(axes[_localUpAxis]).normalized * _localUpSign;
    }

    private static Vector3 GetWorldFrontDir()
    {
        if (BunkbedTransform == null)
            return Vector3.forward;

        Vector3[] axes = { Vector3.right, Vector3.up, Vector3.forward };
        return BunkbedTransform.TransformDirection(axes[_localDepthAxis]).normalized * _localFrontSign;
    }

    private static Vector3 GetWorldHeadDir()
    {
        if (BunkbedTransform == null)
            return Vector3.right;

        Vector3[] axes = { Vector3.right, Vector3.up, Vector3.forward };
        return BunkbedTransform.TransformDirection(axes[_localLengthAxis]).normalized * _localHeadSign;
    }

    public static bool IsAnyEnemyInShip()
    {
        Bounds? shipBounds = null;
        var sor = StartOfRound.Instance;
        if (sor != null && sor.shipInnerRoomBounds != null)
        {
            shipBounds = sor.shipInnerRoomBounds.bounds;
        }

        var rm = RoundManager.Instance;
        if (rm != null && rm.SpawnedEnemies != null)
        {
            for (int i = 0; i < rm.SpawnedEnemies.Count; i++)
            {
                if (IsLiveEnemyInShip(rm.SpawnedEnemies[i], shipBounds))
                    return true;
            }
            return false;
        }

        var enemies = UnityEngine.Object.FindObjectsOfType<EnemyAI>();
        for (int i = 0; i < enemies.Length; i++)
        {
            if (IsLiveEnemyInShip(enemies[i], shipBounds))
                return true;
        }

        return false;
    }

    private static bool IsLiveEnemyInShip(EnemyAI? enemy, Bounds? shipBounds)
    {
        if (enemy == null || enemy.isEnemyDead)
            return false;

        if (enemy.isInsidePlayerShip)
            return true;

        return shipBounds.HasValue && shipBounds.Value.Contains(enemy.transform.position);
    }

    public static void RequestStartSleep()
    {
        var nm = NetworkManager.Singleton;
        var localPlayer = GameNetworkManager.Instance?.localPlayerController;
        if (nm == null || !nm.IsListening || localPlayer == null || localPlayer.isPlayerDead)
            return;

        if (IsLocalPlayerSleeping)
            return;

        if (IsAnyEnemyInShip())
        {
            NoticeRequested?.Invoke("Cannot sleep while an enemy is in the ship!", 3.5f);
            return;
        }

        if (nm.IsServer)
        {
            TryAssignBunkOnServer(localPlayer.OwnerClientId);
            return;
        }

        if (nm.CustomMessagingManager == null)
            return;

        using var writer = new FastBufferWriter(16, Allocator.Temp, 64);
        nm.CustomMessagingManager.SendNamedMessage(
            SleepReqMessage,
            NetworkManager.ServerClientId,
            writer,
            NetworkDelivery.ReliableSequenced);
    }

    public static void RequestWakeUp()
    {
        var nm = NetworkManager.Singleton;
        var localPlayer = GameNetworkManager.Instance?.localPlayerController;
        if (nm == null || !nm.IsListening || localPlayer == null)
            return;

        if (nm.IsServer)
        {
            ClearPlayerOnServer(localPlayer.OwnerClientId, kickedByEnemy: false);
            return;
        }

        if (nm.CustomMessagingManager == null)
            return;

        using var writer = new FastBufferWriter(16, Allocator.Temp, 64);
        nm.CustomMessagingManager.SendNamedMessage(
            WakeReqMessage,
            NetworkManager.ServerClientId,
            writer,
            NetworkDelivery.ReliableSequenced);
    }

    public static void KickAllPlayersForEnemy()
    {
        var nm = NetworkManager.Singleton;
        if (nm == null || !nm.IsServer)
            return;

        bool changed = false;
        for (int i = 0; i < MaxBunks; i++)
        {
            if (Occupants[i] != EmptySlot)
            {
                Occupants[i] = EmptySlot;
                changed = true;
            }
        }

        if (changed)
        {
            Plugin.Log?.LogInfo("[BunkSleep] Enemy boarded ship — kicking all sleeping players out of bed.");
            BroadcastSync(kickedByEnemy: true);
            ApplyOccupantsLocally(kickedByEnemy: true);
        }
    }

    private static void TryAssignBunkOnServer(ulong clientId)
    {
        if (IsAnyEnemyInShip())
            return;

        for (int i = 0; i < MaxBunks; i++)
        {
            if (Occupants[i] == clientId)
                return;
        }

        int freeIdx = -1;
        for (int i = 0; i < MaxBunks; i++)
        {
            if (Occupants[i] == EmptySlot)
            {
                freeIdx = i;
                break;
            }
        }

        if (freeIdx < 0)
        {
            if (GameNetworkManager.Instance?.localPlayerController?.OwnerClientId == clientId)
            {
                NoticeRequested?.Invoke("All bunks are occupied!", 3f);
            }
            return;
        }

        Occupants[freeIdx] = clientId;
        Plugin.Log?.LogInfo($"[BunkSleep] Assigned client {clientId} to bunk #{freeIdx}.");
        BroadcastSync(kickedByEnemy: false);
        ApplyOccupantsLocally(kickedByEnemy: false);
    }

    private static void ClearPlayerOnServer(ulong clientId, bool kickedByEnemy)
    {
        bool changed = false;
        for (int i = 0; i < MaxBunks; i++)
        {
            if (Occupants[i] == clientId)
            {
                Occupants[i] = EmptySlot;
                changed = true;
            }
        }

        if (changed)
        {
            BroadcastSync(kickedByEnemy);
            ApplyOccupantsLocally(kickedByEnemy);
        }
    }

    private static void OnClientConnected(ulong clientId)
    {
        var nm = NetworkManager.Singleton;
        if (nm == null || !nm.IsServer || nm.CustomMessagingManager == null || clientId == NetworkManager.ServerClientId)
            return;

        using var writer = new FastBufferWriter(64, Allocator.Temp, 256);
        WriteSyncPayload(writer, kickedByEnemy: false);
        nm.CustomMessagingManager.SendNamedMessage(SyncMessage, clientId, writer, NetworkDelivery.ReliableSequenced);
    }

    private static void OnClientDisconnected(ulong clientId)
    {
        ClearPlayerOnServer(clientId, kickedByEnemy: false);
    }

    private static void OnReceiveSleepRequest(ulong senderClientId, FastBufferReader reader)
    {
        var nm = NetworkManager.Singleton;
        if (nm == null || !nm.IsServer)
            return;

        TryAssignBunkOnServer(senderClientId);
    }

    private static void OnReceiveWakeRequest(ulong senderClientId, FastBufferReader reader)
    {
        var nm = NetworkManager.Singleton;
        if (nm == null || !nm.IsServer)
            return;

        ClearPlayerOnServer(senderClientId, kickedByEnemy: false);
    }

    private static void OnReceiveSync(ulong senderClientId, FastBufferReader reader)
    {
        var nm = NetworkManager.Singleton;
        if (nm != null && nm.IsServer)
            return;

        if (senderClientId != NetworkManager.ServerClientId)
            return;

        reader.ReadValueSafe(out bool kickedByEnemy);
        for (int i = 0; i < MaxBunks; i++)
        {
            reader.ReadValueSafe(out ulong occ);
            Occupants[i] = occ;
        }

        ApplyOccupantsLocally(kickedByEnemy);
    }

    private static void BroadcastSync(bool kickedByEnemy)
    {
        var nm = NetworkManager.Singleton;
        if (nm == null || !nm.IsServer || nm.CustomMessagingManager == null)
            return;

        using var writer = new FastBufferWriter(64, Allocator.Temp, 256);
        WriteSyncPayload(writer, kickedByEnemy);
        nm.CustomMessagingManager.SendNamedMessageToAll(SyncMessage, writer, NetworkDelivery.ReliableSequenced);
    }

    private static void WriteSyncPayload(FastBufferWriter writer, bool kickedByEnemy)
    {
        writer.WriteValueSafe(in kickedByEnemy);
        for (int i = 0; i < MaxBunks; i++)
        {
            ulong occ = Occupants[i];
            writer.WriteValueSafe(in occ);
        }
    }

    private static void ApplyOccupantsLocally(bool kickedByEnemy)
    {
        int prevLocalBunk = LocalBunkIndex;
        int newLocalBunk = -1;

        var localPlayer = GameNetworkManager.Instance?.localPlayerController;
        ulong localClientId = localPlayer != null ? localPlayer.OwnerClientId : EmptySlot;

        for (int i = 0; i < MaxBunks; i++)
        {
            if (localClientId != EmptySlot && Occupants[i] == localClientId)
            {
                newLocalBunk = i;
                break;
            }
        }

        LocalBunkIndex = newLocalBunk;
        RefreshVisuals();

        if (prevLocalBunk < 0 && newLocalBunk >= 0)
        {
            LocalSleepStarted?.Invoke(newLocalBunk);
        }
        else if (prevLocalBunk >= 0 && newLocalBunk < 0)
        {
            LocalSleepEnded?.Invoke(prevLocalBunk, kickedByEnemy);
        }
    }

    private static void RefreshVisuals()
    {
        var currentlySleeping = new HashSet<ulong>();

        for (int i = 0; i < MaxBunks; i++)
        {
            ulong occ = Occupants[i];
            if (occ == EmptySlot)
            {
                DestroyRagdollAt(i);
                continue;
            }

            currentlySleeping.Add(occ);
            EnsureRagdollAt(i, occ);
            SetPlayerModelVisible(occ, visible: false);
        }

        var toRestore = new List<ulong>();
        foreach (var kv in HiddenPlayerStates)
        {
            if (!currentlySleeping.Contains(kv.Key))
            {
                toRestore.Add(kv.Key);
            }
        }

        for (int i = 0; i < toRestore.Count; i++)
        {
            SetPlayerModelVisible(toRestore[i], visible: true);
        }
    }

    private static void EnsureRagdollAt(int bunkIndex, ulong clientId)
    {
        if (!TryGetBunkRagdollPose(bunkIndex, out Vector3 worldPos, out Quaternion worldRot))
            return;

        if (RagdollClones[bunkIndex] != null && RagdollOwnerIds[bunkIndex] == clientId)
        {
            RagdollClones[bunkIndex]!.transform.SetPositionAndRotation(worldPos, worldRot);
            return;
        }

        DestroyRagdollAt(bunkIndex);

        var sor = StartOfRound.Instance;
        if (sor == null || sor.playerRagdolls == null || sor.playerRagdolls.Count == 0 || sor.playerRagdolls[0] == null)
            return;

        var clone = UnityEngine.Object.Instantiate(sor.playerRagdolls[0], worldPos, worldRot, BunkbedTransform);
        clone.name = $"BGPTweaks_SleepRagdoll_{bunkIndex}";

        // Sanitize immediately so it never counts as a corpse, radar dot, or physics object.
        var deadBodies = clone.GetComponentsInChildren<DeadBodyInfo>(true);
        for (int i = 0; i < deadBodies.Length; i++)
        {
            if (deadBodies[i] != null)
            {
                deadBodies[i].enabled = false;
                UnityEngine.Object.Destroy(deadBodies[i]);
            }
        }

        var grabbables = clone.GetComponentsInChildren<GrabbableObject>(true);
        for (int i = 0; i < grabbables.Length; i++)
        {
            if (grabbables[i] != null)
            {
                grabbables[i].enabled = false;
                UnityEngine.Object.Destroy(grabbables[i]);
            }
        }

        var scanNodes = clone.GetComponentsInChildren<ScanNodeProperties>(true);
        for (int i = 0; i < scanNodes.Length; i++)
        {
            if (scanNodes[i] != null)
            {
                scanNodes[i].enabled = false;
                UnityEngine.Object.Destroy(scanNodes[i]);
            }
        }

        var triggers = clone.GetComponentsInChildren<InteractTrigger>(true);
        for (int i = 0; i < triggers.Length; i++)
        {
            if (triggers[i] != null)
            {
                triggers[i].enabled = false;
                UnityEngine.Object.Destroy(triggers[i]);
            }
        }

        var colliders = clone.GetComponentsInChildren<Collider>(true);
        for (int i = 0; i < colliders.Length; i++)
        {
            if (colliders[i] != null)
                colliders[i].enabled = false;
        }

        var audioSources = clone.GetComponentsInChildren<AudioSource>(true);
        for (int i = 0; i < audioSources.Length; i++)
        {
            if (audioSources[i] != null)
            {
                audioSources[i].Stop();
                audioSources[i].enabled = false;
            }
        }

        var bodies = clone.GetComponentsInChildren<Rigidbody>(true);
        for (int i = 0; i < bodies.Length; i++)
        {
            var rb = bodies[i];
            if (rb != null)
            {
                rb.isKinematic = true;
                rb.useGravity = false;
                rb.detectCollisions = false;
            }
        }

        // Apply the sleeping player's exact suit material (supports tinted suits too).
        var player = FindPlayerByOwnerClientId(clientId);
        if (player != null &&
            sor.unlockablesList != null &&
            sor.unlockablesList.unlockables != null &&
            player.currentSuitID >= 0 &&
            player.currentSuitID < sor.unlockablesList.unlockables.Count)
        {
            var suitMat = sor.unlockablesList.unlockables[player.currentSuitID]?.suitMaterial;
            if (suitMat != null)
            {
                var skinned = clone.GetComponentsInChildren<SkinnedMeshRenderer>(true);
                for (int i = 0; i < skinned.Length; i++)
                {
                    if (skinned[i] != null)
                        skinned[i].material = suitMat;
                }
            }
        }

        RagdollClones[bunkIndex] = clone;
        RagdollOwnerIds[bunkIndex] = clientId;
    }

    private static void DestroyRagdollAt(int bunkIndex)
    {
        if (RagdollClones[bunkIndex] != null)
        {
            UnityEngine.Object.Destroy(RagdollClones[bunkIndex]);
            RagdollClones[bunkIndex] = null;
        }

        RagdollOwnerIds[bunkIndex] = EmptySlot;
    }

    private static void SetPlayerModelVisible(ulong clientId, bool visible)
    {
        var player = FindPlayerByOwnerClientId(clientId);
        if (player == null)
        {
            if (visible)
                HiddenPlayerStates.Remove(clientId);
            return;
        }

        if (player.thisPlayerModel != null) player.thisPlayerModel.enabled = visible;
        if (player.thisPlayerModelLOD1 != null) player.thisPlayerModelLOD1.enabled = visible;
        if (player.thisPlayerModelLOD2 != null) player.thisPlayerModelLOD2.enabled = visible;
        if (player.thisPlayerModelArms != null) player.thisPlayerModelArms.enabled = visible;

        if (visible)
            HiddenPlayerStates.Remove(clientId);
        else
            HiddenPlayerStates[clientId] = true;
    }

    private static void RestoreAllHiddenPlayers()
    {
        var keys = new List<ulong>(HiddenPlayerStates.Keys);
        for (int i = 0; i < keys.Count; i++)
        {
            SetPlayerModelVisible(keys[i], visible: true);
        }

        HiddenPlayerStates.Clear();
    }

    private static PlayerControllerB? FindPlayerByOwnerClientId(ulong clientId)
    {
        var sor = StartOfRound.Instance;
        if (sor == null || sor.allPlayerScripts == null)
            return null;

        for (int i = 0; i < sor.allPlayerScripts.Length; i++)
        {
            var p = sor.allPlayerScripts[i];
            if (p != null && p.OwnerClientId == clientId)
                return p;
        }

        return null;
    }
}
