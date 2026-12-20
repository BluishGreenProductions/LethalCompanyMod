using System;
using BGPTweaks.State;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace BGPTweaks.UI;

/// <summary>
/// Full-screen darkened vignette and crisp bottom status/toast overlay shown while
/// sleeping in the ship's Bunkbeds (and briefly for wake-up / enemy kick-out notices).
/// Rendered on a standalone top-level ScreenSpaceOverlay Canvas so text stays sharp.
/// </summary>
public sealed class BunkSleepOverlayUI : MonoBehaviour
{
    public static BunkSleepOverlayUI? CurrentInstance { get; private set; }

    private static Texture2D? _vignetteTex;
    private static TMP_FontAsset? _crispFont;

    private CanvasGroup _vignetteGroup = null!;
    private TextMeshProUGUI _statusLabel = null!;
    private CanvasGroup _noticeGroup = null!;
    private TextMeshProUGUI _noticeLabel = null!;
    private float _noticeHideTime;

    public static BunkSleepOverlayUI? Attach(HUDManager hud)
    {
        if (hud == null)
            return null;

        if (CurrentInstance != null)
            return CurrentInstance;

        var go = new GameObject(
            "BGPTweaks_BunkSleepOverlay",
            typeof(RectTransform),
            typeof(Canvas),
            typeof(CanvasScaler));
        go.transform.SetParent(null, false);

        var canvas = go.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 40;
        canvas.pixelPerfect = false;

        var scaler = go.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;

        var ui = go.AddComponent<BunkSleepOverlayUI>();
        ui.BuildUI(go.transform, ResolveCrispFont(hud));
        CurrentInstance = ui;

        BunkSleepManager.NoticeRequested -= ui.OnNoticeRequested;
        BunkSleepManager.NoticeRequested += ui.OnNoticeRequested;

        return ui;
    }

    public static void UpdateSleepStatus(int hp, float healRate)
    {
        if (CurrentInstance == null || CurrentInstance._statusLabel == null)
            return;

        string rateText = hp >= 100
            ? "Full HP"
            : (healRate >= 1.5f ? "+2 HP/s - Lights Off" : "+1 HP/s");

        CurrentInstance._statusLabel.text = $"Sleeping...   Hold [E] to wake up   |   HP: {hp} / 100  ({rateText})";
    }

    public static void ShowNotice(string message, float duration = 3.5f)
    {
        CurrentInstance?.OnNoticeRequested(message, duration);
    }

    private void OnDestroy()
    {
        BunkSleepManager.NoticeRequested -= OnNoticeRequested;
        if (CurrentInstance == this)
            CurrentInstance = null;
    }

    private void OnNoticeRequested(string message, float duration)
    {
        if (_noticeLabel == null)
            return;

        _noticeLabel.text = message;
        _noticeHideTime = Time.unscaledTime + Mathf.Max(0.5f, duration);
    }

    private void Update()
    {
        var qm = GameNetworkManager.Instance?.localPlayerController?.quickMenuManager;
        bool pauseOpen = qm != null && qm.isMenuOpen;
        if (pauseOpen)
        {
            _vignetteGroup.alpha = 0f;
            _noticeGroup.alpha = 0f;
            return;
        }

        bool sleeping = BunkSleepManager.IsLocalPlayerSleeping;
        float targetVig = sleeping ? 1f : 0f;
        _vignetteGroup.alpha = Mathf.Lerp(_vignetteGroup.alpha, targetVig, Time.unscaledDeltaTime * 5f);

        bool showNotice = Time.unscaledTime < _noticeHideTime && !string.IsNullOrEmpty(_noticeLabel.text);
        float targetNotice = showNotice ? 1f : 0f;
        _noticeGroup.alpha = Mathf.Lerp(_noticeGroup.alpha, targetNotice, Time.unscaledDeltaTime * 8f);
    }

    private void BuildUI(Transform root, TMP_FontAsset? font)
    {
        // Full-screen radial vignette (dark center, darker edges).
        var vigGo = new GameObject("Vignette", typeof(RectTransform), typeof(CanvasRenderer), typeof(RawImage), typeof(CanvasGroup));
        vigGo.transform.SetParent(root, false);
        var vigRect = vigGo.GetComponent<RectTransform>();
        vigRect.anchorMin = Vector2.zero;
        vigRect.anchorMax = Vector2.one;
        vigRect.offsetMin = Vector2.zero;
        vigRect.offsetMax = Vector2.zero;

        var vigImg = vigGo.GetComponent<RawImage>();
        vigImg.texture = GetOrCreateVignetteTexture();
        vigImg.raycastTarget = false;

        _vignetteGroup = vigGo.GetComponent<CanvasGroup>();
        _vignetteGroup.alpha = 0f;
        _vignetteGroup.blocksRaycasts = false;
        _vignetteGroup.interactable = false;

        // Bottom status bar while sleeping.
        var statusBgGo = new GameObject("StatusBg", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        statusBgGo.transform.SetParent(vigGo.transform, false);
        var sBgRect = statusBgGo.GetComponent<RectTransform>();
        sBgRect.anchorMin = new Vector2(0.5f, 0f);
        sBgRect.anchorMax = new Vector2(0.5f, 0f);
        sBgRect.pivot = new Vector2(0.5f, 0f);
        sBgRect.anchoredPosition = new Vector2(0f, 64f);
        sBgRect.sizeDelta = new Vector2(860f, 52f);
        var sBg = statusBgGo.GetComponent<Image>();
        sBg.color = new Color(0f, 0f, 0f, 0.72f);
        sBg.raycastTarget = false;

        _statusLabel = CreateLabel(statusBgGo.transform, "StatusText", string.Empty, font, 22f, new Color(0.95f, 0.88f, 0.72f, 1f));
        _statusLabel.fontStyle = FontStyles.Bold;
        _statusLabel.rectTransform.anchorMin = Vector2.zero;
        _statusLabel.rectTransform.anchorMax = Vector2.one;
        _statusLabel.rectTransform.offsetMin = new Vector2(14f, 4f);
        _statusLabel.rectTransform.offsetMax = new Vector2(-14f, -4f);

        // Standalone toast notice (persists briefly after waking / being kicked out).
        var noticeGo = new GameObject("NoticeBg", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(CanvasGroup));
        noticeGo.transform.SetParent(root, false);
        var nRect = noticeGo.GetComponent<RectTransform>();
        nRect.anchorMin = new Vector2(0.5f, 0f);
        nRect.anchorMax = new Vector2(0.5f, 0f);
        nRect.pivot = new Vector2(0.5f, 0f);
        nRect.anchoredPosition = new Vector2(0f, 132f);
        nRect.sizeDelta = new Vector2(760f, 48f);
        var nBg = noticeGo.GetComponent<Image>();
        nBg.color = new Color(0.18f, 0.04f, 0.03f, 0.88f);
        nBg.raycastTarget = false;

        _noticeGroup = noticeGo.GetComponent<CanvasGroup>();
        _noticeGroup.alpha = 0f;
        _noticeGroup.blocksRaycasts = false;
        _noticeGroup.interactable = false;

        _noticeLabel = CreateLabel(noticeGo.transform, "NoticeText", string.Empty, font, 20f, new Color(1f, 0.72f, 0.42f, 1f));
        _noticeLabel.fontStyle = FontStyles.Bold;
        _noticeLabel.rectTransform.anchorMin = Vector2.zero;
        _noticeLabel.rectTransform.anchorMax = Vector2.one;
        _noticeLabel.rectTransform.offsetMin = new Vector2(14f, 4f);
        _noticeLabel.rectTransform.offsetMax = new Vector2(-14f, -4f);
    }

    private static TextMeshProUGUI CreateLabel(
        Transform parent,
        string name,
        string text,
        TMP_FontAsset? font,
        float fontSize,
        Color color)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
        go.transform.SetParent(parent, false);
        var lbl = go.GetComponent<TextMeshProUGUI>();
        if (font != null)
            lbl.font = font;
        lbl.text = text;
        lbl.fontSize = fontSize;
        lbl.alignment = TextAlignmentOptions.Center;
        lbl.color = color;
        lbl.raycastTarget = false;
        lbl.enableWordWrapping = false;
        lbl.overflowMode = TextOverflowModes.Ellipsis;
        return lbl;
    }

    private static Texture2D GetOrCreateVignetteTexture()
    {
        if (_vignetteTex != null)
            return _vignetteTex;

        const int size = 128;
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, mipChain: false)
        {
            name = "BGPTweaks_SleepVignette",
            hideFlags = HideFlags.HideAndDontSave,
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear
        };

        var pixels = new Color[size * size];
        for (int y = 0; y < size; y++)
        {
            float ny = (y / (float)(size - 1)) * 2f - 1f;
            for (int x = 0; x < size; x++)
            {
                float nx = (x / (float)(size - 1)) * 2f - 1f;
                float dist = Mathf.Clamp01(Mathf.Sqrt(nx * nx + ny * ny) / 1.35f);
                float alpha = Mathf.Lerp(0.56f, 0.90f, dist * dist);
                pixels[y * size + x] = new Color(0f, 0f, 0f, alpha);
            }
        }

        tex.SetPixels(pixels);
        tex.Apply(updateMipmaps: false, makeNoLongerReadable: true);
        _vignetteTex = tex;
        return tex;
    }

    private static TMP_FontAsset? ResolveCrispFont(HUDManager hud)
    {
        if (_crispFont != null)
            return _crispFont;

        try
        {
            var osFont = Font.CreateDynamicFontFromOSFont(
                new[] { "Segoe UI", "Consolas", "Arial", "Tahoma" },
                48);
            if (osFont != null)
            {
                var tmpFont = TMP_FontAsset.CreateFontAsset(osFont);
                if (tmpFont != null)
                {
                    tmpFont.name = "BGPTweaks_SleepOverlay_SDF";
                    _crispFont = tmpFont;
                    return _crispFont;
                }
            }
        }
        catch (Exception ex)
        {
            Plugin.Log?.LogWarning($"[BunkSleepOverlay] Failed to create dynamic OS SDF font: {ex.Message}");
        }

        if (TMP_Settings.defaultFontAsset != null)
            return TMP_Settings.defaultFontAsset;

        return hud.clockNumber != null ? hud.clockNumber.font : null;
    }
}
