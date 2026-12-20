using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace BGPTweaks.UI;

/// <summary>
/// Manages the Save As, Load (with Move Up / Move Down reordering), and Delete
/// confirmation ("Are you sure?") modals for BGPTweaks preset lists.
/// </summary>
internal sealed class PresetModalUI
{
    private readonly TMP_FontAsset? _font;
    private readonly GameObject _saveAsBackdrop;
    private readonly TMP_InputField _saveAsInput;
    private readonly TextMeshProUGUI _saveAsError;

    private readonly GameObject _loadBackdrop;
    private readonly RectTransform _loadListContent;

    private readonly GameObject _deleteBackdrop;
    private readonly TextMeshProUGUI _deleteMessage;

    private Action<string>? _onSaveAsConfirmed;
    private Action<string>? _onPresetLoaded;
    private Action? _onActivePresetChanged;
    private string? _pendingDeleteId;

    public PresetModalUI(Transform hostScreenRoot, TMP_FontAsset? font)
    {
        _font = font;

        // 1. Save As Modal
        _saveAsBackdrop = CreateBackdrop(hostScreenRoot, "BGPTweaks_SaveAsModal");
        var savePanel = MenuUiFactory.CreatePanel(_saveAsBackdrop.transform, "Panel", MenuUiFactory.ModalBg);
        CenterRect(savePanel.GetComponent<RectTransform>(), 280f, 150f);
        var saveLayout = AddVerticalLayout(savePanel, 10, 6);

        var saveTitle = MenuUiFactory.CreateText(savePanel.transform, "Title", "SAVE TWEAK LIST AS", _font, 13f, TextAlignmentOptions.Center, MenuUiFactory.TextPrimary);
        MenuUiFactory.SetPreferredHeight(saveTitle.gameObject, 22f);

        _saveAsInput = MenuUiFactory.CreateInputField(
            savePanel.transform,
            "NameInput",
            _font,
            12f,
            TMP_InputField.ContentType.Standard,
            "Enter preset name...",
            TextAlignmentOptions.Left);
        MenuUiFactory.SetPreferredHeight(_saveAsInput.gameObject, 28f);

        _saveAsError = MenuUiFactory.CreateText(savePanel.transform, "Error", string.Empty, _font, 10f, TextAlignmentOptions.Center, MenuUiFactory.ErrorText);
        MenuUiFactory.SetPreferredHeight(_saveAsError.gameObject, 16f);

        var saveBtnRow = CreateHorizontalRow(savePanel.transform, "Buttons", 8f);
        MenuUiFactory.SetPreferredHeight(saveBtnRow, 28f);

        var (saveOkBtn, _, _) = MenuUiFactory.CreateButton(
            saveBtnRow.transform, "SaveBtn", "Save", _font, 12f, MenuUiFactory.ButtonActive, MenuUiFactory.TextDark, ConfirmSaveAs);
        MenuUiFactory.SetPreferredWidth(saveOkBtn.gameObject, 0f, 1f);

        var (saveCancelBtn, _, _) = MenuUiFactory.CreateButton(
            saveBtnRow.transform, "CancelBtn", "Cancel", _font, 12f, MenuUiFactory.ButtonNormal, MenuUiFactory.TextPrimary, () => _saveAsBackdrop.SetActive(false));
        MenuUiFactory.SetPreferredWidth(saveCancelBtn.gameObject, 0f, 1f);

        // 2. Load Modal
        _loadBackdrop = CreateBackdrop(hostScreenRoot, "BGPTweaks_LoadModal");
        var loadPanel = MenuUiFactory.CreatePanel(_loadBackdrop.transform, "Panel", MenuUiFactory.ModalBg);
        CenterRect(loadPanel.GetComponent<RectTransform>(), 340f, 280f);
        AddVerticalLayout(loadPanel, 10, 6);

        var loadTitle = MenuUiFactory.CreateText(loadPanel.transform, "Title", "LOAD TWEAK LIST", _font, 13f, TextAlignmentOptions.Center, MenuUiFactory.TextPrimary);
        MenuUiFactory.SetPreferredHeight(loadTitle.gameObject, 22f);

        var (scroll, content) = MenuUiFactory.CreateScrollView(loadPanel.transform, "PresetScroll", 4f);
        var scrollLe = scroll.gameObject.AddComponent<LayoutElement>();
        scrollLe.flexibleHeight = 1f;
        scrollLe.minHeight = 150f;
        _loadListContent = content;

        var loadFooter = CreateHorizontalRow(loadPanel.transform, "Footer", 8f);
        MenuUiFactory.SetPreferredHeight(loadFooter, 28f);
        var (closeLoadBtn, _, _) = MenuUiFactory.CreateButton(
            loadFooter.transform, "CloseBtn", "Close", _font, 12f, MenuUiFactory.ButtonNormal, MenuUiFactory.TextPrimary, () => _loadBackdrop.SetActive(false));
        MenuUiFactory.SetPreferredWidth(closeLoadBtn.gameObject, 0f, 1f);

        // 3. Delete Confirmation Modal (last sibling so it renders above LoadModal)
        _deleteBackdrop = CreateBackdrop(hostScreenRoot, "BGPTweaks_DeleteConfirmModal");
        var delPanel = MenuUiFactory.CreatePanel(_deleteBackdrop.transform, "Panel", MenuUiFactory.ModalBg);
        CenterRect(delPanel.GetComponent<RectTransform>(), 280f, 132f);
        AddVerticalLayout(delPanel, 10, 8);

        var delTitle = MenuUiFactory.CreateText(delPanel.transform, "Title", "ARE YOU SURE?", _font, 14f, TextAlignmentOptions.Center, MenuUiFactory.ButtonActive);
        MenuUiFactory.SetPreferredHeight(delTitle.gameObject, 22f);

        _deleteMessage = MenuUiFactory.CreateText(delPanel.transform, "Message", string.Empty, _font, 11f, TextAlignmentOptions.Center, MenuUiFactory.TextPrimary);
        _deleteMessage.enableWordWrapping = true;
        MenuUiFactory.SetPreferredHeight(_deleteMessage.gameObject, 34f);

        var delBtnRow = CreateHorizontalRow(delPanel.transform, "Buttons", 8f);
        MenuUiFactory.SetPreferredHeight(delBtnRow, 28f);

        var (yesBtn, _, _) = MenuUiFactory.CreateButton(
            delBtnRow.transform, "YesDeleteBtn", "Yes, Delete", _font, 11f, MenuUiFactory.DangerButton, Color.white, ConfirmDelete);
        MenuUiFactory.SetPreferredWidth(yesBtn.gameObject, 0f, 1f);

        var (cancelDelBtn, _, _) = MenuUiFactory.CreateButton(
            delBtnRow.transform, "CancelBtn", "Cancel", _font, 11f, MenuUiFactory.ButtonNormal, MenuUiFactory.TextPrimary, () =>
            {
                _pendingDeleteId = null;
                _deleteBackdrop.SetActive(false);
            });
        MenuUiFactory.SetPreferredWidth(cancelDelBtn.gameObject, 0f, 1f);

        CloseAll();
        _ = saveLayout;
    }

    public void OpenSaveAs(Action<string> onConfirmed, string initialName = "")
    {
        CloseAll();
        _onSaveAsConfirmed = onConfirmed;
        _saveAsError.text = string.Empty;
        _saveAsInput.text = initialName;
        _saveAsBackdrop.transform.SetAsLastSibling();
        _saveAsBackdrop.SetActive(true);
        _saveAsInput.ActivateInputField();
        _saveAsInput.Select();
    }

    public void OpenLoad(Action<string> onPresetLoaded, Action onActivePresetChanged)
    {
        CloseAll();
        _onPresetLoaded = onPresetLoaded;
        _onActivePresetChanged = onActivePresetChanged;
        RebuildLoadList();
        _loadBackdrop.transform.SetAsLastSibling();
        _loadBackdrop.SetActive(true);
    }

    public void CloseAll()
    {
        _saveAsBackdrop.SetActive(false);
        _loadBackdrop.SetActive(false);
        _deleteBackdrop.SetActive(false);
        _pendingDeleteId = null;
    }

    private void ConfirmSaveAs()
    {
        var name = _saveAsInput.text?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(name))
        {
            _saveAsError.text = "Please enter a name.";
            return;
        }

        _saveAsBackdrop.SetActive(false);
        _onSaveAsConfirmed?.Invoke(name);
    }

    private void RebuildLoadList()
    {
        for (int i = _loadListContent.childCount - 1; i >= 0; i--)
        {
            UnityEngine.Object.Destroy(_loadListContent.GetChild(i).gameObject);
        }

        var presets = Plugin.Presets.Presets;
        if (presets.Count == 0)
        {
            var empty = MenuUiFactory.CreateText(
                _loadListContent,
                "Empty",
                "No saved tweak lists yet.",
                _font,
                11f,
                TextAlignmentOptions.Center,
                MenuUiFactory.TextMuted);
            MenuUiFactory.SetPreferredHeight(empty.gameObject, 32f);
            return;
        }

        string? activeId = Plugin.Presets.ActivePresetId;

        for (int i = 0; i < presets.Count; i++)
        {
            var preset = presets[i];
            bool isActive = preset.Id == activeId;
            string idCopy = preset.Id;
            string nameCopy = preset.Name;

            var row = CreateHorizontalRow(_loadListContent, $"Row_{i}", 4f);
            MenuUiFactory.SetPreferredHeight(row, 28f);

            var (selectBtn, _, selectLabel) = MenuUiFactory.CreateButton(
                row.transform,
                "SelectBtn",
                preset.Name,
                _font,
                11f,
                isActive ? MenuUiFactory.ButtonActive : MenuUiFactory.ButtonNormal,
                isActive ? MenuUiFactory.TextDark : MenuUiFactory.TextPrimary,
                () =>
                {
                    _loadBackdrop.SetActive(false);
                    _onPresetLoaded?.Invoke(idCopy);
                });
            selectLabel.alignment = TextAlignmentOptions.MidlineLeft;
            selectLabel.rectTransform.offsetMin = new Vector2(8f, 1f);
            MenuUiFactory.SetPreferredWidth(selectBtn.gameObject, 0f, 1f);

            var (upBtn, _, _) = MenuUiFactory.CreateButton(
                row.transform,
                "UpBtn",
                "^",
                _font,
                11f,
                MenuUiFactory.ButtonNormal,
                MenuUiFactory.TextPrimary,
                () =>
                {
                    if (Plugin.Presets.MovePreset(idCopy, -1))
                        RebuildLoadList();
                });
            upBtn.interactable = i > 0;
            MenuUiFactory.SetPreferredWidth(upBtn.gameObject, 24f);

            var (downBtn, _, _) = MenuUiFactory.CreateButton(
                row.transform,
                "DownBtn",
                "v",
                _font,
                11f,
                MenuUiFactory.ButtonNormal,
                MenuUiFactory.TextPrimary,
                () =>
                {
                    if (Plugin.Presets.MovePreset(idCopy, 1))
                        RebuildLoadList();
                });
            downBtn.interactable = i < presets.Count - 1;
            MenuUiFactory.SetPreferredWidth(downBtn.gameObject, 24f);

            var (delBtn, _, _) = MenuUiFactory.CreateButton(
                row.transform,
                "DeleteBtn",
                "X",
                _font,
                11f,
                MenuUiFactory.DangerButton,
                Color.white,
                () => OpenDeleteConfirm(idCopy, nameCopy));
            MenuUiFactory.SetPreferredWidth(delBtn.gameObject, 26f);
        }
    }

    private void OpenDeleteConfirm(string presetId, string presetName)
    {
        _pendingDeleteId = presetId;
        _deleteMessage.text = $"Delete '{presetName}'?";
        _deleteBackdrop.transform.SetAsLastSibling();
        _deleteBackdrop.SetActive(true);
    }

    private void ConfirmDelete()
    {
        var id = _pendingDeleteId;
        _pendingDeleteId = null;
        _deleteBackdrop.SetActive(false);

        if (string.IsNullOrEmpty(id))
            return;

        bool wasActive = Plugin.Presets.ActivePresetId == id;
        if (Plugin.Presets.DeletePreset(id))
        {
            RebuildLoadList();
            if (wasActive)
            {
                _onActivePresetChanged?.Invoke();
            }
        }
    }

    private static GameObject CreateBackdrop(Transform parent, string name)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        go.transform.SetParent(parent, false);

        var rect = go.GetComponent<RectTransform>();
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;

        var img = go.GetComponent<Image>();
        img.color = new Color(0f, 0f, 0f, 0.65f);
        img.raycastTarget = true;
        return go;
    }

    private static void CenterRect(RectTransform rect, float width, float height)
    {
        rect.anchorMin = new Vector2(0.5f, 0.5f);
        rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = Vector2.zero;
        rect.sizeDelta = new Vector2(width, height);
    }

    private static VerticalLayoutGroup AddVerticalLayout(GameObject go, int padding, float spacing)
    {
        var layout = go.AddComponent<VerticalLayoutGroup>();
        layout.padding = new RectOffset(padding, padding, padding, padding);
        layout.spacing = spacing;
        layout.childControlWidth = true;
        layout.childControlHeight = true;
        layout.childForceExpandWidth = true;
        layout.childForceExpandHeight = false;
        return layout;
    }

    private static GameObject CreateHorizontalRow(Transform parent, string name, float spacing)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(HorizontalLayoutGroup));
        go.transform.SetParent(parent, false);

        var layout = go.GetComponent<HorizontalLayoutGroup>();
        layout.spacing = spacing;
        layout.childControlWidth = true;
        layout.childControlHeight = true;
        layout.childForceExpandWidth = false;
        layout.childForceExpandHeight = true;
        return go;
    }
}
