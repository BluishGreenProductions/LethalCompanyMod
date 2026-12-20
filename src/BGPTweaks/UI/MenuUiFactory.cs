using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace BGPTweaks.UI;

/// <summary>
/// Lightweight UGUI builder matching Lethal Company's dark burgundy/orange CRT menu aesthetic.
/// </summary>
internal static class MenuUiFactory
{
    public static readonly Color PanelBg = new(0.10f, 0.03f, 0.03f, 0.96f);
    public static readonly Color ModalBg = new(0.13f, 0.03f, 0.03f, 0.98f);
    public static readonly Color BorderColor = new(0.76f, 0.22f, 0.14f, 1f);
    public static readonly Color ButtonNormal = new(0.28f, 0.09f, 0.07f, 1f);
    public static readonly Color ButtonHover = new(0.42f, 0.14f, 0.09f, 1f);
    public static readonly Color ButtonActive = new(0.94f, 0.56f, 0.22f, 1f);
    public static readonly Color DangerButton = new(0.55f, 0.10f, 0.10f, 1f);
    public static readonly Color InputBg = new(0.06f, 0.02f, 0.02f, 1f);
    public static readonly Color TextPrimary = new(1f, 0.68f, 0.35f, 1f);
    public static readonly Color TextDark = new(0.08f, 0.03f, 0.02f, 1f);
    public static readonly Color TextMuted = new(0.85f, 0.52f, 0.30f, 0.85f);
    public static readonly Color ErrorText = new(1f, 0.38f, 0.32f, 1f);

    public static GameObject CreatePanel(Transform parent, string name, Color bgColor, bool withBorder = true)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        go.transform.SetParent(parent, false);

        var img = go.GetComponent<Image>();
        img.color = bgColor;
        img.raycastTarget = true;

        if (withBorder)
        {
            var outline = go.AddComponent<Outline>();
            outline.effectColor = BorderColor;
            outline.effectDistance = new Vector2(1.5f, -1.5f);
        }

        return go;
    }

    public static TextMeshProUGUI CreateText(
        Transform parent,
        string name,
        string text,
        TMP_FontAsset? font,
        float fontSize,
        TextAlignmentOptions alignment,
        Color color)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
        go.transform.SetParent(parent, false);

        var tmp = go.GetComponent<TextMeshProUGUI>();
        if (font != null)
            tmp.font = font;

        tmp.text = text;
        tmp.fontSize = fontSize;
        tmp.alignment = alignment;
        tmp.color = color;
        tmp.raycastTarget = false;
        tmp.enableWordWrapping = false;
        tmp.overflowMode = TextOverflowModes.Ellipsis;
        return tmp;
    }

    public static (Button Button, Image Background, TextMeshProUGUI Label) CreateButton(
        Transform parent,
        string name,
        string labelText,
        TMP_FontAsset? font,
        float fontSize,
        Color bgColor,
        Color textColor,
        UnityAction onClick)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Button));
        go.transform.SetParent(parent, false);

        var img = go.GetComponent<Image>();
        img.color = bgColor;
        img.raycastTarget = true;

        var outline = go.AddComponent<Outline>();
        outline.effectColor = new Color(BorderColor.r, BorderColor.g, BorderColor.b, 0.55f);
        outline.effectDistance = new Vector2(1f, -1f);

        var btn = go.GetComponent<Button>();
        btn.targetGraphic = img;
        btn.colors = new ColorBlock
        {
            normalColor = Color.white,
            highlightedColor = new Color(1.18f, 1.12f, 1.05f, 1f),
            pressedColor = new Color(0.85f, 0.78f, 0.72f, 1f),
            selectedColor = Color.white,
            disabledColor = new Color(0.5f, 0.5f, 0.5f, 0.55f),
            colorMultiplier = 1f,
            fadeDuration = 0.06f
        };
        btn.onClick.AddListener(onClick);

        var label = CreateText(go.transform, "Label", labelText, font, fontSize, TextAlignmentOptions.Center, textColor);
        var labelRect = label.rectTransform;
        labelRect.anchorMin = Vector2.zero;
        labelRect.anchorMax = Vector2.one;
        labelRect.offsetMin = new Vector2(4f, 1f);
        labelRect.offsetMax = new Vector2(-4f, -1f);

        return (btn, img, label);
    }

    public static TMP_InputField CreateInputField(
        Transform parent,
        string name,
        TMP_FontAsset? font,
        float fontSize,
        TMP_InputField.ContentType contentType,
        string placeholderText,
        TextAlignmentOptions textAlignment = TextAlignmentOptions.Center)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(TMP_InputField));
        go.transform.SetParent(parent, false);

        var bg = go.GetComponent<Image>();
        bg.color = InputBg;
        bg.raycastTarget = true;

        var outline = go.AddComponent<Outline>();
        outline.effectColor = new Color(BorderColor.r, BorderColor.g, BorderColor.b, 0.7f);
        outline.effectDistance = new Vector2(1f, -1f);

        var viewportGo = new GameObject("Text Area", typeof(RectTransform), typeof(RectMask2D));
        viewportGo.transform.SetParent(go.transform, false);
        var viewportRect = viewportGo.GetComponent<RectTransform>();
        viewportRect.anchorMin = Vector2.zero;
        viewportRect.anchorMax = Vector2.one;
        viewportRect.offsetMin = new Vector2(4f, 2f);
        viewportRect.offsetMax = new Vector2(-4f, -2f);

        var placeholder = CreateText(
            viewportGo.transform,
            "Placeholder",
            placeholderText,
            font,
            fontSize,
            textAlignment,
            new Color(TextMuted.r, TextMuted.g, TextMuted.b, 0.45f));
        placeholder.rectTransform.anchorMin = Vector2.zero;
        placeholder.rectTransform.anchorMax = Vector2.one;
        placeholder.rectTransform.offsetMin = Vector2.zero;
        placeholder.rectTransform.offsetMax = Vector2.zero;

        var text = CreateText(
            viewportGo.transform,
            "Text",
            string.Empty,
            font,
            fontSize,
            textAlignment,
            TextPrimary);
        text.rectTransform.anchorMin = Vector2.zero;
        text.rectTransform.anchorMax = Vector2.one;
        text.rectTransform.offsetMin = Vector2.zero;
        text.rectTransform.offsetMax = Vector2.zero;

        var input = go.GetComponent<TMP_InputField>();
        input.targetGraphic = bg;
        input.textViewport = viewportRect;
        input.textComponent = text;
        input.placeholder = placeholder;
        input.contentType = contentType;
        input.lineType = TMP_InputField.LineType.SingleLine;
        input.caretColor = TextPrimary;
        input.customCaretColor = true;
        input.selectionColor = new Color(0.94f, 0.56f, 0.22f, 0.35f);
        input.richText = false;
        if (font != null)
            input.fontAsset = font;

        return input;
    }

    public static (ScrollRect ScrollRect, RectTransform Content) CreateScrollView(
        Transform parent,
        string name,
        float spacing = 4f)
    {
        var scrollGo = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(ScrollRect));
        scrollGo.transform.SetParent(parent, false);

        var scrollBg = scrollGo.GetComponent<Image>();
        scrollBg.color = new Color(0.05f, 0.015f, 0.015f, 0.55f);
        scrollBg.raycastTarget = true;

        var viewportGo = new GameObject("Viewport", typeof(RectTransform), typeof(RectMask2D));
        viewportGo.transform.SetParent(scrollGo.transform, false);
        var viewportRect = viewportGo.GetComponent<RectTransform>();
        viewportRect.anchorMin = Vector2.zero;
        viewportRect.anchorMax = Vector2.one;
        viewportRect.offsetMin = new Vector2(3f, 3f);
        viewportRect.offsetMax = new Vector2(-3f, -3f);

        var contentGo = new GameObject("Content", typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
        contentGo.transform.SetParent(viewportGo.transform, false);
        var contentRect = contentGo.GetComponent<RectTransform>();
        contentRect.anchorMin = new Vector2(0f, 1f);
        contentRect.anchorMax = new Vector2(1f, 1f);
        contentRect.pivot = new Vector2(0.5f, 1f);
        contentRect.anchoredPosition = Vector2.zero;
        contentRect.sizeDelta = Vector2.zero;

        var layout = contentGo.GetComponent<VerticalLayoutGroup>();
        layout.spacing = spacing;
        layout.padding = new RectOffset(2, 2, 2, 2);
        layout.childControlWidth = true;
        layout.childControlHeight = true;
        layout.childForceExpandWidth = true;
        layout.childForceExpandHeight = false;

        var fitter = contentGo.GetComponent<ContentSizeFitter>();
        fitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
        fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        var scroll = scrollGo.GetComponent<ScrollRect>();
        scroll.viewport = viewportRect;
        scroll.content = contentRect;
        scroll.horizontal = false;
        scroll.vertical = true;
        scroll.movementType = ScrollRect.MovementType.Clamped;
        scroll.scrollSensitivity = 20f;

        return (scroll, contentRect);
    }

    public static void SetPreferredHeight(GameObject go, float height, float flexibleHeight = 0f)
    {
        var le = go.GetComponent<LayoutElement>() ?? go.AddComponent<LayoutElement>();
        le.preferredHeight = height;
        le.minHeight = height;
        le.flexibleHeight = flexibleHeight;
    }

    public static void SetPreferredWidth(GameObject go, float width, float flexibleWidth = 0f)
    {
        var le = go.GetComponent<LayoutElement>() ?? go.AddComponent<LayoutElement>();
        le.preferredWidth = width;
        le.minWidth = width;
        le.flexibleWidth = flexibleWidth;
    }
}
