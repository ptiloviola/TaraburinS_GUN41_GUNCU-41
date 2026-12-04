using UnityEngine;

namespace WolfPack.Commands
{
    public readonly struct ContextCommandPreview
    {
        public bool IsVisible { get; }
        public string Label { get; }
        public Color AccentColor { get; }
        public Vector2 ScreenPosition { get; }

        public ContextCommandPreview(bool isVisible, string label, Color accentColor, Vector2 screenPosition)
        {
            IsVisible = isVisible;
            Label = label;
            AccentColor = accentColor;
            ScreenPosition = screenPosition;
        }

        public static ContextCommandPreview Hidden => new ContextCommandPreview(false, string.Empty, Color.white, Vector2.zero);
    }
}
