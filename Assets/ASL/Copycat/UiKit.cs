using System;
using UnityEngine;
using UnityEngine.UI;

namespace Asl
{
    /// <summary>
    /// Builds uGUI elements in the Figma frame's coordinates: origin at the top left, y down, in design points
    /// on a 393 x 852 phone frame.
    /// </summary>
    public static class UiKit
    {
        public const float PhoneWidth = 393f;
        public const float PhoneHeight = 852f;
        const string ResourceRoot = "ASL/UI/";
        const int CornerPixels = 64;

        public static readonly Color Cream = Hex(0xFFF7E1);
        public static readonly Color TitleBrown = Hex(0x453300);
        public static readonly Color DotBlue = Hex(0x0096D6);
        public static readonly Color DotGrey = Hex(0xD6D0C1);
        public static readonly Color PanelDark = Hex(0x29333A);
        public static readonly Color SkeletonGreen = Hex(0x07C563);
        public static readonly Color SkeletonRed = Hex(0xE54D35);
        public static readonly Color CardGreen = Hex(0x0B9A2C);
        public static readonly Color CardRed = Hex(0xE54D35);
        public static readonly Color CardRedFill = new Color32(252, 237, 235, 255); // white under 10% #E54D35
        public static readonly Color SpeedText = Hex(0x124A7C);

        static Sprite s_Rounded;
        static Font s_Medium;
        static Font s_Bold;

        public static Color Hex(int rgb) => new Color32((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, 255);

        public static RectTransform Node(Transform parent, string name, float x, float y, float width, float height)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.layer = parent.gameObject.layer;
            var rect = (RectTransform)go.transform;
            rect.SetParent(parent, false);
            rect.anchorMin = rect.anchorMax = new Vector2(0f, 1f);
            rect.pivot = new Vector2(0f, 1f);
            Place(rect, x, y, width, height);
            return rect;
        }

        public static void Place(RectTransform rect, float x, float y, float width, float height)
        {
            rect.anchoredPosition = new Vector2(x, -y);
            rect.sizeDelta = new Vector2(width, height);
        }

        public static void Move(RectTransform rect, float x, float y) => rect.anchoredPosition = new Vector2(x, -y);

        public static RawImage Picture(Transform parent, string name, string texture, float x, float y, float width, float height)
        {
            var image = Node(parent, name, x, y, width, height).gameObject.AddComponent<RawImage>();
            image.texture = LoadTexture(texture);
            image.raycastTarget = false;
            return image;
        }

        /// <summary>A solid box, with rounded corners when radius is above zero.</summary>
        public static Image Box(Transform parent, string name, Color color, float x, float y, float width, float height, float radius)
        {
            var image = Node(parent, name, x, y, width, height).gameObject.AddComponent<Image>();
            image.color = color;
            image.raycastTarget = false;
            if (radius > 0f)
            {
                image.sprite = RoundedSprite();
                image.type = Image.Type.Sliced;
                image.pixelsPerUnitMultiplier = CornerPixels / radius;
            }

            return image;
        }

        public static Text Label(Transform parent, string name, string text, bool bold, int size, Color color,
            float x, float y, float width, float height, TextAnchor anchor)
        {
            var label = Node(parent, name, x, y, width, height).gameObject.AddComponent<Text>();
            label.font = bold ? BoldFont : MediumFont;
            label.fontSize = size;
            label.color = color;
            label.alignment = anchor;
            label.horizontalOverflow = HorizontalWrapMode.Wrap;
            label.verticalOverflow = VerticalWrapMode.Overflow;
            label.raycastTarget = false;
            label.text = text;
            return label;
        }

        public static Button MakeButton(Graphic target, Action onClick)
        {
            target.raycastTarget = true;
            var button = target.gameObject.AddComponent<Button>();
            button.targetGraphic = target;
            var colors = button.colors;
            colors.highlightedColor = Color.white;
            colors.selectedColor = Color.white;
            colors.pressedColor = new Color(0.85f, 0.85f, 0.85f);
            button.colors = colors;
            button.navigation = new Navigation { mode = Navigation.Mode.None };
            button.onClick.AddListener(() => onClick());
            return button;
        }

        public static Texture2D LoadTexture(string name)
        {
            var texture = Resources.Load<Texture2D>(ResourceRoot + name);
            if (texture == null)
                Debug.LogError($"Missing UI image: Resources/{ResourceRoot}{name}");
            return texture;
        }

        public static T Load<T>(string name) where T : UnityEngine.Object
        {
            var asset = Resources.Load<T>(ResourceRoot + name);
            if (asset == null)
                Debug.LogError($"Missing UI asset: Resources/{ResourceRoot}{name}");
            return asset;
        }

        static Font MediumFont => s_Medium != null ? s_Medium : s_Medium = Load<Font>("Fonts/Poppins-Medium");
        static Font BoldFont => s_Bold != null ? s_Bold : s_Bold = Load<Font>("Fonts/Poppins-Bold");

        // A white rounded square for 9-slicing. Image.pixelsPerUnitMultiplier sets the drawn corner radius.
        static Sprite RoundedSprite()
        {
            if (s_Rounded != null)
                return s_Rounded;

            const int size = CornerPixels * 2 + 2;
            const float half = size * 0.5f;
            const float straight = half - CornerPixels;
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                name = "Rounded corner",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                hideFlags = HideFlags.DontSave,
            };

            var pixels = new Color32[size * size];
            for (var y = 0; y < size; y++)
            {
                for (var x = 0; x < size; x++)
                {
                    var dx = Mathf.Max(0f, Mathf.Abs(x + 0.5f - half) - straight);
                    var dy = Mathf.Max(0f, Mathf.Abs(y + 0.5f - half) - straight);
                    var alpha = Mathf.Clamp01(CornerPixels - Mathf.Sqrt(dx * dx + dy * dy) + 0.5f);
                    pixels[y * size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(alpha * 255f));
                }
            }

            texture.SetPixels32(pixels);
            texture.Apply(false, true);
            s_Rounded = Sprite.Create(texture, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f, 0,
                SpriteMeshType.FullRect, new Vector4(CornerPixels, CornerPixels, CornerPixels, CornerPixels));
            s_Rounded.hideFlags = HideFlags.DontSave;
            return s_Rounded;
        }
    }
}
