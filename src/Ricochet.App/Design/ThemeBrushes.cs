using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace Ricochet.App.Design;

/// <summary>
/// Paints the store's accent into the brushes every style reads.
/// </summary>
/// <remarks>
/// <para>
/// The brushes in Themes/Tokens.xaml and Themes/Surfaces.xaml are shared
/// instances, so writing a colour into them repaints everything that uses
/// them without any view being told. This is the one place that knows which
/// brush carries which part of the accent family.
/// </para>
/// <para>
/// The stylesheet derives accent-strong and accent-deep with
/// <c>color-mix(in oklab, ...)</c>. These are mixed in sRGB instead; over a
/// dark page the difference is a shade nobody can see, and it keeps this
/// file free of a second colour-space port.
/// </para>
/// </remarks>
public static class ThemeBrushes
{
    private static readonly Color White = Color.FromArgb(255, 255, 255, 255);
    private static readonly Color Ink = Color.FromArgb(255, 0x04, 0x05, 0x0A);

    public static void Apply(AccentPalette.Palette palette)
    {
        var resources = Application.Current.Resources;

        var accent = Opaque(palette.Accent);

        /*
         * One hue, the store's own.
         *
         * The derived companion turns the accent 42 degrees, which takes the
         * default blue into violet, and the owner wants the console in the
         * site's blue alone. So the second tone everywhere here is a lighter
         * tint of the accent itself, the way the stylesheet's own fallback
         * pairs #1f6feb with #619fff. The palette still carries the derived
         * companion; it is simply not painted.
         */
        var companion = Mix(accent, White, 0.62);

        // accent-strong: accent 80% into white. accent-deep: accent 72% into
        // the page. The companion as the primary button mixes it: 85% into
        // the accent, so the far end of the gradient stays in the family.
        var strong = Mix(accent, White, 0.80);
        var deep = Mix(accent, Ink, 0.72);
        var companionMix = Mix(companion, accent, 0.85);

        Solid(resources, "AccentBrush", accent, 1);
        Solid(resources, "Accent2Brush", companion, 1);
        Solid(resources, "AccentStrongBrush", strong, 1);
        Solid(resources, "AccentSoftBrush", accent, 0.14);
        Solid(resources, "AccentMutedBrush", accent, 0.3);
        Solid(resources, "AccentEdgeBrush", accent, 0.45);
        Solid(resources, "AccentHoverEdgeBrush", accent, 0.5);
        Solid(resources, "AccentRingBrush", accent, 0.22);

        Stops(resources, "PrimaryFillBrush",
            (strong, 0), (accent, 0.38), (companionMix, 0.78), (deep, 1));
        Stops(resources, "PrimaryFillHoverBrush",
            (accent, 0), (companionMix, 0.5), (deep, 1));
        // A reply bubble is a large area of the accent with text on it, so it
        // takes the quiet end of the button's light: a touch brighter at the
        // top left, settling into the deep tone, with no bright band.
        Stops(resources, "BubbleFillBrush",
            (Mix(accent, White, 0.9), 0), (accent, 0.55), (Mix(accent, deep, 0.6), 1));
        Stops(resources, "AccentGlowBrush",
            (Alpha(accent, 0x8C), 0), (Alpha(accent, 0x4D), 0.4), (Alpha(accent, 0x14), 0.75), (Alpha(accent, 0), 1));
        Stops(resources, "ChipOnBrush",
            (Alpha(accent, 0x57), 0), (Alpha(companion, 0x38), 1));
        Stops(resources, "BadgeFillBrush",
            (accent, 0), (companion, 1));

        // The washes keep their own alphas and take the new hue, so the
        // backdrop stays exactly as faint as it was.
        Rehue(resources, "AuroraAccentBrush", accent);
        Rehue(resources, "AuroraCompanionBrush", companion);
    }

    private static Color Opaque((byte Red, byte Green, byte Blue) rgb) =>
        Color.FromArgb(255, rgb.Red, rgb.Green, rgb.Blue);

    private static Color Alpha(Color colour, byte alpha) =>
        Color.FromArgb(alpha, colour.R, colour.G, colour.B);

    /// <summary>The first colour at <paramref name="weight"/>, the rest the
    /// second, as color-mix writes it.</summary>
    public static Color Mix(Color first, Color second, double weight)
    {
        byte Channel(byte a, byte b) => (byte)Math.Round(a * weight + b * (1 - weight));
        return Color.FromArgb(255, Channel(first.R, second.R), Channel(first.G, second.G), Channel(first.B, second.B));
    }

    private static void Solid(ResourceDictionary resources, string key, Color colour, double opacity)
    {
        if (resources[key] is not SolidColorBrush brush) return;
        brush.Color = colour;
        brush.Opacity = opacity;
    }

    private static void Stops(ResourceDictionary resources, string key, params (Color Colour, double Offset)[] stops)
    {
        if (resources[key] is not GradientBrush brush) return;

        // Rewritten in place where the count matches, which is always, so a
        // brush already on screen changes colour without being rebuilt.
        if (brush.GradientStops.Count == stops.Length)
        {
            for (var i = 0; i < stops.Length; i++)
            {
                brush.GradientStops[i].Color = stops[i].Colour;
                brush.GradientStops[i].Offset = stops[i].Offset;
            }
            return;
        }

        brush.GradientStops.Clear();
        foreach (var (colour, offset) in stops)
        {
            brush.GradientStops.Add(new GradientStop { Color = colour, Offset = offset });
        }
    }

    private static void Rehue(ResourceDictionary resources, string key, Color colour)
    {
        if (resources[key] is not GradientBrush wash) return;
        foreach (var stop in wash.GradientStops)
        {
            stop.Color = Color.FromArgb(stop.Color.A, colour.R, colour.G, colour.B);
        }
    }
}
