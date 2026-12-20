using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace BGPTweaks.Patches.Ship;

/// <summary>
/// Registers 12 tinted versions of the basic Orange suit (completing full ROYGBIV
/// rainbow alongside vanilla Orange #0, plus Lime, Cyan, Pink, Brown, White, Black)
/// by recoloring only the orange jumpsuit fabric in sRGB space so straps, boots,
/// gloves, visor, tank, and normal maps remain intact. Also arranges suits on the
/// ship rack in spectrum order with dynamic spacing.
/// </summary>
[HarmonyPatch]
internal static class TintedSuitsPatch
{
    private readonly struct SuitSpec
    {
        public readonly string Name;
        public readonly int RackOrder;
        public readonly Color TargetColor;

        public SuitSpec(string name, int rackOrder, string hexColor)
        {
            Name = name;
            RackOrder = rackOrder;
            if (!ColorUtility.TryParseHtmlString(hexColor, out TargetColor))
            {
                TargetColor = Color.white;
            }
        }
    }

    private static readonly SuitSpec[] SuitSpecs =
    {
        new("Red suit", 0, "#D42626"),
        // Vanilla Orange suit (unlockable index 0) gets RackOrder = 1
        new("Yellow suit", 2, "#E8C820"),
        new("Lime suit", 3, "#7ED926"),
        new("Green suit", 4, "#22993A"),
        new("Cyan suit", 5, "#1EC8D8"),
        new("Blue suit", 6, "#245CE0"),
        new("Indigo suit", 7, "#4428B8"),
        new("Violet suit", 8, "#8C2ED6"),
        new("Pink suit", 9, "#E85AA8"),
        new("Brown suit", 10, "#734424"),
        new("White suit", 11, "#E6E8EC"),
        new("Black suit", 12, "#2A2C30")
    };

    private static readonly Dictionary<string, Material> CachedMaterials = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<int, int> RegisteredRackOrder = new();
    private static readonly Dictionary<string, UnlockableItem> RegisteredItemsByName = new(StringComparer.OrdinalIgnoreCase);
    private static bool _loggedBaseMaterial;

    [HarmonyPatch(typeof(StartOfRound), nameof(StartOfRound.Awake))]
    [HarmonyPostfix]
    private static void RegisterTintedSuits(StartOfRound __instance)
    {
        if (__instance == null ||
            __instance.unlockablesList == null ||
            __instance.unlockablesList.unlockables == null ||
            __instance.unlockablesList.unlockables.Count == 0)
        {
            return;
        }

        var unlockables = __instance.unlockablesList.unlockables;
        var baseSuit = unlockables[0];
        if (baseSuit == null || baseSuit.suitMaterial == null)
        {
            Plugin.Log?.LogWarning("[TintedSuits] Base Orange suit (index 0) or its suitMaterial is null; skipping registration.");
            return;
        }

        BuildTintedMaterials(baseSuit.suitMaterial);

        RegisteredRackOrder.Clear();
        RegisteredRackOrder[0] = 1; // Vanilla Orange suit sits between Red and Yellow.

        int addedCount = 0;
        for (int i = 0; i < SuitSpecs.Length; i++)
        {
            var spec = SuitSpecs[i];
            if (!CachedMaterials.TryGetValue(spec.Name, out var tintedMat) || tintedMat == null)
                continue;

            int existingIndex = -1;
            if (RegisteredItemsByName.TryGetValue(spec.Name, out var trackedItem) && trackedItem != null)
            {
                existingIndex = unlockables.IndexOf(trackedItem);
            }

            if (existingIndex >= 0)
            {
                var existing = unlockables[existingIndex];
                existing.suitMaterial = tintedMat;
                RegisteredRackOrder[existingIndex] = spec.RackOrder;
                continue;
            }

            var item = new UnlockableItem
            {
                unlockableName = spec.Name,
                unlockableType = 0,
                suitMaterial = tintedMat,
                alreadyUnlocked = true,
                unlockedInChallengeFile = true,
                hasBeenUnlockedByPlayer = false,
                IsPlaceable = false,
                canBeStored = false,
                inStorage = false,
                hasBeenMoved = false,
                alwaysInStock = false,
                shopSelectionNode = null,
                spawnPrefab = false,
                maxNumber = 1,
                jumpAudio = baseSuit.jumpAudio
            };

            int idx = unlockables.Count;
            unlockables.Add(item);
            RegisteredItemsByName[spec.Name] = item;
            RegisteredRackOrder[idx] = spec.RackOrder;
            addedCount++;
        }

        if (addedCount > 0)
        {
            Plugin.Log?.LogInfo($"[TintedSuits] Registered {addedCount} tinted basic suits (total unlockables={unlockables.Count}).");
        }
    }

    private static void BuildTintedMaterials(Material baseMat)
    {
        bool allCached = true;
        for (int i = 0; i < SuitSpecs.Length; i++)
        {
            if (!CachedMaterials.TryGetValue(SuitSpecs[i].Name, out var mat) || mat == null)
            {
                allCached = false;
                break;
            }
        }

        if (allCached)
            return;

        Texture? srcTex = null;
        if (baseMat.HasProperty("_BaseColorMap"))
            srcTex = baseMat.GetTexture("_BaseColorMap");
        if (srcTex == null)
            srcTex = baseMat.mainTexture;

        if (!_loggedBaseMaterial)
        {
            _loggedBaseMaterial = true;
            string shaderName = baseMat.shader != null ? baseMat.shader.name : "<null>";
            string texInfo = srcTex != null ? $"{srcTex.name} ({srcTex.width}x{srcTex.height})" : "<null>";
            Color baseCol = baseMat.HasProperty("_BaseColor") ? baseMat.GetColor("_BaseColor") : baseMat.color;
            Plugin.Log?.LogInfo($"[TintedSuits] Base suit material: shader='{shaderName}', texture={texInfo}, baseColor={baseCol}.");
        }

        if (srcTex == null)
        {
            CreatePropertyFallbackMaterials(baseMat);
            return;
        }

        int w = Mathf.Clamp(srcTex.width, 1, 1024);
        int h = Mathf.Clamp(srcTex.height, 1, 1024);

        Texture2D? readable = null;
        RenderTexture? prevActive = RenderTexture.active;
        RenderTexture? rt = null;
        try
        {
            rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            Graphics.Blit(srcTex, rt);
            RenderTexture.active = rt;

            readable = new Texture2D(w, h, TextureFormat.RGBA32, mipChain: false, linear: false);
            readable.ReadPixels(new Rect(0f, 0f, w, h), 0, 0, recalculateMipMaps: false);
            readable.Apply(updateMipmaps: false, makeNoLongerReadable: false);
        }
        catch (Exception ex)
        {
            Plugin.Log?.LogWarning($"[TintedSuits] Failed to read base suit texture ({ex.Message}); falling back to material tint.");
            if (readable != null)
                UnityEngine.Object.Destroy(readable);
            CreatePropertyFallbackMaterials(baseMat);
            return;
        }
        finally
        {
            RenderTexture.active = prevActive;
            if (rt != null)
                RenderTexture.ReleaseTemporary(rt);
        }

        try
        {
            Color[] srcPixels = readable.GetPixels();
            int count = srcPixels.Length;
            var masks = new float[count];
            var srcS = new float[count];
            var srcV = new float[count];

            const float orangeHue = 0.065f;
            float sumMask = 0f;
            float sumOrangeV = 0f;

            for (int i = 0; i < count; i++)
            {
                Color.RGBToHSV(srcPixels[i], out float hue, out float sat, out float val);
                float dh = Mathf.Abs(hue - orangeHue);
                if (dh > 0.5f)
                    dh = 1f - dh;

                float mask = Mathf.InverseLerp(0.20f, 0.45f, sat) * (1f - Mathf.InverseLerp(0.08f, 0.16f, dh));
                masks[i] = mask;
                srcS[i] = sat;
                srcV[i] = val;

                if (mask > 0.01f)
                {
                    sumMask += mask;
                    sumOrangeV += val * mask;
                }
            }

            if (sumMask < 10f)
            {
                Plugin.Log?.LogWarning($"[TintedSuits] Orange fabric mask too small (sumMask={sumMask:F1}); falling back to material tint.");
                CreatePropertyFallbackMaterials(baseMat);
                return;
            }

            float avgOrangeV = sumOrangeV / sumMask;
            float invNormV = 1f / Mathf.Max(0.15f, avgOrangeV);

            var outPixels = new Color[count];
            for (int sIdx = 0; sIdx < SuitSpecs.Length; sIdx++)
            {
                var spec = SuitSpecs[sIdx];
                if (CachedMaterials.TryGetValue(spec.Name, out var existingMat) && existingMat != null)
                    continue;

                Color.RGBToHSV(spec.TargetColor, out float th, out float ts, out float tv);

                for (int i = 0; i < count; i++)
                {
                    float m = masks[i];
                    if (m <= 0.001f)
                    {
                        outPixels[i] = srcPixels[i];
                        continue;
                    }

                    float relV = srcV[i] * invNormV;
                    float outV = Mathf.Clamp01(tv * Mathf.Lerp(1f, relV, 0.90f));
                    float outS = Mathf.Clamp01(ts * Mathf.Lerp(0.75f, 1.05f, srcS[i]));
                    Color tinted = Color.HSVToRGB(th, outS, outV);

                    Color final = Color.Lerp(srcPixels[i], tinted, m);
                    final.a = srcPixels[i].a;
                    outPixels[i] = final;
                }

                var tex = new Texture2D(w, h, TextureFormat.RGBA32, mipChain: true, linear: false)
                {
                    name = $"BGPTweaks_{spec.Name.Replace(" ", "_")}_Albedo",
                    hideFlags = HideFlags.HideAndDontSave,
                    wrapMode = srcTex.wrapMode,
                    filterMode = srcTex.filterMode
                };
                tex.SetPixels(outPixels);
                tex.Apply(updateMipmaps: true, makeNoLongerReadable: true);

                var mat = new Material(baseMat)
                {
                    name = $"BGPTweaks_{spec.Name.Replace(" ", "_")}",
                    hideFlags = HideFlags.HideAndDontSave
                };
                mat.mainTexture = tex;
                if (mat.HasProperty("_BaseColorMap"))
                    mat.SetTexture("_BaseColorMap", tex);

                CachedMaterials[spec.Name] = mat;
            }
        }
        finally
        {
            UnityEngine.Object.Destroy(readable);
        }
    }

    private static void CreatePropertyFallbackMaterials(Material baseMat)
    {
        for (int i = 0; i < SuitSpecs.Length; i++)
        {
            var spec = SuitSpecs[i];
            if (CachedMaterials.TryGetValue(spec.Name, out var existingMat) && existingMat != null)
                continue;

            var mat = new Material(baseMat)
            {
                name = $"BGPTweaks_{spec.Name.Replace(" ", "_")}",
                hideFlags = HideFlags.HideAndDontSave
            };

            if (mat.HasProperty("_BaseColor"))
                mat.SetColor("_BaseColor", spec.TargetColor);
            else
                mat.color = spec.TargetColor;

            CachedMaterials[spec.Name] = mat;
        }
    }

    [HarmonyPatch(typeof(StartOfRound), nameof(StartOfRound.PositionSuitsOnRack))]
    [HarmonyPrefix]
    private static bool ArrangeSuitsInSpectrumOrder(StartOfRound __instance)
    {
        var suits = UnityEngine.Object.FindObjectsOfType<UnlockableSuit>();
        if (suits == null || suits.Length == 0 || __instance.rightmostSuitPosition == null)
            return false;

        Array.Sort(suits, (a, b) => GetRackSortKey(a).CompareTo(GetRackSortKey(b)));

        float spacing = suits.Length > 1
            ? Mathf.Min(0.18f, 2.05f / (suits.Length - 1))
            : 0.18f;

        Vector3 forward = __instance.rightmostSuitPosition.forward;
        var baseOffset = new Vector3(-2.45f, 2.75f, -8.41f);
        var rotOffset = new Vector3(0f, 90f, 0f);

        for (int i = 0; i < suits.Length; i++)
        {
            var suit = suits[i];
            if (suit == null)
                continue;

            var autoParent = suit.gameObject.GetComponent<AutoParentToShip>();
            if (autoParent == null)
                continue;

            autoParent.overrideOffset = true;
            autoParent.positionOffset = baseOffset + forward * (spacing * i);
            autoParent.rotationOffset = rotOffset;
        }

        return false;
    }

    private static int GetRackSortKey(UnlockableSuit? suit)
    {
        if (suit == null)
            return int.MaxValue;

        int id = suit.syncedSuitID != null && suit.syncedSuitID.Value >= 0
            ? suit.syncedSuitID.Value
            : suit.suitID;

        if (RegisteredRackOrder.TryGetValue(id, out int order))
            return order;

        return 1000 + id;
    }
}
