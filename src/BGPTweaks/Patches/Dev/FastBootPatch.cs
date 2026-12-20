using System;
using System.Collections;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace BGPTweaks.Patches.Dev;

/// <summary>
/// Skips Unity's splash logo, the Online/LAN launch prompt, the boot-up animation,
/// cold-open cinematics, and the settings-load delay so development builds reach
/// the Main Menu as quickly as possible.
/// </summary>
[HarmonyPatch]
internal static class FastBootPatch
{
    [HarmonyPatch(typeof(IngamePlayerSettings), nameof(IngamePlayerSettings.waitToLoadSettings))]
    [HarmonyPrefix]
    private static bool FastLoadSettings(IngamePlayerSettings __instance, ref IEnumerator __result)
    {
        if (Plugin.ModConfig == null || !Plugin.ModConfig.SkipIntroSplash.Value)
            return true;

        __result = FastLoadSettingsCoroutine(__instance);
        return false;
    }

    private static IEnumerator FastLoadSettingsCoroutine(IngamePlayerSettings instance)
    {
        ES3.Init();

        try
        {
            instance.LoadSettingsFromPrefs();
            instance.UpdateGameToMatchSettings();
        }
        catch (Exception ex)
        {
            instance.DisplaySaveFileError(ex);
            yield break;
        }

        var preInit = UnityEngine.Object.FindObjectOfType<PreInitSceneScript>();
        if (preInit != null)
        {
            preInit.SetLaunchPanelsEnabled();
            if (instance.settings.playerHasFinishedSetup)
            {
                preInit.SkipToFinalSetting();
            }
        }
    }

    [HarmonyPatch(typeof(PreInitSceneScript), nameof(PreInitSceneScript.Start))]
    [HarmonyPostfix]
    private static void SkipPreInitPrompt(PreInitSceneScript __instance)
    {
        if (Plugin.ModConfig == null || !Plugin.ModConfig.SkipIntroSplash.Value)
            return;

        if (__instance.choseLaunchOption)
            return;

        if (__instance.FileCorruptedPanel != null && __instance.FileCorruptedPanel.activeSelf)
            return;

        if (IngamePlayerSettings.Instance != null && IngamePlayerSettings.Instance.encounteredErrorDuringSave)
            return;

        try
        {
            SplashScreen.Stop(SplashScreen.StopBehavior.StopImmediate);
        }
        catch
        {
            // Non-fatal if already finished.
        }

        __instance.choseLaunchOption = true;
        IngamePlayerSettings.Instance?.SetPlayerFinishedLaunchOptions();

        string targetScene = Plugin.ModConfig.FastBootOnlineMode.Value
            ? "InitScene"
            : "InitSceneLANMode";

        Plugin.Log?.LogInfo($"[FastBoot] Skipping PreInit launch screen -> {targetScene}.");
        SceneManager.LoadScene(targetScene);
    }

    [HarmonyPatch(typeof(InitializeGame), nameof(InitializeGame.Start))]
    [HarmonyPrefix]
    private static bool SkipBootUpAnimatics(InitializeGame __instance)
    {
        if (Plugin.ModConfig == null || !Plugin.ModConfig.SkipIntroSplash.Value)
            return true;

        __instance.runBootUpScreen = false;
        __instance.playColdOpenCinematic = false;
        __instance.playColdOpenCinematic2 = false;
        __instance.hasSkipped = true;

        // Wait one frame so InitScene's DontDestroyOnLoad singletons finish initializing.
        __instance.StartCoroutine(LoadMainMenuNextFrame());
        return false;
    }

    private static IEnumerator LoadMainMenuNextFrame()
    {
        yield return null;
        Plugin.Log?.LogInfo("[FastBoot] Skipping boot-up animatics -> MainMenu.");
        SceneManager.LoadScene("MainMenu");
    }

    [HarmonyPatch(typeof(IngamePlayerSettings), nameof(IngamePlayerSettings.UpdateGameToMatchSettings))]
    [HarmonyPostfix]
    private static void ApplyTestWindowOverride()
    {
        var testWin = Environment.GetEnvironmentVariable("BGPTWEAKS_TEST_WINDOW");
        if (string.IsNullOrWhiteSpace(testWin))
            return;

        var parts = testWin.Split('x', 'X');
        if (parts.Length == 2 &&
            int.TryParse(parts[0].Trim(), out int width) &&
            int.TryParse(parts[1].Trim(), out int height) &&
            width >= 640 && height >= 360)
        {
            Screen.SetResolution(width, height, FullScreenMode.Windowed);
        }
    }
}
