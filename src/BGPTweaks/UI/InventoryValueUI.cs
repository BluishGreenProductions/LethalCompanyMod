using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace BGPTweaks.UI;

/// <summary>
/// Overlays upright scrap value (bottom-right) and item weight in lb (top-left) badges
/// with solid black backgrounds over each inventory slot frame in
/// <see cref="HUDManager.itemSlotIconFrames"/>. Counter-rotates against Lethal Company's
/// rotated slot frames so text always renders horizontally.
/// </summary>
public sealed class InventoryValueUI : MonoBehaviour
{
    private const float RefreshInterval = 0.15f;

    private struct SlotBadge
    {
        public GameObject Root;
        public RectTransform Rect;
        public TextMeshProUGUI Label;
        public string LastText;
    }

    private SlotBadge[] _valueBadges = [];
    private SlotBadge[] _weightBadges = [];
    private SlotBadge _carriedTotalBadge;
    private float _nextRefreshTime;

    public static InventoryValueUI? Attach(HUDManager hud)
    {
        if (hud == null || hud.itemSlotIconFrames == null || hud.itemSlotIconFrames.Length == 0)
            return null;

        var existing = hud.GetComponent<InventoryValueUI>();
        if (existing != null)
            return existing;

        var font = hud.clockNumber != null ? hud.clockNumber.font : null;
        int count = hud.itemSlotIconFrames.Length;

        var controller = hud.gameObject.AddComponent<InventoryValueUI>();
        controller._valueBadges = new SlotBadge[count];
        controller._weightBadges = new SlotBadge[count];

        for (int i = 0; i < count; i++)
        {
            var frame = hud.itemSlotIconFrames[i];
            if (frame == null)
                continue;

            var overlay = CreateOverlayContainer(frame.rectTransform, $"BGPTweaks_SlotOverlay_{i}");

            controller._valueBadges[i] = CreateBadge(
                overlay,
                $"BGPTweaks_SlotValue_{i}",
                font,
                new Vector2(1f, 0f),
                new Vector2(1f, 0f),
                new Vector2(1f, 0f),
                new Vector2(-2f, 2f),
                TextAlignmentOptions.BottomRight,
                11f,
                new Color(0.55f, 1f, 0.55f, 1f));

            controller._weightBadges[i] = CreateBadge(
                overlay,
                $"BGPTweaks_SlotWeight_{i}",
                font,
                new Vector2(0f, 1f),
                new Vector2(0f, 1f),
                new Vector2(0f, 1f),
                new Vector2(2f, -2f),
                TextAlignmentOptions.TopLeft,
                10f,
                new Color(1f, 0.92f, 0.65f, 1f));
        }

        controller._carriedTotalBadge = CreateCarriedTotalBadge(hud.itemSlotIconFrames[0], font);
        return controller;
    }

    private static SlotBadge CreateCarriedTotalBadge(Image? leftmostFrame, TMP_FontAsset? font)
    {
        if (leftmostFrame == null || leftmostFrame.transform.parent == null)
            return default;

        var slotParent = leftmostFrame.transform.parent;
        var existing = slotParent.Find("BGPTweaks_CarriedTotal");
        if (existing != null)
        {
            var existingLabel = existing.GetComponentInChildren<TextMeshProUGUI>();
            return new SlotBadge
            {
                Root = existing.gameObject,
                Rect = existing.GetComponent<RectTransform>(),
                Label = existingLabel,
                LastText = string.Empty
            };
        }

        var corners = new Vector3[4];
        leftmostFrame.rectTransform.GetWorldCorners(corners);
        float minX = float.MaxValue;
        float minY = float.MaxValue;
        float maxY = float.MinValue;

        for (int i = 0; i < 4; i++)
        {
            var local = slotParent.InverseTransformPoint(corners[i]);
            if (local.x < minX) minX = local.x;
            if (local.y < minY) minY = local.y;
            if (local.y > maxY) maxY = local.y;
        }

        var badgeGo = new GameObject("BGPTweaks_CarriedTotal", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        badgeGo.transform.SetParent(slotParent, false);

        var badgeRect = badgeGo.GetComponent<RectTransform>();
        badgeRect.anchorMin = new Vector2(0.5f, 0.5f);
        badgeRect.anchorMax = new Vector2(0.5f, 0.5f);
        badgeRect.pivot = new Vector2(1f, 0.5f);
        badgeRect.localRotation = Quaternion.identity;
        badgeRect.localScale = Vector3.one;
        badgeRect.sizeDelta = new Vector2(88f, 22f);
        badgeRect.localPosition = new Vector3(minX - 10f, (minY + maxY) * 0.5f, leftmostFrame.rectTransform.localPosition.z);

        var bg = badgeGo.GetComponent<Image>();
        bg.color = new Color(0f, 0f, 0f, 0.75f);
        bg.raycastTarget = false;

        var textGo = new GameObject("Text", typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
        textGo.transform.SetParent(badgeGo.transform, false);

        var textRect = textGo.GetComponent<RectTransform>();
        textRect.anchorMin = Vector2.zero;
        textRect.anchorMax = Vector2.one;
        textRect.offsetMin = new Vector2(5f, 2f);
        textRect.offsetMax = new Vector2(-5f, -2f);

        var label = textGo.GetComponent<TextMeshProUGUI>();
        if (font != null)
            label.font = font;

        label.alignment = TextAlignmentOptions.MidlineRight;
        label.fontSize = 13f;
        label.enableWordWrapping = false;
        label.overflowMode = TextOverflowModes.Overflow;
        label.raycastTarget = false;
        label.color = new Color(0.55f, 1f, 0.55f, 1f);
        label.text = string.Empty;

        badgeGo.SetActive(false);

        return new SlotBadge
        {
            Root = badgeGo,
            Rect = badgeRect,
            Label = label,
            LastText = string.Empty
        };
    }

    private static RectTransform CreateOverlayContainer(RectTransform frameRect, string name)
    {
        var existing = frameRect.Find(name);
        if (existing != null)
            return existing.GetComponent<RectTransform>();

        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(frameRect, false);

        var rect = go.GetComponent<RectTransform>();
        rect.anchorMin = new Vector2(0.5f, 0.5f);
        rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = Vector2.zero;
        rect.localScale = Vector3.one;

        // Cancel the parent frame's 90-degree Z rotation so badges are upright.
        var inverseRot = Quaternion.Inverse(frameRect.localRotation);
        rect.localRotation = inverseRot;

        Vector2 frameSize = frameRect.rect.size;
        float zAngle = Mathf.Abs(Mathf.DeltaAngle(0f, frameRect.localEulerAngles.z));
        bool swappedAxes = zAngle > 45f && zAngle < 135f;
        rect.sizeDelta = swappedAxes
            ? new Vector2(frameSize.y, frameSize.x)
            : frameSize;

        go.transform.SetAsLastSibling();
        return rect;
    }

    private static SlotBadge CreateBadge(
        RectTransform parent,
        string name,
        TMP_FontAsset? font,
        Vector2 anchorMin,
        Vector2 anchorMax,
        Vector2 pivot,
        Vector2 anchoredPosition,
        TextAlignmentOptions alignment,
        float fontSize,
        Color color)
    {
        var badgeGo = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        badgeGo.transform.SetParent(parent, false);

        var badgeRect = badgeGo.GetComponent<RectTransform>();
        badgeRect.anchorMin = anchorMin;
        badgeRect.anchorMax = anchorMax;
        badgeRect.pivot = pivot;
        badgeRect.anchoredPosition = anchoredPosition;
        badgeRect.sizeDelta = new Vector2(24f, 14f);

        var bg = badgeGo.GetComponent<Image>();
        bg.color = new Color(0f, 0f, 0f, 0.75f);
        bg.raycastTarget = false;

        var textGo = new GameObject("Text", typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
        textGo.transform.SetParent(badgeGo.transform, false);

        var textRect = textGo.GetComponent<RectTransform>();
        textRect.anchorMin = Vector2.zero;
        textRect.anchorMax = Vector2.one;
        textRect.offsetMin = new Vector2(3f, 1f);
        textRect.offsetMax = new Vector2(-3f, -1f);

        var label = textGo.GetComponent<TextMeshProUGUI>();
        if (font != null)
            label.font = font;

        label.alignment = alignment;
        label.fontSize = fontSize;
        label.enableWordWrapping = false;
        label.overflowMode = TextOverflowModes.Overflow;
        label.raycastTarget = false;
        label.color = color;
        label.text = string.Empty;

        badgeGo.SetActive(false);

        return new SlotBadge
        {
            Root = badgeGo,
            Rect = badgeRect,
            Label = label,
            LastText = string.Empty
        };
    }

    private void Update()
    {
        if (Time.unscaledTime < _nextRefreshTime)
            return;

        _nextRefreshTime = Time.unscaledTime + RefreshInterval;

        var hud = HUDManager.Instance;
        var player = GameNetworkManager.Instance?.localPlayerController;
        bool showValue = Plugin.ModConfig != null && Plugin.ModConfig.ShowInventoryScrapValue.Value;
        bool showWeight = Plugin.ModConfig != null && Plugin.ModConfig.ShowInventoryItemWeight.Value;

        int slotLimit = player?.ItemSlots != null
            ? Mathf.Min(_valueBadges.Length, player.ItemSlots.Length)
            : 0;

        int carriedTotal = 0;

        for (int i = 0; i < _valueBadges.Length; i++)
        {
            string valText = string.Empty;
            string weightText = string.Empty;

            if (player != null && i < slotLimit)
            {
                var item = player.ItemSlots[i];
                if (item != null && item.itemProperties != null)
                {
                    if (item.itemProperties.isScrap && item.scrapValue > 0)
                    {
                        carriedTotal += item.scrapValue;
                        if (showValue)
                        {
                            valText = $"${item.scrapValue}";
                        }
                    }

                    if (showWeight)
                    {
                        // Exact vanilla weight formula from HUDManager.UpdateWeightCounter.
                        int lbs = Mathf.RoundToInt(Mathf.Clamp(item.itemProperties.weight - 1f, 0f, 100f) * 105f);
                        if (lbs > 0 || item.itemProperties.isScrap)
                        {
                            weightText = $"{lbs} lb";
                        }
                    }
                }
            }

            UpdateBadge(ref _valueBadges[i], valText);
            UpdateBadge(ref _weightBadges[i], weightText);
        }

        bool showTotal =
            showValue &&
            carriedTotal > 0 &&
            hud != null &&
            !hud.hudHidden &&
            player != null &&
            !player.isPlayerDead &&
            !player.inTerminalMenu &&
            !player.inSpecialMenu &&
            (player.quickMenuManager == null || !player.quickMenuManager.isMenuOpen);

        UpdateBadge(ref _carriedTotalBadge, showTotal ? $"${carriedTotal}" : string.Empty, paddingX: 10f, paddingY: 6f);
    }

    private static void UpdateBadge(ref SlotBadge badge, string text, float paddingX = 6f, float paddingY = 2f)
    {
        if (badge.Root == null || badge.Label == null || badge.LastText == text)
            return;

        badge.LastText = text;
        if (string.IsNullOrEmpty(text))
        {
            badge.Label.text = string.Empty;
            badge.Root.SetActive(false);
            return;
        }

        badge.Root.SetActive(true);
        badge.Label.text = text;
        Vector2 pref = badge.Label.GetPreferredValues(text);
        badge.Rect.sizeDelta = new Vector2(Mathf.Ceil(pref.x) + paddingX, Mathf.Ceil(pref.y) + paddingY);
    }
}
