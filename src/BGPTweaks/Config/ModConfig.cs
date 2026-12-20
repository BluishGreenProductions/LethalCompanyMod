using BepInEx.Configuration;
using BGPTweaks.State;

namespace BGPTweaks.Configuration;

/// <summary>
/// Holds all BepInEx configuration entries for BGPTweaks.
/// BepInEx automatically reads and writes these values to
/// BepInEx/config/&lt;PLUGIN_GUID&gt;.cfg when bound.
/// </summary>
public sealed class ModConfig
{
    /// <summary>
    /// Single source of truth for vanilla/default values used by both config binding and Reset buttons.
    /// </summary>
    public static class Defaults
    {
        public const int StartingCredits = 60;
        public const int StartingQuota = 130;
        public const string StartingShipUpgrades = "";
        public const bool LoseScrapOnWipe = true;
        public const bool LoseEquipmentOnDeath = true;
        public const float DeathPenaltyUnrecoveredPercent = 20f;
        public const float DeathPenaltyRecoveredPercent = 8f;

        public const bool ShowCenterDot = true;
        public const bool ShowInventoryScrapValue = true;
        public const bool ShowInventoryItemWeight = true;
        public const bool AutoSwapLowestScrap = true;
        public const bool ShowShipScrapByClock = true;

        public const bool EnableKeyAndToolSelling = true;
        public const int KeySellValue = 3;
        public const float ToolSellValueMultiplier = 0.5f;

        public const bool SkipIntroSplash = true;
        public const bool FastBootOnlineMode = true;
        public const bool EnableTestingSaveSlot = true;
        public const int SpawnTestScrapCount = 5;
    }

    private readonly ConfigFile _configFile;

    // Difficulty section
    public ConfigEntry<int> StartingCredits { get; }
    public ConfigEntry<int> StartingQuota { get; }
    public ConfigEntry<string> StartingShipUpgrades { get; }
    public ConfigEntry<bool> LoseScrapOnWipe { get; }
    public ConfigEntry<bool> LoseEquipmentOnDeath { get; }
    public ConfigEntry<float> DeathPenaltyUnrecoveredPercent { get; }
    public ConfigEntry<float> DeathPenaltyRecoveredPercent { get; }

    // PlayerUI section
    public ConfigEntry<bool> ShowCenterDot { get; }
    public ConfigEntry<bool> ShowInventoryScrapValue { get; }
    public ConfigEntry<bool> ShowInventoryItemWeight { get; }
    public ConfigEntry<bool> AutoSwapLowestScrap { get; }
    public ConfigEntry<bool> ShowShipScrapByClock { get; }
    public ConfigEntry<bool> EnableKeyAndToolSelling { get; }
    public ConfigEntry<int> KeySellValue { get; }
    public ConfigEntry<float> ToolSellValueMultiplier { get; }

    // Dev section
    public ConfigEntry<bool> SkipIntroSplash { get; }
    public ConfigEntry<bool> FastBootOnlineMode { get; }
    public ConfigEntry<bool> EnableTestingSaveSlot { get; }
    public ConfigEntry<int> SpawnTestScrapCount { get; }

    public ModConfig(ConfigFile config)
    {
        _configFile = config;

        StartingCredits = config.Bind(
            "Difficulty",
            "StartingCredits",
            Defaults.StartingCredits,
            "Credits available at the terminal when starting a new lobby/save.");

        StartingQuota = config.Bind(
            "Difficulty",
            "StartingQuota",
            Defaults.StartingQuota,
            "Profit quota required on the first cycle when starting a new lobby/save.");

        StartingShipUpgrades = config.Bind(
            "Difficulty",
            "StartingShipUpgrades",
            Defaults.StartingShipUpgrades,
            "Comma-separated list of functional ship upgrade names to grant when starting a new save (e.g., \"Teleporter,Loud horn\").");

        LoseScrapOnWipe = config.Bind(
            "Difficulty",
            "LoseScrapOnWipe",
            Defaults.LoseScrapOnWipe,
            "When true, all scrap on the ship is lost if all employees die (vanilla behavior).");

        LoseEquipmentOnDeath = config.Bind(
            "Difficulty",
            "LoseEquipmentOnDeath",
            Defaults.LoseEquipmentOnDeath,
            "When true, employees drop/lose their purchased equipment on death (vanilla behavior).");

        DeathPenaltyUnrecoveredPercent = config.Bind(
            "Difficulty",
            "DeathPenaltyUnrecoveredPercent",
            Defaults.DeathPenaltyUnrecoveredPercent,
            "Percentage of group credits deducted per dead employee whose body is NOT recovered (0-100). Set to 0 to disable.");

        DeathPenaltyRecoveredPercent = config.Bind(
            "Difficulty",
            "DeathPenaltyRecoveredPercent",
            Defaults.DeathPenaltyRecoveredPercent,
            "Percentage of group credits deducted per dead employee whose body IS recovered to the ship (0-100). Set to 0 to disable.");

        ShowCenterDot = config.Bind(
            "PlayerUI",
            "ShowCenterDot",
            Defaults.ShowCenterDot,
            "Display a small accessibility dot at the center of the screen during gameplay.");

        ShowInventoryScrapValue = config.Bind(
            "PlayerUI",
            "ShowInventoryScrapValue",
            Defaults.ShowInventoryScrapValue,
            "Display each held scrap item's credit value over the bottom-right corner of its inventory slot container.");

        ShowInventoryItemWeight = config.Bind(
            "PlayerUI",
            "ShowInventoryItemWeight",
            Defaults.ShowInventoryItemWeight,
            "Display each held item's weight (lb) over the top-left corner of its inventory slot container.");

        AutoSwapLowestScrap = config.Bind(
            "PlayerUI",
            "AutoSwapLowestScrap",
            Defaults.AutoSwapLowestScrap,
            "When inventory is full and picking up higher-value scrap, automatically swap it with the lowest-value held scrap item.");

        ShowShipScrapByClock = config.Bind(
            "PlayerUI",
            "ShowShipScrapByClock",
            Defaults.ShowShipScrapByClock,
            "When inside the ship, display the total value of scrap on board to the right of the clock.");

        EnableKeyAndToolSelling = config.Bind(
            "PlayerUI",
            "EnableKeyAndToolSelling",
            Defaults.EnableKeyAndToolSelling,
            "Allow selling keys and purchased tools at the Company desk.");

        KeySellValue = config.Bind(
            "PlayerUI",
            "KeySellValue",
            Defaults.KeySellValue,
            "Base credit value for keys when sold at the Company desk (scaled by daily buying rate).");

        ToolSellValueMultiplier = config.Bind(
            "PlayerUI",
            "ToolSellValueMultiplier",
            Defaults.ToolSellValueMultiplier,
            "Fraction of a tool's actual purchase price refunded when sold at the Company desk (e.g., 0.5 = half price, scaled by daily buying rate).");

        SkipIntroSplash = config.Bind(
            "Dev",
            "SkipIntroSplash",
            Defaults.SkipIntroSplash,
            "Skip Unity splash, Online/LAN launch prompt, and boot-up/cold-open animatics to boot straight to the Main Menu.");

        FastBootOnlineMode = config.Bind(
            "Dev",
            "FastBootOnlineMode",
            Defaults.FastBootOnlineMode,
            "When SkipIntroSplash is enabled, boot into Online mode (true) or LAN mode (false).");

        EnableTestingSaveSlot = config.Bind(
            "Dev",
            "EnableTestingSaveSlot",
            Defaults.EnableTestingSaveSlot,
            "Adds a 4th 'Testing Only' save file slot on the Host screen that always starts a fresh game and never saves to disk.");

        SpawnTestScrapCount = config.Bind(
            "Dev",
            "SpawnTestScrapCount",
            Defaults.SpawnTestScrapCount,
            "Number of random scrap items to spawn on the ship floor at the start of a 'Testing Only' session (0 to disable).");
    }

    /// <summary>
    /// Persists host-configured gameplay/difficulty settings back to the BepInEx config file.
    /// Does not modify client-local UI preferences.
    /// </summary>
    public void ApplyFromLobbySettings(LobbySettings settings)
    {
        var clean = settings.Clone();
        clean.Sanitize();

        StartingCredits.Value = clean.StartingCredits;
        StartingQuota.Value = clean.StartingQuota;
        StartingShipUpgrades.Value = string.Join(",", clean.StartingShipUpgrades);
        LoseScrapOnWipe.Value = clean.LoseScrapOnWipe;
        LoseEquipmentOnDeath.Value = clean.LoseEquipmentOnDeath;
        DeathPenaltyUnrecoveredPercent.Value = clean.DeathPenaltyUnrecoveredPercent;
        DeathPenaltyRecoveredPercent.Value = clean.DeathPenaltyRecoveredPercent;
        EnableKeyAndToolSelling.Value = clean.EnableKeyAndToolSelling;
        KeySellValue.Value = clean.KeySellValue;
        ToolSellValueMultiplier.Value = clean.ToolSellValueMultiplier;

        _configFile.Save();
    }
}
