using System;
using System.Collections.Generic;
using System.IO;
using BepInEx;
using BGPTweaks.State;
using UnityEngine;

namespace BGPTweaks.Configuration;

/// <summary>
/// A single named preset entry storing a snapshot of <see cref="LobbySettings"/>.
/// </summary>
[Serializable]
public sealed class TweakPreset
{
    public string Id = string.Empty;
    public string Name = string.Empty;
    public LobbySettings Settings = LobbySettings.CreateVanillaDefaults();
}

/// <summary>
/// Manages ordered tweak preset lists persisted to BepInEx/config/BGPTweaks/presets.json.
/// </summary>
public sealed class PresetManager
{
    [Serializable]
    private sealed class PresetCollection
    {
        public int Version = 1;
        public List<TweakPreset> Presets = new();
    }

    private readonly string _filePath;
    private PresetCollection _collection = new();

    public IReadOnlyList<TweakPreset> Presets => _collection.Presets;
    public string? ActivePresetId { get; private set; }

    public TweakPreset? ActivePreset
    {
        get
        {
            if (string.IsNullOrEmpty(ActivePresetId))
                return null;

            return _collection.Presets.Find(p => p.Id == ActivePresetId);
        }
    }

    public PresetManager()
        : this(Path.Combine(Paths.ConfigPath, "BGPTweaks", "presets.json"))
    {
    }

    public PresetManager(string filePath)
    {
        _filePath = filePath;
    }

    public void LoadFromDisk()
    {
        _collection = new PresetCollection();

        if (!File.Exists(_filePath))
        {
            Plugin.Log?.LogInfo("No preset file found yet; starting with an empty tweak preset list.");
            return;
        }

        try
        {
            var json = File.ReadAllText(_filePath);
            var loaded = JsonUtility.FromJson<PresetCollection>(json);
            if (loaded == null || loaded.Presets == null)
            {
                Plugin.Log?.LogWarning($"Preset file at '{_filePath}' could not be parsed; starting empty.");
                return;
            }

            var validPresets = new List<TweakPreset>(loaded.Presets.Count);
            foreach (var preset in loaded.Presets)
            {
                if (preset == null)
                    continue;

                if (string.IsNullOrWhiteSpace(preset.Id))
                    preset.Id = Guid.NewGuid().ToString("N");

                preset.Name = string.IsNullOrWhiteSpace(preset.Name)
                    ? "Unnamed Preset"
                    : preset.Name.Trim();

                preset.Settings ??= LobbySettings.CreateVanillaDefaults();
                preset.Settings.Sanitize();

                validPresets.Add(preset);
            }

            _collection = new PresetCollection
            {
                Version = loaded.Version > 0 ? loaded.Version : 1,
                Presets = validPresets
            };

            if (ActivePreset == null)
                ActivePresetId = null;

            Plugin.Log?.LogInfo($"Loaded {_collection.Presets.Count} tweak preset(s) from disk.");
        }
        catch (Exception ex)
        {
            Plugin.Log?.LogError($"Failed to load tweak presets from '{_filePath}': {ex.Message}");
            _collection = new PresetCollection();
        }
    }

    public void SaveToDisk()
    {
        try
        {
            var dir = Path.GetDirectoryName(_filePath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }

            var json = JsonUtility.ToJson(_collection, true);
            var tempPath = _filePath + ".tmp";
            File.WriteAllText(tempPath, json);

            if (File.Exists(_filePath))
            {
                File.Replace(tempPath, _filePath, null);
            }
            else
            {
                File.Move(tempPath, _filePath);
            }
        }
        catch (Exception ex)
        {
            Plugin.Log?.LogError($"Failed to save tweak presets to '{_filePath}': {ex.Message}");
        }
    }

    public TweakPreset SaveAs(string name, LobbySettings settings)
    {
        var trimmedName = name?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(trimmedName))
            throw new ArgumentException("Preset name cannot be empty.", nameof(name));

        var copy = settings.Clone();
        copy.Sanitize();

        var preset = new TweakPreset
        {
            Id = Guid.NewGuid().ToString("N"),
            Name = trimmedName,
            Settings = copy
        };

        _collection.Presets.Add(preset);
        ActivePresetId = preset.Id;
        SaveToDisk();

        Plugin.Log?.LogInfo($"Saved new tweak preset '{preset.Name}' ({preset.Id}).");
        return preset;
    }

    public bool SaveOverwriteActive(LobbySettings settings)
    {
        var active = ActivePreset;
        if (active == null)
            return false;

        var copy = settings.Clone();
        copy.Sanitize();
        active.Settings = copy;
        SaveToDisk();

        Plugin.Log?.LogInfo($"Updated tweak preset '{active.Name}' ({active.Id}).");
        return true;
    }

    public LobbySettings? LoadPreset(string id)
    {
        var preset = _collection.Presets.Find(p => p.Id == id);
        if (preset == null)
            return null;

        ActivePresetId = preset.Id;
        return preset.Settings.Clone();
    }

    public bool DeletePreset(string id)
    {
        int index = _collection.Presets.FindIndex(p => p.Id == id);
        if (index < 0)
            return false;

        var removed = _collection.Presets[index];
        _collection.Presets.RemoveAt(index);

        if (ActivePresetId == id)
            ActivePresetId = null;

        SaveToDisk();
        Plugin.Log?.LogInfo($"Deleted tweak preset '{removed.Name}' ({removed.Id}).");
        return true;
    }

    public bool MovePreset(string id, int delta)
    {
        int index = _collection.Presets.FindIndex(p => p.Id == id);
        if (index < 0)
            return false;

        int target = index + delta;
        if (target < 0 || target >= _collection.Presets.Count)
            return false;

        var item = _collection.Presets[index];
        _collection.Presets.RemoveAt(index);
        _collection.Presets.Insert(target, item);

        SaveToDisk();
        return true;
    }

    public void ClearActivePreset()
    {
        ActivePresetId = null;
    }
}
