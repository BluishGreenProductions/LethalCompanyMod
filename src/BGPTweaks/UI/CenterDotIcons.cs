using UnityEngine;

namespace BGPTweaks.UI;

/// <summary>
/// Lazily generates crisp anti-aliased procedural sprites for the 3-state center reticle:
/// Dot (default), Ring (interact/pickup range), and Swap (two circular arrows pointing at each other).
/// </summary>
internal static class CenterDotIcons
{
    private const int Size = 64;
    private static Sprite? _dotSprite;
    private static Sprite? _ringSprite;
    private static Sprite? _swapSprite;

    public static Sprite DotSprite => _dotSprite ??= CreateDotSprite();
    public static Sprite RingSprite => _ringSprite ??= CreateRingSprite();
    public static Sprite SwapSprite => _swapSprite ??= CreateSwapSprite();

    private static Sprite CreateDotSprite()
    {
        var tex = NewTexture("BGPTweaks_Dot");
        var pixels = new Color[Size * Size];
        var center = new Vector2((Size - 1) * 0.5f, (Size - 1) * 0.5f);

        const float innerRadius = 9f;
        const float outlineRadius = 11.5f;

        for (int y = 0; y < Size; y++)
        {
            for (int x = 0; x < Size; x++)
            {
                float d = Vector2.Distance(new Vector2(x, y), center);
                float fillAlpha = SmoothStep(innerRadius + 0.75f, innerRadius - 0.75f, d);
                float outlineAlpha = SmoothStep(outlineRadius + 0.75f, outlineRadius - 0.75f, d) * 0.65f;
                pixels[y * Size + x] = BlendWhiteOverDark(fillAlpha, outlineAlpha);
            }
        }

        return FinalizeSprite(tex, pixels);
    }

    private static Sprite CreateRingSprite()
    {
        var tex = NewTexture("BGPTweaks_Ring");
        var pixels = new Color[Size * Size];
        var center = new Vector2((Size - 1) * 0.5f, (Size - 1) * 0.5f);

        const float midRadius = 17.75f;
        const float halfStroke = 2.75f;
        const float outlineExpand = 1.5f;

        for (int y = 0; y < Size; y++)
        {
            for (int x = 0; x < Size; x++)
            {
                float d = Mathf.Abs(Vector2.Distance(new Vector2(x, y), center) - midRadius);
                float fillAlpha = SmoothStep(halfStroke + 0.75f, halfStroke - 0.75f, d);
                float outlineAlpha = SmoothStep(halfStroke + outlineExpand + 0.75f, halfStroke + outlineExpand - 0.75f, d) * 0.65f;
                pixels[y * Size + x] = BlendWhiteOverDark(fillAlpha, outlineAlpha);
            }
        }

        return FinalizeSprite(tex, pixels);
    }

    private static Sprite CreateSwapSprite()
    {
        var tex = NewTexture("BGPTweaks_Swap");
        var pixels = new Color[Size * Size];
        var center = new Vector2((Size - 1) * 0.5f, (Size - 1) * 0.5f);

        const float radius = 18f;
        const float halfStroke = 2.6f;
        const float outlineExpand = 1.4f;

        // Two clockwise arcs spanning 125 degrees on opposite sides (180 deg apart)
        // with triangular arrowheads pointing toward the other arc's tail.
        float[] startDegs = { 25f, 205f };
        const float arcSpanDeg = 122f;

        var heads = new (Vector2 Tip, Vector2 BaseL, Vector2 BaseR)[2];
        for (int i = 0; i < 2; i++)
        {
            // Head sits at startDeg pointing clockwise (decreasing angle).
            float tipRad = (startDegs[i] - 8f) * Mathf.Deg2Rad;
            float baseRad = (startDegs[i] + 5f) * Mathf.Deg2Rad;

            var tip = center + new Vector2(Mathf.Cos(tipRad), Mathf.Sin(tipRad)) * radius;
            var radial = new Vector2(Mathf.Cos(baseRad), Mathf.Sin(baseRad));
            var baseCenter = center + radial * radius;
            const float halfHeadWidth = 6.2f;

            heads[i] = (tip, baseCenter + radial * halfHeadWidth, baseCenter - radial * halfHeadWidth);
        }

        for (int y = 0; y < Size; y++)
        {
            for (int x = 0; x < Size; x++)
            {
                var p = new Vector2(x, y);
                float minDist = float.MaxValue;

                // Arc distance (angle increases counter-clockwise from startDeg to startDeg + arcSpanDeg)
                float distToCenter = Vector2.Distance(p, center);
                float angleDeg = Mathf.Atan2(p.y - center.y, p.x - center.x) * Mathf.Rad2Deg;
                if (angleDeg < 0f) angleDeg += 360f;

                for (int i = 0; i < 2; i++)
                {
                    float rel = NormalizeAngle360(angleDeg - startDegs[i]);
                    if (rel >= 0f && rel <= arcSpanDeg)
                    {
                        minDist = Mathf.Min(minDist, Mathf.Abs(distToCenter - radius));
                    }
                    else
                    {
                        float startRad = startDegs[i] * Mathf.Deg2Rad;
                        float endRad = (startDegs[i] + arcSpanDeg) * Mathf.Deg2Rad;
                        var pStart = center + new Vector2(Mathf.Cos(startRad), Mathf.Sin(startRad)) * radius;
                        var pEnd = center + new Vector2(Mathf.Cos(endRad), Mathf.Sin(endRad)) * radius;
                        minDist = Mathf.Min(minDist, Vector2.Distance(p, pStart));
                        minDist = Mathf.Min(minDist, Vector2.Distance(p, pEnd));
                    }

                    // Arrowhead signed distance
                    float triDist = SignedDistanceToTriangle(p, heads[i].Tip, heads[i].BaseL, heads[i].BaseR);
                    // Convert triangle SDF to stroke-comparable distance (inside <= 0 => distance 0)
                    float adjusted = Mathf.Max(0f, triDist + halfStroke);
                    minDist = Mathf.Min(minDist, adjusted);
                }

                float fillAlpha = SmoothStep(halfStroke + 0.75f, halfStroke - 0.75f, minDist);
                float outlineAlpha = SmoothStep(halfStroke + outlineExpand + 0.75f, halfStroke + outlineExpand - 0.75f, minDist) * 0.7f;
                pixels[y * Size + x] = BlendWhiteOverDark(fillAlpha, outlineAlpha);
            }
        }

        return FinalizeSprite(tex, pixels);
    }

    private static Texture2D NewTexture(string name)
    {
        var tex = new Texture2D(Size, Size, TextureFormat.RGBA32, false)
        {
            name = name,
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp,
            hideFlags = HideFlags.HideAndDontSave
        };
        return tex;
    }

    private static Sprite FinalizeSprite(Texture2D tex, Color[] pixels)
    {
        tex.SetPixels(pixels);
        tex.Apply(false, true);
        var sprite = Sprite.Create(tex, new Rect(0, 0, Size, Size), new Vector2(0.5f, 0.5f), 100f);
        sprite.name = tex.name + "_Sprite";
        sprite.hideFlags = HideFlags.HideAndDontSave;
        return sprite;
    }

    private static Color BlendWhiteOverDark(float whiteAlpha, float darkAlpha)
    {
        float outAlpha = whiteAlpha + darkAlpha * (1f - whiteAlpha);
        if (outAlpha <= 0.001f)
            return Color.clear;

        float rgb = whiteAlpha / outAlpha;
        return new Color(rgb, rgb, rgb, Mathf.Clamp01(outAlpha));
    }

    private static float SmoothStep(float edge0, float edge1, float x)
    {
        float t = Mathf.Clamp01((x - edge0) / (edge1 - edge0));
        return t * t * (3f - 2f * t);
    }

    private static float NormalizeAngle360(float deg)
    {
        deg %= 360f;
        if (deg < 0f) deg += 360f;
        return deg;
    }

    private static float SignedDistanceToTriangle(Vector2 p, Vector2 a, Vector2 b, Vector2 c)
    {
        float d0 = DistanceToSegment(p, a, b);
        float d1 = DistanceToSegment(p, b, c);
        float d2 = DistanceToSegment(p, c, a);
        float minDist = Mathf.Min(d0, Mathf.Min(d1, d2));

        float s0 = Cross(b - a, p - a);
        float s1 = Cross(c - b, p - b);
        float s2 = Cross(a - c, p - c);
        bool inside = (s0 >= 0f && s1 >= 0f && s2 >= 0f) || (s0 <= 0f && s1 <= 0f && s2 <= 0f);
        return inside ? -minDist : minDist;
    }

    private static float DistanceToSegment(Vector2 p, Vector2 a, Vector2 b)
    {
        var ab = b - a;
        float denom = Vector2.Dot(ab, ab);
        if (denom <= 0.0001f)
            return Vector2.Distance(p, a);

        float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / denom);
        return Vector2.Distance(p, a + ab * t);
    }

    private static float Cross(Vector2 a, Vector2 b) => a.x * b.y - a.y * b.x;
}
