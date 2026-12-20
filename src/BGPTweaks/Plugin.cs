using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using BepInEx;
using BepInEx.Logging;
using BGPTweaks.Configuration;
using BGPTweaks.State;
using HarmonyLib;
using UnityEngine.Rendering;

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

        if (ModConfig.SkipIntroSplash.Value)
        {
            TryStopSplashScreen();
            Task.Run(() =>
            {
                try
                {
                    var sw = Stopwatch.StartNew();
                    while (!SplashScreen.isFinished && sw.ElapsedMilliseconds < 5000)
                    {
                        TryStopSplashScreen();
                        Thread.Sleep(5);
                    }
                }
                catch
                {
                    // Ignore thread/splash state exceptions once the splash finishes.
                }
            });
        }

        LobbySettings.ResetToLocalConfig();

        Presets = new PresetManager();
        Presets.LoadFromDisk();

        _harmony = new Harmony(MyPluginInfo.PLUGIN_GUID);
        _harmony.PatchAll();

        Log.LogInfo($"{MyPluginInfo.PLUGIN_NAME} v{MyPluginInfo.PLUGIN_VERSION} ({MyPluginInfo.PLUGIN_GUID}) loaded.");
        Log.LogInfo($"Local settings: {LobbySettings.Current.ToSummaryString()}");
    }

    // Do not unpatch Harmony in OnDestroy(): when HideManagerGameObject is false (Thunderstore default),
    // Lethal Company destroys BepInEx's Manager GameObject during initial scene load, which would
    // remove all patches before MenuManager.Start or StartOfRound.Start ever run.

    private static void TryStopSplashScreen()
    {
        try
        {
            SplashScreen.Stop(SplashScreen.StopBehavior.StopImmediate);
        }
        catch
        {
            // Non-fatal if splash screen has already ended or cannot be stopped yet.
        }
    }
}
