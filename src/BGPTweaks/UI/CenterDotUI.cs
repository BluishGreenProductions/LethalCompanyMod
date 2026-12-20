using BGPTweaks.Patches.PlayerUI;
using BGPTweaks.State;
using GameNetcodeStuff;
using UnityEngine;
using UnityEngine.UI;

namespace BGPTweaks.UI;

/// <summary>
/// Displays an accessibility dot at the center of the screen (layered behind the
/// vanilla Hand interact icon), a Swap icon offset to the left when the player's
/// inventory is full and hovering over strictly higher-value scrap, and a 75%
/// opacity black background behind HUD interaction/swap prompt text.
/// </summary>
public sealed class CenterDotUI : MonoBehaviour
{
    private const float SwapOffsetX = -42f;
    private static readonly Color TextBgColor = new(0f, 0f, 0f, 0.75f);

    private Image _dotImage = null!;
    private Image _swapImage = null!;
    private bool _anchoredBehindCursorIcon;

    private Image? _cursorTipBg;
    private RectTransform? _cursorTipBgRect;
    private string _lastTipText = string.Empty;

    public static CenterDotUI? Attach(HUDManager hud)
    {
        if (hud == null)
            return null;

        var parent = hud.HUDContainer != null ? hud.HUDContainer.transform : hud.transform;
        var existing = parent.Find("BGPTweaks_CenterDot");
        if (existing != null)
            return existing.GetComponent<CenterDotUI>();

        var root = new GameObject("BGPTweaks_CenterDot", typeof(RectTransform));
        root.transform.SetParent(parent, false);

        var rootRect = root.GetComponent<RectTransform>();
        rootRect.anchorMin = new Vector2(0.5f, 0.5f);
        rootRect.anchorMax = new Vector2(0.5f, 0.5f);
        rootRect.pivot = new Vector2(0.5f, 0.5f);
        rootRect.anchoredPosition = Vector2.zero;
        rootRect.sizeDelta = Vector2.zero;

        var dotGo = new GameObject("Dot", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        dotGo.transform.SetParent(root.transform, false);
        var dotRect = dotGo.GetComponent<RectTransform>();
        dotRect.anchorMin = new Vector2(0.5f, 0.5f);
        dotRect.anchorMax = new Vector2(0.5f, 0.5f);
        dotRect.pivot = new Vector2(0.5f, 0.5f);
        dotRect.anchoredPosition = Vector2.zero;
        dotRect.sizeDelta = new Vector2(20f, 20f);
        var dotImg = dotGo.GetComponent<Image>();
        dotImg.sprite = CenterDotIcons.DotSprite;
        dotImg.preserveAspect = true;
        dotImg.raycastTarget = false;
        dotImg.color = new Color(1f, 1f, 1f, 0.85f);

        var swapGo = new GameObject("SwapIcon", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        swapGo.transform.SetParent(root.transform, false);
        var swapRect = swapGo.GetComponent<RectTransform>();
        swapRect.anchorMin = new Vector2(0.5f, 0.5f);
        swapRect.anchorMax = new Vector2(0.5f, 0.5f);
        swapRect.pivot = new Vector2(0.5f, 0.5f);
        swapRect.anchoredPosition = new Vector2(SwapOffsetX, 0f);
        swapRect.sizeDelta = new Vector2(28f, 28f);
        var swapImg = swapGo.GetComponent<Image>();
        swapImg.sprite = CenterDotIcons.SwapSprite;
        swapImg.preserveAspect = true;
        swapImg.raycastTarget = false;
        swapImg.color = Color.white;
        swapImg.enabled = false;

        var controller = root.AddComponent<CenterDotUI>();
        controller._dotImage = dotImg;
        controller._swapImage = swapImg;
        return controller;
    }

    private void LateUpdate()
    {
        var hud = HUDManager.Instance;
        var player = GameNetworkManager.Instance?.localPlayerController;

        if (!_anchoredBehindCursorIcon &&
            player != null &&
            player.cursorIcon != null &&
            player.cursorIcon.transform.parent != null)
        {
            var cursorParent = player.cursorIcon.transform.parent;
            transform.SetParent(cursorParent, false);
            var rootRect = GetComponent<RectTransform>();
            rootRect.anchorMin = new Vector2(0.5f, 0.5f);
            rootRect.anchorMax = new Vector2(0.5f, 0.5f);
            rootRect.pivot = new Vector2(0.5f, 0.5f);
            rootRect.anchoredPosition = Vector2.zero;
            rootRect.localScale = Vector3.one;
            rootRect.localRotation = Quaternion.identity;
            transform.SetSiblingIndex(0);
            _anchoredBehindCursorIcon = true;
        }

        bool shouldShow =
            Plugin.ModConfig != null &&
            Plugin.ModConfig.ShowCenterDot.Value &&
            hud != null &&
            !hud.hudHidden &&
            player != null &&
            !player.isPlayerDead &&
            !player.inTerminalMenu &&
            !player.inSpecialMenu &&
            !player.inSpecialInteractAnimation &&
            !BunkSleepManager.IsLocalPlayerSleeping &&
            (player.quickMenuManager == null || !player.quickMenuManager.isMenuOpen);

        if (!shouldShow)
        {
            if (_dotImage.enabled) _dotImage.enabled = false;
            if (_swapImage.enabled) _swapImage.enabled = false;
            UpdateCursorTipBackground(player, visible: false);
            return;
        }

        if (!_dotImage.enabled)
            _dotImage.enabled = true;

        if (AutoSwapHelper.TryFindAutoSwapTarget(player, out var hoveredScrap, out int swapSlot) && hoveredScrap != null)
        {
            if (!_swapImage.enabled)
                _swapImage.enabled = true;

            if (player!.cursorTip != null && swapSlot >= 0 && swapSlot < player.ItemSlots.Length)
            {
                var held = player.ItemSlots[swapSlot];
                int heldVal = held != null ? held.scrapValue : 0;
                player.cursorTip.text = $"Swap (${hoveredScrap.scrapValue} > ${heldVal}) [E]";
            }
        }
        else
        {
            if (_swapImage.enabled)
                _swapImage.enabled = false;
        }

        UpdateCursorTipBackground(player, visible: true);
    }

    private void UpdateCursorTipBackground(PlayerControllerB? player, bool visible)
    {
        var tip = player != null ? player.cursorTip : null;
        bool hasTip =
            visible &&
            tip != null &&
            tip.enabled &&
            tip.gameObject.activeInHierarchy &&
            !string.IsNullOrWhiteSpace(tip.text);

        if (!hasTip || tip == null || tip.transform.parent == null)
        {
            if (_cursorTipBg != null && _cursorTipBg.enabled)
                _cursorTipBg.enabled = false;
            _lastTipText = string.Empty;
            return;
        }

        if (_cursorTipBg == null)
        {
            var tipParent = tip.transform.parent;
            var existing = tipParent.Find("BGPTweaks_CursorTipBg");
            GameObject bgGo;
            if (existing != null)
            {
                bgGo = existing.gameObject;
            }
            else
            {
                bgGo = new GameObject("BGPTweaks_CursorTipBg", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
                bgGo.transform.SetParent(tipParent, false);
            }

            _cursorTipBgRect = bgGo.GetComponent<RectTransform>();
            _cursorTipBgRect.pivot = new Vector2(0.5f, 0.5f);

            _cursorTipBg = bgGo.GetComponent<Image>();
            _cursorTipBg.color = TextBgColor;
            _cursorTipBg.raycastTarget = false;
            _cursorTipBg.enabled = false;

            bgGo.transform.SetSiblingIndex(tip.transform.GetSiblingIndex());
        }

        if (_cursorTipBgRect == null)
            return;

        // Keep background strictly behind cursorTip in sibling order.
        int tipIndex = tip.transform.GetSiblingIndex();
        int bgIndex = _cursorTipBg.transform.GetSiblingIndex();
        if (bgIndex > tipIndex)
        {
            _cursorTipBg.transform.SetSiblingIndex(tipIndex);
        }

        if (tip.text == _lastTipText && _cursorTipBg.enabled)
            return;

        var tipRect = tip.rectTransform;
        _cursorTipBgRect.anchorMin = tipRect.anchorMin;
        _cursorTipBgRect.anchorMax = tipRect.anchorMax;
        _cursorTipBgRect.localRotation = tipRect.localRotation;
        _cursorTipBgRect.localScale = tipRect.localScale;

        tip.ForceMeshUpdate(false, false);
        Bounds b = tip.textBounds;
        if (b.size.x > 0.5f && b.size.y > 0.5f)
        {
            _cursorTipBgRect.sizeDelta = new Vector2(b.size.x + 14f, b.size.y + 8f);
            _cursorTipBgRect.localPosition = tipRect.localPosition + new Vector3(
                b.center.x * tipRect.localScale.x,
                b.center.y * tipRect.localScale.y,
                0f);
            _cursorTipBg.enabled = true;
            _lastTipText = tip.text;
        }
        else
        {
            _cursorTipBg.enabled = false;
            _lastTipText = string.Empty;
        }
    }
}
