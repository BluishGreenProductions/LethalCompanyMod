using BepInEx.Configuration;

namespace BGPTweaks.Configuration;

/// <summary>
/// Holds all BepInEx configuration entries for BGPTweaks.
/// BepInEx automatically reads and writes these values to
/// BepInEx/config/&lt;PLUGIN_GUID&gt;.cfg when bound.
/// </summary>
public sealed class ModConfig
{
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
    public ConfigEntry<bool> AutoSwapLowestScrap { get; }
    public ConfigEntry<bool> ShowShipScrapByClock { get; }
    public ConfigEntry<bool> EnableKeyAndToolSelling { get; }
    public ConfigEntry<int> KeySellValue { get; }
    public ConfigEntry<float> ToolSellValueMultiplier { get; }

    public ModConfig(ConfigFile config)
    {
        StartingCredits = config.Bind(
            "Difficulty",
            "StartingCredits",
            60,
            "Credits available at the terminal when starting a new lobby/save.");

        StartingQuota = config.Bind(
            "Difficulty",
            "StartingQuota",
            130,
            "Profit quota required on the first cycle when starting a new lobby/save.");

        StartingShipUpgrades = config.Bind(
            "Difficulty",
            "StartingShipUpgrades",
            string.Empty,
            "Comma-separated list of ship unlockable names to grant when starting a new save (e.g., \"Teleporter,Loud horn\").");

        LoseScrapOnWipe = config.Bind(
            "Difficulty",
            "LoseScrapOnWipe",
            true,
            "When true, all scrap on the ship is lost if all employees die (vanilla behavior).");

        LoseEquipmentOnDeath = config.Bind(
            "Difficulty",
            "LoseEquipmentOnDeath",
            true,
            "When true, employees drop/lose their purchased equipment on death (vanilla behavior).");

        DeathPenaltyUnrecoveredPercent = config.Bind(
            "Difficulty",
            "DeathPenaltyUnrecoveredPercent",
            20f,
            "Percentage of group credits deducted per dead employee whose body is NOT recovered (0-100). Set to 0 to disable.");

        DeathPenaltyRecoveredPercent = config.Bind(
            "Difficulty",
            "DeathPenaltyRecoveredPercent",
            8f,
            "Percentage of group credits deducted per dead employee whose body IS recovered to the ship (0-100). Set to 0 to disable.");

        ShowCenterDot = config.Bind(
            "PlayerUI",
            "ShowCenterDot",
            true,
            "Display a small accessibility dot at the center of the screen during gameplay.");

        ShowInventoryScrapValue = config.Bind(
            "PlayerUI",
            "ShowInventoryScrapValue",
            true,
            "Display each held scrap item's credit value over its inventory slot container.");

        AutoSwapLowestScrap = config.Bind(
            "PlayerUI",
            "AutoSwapLowestScrap",
            true,
            "When inventory is full and picking up scrap, automatically swap it with the lowest-value held scrap item.");

        ShowShipScrapByClock = config.Bind(
            "PlayerUI",
            "ShowShipScrapByClock",
            true,
            "When inside the ship, display the total value of scrap on board to the right of the clock.");

        EnableKeyAndToolSelling = config.Bind(
            "PlayerUI",
            "EnableKeyAndToolSelling",
            true,
            "Allow selling keys and purchased tools at the Company desk.");

        KeySellValue = config.Bind(
            "PlayerUI",
            "KeySellValue",
            3,
            "Credit value for keys when sold at the Company desk.");

        ToolSellValueMultiplier = config.Bind(
            "PlayerUI",
            "ToolSellValueMultiplier",
            0.5f,
            "Fraction of a tool's purchase price refunded when sold at the Company desk (e.g., 0.5 = half price).");
    }
}
