using BepInEx;
using BepInEx.Logging;
using BGPTweaks.Configuration;
using BGPTweaks.Networking;
using BGPTweaks.State;
using HarmonyLib;

namespace BGPTweaks;

/// <summary>
/// Main entry point for BGPTweaks. BepInEx instantiates this MonoBehaviour-derived class
/// before the game's scenes load and invokes <see cref="Awake"/>.
/// </summary>
[BepInPlugin(MyPluginInfo.PLUGIN_GUID, MyPluginInfo.PLUGIN_NAME, MyPluginInfo.PLUGIN_VERSION)]
public sealed class Plugin : BaseUnityPlugin
{
    public static Plugin Instance { get; private set; } = null!;
    public static ManualLogSource Log { get; private set; } = null!;
    public static ModConfig ModConfig { get; private set; } = null!;
    public static PresetManager Presets { get; private set; } = null!;

    private Harmony? _harmony;

    private void Awake()
    {
        Instance = this;
        Log = Logger;

        ModConfig = new ModConfig(Config);
        LobbySettings.ResetToLocalConfig();

        Presets = new PresetManager();
        Presets.LoadFromDisk();

        _harmony = new Harmony(MyPluginInfo.PLUGIN_GUID);
        _harmony.PatchAll();

        Log.LogInfo($"{MyPluginInfo.PLUGIN_NAME} v{MyPluginInfo.PLUGIN_VERSION} ({MyPluginInfo.PLUGIN_GUID}) loaded.");
        Log.LogInfo($"Local settings: {LobbySettings.Current.ToSummaryString()}");
    }

    private void OnDestroy()
    {
        SettingsSync.Shutdown();
        _harmony?.UnpatchSelf();
    }
}
