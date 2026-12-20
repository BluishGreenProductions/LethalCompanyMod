using System;
using System.Collections.Generic;
using BGPTweaks.Configuration;
using BGPTweaks.State;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace BGPTweaks.UI;

/// <summary>
/// Builds and drives the BGPTweaks settings panel on the Main Menu Host screen,
/// including per-option reset buttons, Reset All, functional ship upgrade checkboxes,
/// and Save / Save As / Load preset list controls.
/// </summary>
public sealed class HostSettingsUI : MonoBehaviour
{
    public static HostSettingsUI? CurrentInstance { get; private set; }

    private const float PanelWidth = 268f;
    private const float PanelHeight = 360f;
    private const float RowHeight = 25f;

    private TMP_FontAsset? _font;
    private PresetModalUI _modals = null!;
    private LobbySettings _draft = LobbySettings.CreateVanillaDefaults();

    private TextMeshProUGUI _presetStatusLabel = null!;
    private TMP_InputField _creditsInput = null!;
    private TMP_InputField _quotaInput = null!;
    private Image _loseScrapBg = null!;
    private TextMeshProUGUI _loseScrapLabel = null!;
    private Image _loseEquipBg = null!;
    private TextMeshProUGUI _loseEquipLabel = null!;
    private TMP_InputField _unrecPenaltyInput = null!;
    private TMP_InputField _recPenaltyInput = null!;

    private readonly Dictionary<string, (Image Bg, TextMeshProUGUI Label)> _upgradeCheckboxes = new(StringComparer.OrdinalIgnoreCase);

    public static HostSettingsUI? Attach(MenuManager menu)
    {
        if (menu == null || menu.isInitScene || menu.HostSettingsScreen == null)
            return null;

        var screenTransform = menu.HostSettingsScreen.transform;
        var existing = screenTransform.Find("BGPTweaks_HostPanel");
        if (existing != null)
        {
            var inst = existing.GetComponent<HostSettingsUI>();
            CurrentInstance = inst;
            return inst;
        }

        var font = menu.lobbyNameInputField?.textComponent?.font ?? menu.tipTextHostSettings?.font;

        var panelGo = MenuUiFactory.CreatePanel(screenTransform, "BGPTweaks_HostPanel", MenuUiFactory.PanelBg);
        var panelRect = panelGo.GetComponent<RectTransform>();
        panelRect.anchorMin = new Vector2(0.5f, 0.5f);
        panelRect.anchorMax = new Vector2(0.5f, 0.5f);
        panelRect.pivot = new Vector2(1f, 0.5f);
        panelRect.sizeDelta = new Vector2(PanelWidth, PanelHeight);

        // Position cleanly to the left of the center Host panel.
        float targetRightX = -150f;
        float targetCenterY = 0f;
        var refObj = menu.hostSettingsPanel != null
            ? menu.hostSettingsPanel
            : (menu.startHostButton != null ? menu.startHostButton.transform.parent.gameObject : null);

        if (refObj != null)
        {
            var refRect = refObj.GetComponent<RectTransform>();
            if (refRect != null)
            {
                var corners = new Vector3[4];
                refRect.GetWorldCorners(corners);
                float minX = float.MaxValue;
                float minY = float.MaxValue;
                float maxY = float.MinValue;

                for (int i = 0; i < 4; i++)
                {
                    var local = screenTransform.InverseTransformPoint(corners[i]);
                    if (local.x < minX) minX = local.x;
                    if (local.y < minY) minY = local.y;
                    if (local.y > maxY) maxY = local.y;
                }

                targetRightX = minX - 16f;
                targetCenterY = (minY + maxY) * 0.5f;
            }
        }

        // Clamp so left edge never clips past the left edge of HostSettingsScreen.
        var screenRect = screenTransform.GetComponent<RectTransform>();
        if (screenRect != null && screenRect.rect.width > PanelWidth + 20f)
        {
            float minAllowedRightX = screenRect.rect.xMin + PanelWidth + 10f;
            if (targetRightX < minAllowedRightX)
            {
                targetRightX = minAllowedRightX;
            }
        }

        panelRect.localPosition = new Vector3(targetRightX, targetCenterY, 0f);
        panelRect.localScale = Vector3.one;
        panelRect.localRotation = Quaternion.identity;

        var layout = panelGo.AddComponent<VerticalLayoutGroup>();
        layout.padding = new RectOffset(8, 8, 8, 8);
        layout.spacing = 4f;
        layout.childControlWidth = true;
        layout.childControlHeight = true;
        layout.childForceExpandWidth = true;
        layout.childForceExpandHeight = false;

        var controller = panelGo.AddComponent<HostSettingsUI>();
        controller._font = font;
        controller._modals = new PresetModalUI(screenTransform, font);
        controller.BuildContents(panelGo.transform);
        controller.ReloadFromConfig();

        CurrentInstance = controller;
        Plugin.Log?.LogInfo($"[HostMenu] Attached BGPTweaks_HostPanel at localPosition={panelRect.localPosition}.");
        return controller;
    }

    private void OnDestroy()
    {
        if (CurrentInstance == this)
            CurrentInstance = null;
    }

    private void BuildContents(Transform root)
    {
        // Header
        var title = MenuUiFactory.CreateText(root, "Title", "BGPTweaks", _font, 15f, TextAlignmentOptions.Center, MenuUiFactory.ButtonActive);
        MenuUiFactory.SetPreferredHeight(title.gameObject, 20f);

        _presetStatusLabel = MenuUiFactory.CreateText(root, "PresetStatus", "Preset: Custom", _font, 10f, TextAlignmentOptions.Center, MenuUiFactory.TextMuted);
        MenuUiFactory.SetPreferredHeight(_presetStatusLabel.gameObject, 14f);

        // Preset buttons bar
        var presetRow = CreateRow(root, "PresetBar", 24f, 4f);
        var (saveBtn, _, _) = MenuUiFactory.CreateButton(
            presetRow.transform, "SaveBtn", "Save", _font, 10.5f, MenuUiFactory.ButtonNormal, MenuUiFactory.TextPrimary, OnSaveClicked);
        MenuUiFactory.SetPreferredWidth(saveBtn.gameObject, 0f, 1f);

        var (saveAsBtn, _, _) = MenuUiFactory.CreateButton(
            presetRow.transform, "SaveAsBtn", "Save As", _font, 10.5f, MenuUiFactory.ButtonNormal, MenuUiFactory.TextPrimary, OnSaveAsClicked);
        MenuUiFactory.SetPreferredWidth(saveAsBtn.gameObject, 0f, 1.15f);

        var (loadBtn, _, _) = MenuUiFactory.CreateButton(
            presetRow.transform, "LoadBtn", "Load", _font, 10.5f, MenuUiFactory.ButtonNormal, MenuUiFactory.TextPrimary, OnLoadClicked);
        MenuUiFactory.SetPreferredWidth(loadBtn.gameObject, 0f, 1f);

        // Scrollable settings body
        var (scroll, content) = MenuUiFactory.CreateScrollView(root, "SettingsScroll", 4f);
        var scrollLe = scroll.gameObject.AddComponent<LayoutElement>();
        scrollLe.flexibleHeight = 1f;
        scrollLe.minHeight = 180f;

        _creditsInput = BuildNumberRow(
            content, "Starting Cash", TMP_InputField.ContentType.IntegerNumber,
            () => { _draft.StartingCredits = ModConfig.Defaults.StartingCredits; RefreshControls(); });

        _quotaInput = BuildNumberRow(
            content, "Starting Quota", TMP_InputField.ContentType.IntegerNumber,
            () => { _draft.StartingQuota = ModConfig.Defaults.StartingQuota; RefreshControls(); });

        (_loseScrapBg, _loseScrapLabel) = BuildToggleRow(
            content, "Scrap Lost on Wipe",
            () => { _draft.LoseScrapOnWipe = !_draft.LoseScrapOnWipe; RefreshControls(); },
            () => { _draft.LoseScrapOnWipe = ModConfig.Defaults.LoseScrapOnWipe; RefreshControls(); });

        (_loseEquipBg, _loseEquipLabel) = BuildToggleRow(
            content, "Equip Lost on Death",
            () => { _draft.LoseEquipmentOnDeath = !_draft.LoseEquipmentOnDeath; RefreshControls(); },
            () => { _draft.LoseEquipmentOnDeath = ModConfig.Defaults.LoseEquipmentOnDeath; RefreshControls(); });

        _unrecPenaltyInput = BuildNumberRow(
            content, "Death Pen. (Lost %)", TMP_InputField.ContentType.DecimalNumber,
            () => { _draft.DeathPenaltyUnrecoveredPercent = ModConfig.Defaults.DeathPenaltyUnrecoveredPercent; RefreshControls(); });

        _recPenaltyInput = BuildNumberRow(
            content, "Death Pen. (Rec. %)", TMP_InputField.ContentType.DecimalNumber,
            () => { _draft.DeathPenaltyRecoveredPercent = ModConfig.Defaults.DeathPenaltyRecoveredPercent; RefreshControls(); });

        // Ship upgrades section header + reset
        var upHeader = CreateRow(content, "UpgradesHeader", 22f, 4f);
        var upTitle = MenuUiFactory.CreateText(upHeader.transform, "Label", "Ship Upgrades (Functional)", _font, 10.5f, TextAlignmentOptions.MidlineLeft, MenuUiFactory.TextPrimary);
        MenuUiFactory.SetPreferredWidth(upTitle.gameObject, 0f, 1f);
        var (upReset, _, _) = MenuUiFactory.CreateButton(
            upHeader.transform, "ResetUpgrades", "R", _font, 10f, MenuUiFactory.ButtonNormal, MenuUiFactory.TextMuted,
            () => { _draft.StartingShipUpgrades.Clear(); RefreshControls(); });
        MenuUiFactory.SetPreferredWidth(upReset.gameObject, 22f);

        // Functional ship upgrade checkboxes
        for (int i = 0; i < LobbySettings.FunctionalShipUpgrades.Length; i++)
        {
            string upgradeName = LobbySettings.FunctionalShipUpgrades[i];
            var (btn, bg, lbl) = MenuUiFactory.CreateButton(
                content,
                $"Upgrade_{i}",
                $"[ ] {upgradeName}",
                _font,
                10.5f,
                MenuUiFactory.ButtonNormal,
                MenuUiFactory.TextPrimary,
                () => ToggleUpgrade(upgradeName));
            lbl.alignment = TextAlignmentOptions.MidlineLeft;
            lbl.rectTransform.offsetMin = new Vector2(8f, 1f);
            MenuUiFactory.SetPreferredHeight(btn.gameObject, 23f);
            _upgradeCheckboxes[upgradeName] = (bg, lbl);
        }

        // Footer: Reset All
        var footer = CreateRow(root, "Footer", 26f, 4f);
        var (resetAllBtn, _, _) = MenuUiFactory.CreateButton(
            footer.transform,
            "ResetAllBtn",
            "Reset All",
            _font,
            11f,
            MenuUiFactory.ButtonHover,
            MenuUiFactory.TextPrimary,
            OnResetAllClicked);
        MenuUiFactory.SetPreferredWidth(resetAllBtn.gameObject, 0f, 1f);
    }

    private TMP_InputField BuildNumberRow(
        Transform parent,
        string labelText,
        TMP_InputField.ContentType contentType,
        Action onReset)
    {
        var row = CreateRow(parent, $"Row_{labelText}", RowHeight, 4f);

        var label = MenuUiFactory.CreateText(row.transform, "Label", labelText, _font, 10.5f, TextAlignmentOptions.MidlineLeft, MenuUiFactory.TextPrimary);
        MenuUiFactory.SetPreferredWidth(label.gameObject, 0f, 1f);

        var input = MenuUiFactory.CreateInputField(row.transform, "Input", _font, 10.5f, contentType, "0");
        MenuUiFactory.SetPreferredWidth(input.gameObject, 58f);

        var (resetBtn, _, _) = MenuUiFactory.CreateButton(
            row.transform, "ResetBtn", "R", _font, 10f, MenuUiFactory.ButtonNormal, MenuUiFactory.TextMuted, () => onReset());
        MenuUiFactory.SetPreferredWidth(resetBtn.gameObject, 22f);

        return input;
    }

    private (Image Bg, TextMeshProUGUI Label) BuildToggleRow(
        Transform parent,
        string labelText,
        Action onToggle,
        Action onReset)
    {
        var row = CreateRow(parent, $"Row_{labelText}", RowHeight, 4f);

        var label = MenuUiFactory.CreateText(row.transform, "Label", labelText, _font, 10.5f, TextAlignmentOptions.MidlineLeft, MenuUiFactory.TextPrimary);
        MenuUiFactory.SetPreferredWidth(label.gameObject, 0f, 1f);

        var (toggleBtn, bg, toggleLabel) = MenuUiFactory.CreateButton(
            row.transform, "ToggleBtn", "ON", _font, 10.5f, MenuUiFactory.ButtonActive, MenuUiFactory.TextDark, () => onToggle());
        MenuUiFactory.SetPreferredWidth(toggleBtn.gameObject, 58f);

        var (resetBtn, _, _) = MenuUiFactory.CreateButton(
            row.transform, "ResetBtn", "R", _font, 10f, MenuUiFactory.ButtonNormal, MenuUiFactory.TextMuted, () => onReset());
        MenuUiFactory.SetPreferredWidth(resetBtn.gameObject, 22f);

        return (bg, toggleLabel);
    }

    public void ReloadFromConfig()
    {
        _modals.CloseAll();
        _draft = Plugin.ModConfig != null
            ? LobbySettings.FromConfig(Plugin.ModConfig)
            : LobbySettings.CreateVanillaDefaults();
        RefreshControls();
    }

    public LobbySettings CommitDraftToHostSettings()
    {
        SyncInputsIntoDraft();
        _draft.Sanitize();

        Plugin.ModConfig?.ApplyFromLobbySettings(_draft);
        LobbySettings.SetHostSettings(_draft);
        return _draft.Clone();
    }

    private void SyncInputsIntoDraft()
    {
        if (int.TryParse(_creditsInput.text, out int credits))
            _draft.StartingCredits = credits;

        if (int.TryParse(_quotaInput.text, out int quota))
            _draft.StartingQuota = quota;

        if (float.TryParse(_unrecPenaltyInput.text, out float unrecPct))
            _draft.DeathPenaltyUnrecoveredPercent = unrecPct;

        if (float.TryParse(_recPenaltyInput.text, out float recPct))
            _draft.DeathPenaltyRecoveredPercent = recPct;

        _draft.Sanitize();
    }

    private void RefreshControls(string? overrideStatus = null)
    {
        _creditsInput.text = _draft.StartingCredits.ToString();
        _quotaInput.text = _draft.StartingQuota.ToString();
        _unrecPenaltyInput.text = _draft.DeathPenaltyUnrecoveredPercent.ToString("0.#");
        _recPenaltyInput.text = _draft.DeathPenaltyRecoveredPercent.ToString("0.#");

        SetToggleVisual(_loseScrapBg, _loseScrapLabel, _draft.LoseScrapOnWipe);
        SetToggleVisual(_loseEquipBg, _loseEquipLabel, _draft.LoseEquipmentOnDeath);

        var selected = new HashSet<string>(_draft.StartingShipUpgrades, StringComparer.OrdinalIgnoreCase);
        foreach (var kvp in _upgradeCheckboxes)
        {
            bool isChecked = selected.Contains(kvp.Key);
            kvp.Value.Bg.color = isChecked ? MenuUiFactory.ButtonActive : MenuUiFactory.ButtonNormal;
            kvp.Value.Label.color = isChecked ? MenuUiFactory.TextDark : MenuUiFactory.TextPrimary;
            kvp.Value.Label.text = isChecked ? $"[X] {kvp.Key}" : $"[ ] {kvp.Key}";
        }

        if (!string.IsNullOrEmpty(overrideStatus))
        {
            _presetStatusLabel.text = overrideStatus;
        }
        else
        {
            var active = Plugin.Presets.ActivePreset;
            _presetStatusLabel.text = active != null
                ? $"Preset: {active.Name}"
                : "Preset: Custom";
        }
    }

    private static void SetToggleVisual(Image bg, TextMeshProUGUI label, bool value)
    {
        bg.color = value ? MenuUiFactory.ButtonActive : MenuUiFactory.ButtonNormal;
        label.color = value ? MenuUiFactory.TextDark : MenuUiFactory.TextPrimary;
        label.text = value ? "ON" : "OFF";
    }

    private void ToggleUpgrade(string upgradeName)
    {
        SyncInputsIntoDraft();

        int idx = _draft.StartingShipUpgrades.FindIndex(
            u => string.Equals(u, upgradeName, StringComparison.OrdinalIgnoreCase));

        if (idx >= 0)
            _draft.StartingShipUpgrades.RemoveAt(idx);
        else
            _draft.StartingShipUpgrades.Add(upgradeName);

        RefreshControls();
    }

    private void OnSaveClicked()
    {
        SyncInputsIntoDraft();
        if (Plugin.Presets.SaveOverwriteActive(_draft))
        {
            RefreshControls($"Saved: {Plugin.Presets.ActivePreset?.Name}");
        }
        else
        {
            OnSaveAsClicked();
        }
    }

    private void OnSaveAsClicked()
    {
        SyncInputsIntoDraft();
        _modals.OpenSaveAs(name =>
        {
            var created = Plugin.Presets.SaveAs(name, _draft);
            RefreshControls($"Saved: {created.Name}");
        });
    }

    private void OnLoadClicked()
    {
        SyncInputsIntoDraft();
        _modals.OpenLoad(
            presetId =>
            {
                var loaded = Plugin.Presets.LoadPreset(presetId);
                if (loaded != null)
                {
                    _draft = loaded;
                    _draft.Sanitize();
                    RefreshControls();
                }
            },
            () => RefreshControls());
    }

    private void OnResetAllClicked()
    {
        _draft = LobbySettings.CreateVanillaDefaults();
        Plugin.Presets.ClearActivePreset();
        RefreshControls("Reset to defaults");
    }

    private static GameObject CreateRow(Transform parent, string name, float height, float spacing)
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
}
