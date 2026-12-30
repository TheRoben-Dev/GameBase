using App.Ui.Logic;
using Godot;

namespace App.Ui;

/// <summary>Type sizes and text colors in one place. Sizes are layout units; <see cref="Apply"/> multiplies them by the user's text scale.</summary>
public static class Styles
{
    public static readonly LabelSettings CardTitle = new();
    public static readonly LabelSettings Title = new();
    public static readonly LabelSettings Meta = new();
    public static readonly LabelSettings Small = new();
    public static readonly LabelSettings Wordmark = new();
    public static readonly LabelSettings Hint = new();
    public static readonly LabelSettings Glyph = new();
    public static readonly LabelSettings SplashTitle = new();
    public static readonly LabelSettings Body = new();

    public static float TextScale { get; private set; } = 1;

    public static void Apply(UiSettings settings)
    {
        TextScale = settings.TextScale;
        var regular = ThemeDB.FallbackFont;
        var bold = new FontVariation { BaseFont = regular, VariationEmbolden = 0.7f };
        var spaced = new FontVariation { BaseFont = regular, SpacingGlyph = 5, VariationEmbolden = 0.4f };
        Set(CardTitle, bold, 19, new(1, 1, 1, 0.95f), shadow: 6);
        Set(Title, bold, 46, new(1, 1, 1, 1), shadow: 12);
        Set(Meta, regular, 24, new(1, 1, 1, 0.72f), shadow: 8);
        Set(Small, regular, 22, new(1, 1, 1, 0.80f), shadow: 6);
        Set(Wordmark, spaced, 20, new(1, 1, 1, 0.55f), shadow: 0);
        Set(Hint, regular, 22, new(1, 1, 1, 0.80f), shadow: 6);
        Set(Glyph, bold, 17, new(0.04f, 0.05f, 0.08f, 1), shadow: 0);
        Set(SplashTitle, bold, 64, new(1, 1, 1, 1), shadow: 18);
        Set(Body, regular, 28, new(1, 1, 1, 0.88f), shadow: 10);
    }

    private static void Set(LabelSettings settings, Font font, int size, Color color, int shadow)
    {
        settings.Font = font;
        settings.FontSize = Mathf.RoundToInt(size * TextScale);
        settings.FontColor = color;
        settings.ShadowSize = shadow;
        settings.ShadowColor = new(0, 0, 0, shadow > 0 ? 0.55f : 0);
        settings.ShadowOffset = new(0, shadow > 0 ? 2 : 0);
    }

    public static Vector3 Vec(Rgb color) => new(color.R, color.G, color.B);
}
