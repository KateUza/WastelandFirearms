using System;
using UnityEngine;

namespace AIGame2.RWProto
{
    /// <summary>
    /// release shared Rain World settings-menu style white pixel IMGUI. Every texture is
    /// generated in code with FilterMode.Point; the panel frame is drawn from a 3x3 hard-pixel
    /// border texture, the fill is a high-contrast near-black translucent tile, text is pure
    /// white and a hovered / toggled button inverts to white with black text.
    /// </summary>
    internal static class PixelGui
    {
        internal static readonly Color PanelBackground = new Color(8f / 255f, 8f / 255f, 10f / 255f, 0.88f);
        internal static readonly Color ButtonBackground = new Color(8f / 255f, 8f / 255f, 10f / 255f, 0.92f);
        internal static readonly Color White = Color.white;

        private static Texture2D _white;
        private static Texture2D _border;
        private static GUIStyle _label;
        private static GUIStyle _hit;
        private static Font _defaultFont;

        internal static bool Ensure()
        {
            if (_white == null) _white = CreateSolidTexture(1, 1, Color.white);
            if (_border == null) _border = CreateBorderTexture();
            if (_white == null || _border == null) return false;
            if (_label == null)
            {
                _label = GUI.skin != null ? new GUIStyle(GUI.skin.label) : new GUIStyle();
                _label.wordWrap = false;
                _label.richText = false;
                _label.clipping = TextClipping.Clip;
                _label.padding = new RectOffset(0, 0, 0, 0);
                _label.margin = new RectOffset(0, 0, 0, 0);
            }
            if (_hit == null)
            {
                _hit = new GUIStyle();
                _hit.normal.background = null;
                _hit.hover.background = null;
                _hit.active.background = null;
                _hit.focused.background = null;
                _hit.onNormal.background = null;
                _hit.onHover.background = null;
                _hit.onActive.background = null;
                _hit.onFocused.background = null;
                _hit.normal.textColor = Color.clear;
                _hit.hover.textColor = Color.clear;
                _hit.active.textColor = Color.clear;
                _hit.focused.textColor = Color.clear;
                _hit.onNormal.textColor = Color.clear;
                _hit.onHover.textColor = Color.clear;
                _hit.onActive.textColor = Color.clear;
                _hit.onFocused.textColor = Color.clear;
                _hit.padding = new RectOffset(0, 0, 0, 0);
                _hit.margin = new RectOffset(0, 0, 0, 0);
                _hit.border = new RectOffset(0, 0, 0, 0);
                _hit.wordWrap = false;
                _hit.richText = false;
            }
            if (_defaultFont == null) _defaultFont = _label.font;
            return true;
        }

        /// <summary>Applies the shared CJK/English font once per OnGUI frame.</summary>
        internal static bool Prepare()
        {
            if (!Ensure()) return false;
            Font font = ModText.OnGuiFont;
            _label.font = font != null ? font : _defaultFont;
            return true;
        }

        internal static float FrameThickness(float scale)
        {
            return Mathf.Clamp(Mathf.Round(scale * 0.75f), 1f, 2f);
        }

        internal static void Panel(Rect rect, float scale)
        {
            Fill(rect, PanelBackground);
            Frame(rect, FrameThickness(scale), Color.white, 1f);
        }

        internal static void Fill(Rect rect, Color color)
        {
            if (_white == null || rect.width <= 0f || rect.height <= 0f) return;
            Color previous = GUI.color;
            GUI.color = color;
            GUI.DrawTexture(rect, _white, ScaleMode.StretchToFill, true);
            GUI.color = previous;
        }

        internal static void Frame(Rect rect, float thickness, Color color, float alpha)
        {
            if (_border == null || rect.width <= 0.5f || rect.height <= 0.5f || thickness <= 0f) return;
            float max = Mathf.Min(rect.width, rect.height) * 0.5f;
            if (thickness > max) thickness = max;
            if (thickness <= 0f) return;
            Color previous = GUI.color;
            Color tint = new Color(color.r, color.g, color.b, color.a * Mathf.Clamp01(alpha));
            GUI.color = tint;
            float u = 1f / 3f;
            // Top / bottom edge strips and left / right edge strips sliced from the 3x3 hard
            // pixel border texture (outer ring is pure white). FilterMode.Point keeps it crisp.
            GUI.DrawTextureWithTexCoords(new Rect(rect.x, rect.y, rect.width, thickness),
                _border, new Rect(0f, 2f * u, 1f, u));
            GUI.DrawTextureWithTexCoords(new Rect(rect.x, rect.yMax - thickness, rect.width, thickness),
                _border, new Rect(0f, 0f, 1f, u));
            GUI.DrawTextureWithTexCoords(new Rect(rect.x, rect.y + thickness, thickness, rect.height - thickness * 2f),
                _border, new Rect(0f, u, u, u));
            GUI.DrawTextureWithTexCoords(new Rect(rect.xMax - thickness, rect.y + thickness, thickness, rect.height - thickness * 2f),
                _border, new Rect(2f * u, u, u, u));
            GUI.color = previous;
        }

        internal static void Divider(Rect rect, float alpha)
        {
            Fill(rect, new Color(1f, 1f, 1f, Mathf.Clamp01(alpha)));
        }

        internal static void Label(Rect rect, string text, float fontSizeLogical, float scale,
            TextAnchor alignment, Color color, bool bold)
        {
            if (_label == null || string.IsNullOrEmpty(text)) return;
            _label.fontSize = Mathf.Max(8, Mathf.RoundToInt(fontSizeLogical * scale));
            _label.alignment = alignment;
            _label.fontStyle = bold ? FontStyle.Bold : FontStyle.Normal;
            _label.normal.textColor = color;
            _label.clipping = TextClipping.Clip;
            _label.wordWrap = false;
            GUI.Label(rect, text, _label);
        }

        /// <summary>
        /// White pixel button. Returns true on click. Hover (and toggled-on state) inverts to a
        /// white fill with black text; the frame brightens on hover.
        /// </summary>
        internal static bool Button(Rect rect, string text, float fontSizeLogical, float scale,
            bool enabled, bool highlighted)
        {
            if (_hit == null || _white == null) return false;
            bool hover = enabled && Event.current != null && rect.Contains(Event.current.mousePosition);
            bool invert = enabled && (highlighted || hover);
            if (invert) Fill(rect, Color.white);
            else if (enabled) Fill(rect, ButtonBackground);
            Frame(rect, FrameThickness(scale), Color.white,
                !enabled ? 0.3f : (invert ? 1f : 0.72f));
            bool clicked = false;
            if (enabled) clicked = GUI.Button(rect, GUIContent.none, _hit);
            Color textColor = !enabled
                ? new Color(1f, 1f, 1f, 0.35f)
                : (invert ? Color.black : Color.white);
            Label(rect, text, fontSizeLogical, scale, TextAnchor.MiddleCenter, textColor, true);
            return clicked;
        }

        internal static void Shutdown()
        {
            DestroyTexture(ref _white);
            DestroyTexture(ref _border);
            _label = null;
            _hit = null;
            _defaultFont = null;
        }

        private static void DestroyTexture(ref Texture2D texture)
        {
            if (texture == null) return;
            try
            {
                UnityEngine.Object.Destroy(texture);
            }
            catch
            {
            }
            texture = null;
        }

        private static Texture2D CreateSolidTexture(int width, int height, Color color)
        {
            try
            {
                Texture2D texture = new Texture2D(width, height, TextureFormat.RGBA32, false);
                texture.hideFlags = HideFlags.HideAndDontSave;
                texture.filterMode = FilterMode.Point;
                texture.wrapMode = TextureWrapMode.Clamp;
                Color[] pixels = new Color[width * height];
                for (int i = 0; i < pixels.Length; i++) pixels[i] = color;
                texture.SetPixels(pixels);
                texture.Apply();
                return texture;
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("pixel-gui-texture", ex);
                return null;
            }
        }

        /// <summary>3x3 white ring with a transparent center, sampled as crisp 1px border slices.</summary>
        private static Texture2D CreateBorderTexture()
        {
            try
            {
                Texture2D texture = new Texture2D(3, 3, TextureFormat.RGBA32, false);
                texture.hideFlags = HideFlags.HideAndDontSave;
                texture.filterMode = FilterMode.Point;
                texture.wrapMode = TextureWrapMode.Clamp;
                for (int y = 0; y < 3; y++)
                {
                    for (int x = 0; x < 3; x++)
                    {
                        bool edge = x == 0 || x == 2 || y == 0 || y == 2;
                        texture.SetPixel(x, y, edge ? Color.white : new Color(0f, 0f, 0f, 0f));
                    }
                }
                texture.Apply();
                return texture;
            }
            catch (Exception ex)
            {
                RWProtoPlugin.LogErrorOnce("pixel-gui-border", ex);
                return null;
            }
        }
    }
}
