using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

namespace BGPTweaks.State;

/// <summary>
/// Server-authoritative manager for scrap parked inside the ship's repurposed File Cabinet.
/// Kept as live <see cref="GrabbableObject"/> instances (meshes/colliders disabled, parked
/// at the cabinet with isInShipRoom = true) so Deadline monitor totals, wipe protection,
/// and ES3 persistence all work naturally without duplicating items.
/// </summary>
public static class ShipStorageManager
{
    public const string SyncMessageName = "BGPTweaks.ShipStorageSync";
    public const string StoreReqMessageName = "BGPTweaks.ShipStorageStoreReq";
    public const string RetrieveReqMessageName = "BGPTweaks.ShipStorageRetrieveReq";
    public const string SaveKey = "BGPTweaks_ShipStorageFlags";

    public static Transform? CabinetTransform { get; set; }

    private static readonly List<ulong> StoredNetIds = new();
    private static readonly HashSet<ulong> StoredNetIdSet = new();

    private static bool _handlersRegistered;
    private static bool _serverCallbackSubscribed;

    public static event Action? StorageChanged;

    public static void InitializeForSession()
    {
        var nm = NetworkManager.Singleton;
        if (nm == null || !nm.IsListening)
            return;

        if (nm.CustomMessagingManager != null && !_handlersRegistered)
        {
            nm.CustomMessagingManager.RegisterNamedMessageHandler(SyncMessageName, OnReceiveSync);
            nm.CustomMessagingManager.RegisterNamedMessageHandler(StoreReqMessageName, OnReceiveStoreRequest);
            nm.CustomMessagingManager.RegisterNamedMessageHandler(RetrieveReqMessageName, OnReceiveRetrieveRequest);
            _handlersRegistered = true;
        }

        if (nm.IsServer && !_serverCallbackSubscribed)
        {
            nm.OnClientConnectedCallback += OnClientConnected;
            _serverCallbackSubscribed = true;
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
                    nm.CustomMessagingManager.UnregisterNamedMessageHandler(SyncMessageName);
                    nm.CustomMessagingManager.UnregisterNamedMessageHandler(StoreReqMessageName);
                    nm.CustomMessagingManager.UnregisterNamedMessageHandler(RetrieveReqMessageName);
                }
                catch (Exception ex)
                {
                    Plugin.Log?.LogDebug($"[ShipStorage] Unregister during shutdown ignored: {ex.Message}");
                }
            }

            if (_serverCallbackSubscribed)
            {
                nm.OnClientConnectedCallback -= OnClientConnected;
            }
        }

        _handlersRegistered = false;
        _serverCallbackSubscribed = false;
    }

    public static void ResetSession()
    {
        Shutdown();
        StoredNetIds.Clear();
        StoredNetIdSet.Clear();
        CabinetTransform = null;
        StorageChanged?.Invoke();
    }

    public static bool IsStored(ulong netId) => StoredNetIdSet.Contains(netId);

    public static bool TryFindGrabbable(ulong netId, out GrabbableObject? obj)
    {
        obj = null;
        var nm = NetworkManager.Singleton;
        if (nm == null || nm.SpawnManager == null)
            return false;

        if (!nm.SpawnManager.SpawnedObjects.TryGetValue(netId, out var netObj) || netObj == null)
            return false;

        obj = netObj.GetComponent<GrabbableObject>();
        return obj != null;
    }

    public static List<GrabbableObject> GetStoredObjects()
    {
        var result = new List<GrabbableObject>(StoredNetIds.Count);
        for (int i = 0; i < StoredNetIds.Count; i++)
        {
            if (TryFindGrabbable(StoredNetIds[i], out var obj) &&
                obj != null &&
                obj.itemProperties != null &&
                obj.itemProperties.isScrap &&
                !obj.deactivated &&
                !obj.isHeld)
            {
                result.Add(obj);
            }
        }

        return result;
    }

    public static void RequestStoreItems(IReadOnlyList<ulong> netIds)
    {
        if (netIds == null || netIds.Count == 0)
            return;

        var nm = NetworkManager.Singleton;
        if (nm == null || !nm.IsListening)
            return;

        if (nm.IsServer)
        {
            StoreItemsOnServer(netIds);
            return;
        }

        if (nm.CustomMessagingManager == null)
            return;

        using var writer = new FastBufferWriter(64 + netIds.Count * 8, Allocator.Temp, 4096);
        int count = netIds.Count;
        writer.WriteValueSafe(in count);
        for (int i = 0; i < count; i++)
        {
            ulong id = netIds[i];
            writer.WriteValueSafe(in id);
        }

        nm.CustomMessagingManager.SendNamedMessage(
            StoreReqMessageName,
            NetworkManager.ServerClientId,
            writer,
            NetworkDelivery.ReliableSequenced);
    }

    public static void RequestRetrieveItem(ulong netId)
    {
        var nm = NetworkManager.Singleton;
        if (nm == null || !nm.IsListening)
            return;

        if (nm.IsServer)
        {
            RetrieveItemOnServer(netId);
            return;
        }

        if (nm.CustomMessagingManager == null)
            return;

        using var writer = new FastBufferWriter(16, Allocator.Temp, 128);
        writer.WriteValueSafe(in netId);

        nm.CustomMessagingManager.SendNamedMessage(
            RetrieveReqMessageName,
            NetworkManager.ServerClientId,
            writer,
            NetworkDelivery.ReliableSequenced);
    }

    public static void RestoreLoadedStoredIds(IEnumerable<ulong> netIds)
    {
        var nm = NetworkManager.Singleton;
        if (nm == null || !nm.IsServer)
            return;

        StoredNetIds.Clear();
        StoredNetIdSet.Clear();

        foreach (var id in netIds)
        {
            if (TryFindGrabbable(id, out var obj) &&
                obj != null &&
                obj.itemProperties != null &&
                obj.itemProperties.isScrap &&
                !obj.deactivated)
            {
                if (StoredNetIdSet.Add(id))
                {
                    StoredNetIds.Add(id);
                    ApplyStoredVisuals(obj);
                }
            }
        }

        if (StoredNetIds.Count > 0)
        {
            Plugin.Log?.LogInfo($"[ShipStorage] Restored {StoredNetIds.Count} stored scrap item(s) from save.");
        }

        BroadcastSync();
        StorageChanged?.Invoke();
    }

    public static void PruneInvalidAndBroadcast()
    {
        var nm = NetworkManager.Singleton;
        if (nm == null || !nm.IsServer)
            return;

        bool changed = false;
        for (int i = StoredNetIds.Count - 1; i >= 0; i--)
        {
            ulong id = StoredNetIds[i];
            if (!TryFindGrabbable(id, out var obj) ||
                obj == null ||
                obj.deactivated ||
                obj.isHeld ||
                obj.itemProperties == null ||
                !obj.itemProperties.isScrap)
            {
                StoredNetIdSet.Remove(id);
                StoredNetIds.RemoveAt(i);
                changed = true;
            }
        }

        if (changed)
        {
            BroadcastSync();
            StorageChanged?.Invoke();
        }
    }

    public static void SaveFlagsToFile(string saveFileName, bool[] flags)
    {
        if (string.IsNullOrEmpty(saveFileName))
            return;

        bool anyStored = false;
        for (int i = 0; i < flags.Length; i++)
        {
            if (flags[i])
            {
                anyStored = true;
                break;
            }
        }

        if (!anyStored)
        {
            if (ES3.KeyExists(SaveKey, saveFileName))
            {
                ES3.DeleteKey(SaveKey, saveFileName);
            }
            return;
        }

        ES3.Save(SaveKey, flags, saveFileName);
    }

    public static bool[]? LoadFlagsFromFile(string saveFileName)
    {
        if (string.IsNullOrEmpty(saveFileName) || !ES3.KeyExists(SaveKey, saveFileName))
            return null;

        return ES3.Load<bool[]>(SaveKey, saveFileName);
    }

    private static void StoreItemsOnServer(IReadOnlyList<ulong> netIds)
    {
        bool changed = false;
        for (int i = 0; i < netIds.Count; i++)
        {
            ulong id = netIds[i];
            if (StoredNetIdSet.Contains(id))
                continue;

            if (!TryFindGrabbable(id, out var obj) || obj == null || obj.itemProperties == null)
                continue;

            if (!obj.itemProperties.isScrap || obj.deactivated || obj.isHeld)
                continue;

            StoredNetIdSet.Add(id);
            StoredNetIds.Add(id);
            ApplyStoredVisuals(obj);
            changed = true;
        }

        if (changed)
        {
            BroadcastSync();
            StorageChanged?.Invoke();
        }
    }

    private static void RetrieveItemOnServer(ulong netId)
    {
        if (!StoredNetIdSet.Remove(netId))
            return;

        StoredNetIds.Remove(netId);

        if (TryFindGrabbable(netId, out var obj) && obj != null)
        {
            ApplyUnstoredVisuals(obj);
        }

        BroadcastSync();
        StorageChanged?.Invoke();
    }

    public static void ApplyStoredVisuals(GrabbableObject item)
    {
        item.grabbable = false;
        item.grabbableToEnemies = false;
        item.isHeld = false;
        item.isPocketed = true;
        item.isInShipRoom = true;
        item.isInElevator = true;
        item.hasHitGround = true;
        item.fallTime = 1f;
        item.EnableItemMeshes(false);
        item.EnablePhysics(false);

        var suppressor = item.GetComponent<StoredItemSuppressor>();
        if (suppressor == null)
        {
            suppressor = item.gameObject.AddComponent<StoredItemSuppressor>();
        }
        suppressor.CaptureAndSuppress(item);

        Vector3 parkPos = CabinetTransform != null
            ? CabinetTransform.position + Vector3.up * 0.5f
            : (StartOfRound.Instance != null && StartOfRound.Instance.elevatorTransform != null
                ? StartOfRound.Instance.elevatorTransform.position + Vector3.up * 0.5f
                : item.transform.position);

        item.transform.position = parkPos;
    }

    public static void ApplyUnstoredVisuals(GrabbableObject item)
    {
        var suppressor = item.GetComponent<StoredItemSuppressor>();
        if (suppressor != null)
        {
            suppressor.RestoreAndDestroy();
        }

        item.grabbable = true;
        item.grabbableToEnemies = true;
        item.isPocketed = false;
        item.isInShipRoom = true;
        item.isInElevator = true;
        item.EnableItemMeshes(true);
        item.EnablePhysics(true);

        var localPlayer = GameNetworkManager.Instance?.localPlayerController;
        if (CabinetTransform != null)
        {
            item.transform.position = CabinetTransform.position + CabinetTransform.forward * 0.7f + Vector3.up * 0.45f;
        }
        else if (localPlayer != null)
        {
            item.transform.position = localPlayer.transform.position + Vector3.up * 0.4f;
        }
    }

    private sealed class StoredItemSuppressor : MonoBehaviour
    {
        private readonly List<Light> _lights = new();
        private readonly List<Renderer> _renderers = new();
        private readonly List<(AudioSource Source, bool WasMuted)> _audioSources = new();
        private readonly List<Collider> _scanColliders = new();
        private bool _captured;

        public void CaptureAndSuppress(GrabbableObject item)
        {
            if (!_captured)
            {
                _captured = true;

                var lights = item.GetComponentsInChildren<Light>(true);
                for (int i = 0; i < lights.Length; i++)
                {
                    var light = lights[i];
                    if (light != null && light.enabled)
                    {
                        _lights.Add(light);
                    }
                }

                // Capture any renderers that EnableItemMeshes(false) skipped
                // (e.g., lamp glow/halo meshes tagged DoNotSet, SpriteRenderer, ParticleSystemRenderer).
                var renderers = item.GetComponentsInChildren<Renderer>(true);
                for (int i = 0; i < renderers.Length; i++)
                {
                    var r = renderers[i];
                    if (r != null && r.enabled)
                    {
                        _renderers.Add(r);
                    }
                }

                var audioSources = item.GetComponentsInChildren<AudioSource>(true);
                for (int i = 0; i < audioSources.Length; i++)
                {
                    var src = audioSources[i];
                    if (src != null)
                    {
                        _audioSources.Add((src, src.mute));
                    }
                }

                var scanNodes = item.GetComponentsInChildren<ScanNodeProperties>(true);
                for (int i = 0; i < scanNodes.Length; i++)
                {
                    var node = scanNodes[i];
                    if (node == null)
                        continue;

                    var cols = node.GetComponents<Collider>();
                    for (int j = 0; j < cols.Length; j++)
                    {
                        if (cols[j] != null && cols[j].enabled)
                        {
                            _scanColliders.Add(cols[j]);
                        }
                    }
                }
            }

            EnforceSuppressed();
        }

        private void LateUpdate()
        {
            if (_captured)
            {
                EnforceSuppressed();
            }
        }

        private void EnforceSuppressed()
        {
            for (int i = 0; i < _lights.Count; i++)
            {
                var light = _lights[i];
                if (light != null && light.enabled)
                    light.enabled = false;
            }

            for (int i = 0; i < _renderers.Count; i++)
            {
                var r = _renderers[i];
                if (r != null && r.enabled)
                    r.enabled = false;
            }

            for (int i = 0; i < _audioSources.Count; i++)
            {
                var src = _audioSources[i].Source;
                if (src != null)
                {
                    if (src.isPlaying)
                        src.Stop();
                    if (!src.mute)
                        src.mute = true;
                }
            }

            for (int i = 0; i < _scanColliders.Count; i++)
            {
                var col = _scanColliders[i];
                if (col != null && col.enabled)
                    col.enabled = false;
            }
        }

        public void RestoreAndDestroy()
        {
            for (int i = 0; i < _lights.Count; i++)
            {
                if (_lights[i] != null)
                    _lights[i].enabled = true;
            }

            for (int i = 0; i < _renderers.Count; i++)
            {
                if (_renderers[i] != null)
                    _renderers[i].enabled = true;
            }

            for (int i = 0; i < _audioSources.Count; i++)
            {
                var (src, wasMuted) = _audioSources[i];
                if (src != null)
                    src.mute = wasMuted;
            }

            for (int i = 0; i < _scanColliders.Count; i++)
            {
                if (_scanColliders[i] != null)
                    _scanColliders[i].enabled = true;
            }

            _lights.Clear();
            _renderers.Clear();
            _audioSources.Clear();
            _scanColliders.Clear();
            _captured = false;
            UnityEngine.Object.Destroy(this);
        }
    }

    private static void BroadcastSync()
    {
        var nm = NetworkManager.Singleton;
        if (nm == null || !nm.IsServer || nm.CustomMessagingManager == null)
            return;

        using var writer = new FastBufferWriter(32 + StoredNetIds.Count * 8, Allocator.Temp, 8192);
        WriteStoredList(writer);
        nm.CustomMessagingManager.SendNamedMessageToAll(SyncMessageName, writer, NetworkDelivery.ReliableSequenced);
    }

    private static void SendSyncToClient(ulong clientId)
    {
        var nm = NetworkManager.Singleton;
        if (nm == null || !nm.IsServer || nm.CustomMessagingManager == null || clientId == NetworkManager.ServerClientId)
            return;

        using var writer = new FastBufferWriter(32 + StoredNetIds.Count * 8, Allocator.Temp, 8192);
        WriteStoredList(writer);
        nm.CustomMessagingManager.SendNamedMessage(SyncMessageName, clientId, writer, NetworkDelivery.ReliableSequenced);
    }

    private static void WriteStoredList(FastBufferWriter writer)
    {
        int count = StoredNetIds.Count;
        writer.WriteValueSafe(in count);
        for (int i = 0; i < count; i++)
        {
            ulong id = StoredNetIds[i];
            writer.WriteValueSafe(in id);
        }
    }

    private static void OnClientConnected(ulong clientId)
    {
        var nm = NetworkManager.Singleton;
        if (nm == null || !nm.IsServer || clientId == NetworkManager.ServerClientId)
            return;

        SendSyncToClient(clientId);
    }

    private static void OnReceiveStoreRequest(ulong senderClientId, FastBufferReader reader)
    {
        var nm = NetworkManager.Singleton;
        if (nm == null || !nm.IsServer)
            return;

        reader.ReadValueSafe(out int count);
        int safeCount = Mathf.Clamp(count, 0, 32);
        var ids = new List<ulong>(safeCount);
        for (int i = 0; i < safeCount; i++)
        {
            reader.ReadValueSafe(out ulong id);
            ids.Add(id);
        }

        StoreItemsOnServer(ids);
    }

    private static void OnReceiveRetrieveRequest(ulong senderClientId, FastBufferReader reader)
    {
        var nm = NetworkManager.Singleton;
        if (nm == null || !nm.IsServer)
            return;

        reader.ReadValueSafe(out ulong netId);
        RetrieveItemOnServer(netId);
    }

    private static void OnReceiveSync(ulong senderClientId, FastBufferReader reader)
    {
        var nm = NetworkManager.Singleton;
        if (nm != null && nm.IsServer)
            return;

        if (senderClientId != NetworkManager.ServerClientId)
            return;

        reader.ReadValueSafe(out int count);
        int safeCount = Mathf.Clamp(count, 0, 512);

        // Unstore any previously-stored item no longer in the new set.
        var incoming = new List<ulong>(safeCount);
        var incomingSet = new HashSet<ulong>();
        for (int i = 0; i < safeCount; i++)
        {
            reader.ReadValueSafe(out ulong id);
            if (incomingSet.Add(id))
            {
                incoming.Add(id);
            }
        }

        for (int i = 0; i < StoredNetIds.Count; i++)
        {
            ulong oldId = StoredNetIds[i];
            if (!incomingSet.Contains(oldId) && TryFindGrabbable(oldId, out var oldObj) && oldObj != null && !oldObj.isHeld)
            {
                ApplyUnstoredVisuals(oldObj);
            }
        }

        StoredNetIds.Clear();
        StoredNetIdSet.Clear();

        for (int i = 0; i < incoming.Count; i++)
        {
            ulong id = incoming[i];
            StoredNetIds.Add(id);
            StoredNetIdSet.Add(id);

            if (TryFindGrabbable(id, out var obj) && obj != null)
            {
                ApplyStoredVisuals(obj);
            }
        }

        StorageChanged?.Invoke();
    }
}
