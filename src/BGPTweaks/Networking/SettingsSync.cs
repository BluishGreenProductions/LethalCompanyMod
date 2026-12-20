using System;
using BGPTweaks.State;
using HarmonyLib;
using Unity.Collections;
using Unity.Netcode;

namespace BGPTweaks.Networking;

/// <summary>
/// Broadcasts active <see cref="LobbySettings"/> from the host to connecting/connected clients
/// using Unity NGO's built-in <see cref="CustomMessagingManager"/> (no NetcodePatcher or extra
/// networking dependencies required).
/// </summary>
public static class SettingsSync
{
    public const string MessageName = "BGPTweaks.LobbySettingsSync";

    private static bool _handlerRegistered;
    private static bool _serverCallbackSubscribed;

    public static void InitializeForSession()
    {
        var nm = NetworkManager.Singleton;
        if (nm == null || !nm.IsListening)
            return;

        if (nm.CustomMessagingManager != null && !_handlerRegistered)
        {
            nm.CustomMessagingManager.RegisterNamedMessageHandler(MessageName, OnReceiveSettingsMessage);
            _handlerRegistered = true;
        }

        if (nm.IsServer)
        {
            if (!_serverCallbackSubscribed)
            {
                nm.OnClientConnectedCallback += OnClientConnected;
                _serverCallbackSubscribed = true;
            }

            Plugin.Log?.LogInfo($"[SettingsSync] Host active settings: {LobbySettings.Current.ToSummaryString()}");
            BroadcastToAllClients();
        }
    }

    public static void BroadcastToAllClients()
    {
        var nm = NetworkManager.Singleton;
        if (nm == null || !nm.IsServer || nm.CustomMessagingManager == null)
            return;

        using var writer = new FastBufferWriter(256, Allocator.Temp, 4096);
        LobbySettings.Current.WriteToBuffer(writer);
        nm.CustomMessagingManager.SendNamedMessageToAll(MessageName, writer, NetworkDelivery.ReliableSequenced);
    }

    public static void SendSettingsToClient(ulong clientId)
    {
        var nm = NetworkManager.Singleton;
        if (nm == null || !nm.IsServer || nm.CustomMessagingManager == null)
            return;

        if (clientId == NetworkManager.ServerClientId)
            return;

        using var writer = new FastBufferWriter(256, Allocator.Temp, 4096);
        LobbySettings.Current.WriteToBuffer(writer);
        nm.CustomMessagingManager.SendNamedMessage(MessageName, clientId, writer, NetworkDelivery.ReliableSequenced);
    }

    private static void OnClientConnected(ulong clientId)
    {
        var nm = NetworkManager.Singleton;
        if (nm == null || !nm.IsServer)
            return;

        if (clientId == NetworkManager.ServerClientId)
            return;

        SendSettingsToClient(clientId);
        Plugin.Log?.LogInfo($"[SettingsSync] Sent lobby settings to client {clientId}.");
    }

    private static void OnReceiveSettingsMessage(ulong senderClientId, FastBufferReader reader)
    {
        var nm = NetworkManager.Singleton;
        if (nm != null && nm.IsServer)
            return;

        if (senderClientId != NetworkManager.ServerClientId)
        {
            Plugin.Log?.LogWarning(
                $"[SettingsSync] Ignored settings message from non-host client {senderClientId}.");
            return;
        }

        try
        {
            var synced = LobbySettings.ReadFromBuffer(reader);
            LobbySettings.ApplySyncedSettings(synced);
            Plugin.Log?.LogInfo($"[SettingsSync] Applied host lobby settings: {synced.ToSummaryString()}");
        }
        catch (Exception ex)
        {
            Plugin.Log?.LogError($"[SettingsSync] Failed to read host lobby settings: {ex.Message}");
        }
    }

    public static void Shutdown()
    {
        var nm = NetworkManager.Singleton;
        if (nm != null)
        {
            if (_handlerRegistered && nm.CustomMessagingManager != null)
            {
                try
                {
                    nm.CustomMessagingManager.UnregisterNamedMessageHandler(MessageName);
                }
                catch (Exception ex)
                {
                    Plugin.Log?.LogDebug($"[SettingsSync] Handler unregister during shutdown ignored: {ex.Message}");
                }
            }

            if (_serverCallbackSubscribed)
            {
                nm.OnClientConnectedCallback -= OnClientConnected;
            }
        }

        _handlerRegistered = false;
        _serverCallbackSubscribed = false;
        ShipStorageManager.Shutdown();
        BunkSleepManager.Shutdown();
    }

    public static void ResetSessionState()
    {
        Shutdown();
        ShipStorageManager.ResetSession();
        BunkSleepManager.ResetSession();
        PurchasedToolTracker.Clear();
        LobbySettings.ResetToLocalConfig();
    }
}

[HarmonyPatch]
internal static class SettingsSyncPatches
{
    [HarmonyPatch(typeof(StartOfRound), nameof(StartOfRound.Start))]
    [HarmonyPrefix]
    private static void OnStartOfRoundStart()
    {
        SettingsSync.InitializeForSession();
    }

    [HarmonyPatch(typeof(GameNetworkManager), nameof(GameNetworkManager.StartDisconnect))]
    [HarmonyPostfix]
    private static void OnStartDisconnect()
    {
        SettingsSync.ResetSessionState();
    }

    [HarmonyPatch(typeof(MenuManager), nameof(MenuManager.Start))]
    [HarmonyPostfix]
    private static void OnMenuStart()
    {
        var nm = NetworkManager.Singleton;
        if (nm == null || !nm.IsListening)
        {
            SettingsSync.ResetSessionState();
        }
    }
}
