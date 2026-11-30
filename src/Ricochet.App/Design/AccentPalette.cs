namespace Ricochet.App.Design;

/// <summary>
/// The accent, and the companion hue derived from it.
/// </summary>
/// <remarks>
/// <para>
/// A port of <c>src/utils/accent.js</c>, constant for constant. The owner
/// sets one colour in site settings; a single hue makes a flat surface,
/// because every gradient then runs from the accent to a darker version of
/// itself, which is a ramp rather than a light. Two hues give the backdrop
/// somewhere to travel.
/// </para>
/// <para>
/// The rotation is done in OKLCH, not HSL, for the reason the website gives:
/// HSL's hue wheel is not perceptually even, so the same numeric rotation
/// moves a long way through the greens and barely at all through the blues,
/// and one store's companion would be a close neighbour while another's was
/// its opposite.
/// </para>
/// <para>
/// Nothing here mentions a brush or a Color. It is plain arithmetic over
/// bytes so it can be tested against the numbers accent.js produces without
/// a window, a dispatcher or a Windows runtime; Design/ThemeBrushes.cs is
/// where the result becomes something to paint with.
/// </para>
/// <para>
/// This is a port and not an approximation on purpose. The console is handed
/// the accent by <c>/api/staff/me</c> and could have been handed the
/// companion too, but then a console running against an older store would
/// quietly paint itself a different second colour than the website. Deriving
/// it the same way from the same input means the two agree whatever they are
/// talking to, and the test suite checks these numbers against the values
/// accent.js produces.
/// </para>
/// </remarks>
public static class AccentPalette
{
    /// <summary>How far the companion sits from the accent, in degrees.
    /// Positive turns toward the warmer side, so a blue store reads blue to
    /// violet and a green one green to teal.</summary>
    public const double CompanionShift = 42;

    /// <summary>An accent with almost no chroma is a grey, and rotating the
    /// hue of a grey gives another grey. The companion is given at least this
    /// much so the pair is still two colours.</summary>
    public const double MinCompanionChroma = 0.09;

    /// <summary>What the stylesheet falls back to, and what the console
    /// paints with before it has spoken to a store.</summary>
    public const string DefaultAccent = "#1f6feb";

    public readonly record struct Oklch(double Lightness, double Chroma, double Hue);

    private static double Clamp(double value, double low, double high) =>
        value < low ? low : value > high ? high : value;

    private static double ToLinear(byte channel)
    {
        var c = channel / 255.0;
        return c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
    }

    private static byte ToChannel(double linear)
    {
        var c = linear <= 0.0031308
            ? linear * 12.92
            : 1.055 * Math.Pow(linear, 1 / 2.4) - 0.055;
        return (byte)Math.Round(Clamp(c, 0, 1) * 255);
    }

    /// <summary>sRGB to OKLCH, with Bjorn Ottosson's published Oklab
    /// constants.</summary>
    public static Oklch ToOklch(byte red, byte green, byte blue)
    {
        var r = ToLinear(red);
        var g = ToLinear(green);
        var b = ToLinear(blue);

        var l = Math.Cbrt(0.4122214708 * r + 0.5363325363 * g + 0.0514459929 * b);
        var m = Math.Cbrt(0.2119034982 * r + 0.6806995451 * g + 0.1073969566 * b);
        var s = Math.Cbrt(0.0883024619 * r + 0.2817188376 * g + 0.6299787005 * b);

        var lightness = 0.2104542553 * l + 0.7936177850 * m - 0.0040720468 * s;
        var aa = 1.9779984951 * l - 2.4285922050 * m + 0.4505937099 * s;
        var bb = 0.0259040371 * l + 0.7827717662 * m - 0.8086757660 * s;

        return new Oklch(
            lightness,
            Math.Sqrt(aa * aa + bb * bb),
            Math.Atan2(bb, aa) * 180 / Math.PI);
    }

    /// <summary>OKLCH back to sRGB, clamped into gamut a channel at a time,
    /// exactly as the stylesheet's generator does.</summary>
    public static (byte Red, byte Green, byte Blue) ToRgb(Oklch colour)
    {
        var radians = colour.Hue * Math.PI / 180;
        var a = colour.Chroma * Math.Cos(radians);
        var b = colour.Chroma * Math.Sin(radians);

        var l = Math.Pow(colour.Lightness + 0.3963377774 * a + 0.2158037573 * b, 3);
        var m = Math.Pow(colour.Lightness - 0.1055613458 * a - 0.0638541728 * b, 3);
        var s = Math.Pow(colour.Lightness - 0.0894841775 * a - 1.2914855480 * b, 3);

        return (
            ToChannel(4.0767416621 * l - 3.3077115913 * m + 0.2309699292 * s),
            ToChannel(-1.2684380046 * l + 2.6097574011 * m - 0.3413193965 * s),
            ToChannel(-0.0041960863 * l - 0.7034186147 * m + 1.7076147010 * s));
    }

    /// <summary>A six-digit hex, or null for anything else. A caller falls
    /// back to the default rather than painting from a bad value.</summary>
    public static (byte Red, byte Green, byte Blue)? ParseHex(string? value)
    {
        var hex = (value ?? string.Empty).Trim();
        if (hex.Length != 7 || hex[0] != '#') return null;

        for (var i = 1; i < 7; i++)
        {
            if (!Uri.IsHexDigit(hex[i])) return null;
        }

        return (
            Convert.ToByte(hex.Substring(1, 2), 16),
            Convert.ToByte(hex.Substring(3, 2), 16),
            Convert.ToByte(hex.Substring(5, 2), 16));
    }

    public static string ToHex(byte red, byte green, byte blue) =>
        $"#{red:x2}{green:x2}{blue:x2}";

    /// <summary>
    /// The pair, from one setting. An invalid or missing value yields the
    /// default accent rather than throwing, because this runs while a window
    /// is being painted.
    /// </summary>
    public static Palette Derive(string? accent)
    {
        var rgb = ParseHex(accent) ?? ParseHex(DefaultAccent)!.Value;
        var baseColour = ToOklch(rgb.Red, rgb.Green, rgb.Blue);

        var companion = ToRgb(new Oklch(
            // Lifted slightly, so the pair reads as one light falling across
            // two surfaces rather than two unrelated fills of equal weight.
            Clamp(baseColour.Lightness + 0.06, 0, 1),
            Math.Max(baseColour.Chroma, MinCompanionChroma),
            baseColour.Hue + CompanionShift));

        return new Palette(
            ToHex(rgb.Red, rgb.Green, rgb.Blue),
            rgb,
            ToHex(companion.Red, companion.Green, companion.Blue),
            companion);
    }

    public readonly record struct Palette(
        string AccentHex,
        (byte Red, byte Green, byte Blue) Accent,
        string CompanionHex,
        (byte Red, byte Green, byte Blue) Companion);
}
