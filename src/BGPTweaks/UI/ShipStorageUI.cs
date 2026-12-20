using System;
using System.Collections;
using System.Collections.Generic;
using BGPTweaks.State;
using GameNetcodeStuff;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace BGPTweaks.UI;

/// <summary>
/// Interactive drag-and-drop Scrap Storage UI opened from the ship's repurposed File Cabinet.
/// Scrap only (tools belong on the ship's storage shelves). Includes Dump All Scrap and
/// Auto-Fill (up to 3 regular + 1 two-handed, prioritizing highest value; fills 4th slot
/// with regular scrap if no two-handed item is available).
/// </summary>
public sealed class ShipStorageUI : MonoBehaviour
{
    public static ShipStorageUI? CurrentInstance { get; private set; }
    public static bool IsOpen => CurrentInstance != null && CurrentInstance._backdrop != null && CurrentInstance._backdrop.activeSelf;
    public static bool IsBusy => CurrentInstance != null && CurrentInstance._isBusy;

    private enum SortMode
    {
        ValueDesc,
        ValueAsc,
        WeightAsc,
        NameAsc
    }

    private sealed class DragPayload
    {
        public bool FromStorage;
        public ulong NetId;
        public int SourceSlotIndex = -1;
        public Sprite? Icon;
        public string Label = string.Empty;
    }

    private static TMP_FontAsset? _crispFont;

    private TMP_FontAsset? _font;
    private CanvasGroup _canvasGroup = null!;
    private GameObject _backdrop = null!;
    private TextMeshProUGUI _summaryLabel = null!;
    private TextMeshProUGUI _sortButtonLabel = null!;
    private TextMeshProUGUI _statusLabel = null!;
    private RectTransform _storageGridContent = null!;
    private RectTransform _inventoryRow = null!;
    private GameObject _dragGhost = null!;
    private Image _dragGhostIcon = null!;
    private TextMeshProUGUI _dragGhostLabel = null!;
    private RectTransform _dragGhostRect = null!;

    private SortMode _sortMode = SortMode.ValueDesc;
    private bool _isBusy;
    private DragPayload? _activeDrag;
    private float _nextInventoryRefresh;

    public static ShipStorageUI? Attach(HUDManager hud)
    {
        if (hud == null)
            return null;

        if (CurrentInstance != null)
            return CurrentInstance;

        var go = new GameObject(
            "BGPTweaks_ShipStorageUI",
            typeof(RectTransform),
            typeof(Canvas),
            typeof(CanvasScaler),
            typeof(GraphicRaycaster),
            typeof(CanvasGroup));
        // Must remain a top-level root GameObject (NOT parented under hud.transform)
        // so Unity renders it directly at native resolution instead of inheriting
        // Lethal Company's low-res 860x520 ScreenSpaceCamera CRT Canvas.
        go.transform.SetParent(null, false);

        var canvas = go.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 100;
        canvas.pixelPerfect = false;

        var scaler = go.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;

        var canvasGroup = go.GetComponent<CanvasGroup>();
        canvasGroup.ignoreParentGroups = true;
        canvasGroup.interactable = true;
        canvasGroup.blocksRaycasts = false;

        var ui = go.AddComponent<ShipStorageUI>();
        ui._canvasGroup = canvasGroup;
        ui._font = ResolveCrispFont(hud);
        ui.BuildUI(go.transform);
        ui._backdrop.SetActive(false);
        ui._dragGhost.SetActive(false);

        CurrentInstance = ui;
        return ui;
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
                    tmpFont.name = "BGPTweaks_CrispUI_SDF";
                    _crispFont = tmpFont;
                    Plugin.Log?.LogInfo($"[ShipStorageUI] Created crisp dynamic TMP font from OS font '{osFont.name}'.");
                    return _crispFont;
                }
            }
        }
        catch (Exception ex)
        {
            Plugin.Log?.LogWarning($"[ShipStorageUI] Failed to create dynamic OS SDF font: {ex.Message}");
        }

        if (TMP_Settings.defaultFontAsset != null)
            return TMP_Settings.defaultFontAsset;

        return hud.clockNumber != null ? hud.clockNumber.font : null;
    }

    public static void Open()
    {
        if (CurrentInstance == null)
        {
            if (HUDManager.Instance != null)
                Attach(HUDManager.Instance);
            else
                return;
        }

        CurrentInstance?.OpenInternal();
    }

    public static void Close()
    {
        CurrentInstance?.CloseInternal();
    }

    public static bool DumpAllScrapQuick()
    {
        if (CurrentInstance == null)
        {
            if (HUDManager.Instance != null)
                Attach(HUDManager.Instance);
            else
                return false;
        }

        if (CurrentInstance == null || CurrentInstance._isBusy)
            return false;

        CurrentInstance.StartCoroutine(CurrentInstance.DumpAllScrapCoroutine(fromWorldQuickDump: true));
        return true;
    }

    private void OnDestroy()
    {
        if (_backdrop != null && _backdrop.activeSelf)
        {
            CloseInternal();
        }

        ShipStorageManager.StorageChanged -= OnStorageChanged;
        if (CurrentInstance == this)
            CurrentInstance = null;
    }

    private void OpenInternal()
    {
        var player = GameNetworkManager.Instance?.localPlayerController;
        if (player == null || player.isPlayerDead || player.inTerminalMenu)
            return;

        ShipStorageManager.InitializeForSession();

        if (EventSystem.current == null)
        {
            Plugin.Log?.LogWarning("[ShipStorageUI] EventSystem.current is null; UI clicks/drags may not register.");
        }

        _backdrop.transform.SetAsLastSibling();
        _dragGhost.transform.SetAsLastSibling();
        transform.SetAsLastSibling();
        _backdrop.SetActive(true);
        _canvasGroup.blocksRaycasts = true;
        _dragGhost.SetActive(false);
        _activeDrag = null;

        player.inSpecialMenu = true;
        player.disableMoveInput = true;
        player.disableLookInput = true;
        player.moveInputVector = Vector2.zero;

        if (player.cursorIcon != null)
            player.cursorIcon.enabled = false;
        if (player.cursorTip != null)
            player.cursorTip.text = string.Empty;

        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;
        if (HUDManager.Instance != null && HUDManager.Instance.defaultCursorTex != null)
        {
            Cursor.SetCursor(HUDManager.Instance.defaultCursorTex, Vector2.zero, CursorMode.Auto);
        }

        ShipStorageManager.StorageChanged -= OnStorageChanged;
        ShipStorageManager.StorageChanged += OnStorageChanged;

        SetStatus("Drag scrap between Storage & Inventory, or click a stored item to grab.");
        RefreshAll();
        Plugin.Log?.LogInfo("[ShipStorageUI] Opened Scrap Storage UI.");
    }

    private void CloseInternal()
    {
        ShipStorageManager.StorageChanged -= OnStorageChanged;
        _canvasGroup.blocksRaycasts = false;
        _backdrop.SetActive(false);
        _dragGhost.SetActive(false);
        _activeDrag = null;

        var player = GameNetworkManager.Instance?.localPlayerController;
        if (player != null)
        {
            player.inSpecialMenu = false;
            player.disableMoveInput = false;
            player.disableLookInput = false;
            if (!player.inTerminalMenu && (player.quickMenuManager == null || !player.quickMenuManager.isMenuOpen))
            {
                Cursor.lockState = CursorLockMode.Locked;
                Cursor.visible = false;
            }
        }
    }

    private void Update()
    {
        if (!_backdrop.activeSelf)
            return;

        var player = GameNetworkManager.Instance?.localPlayerController;
        if (player == null || player.isPlayerDead)
        {
            CloseInternal();
            return;
        }

        player.disableMoveInput = true;
        player.disableLookInput = true;
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;

        var kb = Keyboard.current;
        if (kb != null && (kb.escapeKey.wasPressedThisFrame || kb.tabKey.wasPressedThisFrame))
        {
            CloseInternal();
            return;
        }

        if (!_isBusy && Time.unscaledTime >= _nextInventoryRefresh)
        {
            _nextInventoryRefresh = Time.unscaledTime + 0.4f;
            if (_activeDrag == null)
            {
                RebuildInventoryRow();
            }
        }
    }

    private void OnStorageChanged()
    {
        if (_backdrop.activeSelf && _activeDrag == null)
        {
            RefreshAll();
        }
    }

    private void BuildUI(Transform root)
    {
        // Dimmed backdrop
        _backdrop = new GameObject("Backdrop", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        _backdrop.transform.SetParent(root, false);
        var bdRect = _backdrop.GetComponent<RectTransform>();
        bdRect.anchorMin = Vector2.zero;
        bdRect.anchorMax = Vector2.one;
        bdRect.offsetMin = Vector2.zero;
        bdRect.offsetMax = Vector2.zero;
        var bdImg = _backdrop.GetComponent<Image>();
        bdImg.color = new Color(0f, 0f, 0f, 0.55f);
        bdImg.raycastTarget = true;

        // Centered modal panel
        var modal = MenuUiFactory.CreatePanel(_backdrop.transform, "Modal", MenuUiFactory.PanelBg);
        var modalRect = modal.GetComponent<RectTransform>();
        modalRect.anchorMin = new Vector2(0.5f, 0.5f);
        modalRect.anchorMax = new Vector2(0.5f, 0.5f);
        modalRect.pivot = new Vector2(0.5f, 0.5f);
        modalRect.sizeDelta = new Vector2(1240f, 800f);
        modalRect.anchoredPosition = Vector2.zero;

        var modalLayout = modal.AddComponent<VerticalLayoutGroup>();
        modalLayout.padding = new RectOffset(20, 20, 18, 16);
        modalLayout.spacing = 12f;
        modalLayout.childControlWidth = true;
        modalLayout.childControlHeight = true;
        modalLayout.childForceExpandWidth = true;
        modalLayout.childForceExpandHeight = false;

        // Header row
        var header = CreateHorizontalRow(modal.transform, "Header", 48f, 14f);
        var title = MenuUiFactory.CreateText(header.transform, "Title", "SHIP SCRAP STORAGE", _font, 30f, TextAlignmentOptions.MidlineLeft, MenuUiFactory.ButtonActive);
        title.fontStyle = FontStyles.Bold;
        MenuUiFactory.SetPreferredWidth(title.gameObject, 380f);

        _summaryLabel = MenuUiFactory.CreateText(header.transform, "Summary", "Stored: 0 ($0)", _font, 22f, TextAlignmentOptions.MidlineLeft, new Color(0.55f, 1f, 0.55f, 1f));
        _summaryLabel.fontStyle = FontStyles.Bold;
        MenuUiFactory.SetPreferredWidth(_summaryLabel.gameObject, 0f, 1f);

        var (closeBtn, _, closeLabel) = MenuUiFactory.CreateButton(
            header.transform, "CloseBtn", "Close", _font, 20f, MenuUiFactory.DangerButton, Color.white, CloseInternal);
        closeLabel.fontStyle = FontStyles.Bold;
        MenuUiFactory.SetPreferredWidth(closeBtn.gameObject, 120f);

        // Action bar
        var actionBar = CreateHorizontalRow(modal.transform, "ActionBar", 48f, 12f);
        var (dumpBtn, _, dumpLabel) = MenuUiFactory.CreateButton(
            actionBar.transform, "DumpAllBtn", "Dump All Scrap", _font, 20f, MenuUiFactory.ButtonActive, MenuUiFactory.TextDark, OnDumpAllClicked);
        dumpLabel.fontStyle = FontStyles.Bold;
        MenuUiFactory.SetPreferredWidth(dumpBtn.gameObject, 230f);

        var (autoFillBtn, _, autoFillLabel) = MenuUiFactory.CreateButton(
            actionBar.transform, "AutoFillBtn", "Auto-Fill (3 + 1 2H)", _font, 20f, MenuUiFactory.ButtonHover, MenuUiFactory.TextPrimary, OnAutoFillClicked);
        autoFillLabel.fontStyle = FontStyles.Bold;
        MenuUiFactory.SetPreferredWidth(autoFillBtn.gameObject, 270f);

        var spacer = new GameObject("Spacer", typeof(RectTransform));
        spacer.transform.SetParent(actionBar.transform, false);
        MenuUiFactory.SetPreferredWidth(spacer, 0f, 1f);

        var (sortBtn, _, sortLabel) = MenuUiFactory.CreateButton(
            actionBar.transform, "SortBtn", "Sort: Value ↓", _font, 20f, MenuUiFactory.ButtonNormal, MenuUiFactory.TextPrimary, OnCycleSortClicked);
        sortLabel.fontStyle = FontStyles.Bold;
        MenuUiFactory.SetPreferredWidth(sortBtn.gameObject, 210f);
        _sortButtonLabel = sortLabel;

        // Storage Grid scroll view (also drop zone for depositing dragged inventory scrap)
        var scrollGo = new GameObject("StorageScroll", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(ScrollRect));
        scrollGo.transform.SetParent(modal.transform, false);
        var scrollLe = scrollGo.AddComponent<LayoutElement>();
        scrollLe.flexibleHeight = 1f;
        scrollLe.minHeight = 360f;

        var scrollBg = scrollGo.GetComponent<Image>();
        scrollBg.color = new Color(0.05f, 0.015f, 0.015f, 0.7f);
        scrollBg.raycastTarget = true;

        var storageDrop = scrollGo.AddComponent<StorageDropZone>();
        storageDrop.Initialize(this, isStorageZone: true, targetSlotIndex: -1);

        var viewportGo = new GameObject("Viewport", typeof(RectTransform), typeof(RectMask2D));
        viewportGo.transform.SetParent(scrollGo.transform, false);
        var vpRect = viewportGo.GetComponent<RectTransform>();
        vpRect.anchorMin = Vector2.zero;
        vpRect.anchorMax = Vector2.one;
        vpRect.offsetMin = new Vector2(10f, 10f);
        vpRect.offsetMax = new Vector2(-10f, -10f);

        var contentGo = new GameObject("Content", typeof(RectTransform), typeof(GridLayoutGroup), typeof(ContentSizeFitter));
        contentGo.transform.SetParent(viewportGo.transform, false);
        _storageGridContent = contentGo.GetComponent<RectTransform>();
        _storageGridContent.anchorMin = new Vector2(0f, 1f);
        _storageGridContent.anchorMax = new Vector2(1f, 1f);
        _storageGridContent.pivot = new Vector2(0.5f, 1f);
        _storageGridContent.anchoredPosition = Vector2.zero;
        _storageGridContent.sizeDelta = Vector2.zero;

        var grid = contentGo.GetComponent<GridLayoutGroup>();
        grid.cellSize = new Vector2(184f, 156f);
        grid.spacing = new Vector2(10f, 10f);
        grid.padding = new RectOffset(4, 4, 4, 4);
        grid.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
        grid.constraintCount = 6;
        grid.childAlignment = TextAnchor.UpperLeft;

        var fitter = contentGo.GetComponent<ContentSizeFitter>();
        fitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
        fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        var scroll = scrollGo.GetComponent<ScrollRect>();
        scroll.viewport = vpRect;
        scroll.content = _storageGridContent;
        scroll.horizontal = false;
        scroll.vertical = true;
        scroll.movementType = ScrollRect.MovementType.Clamped;
        scroll.scrollSensitivity = 36f;

        // Inventory header
        var invHeader = MenuUiFactory.CreateText(modal.transform, "InvHeader", "YOUR INVENTORY  (Drop stored scrap onto an empty slot, or drag scrap up to store)", _font, 18f, TextAlignmentOptions.MidlineLeft, MenuUiFactory.TextMuted);
        MenuUiFactory.SetPreferredHeight(invHeader.gameObject, 26f);

        // Inventory row (4 slots)
        var invRowGo = CreateHorizontalRow(modal.transform, "InventoryRow", 152f, 12f);
        _inventoryRow = invRowGo.GetComponent<RectTransform>();
        var invDrop = invRowGo.AddComponent<StorageDropZone>();
        invDrop.Initialize(this, isStorageZone: false, targetSlotIndex: -1);

        // Status bar
        _statusLabel = MenuUiFactory.CreateText(modal.transform, "Status", string.Empty, _font, 18f, TextAlignmentOptions.MidlineLeft, MenuUiFactory.TextPrimary);
        MenuUiFactory.SetPreferredHeight(_statusLabel.gameObject, 28f);

        // Drag ghost (floating icon + value under cursor)
        _dragGhost = new GameObject("DragGhost", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(CanvasGroup));
        _dragGhost.transform.SetParent(root, false);
        _dragGhostRect = _dragGhost.GetComponent<RectTransform>();
        _dragGhostRect.anchorMin = new Vector2(0.5f, 0.5f);
        _dragGhostRect.anchorMax = new Vector2(0.5f, 0.5f);
        _dragGhostRect.pivot = new Vector2(0.5f, 0.5f);
        _dragGhostRect.sizeDelta = new Vector2(112f, 112f);

        var ghostBg = _dragGhost.GetComponent<Image>();
        ghostBg.color = new Color(0f, 0f, 0f, 0.8f);
        ghostBg.raycastTarget = false;

        var ghostGroup = _dragGhost.GetComponent<CanvasGroup>();
        ghostGroup.blocksRaycasts = false;
        ghostGroup.interactable = false;

        var iconGo = new GameObject("Icon", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        iconGo.transform.SetParent(_dragGhost.transform, false);
        var iconRect = iconGo.GetComponent<RectTransform>();
        iconRect.anchorMin = new Vector2(0.1f, 0.2f);
        iconRect.anchorMax = new Vector2(0.9f, 0.92f);
        iconRect.offsetMin = Vector2.zero;
        iconRect.offsetMax = Vector2.zero;
        _dragGhostIcon = iconGo.GetComponent<Image>();
        _dragGhostIcon.preserveAspect = true;
        _dragGhostIcon.raycastTarget = false;

        _dragGhostLabel = MenuUiFactory.CreateText(_dragGhost.transform, "Label", string.Empty, _font, 18f, TextAlignmentOptions.BottomRight, new Color(0.55f, 1f, 0.55f, 1f));
        _dragGhostLabel.rectTransform.anchorMin = Vector2.zero;
        _dragGhostLabel.rectTransform.anchorMax = Vector2.one;
        _dragGhostLabel.rectTransform.offsetMin = new Vector2(4f, 4f);
        _dragGhostLabel.rectTransform.offsetMax = new Vector2(-5f, -4f);
    }

    private void RefreshAll()
    {
        RebuildStorageGrid();
        RebuildInventoryRow();
    }

    private void RebuildStorageGrid()
    {
        for (int i = _storageGridContent.childCount - 1; i >= 0; i--)
        {
            UnityEngine.Object.Destroy(_storageGridContent.GetChild(i).gameObject);
        }

        var items = ShipStorageManager.GetStoredObjects();
        SortItems(items);

        int totalValue = 0;
        for (int i = 0; i < items.Count; i++)
        {
            totalValue += items[i].scrapValue;
            CreateStorageTile(_storageGridContent, items[i]);
        }

        _summaryLabel.text = $"Stored: {items.Count} ({$"${totalValue}"})";
    }

    private void RebuildInventoryRow()
    {
        for (int i = _inventoryRow.childCount - 1; i >= 0; i--)
        {
            UnityEngine.Object.Destroy(_inventoryRow.GetChild(i).gameObject);
        }

        var player = GameNetworkManager.Instance?.localPlayerController;
        int slotCount = player?.ItemSlots != null ? Mathf.Min(4, player.ItemSlots.Length) : 4;

        for (int i = 0; i < slotCount; i++)
        {
            var item = player?.ItemSlots[i];
            CreateInventorySlotCard(_inventoryRow, i, item);
        }
    }

    private void CreateStorageTile(Transform parent, GrabbableObject item)
    {
        var tileGo = MenuUiFactory.CreatePanel(parent, $"Stored_{item.NetworkObjectId}", MenuUiFactory.ButtonNormal);
        var bg = tileGo.GetComponent<Image>();
        bg.raycastTarget = true;

        BuildItemCardVisuals(tileGo.transform, item, isTool: false);

        var drag = tileGo.AddComponent<StorageDragTile>();
        drag.Initialize(
            this,
            new DragPayload
            {
                FromStorage = true,
                NetId = item.NetworkObjectId,
                SourceSlotIndex = -1,
                Icon = item.itemProperties?.itemIcon,
                Label = $"${item.scrapValue}"
            });
    }

    private void CreateInventorySlotCard(Transform parent, int slotIndex, GrabbableObject? item)
    {
        bool isScrap = item != null && item.itemProperties != null && item.itemProperties.isScrap;
        bool isEmpty = item == null;

        Color bgColor = isEmpty
            ? new Color(0.08f, 0.03f, 0.03f, 0.85f)
            : (isScrap ? MenuUiFactory.ButtonNormal : new Color(0.18f, 0.14f, 0.10f, 0.9f));

        var cardGo = MenuUiFactory.CreatePanel(parent, $"InvSlot_{slotIndex}", bgColor);
        MenuUiFactory.SetPreferredWidth(cardGo, 0f, 1f);

        var dropZone = cardGo.AddComponent<StorageDropZone>();
        dropZone.Initialize(this, isStorageZone: false, targetSlotIndex: slotIndex);

        if (isEmpty)
        {
            var emptyText = MenuUiFactory.CreateText(cardGo.transform, "Empty", $"Slot {slotIndex + 1}\nEmpty", _font, 20f, TextAlignmentOptions.Center, MenuUiFactory.TextMuted);
            emptyText.fontStyle = FontStyles.Bold;
            emptyText.enableWordWrapping = true;
            emptyText.rectTransform.anchorMin = Vector2.zero;
            emptyText.rectTransform.anchorMax = Vector2.one;
            emptyText.rectTransform.offsetMin = Vector2.zero;
            emptyText.rectTransform.offsetMax = Vector2.zero;
            return;
        }

        BuildItemCardVisuals(cardGo.transform, item!, isTool: !isScrap);

        if (isScrap && item!.NetworkObject != null)
        {
            var drag = cardGo.AddComponent<StorageDragTile>();
            drag.Initialize(
                this,
                new DragPayload
                {
                    FromStorage = false,
                    NetId = item.NetworkObjectId,
                    SourceSlotIndex = slotIndex,
                    Icon = item.itemProperties?.itemIcon,
                    Label = $"${item.scrapValue}"
                });
        }
    }

    private void BuildItemCardVisuals(Transform card, GrabbableObject item, bool isTool)
    {
        var props = item.itemProperties;
        if (props != null && props.itemIcon != null)
        {
            var iconGo = new GameObject("Icon", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            iconGo.transform.SetParent(card, false);
            var iconRect = iconGo.GetComponent<RectTransform>();
            iconRect.anchorMin = new Vector2(0.18f, 0.28f);
            iconRect.anchorMax = new Vector2(0.82f, 0.84f);
            iconRect.offsetMin = Vector2.zero;
            iconRect.offsetMax = Vector2.zero;

            var img = iconGo.GetComponent<Image>();
            img.sprite = props.itemIcon;
            img.preserveAspect = true;
            img.raycastTarget = false;
        }

        // Top-left weight badge (75% black bg)
        if (props != null)
        {
            int lbs = Mathf.RoundToInt(Mathf.Clamp(props.weight - 1f, 0f, 100f) * 105f);
            if (lbs > 0 || props.isScrap)
            {
                CreateCornerBadge(
                    card, "Weight", $"{lbs} lb",
                    new Vector2(0f, 1f), new Vector2(5f, -5f),
                    TextAlignmentOptions.TopLeft, 16f, new Color(1f, 0.92f, 0.65f, 1f));
            }
        }

        // Top-right 2H / Tool tag
        if (isTool)
        {
            CreateCornerBadge(
                card, "ToolTag", "TOOL",
                new Vector2(1f, 1f), new Vector2(-5f, -5f),
                TextAlignmentOptions.TopRight, 15f, MenuUiFactory.TextMuted);
        }
        else if (props != null && props.twoHanded)
        {
            CreateCornerBadge(
                card, "TwoHandTag", "2H",
                new Vector2(1f, 1f), new Vector2(-5f, -5f),
                TextAlignmentOptions.TopRight, 15f, MenuUiFactory.ButtonActive);
        }

        // Bottom-right value badge (scrap only)
        if (!isTool && item.scrapValue > 0)
        {
            CreateCornerBadge(
                card, "Value", $"${item.scrapValue}",
                new Vector2(1f, 0f), new Vector2(-5f, 32f),
                TextAlignmentOptions.BottomRight, 18f, new Color(0.55f, 1f, 0.55f, 1f));
        }

        // Bottom name bar
        string itemName = props != null ? props.itemName : "Item";
        var nameLbl = MenuUiFactory.CreateText(card, "Name", itemName, _font, 16f, TextAlignmentOptions.Center, MenuUiFactory.TextPrimary);
        nameLbl.fontStyle = FontStyles.Bold;
        nameLbl.enableWordWrapping = false;
        nameLbl.overflowMode = TextOverflowModes.Ellipsis;
        var nameRect = nameLbl.rectTransform;
        nameRect.anchorMin = new Vector2(0f, 0f);
        nameRect.anchorMax = new Vector2(1f, 0f);
        nameRect.pivot = new Vector2(0.5f, 0f);
        nameRect.sizeDelta = new Vector2(0f, 28f);
        nameRect.anchoredPosition = new Vector2(0f, 2f);
        nameRect.offsetMin = new Vector2(5f, 2f);
        nameRect.offsetMax = new Vector2(-5f, 30f);
    }

    private void CreateCornerBadge(
        Transform parent,
        string name,
        string text,
        Vector2 anchor,
        Vector2 anchoredPos,
        TextAlignmentOptions align,
        float fontSize,
        Color color)
    {
        var bgGo = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        bgGo.transform.SetParent(parent, false);

        var rect = bgGo.GetComponent<RectTransform>();
        rect.anchorMin = anchor;
        rect.anchorMax = anchor;
        rect.pivot = anchor;
        rect.anchoredPosition = anchoredPos;

        var bg = bgGo.GetComponent<Image>();
        bg.color = new Color(0f, 0f, 0f, 0.75f);
        bg.raycastTarget = false;

        var lbl = MenuUiFactory.CreateText(bgGo.transform, "Text", text, _font, fontSize, align, color);
        lbl.fontStyle = FontStyles.Bold;
        lbl.rectTransform.anchorMin = Vector2.zero;
        lbl.rectTransform.anchorMax = Vector2.one;
        lbl.rectTransform.offsetMin = new Vector2(6f, 3f);
        lbl.rectTransform.offsetMax = new Vector2(-6f, -3f);

        Vector2 pref = lbl.GetPreferredValues(text);
        rect.sizeDelta = new Vector2(Mathf.Ceil(pref.x) + 12f, Mathf.Ceil(pref.y) + 6f);
    }

    private void SortItems(List<GrabbableObject> items)
    {
        switch (_sortMode)
        {
            case SortMode.ValueDesc:
                items.Sort((a, b) => b.scrapValue.CompareTo(a.scrapValue));
                break;
            case SortMode.ValueAsc:
                items.Sort((a, b) => a.scrapValue.CompareTo(b.scrapValue));
                break;
            case SortMode.WeightAsc:
                items.Sort((a, b) =>
                {
                    float wa = a.itemProperties != null ? a.itemProperties.weight : 0f;
                    float wb = b.itemProperties != null ? b.itemProperties.weight : 0f;
                    int cmp = wa.CompareTo(wb);
                    return cmp != 0 ? cmp : b.scrapValue.CompareTo(a.scrapValue);
                });
                break;
            case SortMode.NameAsc:
                items.Sort((a, b) => string.Compare(
                    a.itemProperties?.itemName ?? string.Empty,
                    b.itemProperties?.itemName ?? string.Empty,
                    StringComparison.OrdinalIgnoreCase));
                break;
        }
    }

    private void OnCycleSortClicked()
    {
        _sortMode = _sortMode switch
        {
            SortMode.ValueDesc => SortMode.ValueAsc,
            SortMode.ValueAsc => SortMode.WeightAsc,
            SortMode.WeightAsc => SortMode.NameAsc,
            _ => SortMode.ValueDesc
        };

        _sortButtonLabel.text = _sortMode switch
        {
            SortMode.ValueDesc => "Sort: Value ↓",
            SortMode.ValueAsc => "Sort: Value ↑",
            SortMode.WeightAsc => "Sort: Weight ↑",
            _ => "Sort: Name"
        };

        RebuildStorageGrid();
    }

    private void OnDumpAllClicked()
    {
        if (!_isBusy)
            StartCoroutine(DumpAllScrapCoroutine(fromWorldQuickDump: false));
    }

    private void OnAutoFillClicked()
    {
        if (!_isBusy)
            StartCoroutine(AutoFillCoroutine());
    }

    private void BeginDrag(DragPayload payload, PointerEventData eventData)
    {
        if (_isBusy)
            return;

        _activeDrag = payload;
        _dragGhostIcon.sprite = payload.Icon;
        _dragGhostIcon.enabled = payload.Icon != null;
        _dragGhostLabel.text = payload.Label;
        _dragGhost.transform.SetAsLastSibling();
        _dragGhost.SetActive(true);
        UpdateDrag(eventData);
    }

    private void UpdateDrag(PointerEventData eventData)
    {
        if (_activeDrag == null)
            return;

        var parentRect = transform as RectTransform;
        if (parentRect != null &&
            RectTransformUtility.ScreenPointToLocalPointInRectangle(parentRect, eventData.position, null, out var localPos))
        {
            _dragGhostRect.anchoredPosition = localPos;
        }
    }

    private void EndDrag()
    {
        _activeDrag = null;
        _dragGhost.SetActive(false);
    }

    private void HandleDrop(bool isStorageZone, int targetSlotIndex)
    {
        var drag = _activeDrag;
        EndDrag();

        if (drag == null || _isBusy)
            return;

        if (isStorageZone && !drag.FromStorage)
        {
            StartCoroutine(DepositSingleSlotCoroutine(drag.SourceSlotIndex));
        }
        else if (!isStorageZone && drag.FromStorage)
        {
            StartCoroutine(RetrieveItemCoroutine(drag.NetId, targetSlotIndex));
        }
    }

    private void HandleTileClick(DragPayload payload)
    {
        if (_isBusy || _activeDrag != null)
            return;

        if (payload.FromStorage)
        {
            StartCoroutine(RetrieveItemCoroutine(payload.NetId, -1));
        }
    }

    private void SetStatus(string msg)
    {
        if (_statusLabel != null)
            _statusLabel.text = msg;
    }

    private IEnumerator DepositSingleSlotCoroutine(int slotIndex)
    {
        var player = GameNetworkManager.Instance?.localPlayerController;
        if (player == null || player.ItemSlots == null || slotIndex < 0 || slotIndex >= player.ItemSlots.Length)
            yield break;

        var item = player.ItemSlots[slotIndex];
        if (item == null || item.itemProperties == null)
            yield break;

        if (!item.itemProperties.isScrap)
        {
            SetStatus("Tools belong on the storage shelves.");
            yield break;
        }

        if (item.NetworkObject == null)
            yield break;

        _isBusy = true;
        try
        {
            ulong netId = item.NetworkObjectId;
            string itemName = item.itemProperties.itemName;

            if (player.currentItemSlot != slotIndex)
            {
                player.SwitchToItemSlot(slotIndex);
                player.SwitchToSlotServerRpc(slotIndex);
            }

            player.DiscardHeldObject();

            float elapsed = 0f;
            while (elapsed < 0.35f && player != null && player.ItemSlots[slotIndex] != null)
            {
                elapsed += Time.unscaledDeltaTime;
                yield return null;
            }

            ShipStorageManager.RequestStoreItems(new[] { netId });
            SetStatus($"Stored {itemName}.");
            yield return null;
            RefreshAll();
        }
        finally
        {
            _isBusy = false;
        }
    }

    private IEnumerator DumpAllScrapCoroutine(bool fromWorldQuickDump = false)
    {
        var player = GameNetworkManager.Instance?.localPlayerController;
        if (player == null || player.ItemSlots == null)
            yield break;

        // Order currently held two-handed scrap FIRST so hands unlock before switching slots.
        var scrapSlots = new List<(int Slot, GrabbableObject Item)>();
        for (int i = 0; i < player.ItemSlots.Length; i++)
        {
            var item = player.ItemSlots[i];
            if (item != null && item.itemProperties != null && item.itemProperties.isScrap && item.NetworkObject != null)
            {
                scrapSlots.Add((i, item));
            }
        }

        if (scrapSlots.Count == 0)
        {
            if (!fromWorldQuickDump || _backdrop.activeSelf)
                SetStatus("No scrap to dump (tools belong on the storage shelves).");
            yield break;
        }

        scrapSlots.Sort((a, b) =>
        {
            bool a2H = a.Item.itemProperties.twoHanded;
            bool b2H = b.Item.itemProperties.twoHanded;
            if (a2H != b2H) return a2H ? -1 : 1;
            return a.Slot.CompareTo(b.Slot);
        });

        _isBusy = true;
        try
        {
            var dumpedIds = new List<ulong>(scrapSlots.Count);
            int dumpedValue = 0;

            for (int i = 0; i < scrapSlots.Count; i++)
            {
                if (player == null || player.isPlayerDead)
                    break;

                var (slotIdx, item) = scrapSlots[i];
                if (item == null || item.NetworkObject == null)
                    continue;

                if (player.currentItemSlot != slotIdx)
                {
                    player.SwitchToItemSlot(slotIdx);
                    player.SwitchToSlotServerRpc(slotIdx);
                }

                float switchElapsed = 0f;
                while (switchElapsed < 0.25f &&
                       player != null &&
                       player.currentlyHeldObjectServer != item &&
                       player.ItemSlots[slotIdx] == item)
                {
                    yield return null;
                    switchElapsed += Time.unscaledDeltaTime;
                }

                if (player == null || player.currentlyHeldObjectServer != item)
                    continue;

                player.DiscardHeldObject();

                float elapsed = 0f;
                while (elapsed < 0.35f && player != null && player.ItemSlots[slotIdx] != null)
                {
                    elapsed += Time.unscaledDeltaTime;
                    yield return null;
                }

                dumpedIds.Add(item.NetworkObjectId);
                dumpedValue += item.scrapValue;
            }

            if (dumpedIds.Count > 0)
            {
                ShipStorageManager.RequestStoreItems(dumpedIds);
                ShipScrapHudUI.RefreshMonitorNow();

                var hud = HUDManager.Instance;
                if (hud != null && hud.UIAudio != null && hud.addToScrapTotalSFX != null)
                {
                    hud.UIAudio.PlayOneShot(hud.addToScrapTotalSFX);
                }

                Plugin.Log?.LogInfo($"[ShipStorage] Dumped {dumpedIds.Count} scrap item(s) (${dumpedValue}) into File Cabinet.");
                if (_backdrop.activeSelf)
                {
                    SetStatus($"Dumped {dumpedIds.Count} scrap item(s) (${dumpedValue}).");
                }
            }

            yield return null;
            if (_backdrop.activeSelf)
            {
                RefreshAll();
            }
        }
        finally
        {
            _isBusy = false;
        }
    }

    private IEnumerator RetrieveItemCoroutine(ulong netId, int preferredSlot)
    {
        var player = GameNetworkManager.Instance?.localPlayerController;
        if (player == null || player.ItemSlots == null)
            yield break;

        if (!ShipStorageManager.TryFindGrabbable(netId, out var item) || item == null || item.itemProperties == null)
            yield break;

        if (player.twoHanded && item.itemProperties.twoHanded)
        {
            SetStatus("Already holding a two-handed item!");
            yield break;
        }

        if (player.FirstEmptyItemSlot(item) == -1)
        {
            SetStatus("Inventory is full!");
            yield break;
        }

        _isBusy = true;
        try
        {
            yield return RetrieveItemCore(player, netId, item, preferredSlot);
            RefreshAll();
        }
        finally
        {
            _isBusy = false;
        }
    }

    private IEnumerator RetrieveItemCore(PlayerControllerB player, ulong netId, GrabbableObject item, int preferredSlot)
    {
        bool wasTwoHanded = player.twoHanded;
        int prev2HSlot = player.currentItemSlot;
        GrabbableObject? prev2HItem = wasTwoHanded && prev2HSlot >= 0 && prev2HSlot < player.ItemSlots.Length
            ? player.ItemSlots[prev2HSlot]
            : null;

        ShipStorageManager.RequestRetrieveItem(netId);

        float wait = 0f;
        while (wait < 0.5f && (ShipStorageManager.IsStored(netId) || !item.grabbable))
        {
            wait += Time.unscaledDeltaTime;
            yield return null;
        }

        if (item == null || item.isHeld || player == null || player.isPlayerDead)
            yield break;

        if (wasTwoHanded && item.itemProperties.twoHanded)
            yield break;

        int targetSlot = preferredSlot;
        if (targetSlot < 0 || targetSlot >= player.ItemSlots.Length || player.ItemSlots[targetSlot] != null)
        {
            targetSlot = player.FirstEmptyItemSlot(item);
        }

        if (targetSlot == -1)
            yield break;

        if (player.currentItemSlot != targetSlot)
        {
            player.SwitchToItemSlot(targetSlot);
            player.SwitchToSlotServerRpc(targetSlot);
        }

        // Perform vanilla grab RPC sequence directly so inSpecialMenu doesn't block us.
        player.currentlyGrabbingObject = item;
        player.grabInvalidated = false;
        player.isGrabbingObjectAnimation = true;
        player.twoHanded = item.itemProperties.twoHanded;
        player.carryWeight = Mathf.Clamp(player.carryWeight + Mathf.Clamp(item.itemProperties.weight - 1f, 0f, 10f), 1f, 10f);
        StartOfRound.Instance?.SendChangedWeightEvent();
        player.grabObjectAnimationTime = 0.08f;
        player.GrabObjectServerRpc(item.NetworkObject);

        if (player.grabObjectCoroutine != null)
            player.StopCoroutine(player.grabObjectCoroutine);
        player.grabObjectCoroutine = player.StartCoroutine(player.GrabObject());

        float grabWait = 0f;
        while (grabWait < 0.6f && player != null && player.isGrabbingObjectAnimation)
        {
            grabWait += Time.unscaledDeltaTime;
            yield return null;
        }

        if (wasTwoHanded &&
            !item.itemProperties.twoHanded &&
            player != null &&
            !player.isPlayerDead &&
            prev2HItem != null &&
            prev2HSlot >= 0 &&
            prev2HSlot < player.ItemSlots.Length &&
            player.ItemSlots[prev2HSlot] == prev2HItem)
        {
            if (player.currentItemSlot != prev2HSlot)
            {
                player.SwitchToItemSlot(prev2HSlot);
                player.SwitchToSlotServerRpc(prev2HSlot);
            }

            player.twoHanded = true;
            player.twoHandedAnimation = prev2HItem.itemProperties != null && prev2HItem.itemProperties.twoHandedAnimation;
            if (HUDManager.Instance?.holdingTwoHandedItem != null)
            {
                HUDManager.Instance.holdingTwoHandedItem.enabled = true;
            }
        }

        SetStatus($"Retrieved {item.itemProperties.itemName} (${item.scrapValue}).");
    }

    private IEnumerator AutoFillCoroutine()
    {
        var player = GameNetworkManager.Instance?.localPlayerController;
        if (player == null || player.ItemSlots == null)
            yield break;

        bool alreadyHolding2H = player.twoHanded;

        int emptyCount = 0;
        for (int i = 0; i < player.ItemSlots.Length; i++)
        {
            if (player.ItemSlots[i] == null)
                emptyCount++;
        }

        if (emptyCount == 0)
        {
            SetStatus("Inventory is full!");
            yield break;
        }

        var stored = ShipStorageManager.GetStoredObjects();
        if (stored.Count == 0)
        {
            SetStatus("Scrap storage is empty.");
            yield break;
        }

        var regular = new List<GrabbableObject>();
        var twoHanded = new List<GrabbableObject>();
        for (int i = 0; i < stored.Count; i++)
        {
            if (stored[i].itemProperties.twoHanded)
                twoHanded.Add(stored[i]);
            else
                regular.Add(stored[i]);
        }

        regular.Sort((a, b) => b.scrapValue.CompareTo(a.scrapValue));
        twoHanded.Sort((a, b) => b.scrapValue.CompareTo(a.scrapValue));

        var plan = new List<GrabbableObject>(emptyCount);
        int pickedRegular = 0;
        int picked2H = 0;

        if (!alreadyHolding2H && twoHanded.Count > 0)
        {
            // Reserve 1 slot for the highest-value two-handed item, fill regular items FIRST.
            int regularTarget = Mathf.Min(3, emptyCount - 1, regular.Count);
            for (int i = 0; i < regularTarget; i++)
            {
                plan.Add(regular[i]);
                pickedRegular++;
            }

            // Always grab the 2H item LAST so hands don't lock before regular items are picked up.
            plan.Add(twoHanded[0]);
            picked2H = 1;
        }
        else
        {
            // Already holding a 2H item or no 2H items available — fill all empty slots with highest-value regular scrap.
            int regularTarget = Mathf.Min(emptyCount, regular.Count);
            for (int i = 0; i < regularTarget; i++)
            {
                plan.Add(regular[i]);
                pickedRegular++;
            }
        }

        if (plan.Count == 0)
        {
            SetStatus("No compatible scrap in storage.");
            yield break;
        }

        _isBusy = true;
        try
        {
            int totalValue = 0;
            for (int i = 0; i < plan.Count; i++)
            {
                var item = plan[i];
                if (item == null || item.NetworkObject == null)
                    continue;

                totalValue += item.scrapValue;
                yield return RetrieveItemCore(player, item.NetworkObjectId, item, -1);
                RefreshAll();
            }

            SetStatus($"Auto-filled {pickedRegular} regular + {picked2H} 2H (${totalValue}).");
        }
        finally
        {
            _isBusy = false;
        }
    }

    private static GameObject CreateHorizontalRow(Transform parent, string name, float height, float spacing)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(HorizontalLayoutGroup));
        go.transform.SetParent(parent, false);

        var layout = go.GetComponent<HorizontalLayoutGroup>();
        layout.spacing = spacing;
        layout.childControlWidth = true;
        layout.childControlHeight = true;
        layout.childForceExpandWidth = false;
        layout.childForceExpandHeight = true;

        MenuUiFactory.SetPreferredHeight(go, height);
        return go;
    }

    private sealed class StorageDragTile : MonoBehaviour, IBeginDragHandler, IDragHandler, IEndDragHandler, IPointerClickHandler
    {
        private ShipStorageUI _owner = null!;
        private DragPayload _payload = null!;
        private bool _dragging;

        public void Initialize(ShipStorageUI owner, DragPayload payload)
        {
            _owner = owner;
            _payload = payload;
        }

        public void OnBeginDrag(PointerEventData eventData)
        {
            _dragging = true;
            _owner.BeginDrag(_payload, eventData);
        }

        public void OnDrag(PointerEventData eventData)
        {
            _owner.UpdateDrag(eventData);
        }

        public void OnEndDrag(PointerEventData eventData)
        {
            _dragging = false;
            _owner.EndDrag();
        }

        public void OnPointerClick(PointerEventData eventData)
        {
            if (!_dragging && eventData.button == PointerEventData.InputButton.Left)
            {
                _owner.HandleTileClick(_payload);
            }
        }
    }

    private sealed class StorageDropZone : MonoBehaviour, IDropHandler
    {
        private ShipStorageUI _owner = null!;
        private bool _isStorageZone;
        private int _targetSlotIndex;

        public void Initialize(ShipStorageUI owner, bool isStorageZone, int targetSlotIndex)
        {
            _owner = owner;
            _isStorageZone = isStorageZone;
            _targetSlotIndex = targetSlotIndex;
        }

        public void OnDrop(PointerEventData eventData)
        {
            _owner.HandleDrop(_isStorageZone, _targetSlotIndex);
        }
    }
}
