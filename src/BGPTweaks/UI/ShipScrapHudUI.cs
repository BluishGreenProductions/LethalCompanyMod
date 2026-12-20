using System;
using UnityEngine;

namespace BGPTweaks.UI;

/// <summary>
/// Displays the total value of all scrap currently aboard the ship as a second section
/// on the ship's "DEADLINE: X Days" monitor (<see cref="StartOfRound.deadlineMonitorText"/>),
/// and keeps the HUD clock visible while the local player is inside the ship.
/// </summary>
public sealed class ShipScrapHudUI : MonoBehaviour
{
    private const float RefreshInterval = 0.35f;
    private const string OnShipMarker = "\nOn Ship:";

    private static ShipScrapHudUI? _instance;
    private string _lastBaseText = string.Empty;
    private int _lastShipTotal = -1;
    private float _nextRefreshTime;

    public static ShipScrapHudUI? Attach(HUDManager hud)
    {
        if (hud == null)
            return null;

        var existing = hud.GetComponent<ShipScrapHudUI>();
        if (existing != null)
        {
            _instance = existing;
            return existing;
        }

        var controller = hud.gameObject.AddComponent<ShipScrapHudUI>();
        _instance = controller;
        return controller;
    }

    public static void RefreshMonitorNow()
    {
        if (_instance == null)
            return;

        _instance.UpdateDeadlineMonitor(force: true);
    }

    private void Update()
    {
        if (Time.unscaledTime < _nextRefreshTime)
            return;

        _nextRefreshTime = Time.unscaledTime + RefreshInterval;

        var hud = HUDManager.Instance;
        var player = GameNetworkManager.Instance?.localPlayerController;

        if (Plugin.ModConfig != null &&
            Plugin.ModConfig.ShowShipScrapByClock.Value &&
            hud != null &&
            !hud.hudHidden &&
            player != null &&
            !player.isPlayerDead &&
            !player.inTerminalMenu &&
            !player.inSpecialMenu &&
            player.isInHangarShipRoom &&
            (player.quickMenuManager == null || !player.quickMenuManager.isMenuOpen))
        {
            hud.SetClockVisible(true);
            if (hud.Clock != null)
                hud.Clock.targetAlpha = 1f;
        }

        UpdateDeadlineMonitor(force: false);
    }

    private void UpdateDeadlineMonitor(bool force)
    {
        var sor = StartOfRound.Instance;
        if (sor == null || sor.deadlineMonitorText == null)
            return;

        string currentText = sor.deadlineMonitorText.text ?? string.Empty;
        string baseText = StripOnShipSection(currentText);

        if (Plugin.ModConfig == null || !Plugin.ModConfig.ShowShipScrapByClock.Value)
        {
            if (currentText != baseText)
            {
                sor.deadlineMonitorText.text = baseText;
                _lastBaseText = baseText;
                _lastShipTotal = -1;
            }
            return;
        }

        int total = CalculateShipScrapValue();
        if (!force && baseText == _lastBaseText && total == _lastShipTotal && currentText.Contains(OnShipMarker))
            return;

        _lastBaseText = baseText;
        _lastShipTotal = total;
        sor.deadlineMonitorText.text = $"{baseText}{OnShipMarker}\n${total}";
    }

    private static string StripOnShipSection(string text)
    {
        int idx = text.IndexOf(OnShipMarker, StringComparison.Ordinal);
        return idx >= 0 ? text.Substring(0, idx) : text;
    }

    private static int CalculateShipScrapValue()
    {
        int total = 0;
        var items = FindObjectsOfType<GrabbableObject>();

        for (int i = 0; i < items.Length; i++)
        {
            var obj = items[i];
            if (obj == null || obj.itemProperties == null || !obj.itemProperties.isScrap || obj.deactivated || obj.scrapValue <= 0)
                continue;

            bool inShip = obj.isInShipRoom || (obj.isHeld && obj.playerHeldBy != null && obj.playerHeldBy.isInHangarShipRoom);
            if (inShip)
            {
                total += obj.scrapValue;
            }
        }

        return total;
    }
}
