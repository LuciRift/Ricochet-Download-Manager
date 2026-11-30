namespace Ricochet.App.Design;

/// <summary>
/// What a rail entry is called for a screen reader. The name has to be on
/// the RadioButton itself and has to include the count, because the count is
/// the reason somebody would go there.
/// </summary>
public static class Rail
{
    public static string Name(string text, int count) =>
        count > 0 ? $"{text}, {count} running" : text;
}
