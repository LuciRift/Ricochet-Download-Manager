using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace Ricochet.App.Design;

/// <summary>
/// The colour a download's state is shown in. Running is the accent, done
/// and seeding are the ok green, failed is red, everything waiting recedes
/// into film. The words are always beside it, so colour is never the only
/// signal.
/// </summary>
public static class Tone
{
    private static Brush Find(string key) => (Brush)Application.Current.Resources[key];

    public static Brush Fill(string? tone) => Find(tone switch
    {
        "done" or "seeding" => "OkSoftBrush",
        "failed" => "BadSoftBrush",
        "idle" => "Film2Brush",
        _ => "AccentSoftBrush",
    });

    public static Brush Edge(string? tone) => Find(tone switch
    {
        "done" or "seeding" => "OkEdgeBrush",
        "failed" => "BadEdgeBrush",
        "idle" => "LineSoftBrush",
        _ => "AccentEdgeBrush",
    });

    public static Brush Ink(string? tone) => Find(tone switch
    {
        "done" or "seeding" => "OkBrush",
        "failed" => "BadBrush",
        "idle" => "Fg2Brush",
        _ => "AccentStrongBrush",
    });

    /// <summary>The progress bar's colour.</summary>
    public static Brush Bar(string? tone) => Find(tone switch
    {
        "done" or "seeding" => "OkBrush",
        "failed" => "BadBrush",
        "idle" => "Fg3Brush",
        _ => "AccentBrush",
    });
}
