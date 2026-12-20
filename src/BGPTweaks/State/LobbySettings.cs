using System;
using System.Collections.Generic;
using BGPTweaks.Configuration;
using Unity.Netcode;
using UnityEngine;

namespace BGPTweaks.State;

/// <summary>
/// Host-configured difficulty and economy rules active for the current lobby/session.
/// Serialized with <see cref="JsonUtility"/> for preset files and with NGO
/// <see cref="FastBufferWriter"/>/<see cref="FastBufferReader"/> for host-to-client sync.
/// </summary>
[Serializable]
public sealed class LobbySettings
{
    public const int ProtocolVersion = 1;

    /// <summary>
    /// Functional ship upgrades eligible for the lobby checkbox list (no decorative furniture or suits).
    /// </summary>
    public static readonly string[] FunctionalShipUpgrades =
    {
        "Teleporter",
        "Inverse Teleporter",
        "Loud horn",
        "Signal translator"
    };

    public int StartingCredits = ModConfig.Defaults.StartingCredits;
    public int StartingQuota = ModConfig.Defaults.StartingQuota;
    public List<string> StartingShipUpgrades = new();
    public bool LoseScrapOnWipe = ModConfig.Defaults.LoseScrapOnWipe;
    public bool LoseEquipmentOnDeath = ModConfig.Defaults.LoseEquipmentOnDeath;
    public float DeathPenaltyUnrecoveredPercent = ModConfig.Defaults.DeathPenaltyUnrecoveredPercent;
    public float DeathPenaltyRecoveredPercent = ModConfig.Defaults.DeathPenaltyRecoveredPercent;
    public bool EnableKeyAndToolSelling = ModConfig.Defaults.EnableKeyAndToolSelling;
    public int KeySellValue = ModConfig.Defaults.KeySellValue;
    public float ToolSellValueMultiplier = ModConfig.Defaults.ToolSellValueMultiplier;

    public static LobbySettings Current { get; private set; } = CreateVanillaDefaults();
    public static bool IsSyncedFromHost { get; private set; }

    public static event Action<LobbySettings>? SettingsChanged;

    public static LobbySettings CreateVanillaDefaults() => new()
    {
        StartingCredits = ModConfig.Defaults.StartingCredits,
        StartingQuota = ModConfig.Defaults.StartingQuota,
        StartingShipUpgrades = new List<string>(),
        LoseScrapOnWipe = ModConfig.Defaults.LoseScrapOnWipe,
        LoseEquipmentOnDeath = ModConfig.Defaults.LoseEquipmentOnDeath,
        DeathPenaltyUnrecoveredPercent = ModConfig.Defaults.DeathPenaltyUnrecoveredPercent,
        DeathPenaltyRecoveredPercent = ModConfig.Defaults.DeathPenaltyRecoveredPercent,
        EnableKeyAndToolSelling = ModConfig.Defaults.EnableKeyAndToolSelling,
        KeySellValue = ModConfig.Defaults.KeySellValue,
        ToolSellValueMultiplier = ModConfig.Defaults.ToolSellValueMultiplier
    };

    public static LobbySettings FromConfig(ModConfig config)
    {
        var upgrades = new List<string>();
        var raw = config.StartingShipUpgrades.Value ?? string.Empty;
        foreach (var part in raw.Split(','))
        {
            var trimmed = part.Trim();
            if (!string.IsNullOrEmpty(trimmed))
            {
                upgrades.Add(trimmed);
            }
        }

        var settings = new LobbySettings
        {
            StartingCredits = config.StartingCredits.Value,
            StartingQuota = config.StartingQuota.Value,
            StartingShipUpgrades = upgrades,
            LoseScrapOnWipe = config.LoseScrapOnWipe.Value,
            LoseEquipmentOnDeath = config.LoseEquipmentOnDeath.Value,
            DeathPenaltyUnrecoveredPercent = config.DeathPenaltyUnrecoveredPercent.Value,
            DeathPenaltyRecoveredPercent = config.DeathPenaltyRecoveredPercent.Value,
            EnableKeyAndToolSelling = config.EnableKeyAndToolSelling.Value,
            KeySellValue = config.KeySellValue.Value,
            ToolSellValueMultiplier = config.ToolSellValueMultiplier.Value
        };

        settings.Sanitize();
        return settings;
    }

    public LobbySettings Clone() => new()
    {
        StartingCredits = StartingCredits,
        StartingQuota = StartingQuota,
        StartingShipUpgrades = StartingShipUpgrades != null
            ? new List<string>(StartingShipUpgrades)
            : new List<string>(),
        LoseScrapOnWipe = LoseScrapOnWipe,
        LoseEquipmentOnDeath = LoseEquipmentOnDeath,
        DeathPenaltyUnrecoveredPercent = DeathPenaltyUnrecoveredPercent,
        DeathPenaltyRecoveredPercent = DeathPenaltyRecoveredPercent,
        EnableKeyAndToolSelling = EnableKeyAndToolSelling,
        KeySellValue = KeySellValue,
        ToolSellValueMultiplier = ToolSellValueMultiplier
    };

    public void Sanitize()
    {
        StartingCredits = Mathf.Max(0, StartingCredits);
        StartingQuota = Mathf.Max(0, StartingQuota);
        DeathPenaltyUnrecoveredPercent = Mathf.Clamp(DeathPenaltyUnrecoveredPercent, 0f, 100f);
        DeathPenaltyRecoveredPercent = Mathf.Clamp(DeathPenaltyRecoveredPercent, 0f, 100f);
        KeySellValue = Mathf.Max(0, KeySellValue);
        ToolSellValueMultiplier = Mathf.Clamp(ToolSellValueMultiplier, 0f, 1f);

        var cleaned = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (StartingShipUpgrades != null)
        {
            foreach (var name in StartingShipUpgrades)
            {
                if (string.IsNullOrWhiteSpace(name))
                    continue;

                var trimmed = name.Trim();
                if (seen.Add(trimmed))
                {
                    cleaned.Add(trimmed);
                }
            }
        }

        StartingShipUpgrades = cleaned;
    }

    public static void SetHostSettings(LobbySettings settings)
    {
        var copy = settings.Clone();
        copy.Sanitize();
        Current = copy;
        IsSyncedFromHost = false;
        SettingsChanged?.Invoke(Current);
    }

    public static void ApplySyncedSettings(LobbySettings settings)
    {
        var copy = settings.Clone();
        copy.Sanitize();
        Current = copy;
        IsSyncedFromHost = true;
        SettingsChanged?.Invoke(Current);
    }

    public static void ResetToLocalConfig()
    {
        Current = Plugin.ModConfig != null
            ? FromConfig(Plugin.ModConfig)
            : CreateVanillaDefaults();
        IsSyncedFromHost = false;
        SettingsChanged?.Invoke(Current);
    }

    public void WriteToBuffer(FastBufferWriter writer)
    {
        Sanitize();

        int version = ProtocolVersion;
        writer.WriteValueSafe(in version);
        writer.WriteValueSafe(in StartingCredits);
        writer.WriteValueSafe(in StartingQuota);

        int upgradeCount = StartingShipUpgrades.Count;
        writer.WriteValueSafe(in upgradeCount);
        for (int i = 0; i < upgradeCount; i++)
        {
            writer.WriteValueSafe(StartingShipUpgrades[i] ?? string.Empty);
        }

        writer.WriteValueSafe(in LoseScrapOnWipe);
        writer.WriteValueSafe(in LoseEquipmentOnDeath);
        writer.WriteValueSafe(in DeathPenaltyUnrecoveredPercent);
        writer.WriteValueSafe(in DeathPenaltyRecoveredPercent);
        writer.WriteValueSafe(in EnableKeyAndToolSelling);
        writer.WriteValueSafe(in KeySellValue);
        writer.WriteValueSafe(in ToolSellValueMultiplier);
    }

    public static LobbySettings ReadFromBuffer(FastBufferReader reader)
    {
        reader.ReadValueSafe(out int version);
        if (version != ProtocolVersion)
        {
            Plugin.Log?.LogWarning(
                $"Received LobbySettings with protocol version {version} (expected {ProtocolVersion}). Attempting best-effort read.");
        }

        var settings = CreateVanillaDefaults();
        reader.ReadValueSafe(out settings.StartingCredits);
        reader.ReadValueSafe(out settings.StartingQuota);

        reader.ReadValueSafe(out int upgradeCount);
        const int maxUpgradeCount = 64;
        int safeCount = Mathf.Clamp(upgradeCount, 0, maxUpgradeCount);
        settings.StartingShipUpgrades = new List<string>(safeCount);
        for (int i = 0; i < safeCount; i++)
        {
            reader.ReadValueSafe(out string upgradeName);
            if (!string.IsNullOrWhiteSpace(upgradeName))
            {
                settings.StartingShipUpgrades.Add(upgradeName);
            }
        }

        reader.ReadValueSafe(out settings.LoseScrapOnWipe);
        reader.ReadValueSafe(out settings.LoseEquipmentOnDeath);
        reader.ReadValueSafe(out settings.DeathPenaltyUnrecoveredPercent);
        reader.ReadValueSafe(out settings.DeathPenaltyRecoveredPercent);
        reader.ReadValueSafe(out settings.EnableKeyAndToolSelling);
        reader.ReadValueSafe(out settings.KeySellValue);
        reader.ReadValueSafe(out settings.ToolSellValueMultiplier);

        settings.Sanitize();
        return settings;
    }

    public string ToSummaryString()
    {
        var upgradesText = StartingShipUpgrades.Count > 0
            ? string.Join(", ", StartingShipUpgrades)
            : "none";

        return $"Credits=${StartingCredits}, Quota=${StartingQuota}, Upgrades=[{upgradesText}], " +
               $"LoseScrapOnWipe={LoseScrapOnWipe}, LoseEquipOnDeath={LoseEquipmentOnDeath}, " +
               $"Penalty(Unrec={DeathPenaltyUnrecoveredPercent:0.#}%, Rec={DeathPenaltyRecoveredPercent:0.#}%), " +
               $"SellKeysTools={EnableKeyAndToolSelling}(Key=${KeySellValue}, ToolMult={ToolSellValueMultiplier:0.##})";
    }
}
