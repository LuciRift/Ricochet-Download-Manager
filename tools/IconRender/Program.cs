using SkiaSharp;
using Svg.Skia;

// Renders the logo at every size the app, the installer and the README use.
// Below 48 px the simplified drawing is used, because the full one's trail,
// spark and tray turn to noise at that scale.

var root = args.Length > 0 ? args[0] : Directory.GetCurrentDirectory();
var branding = Path.Combine(root, "branding");
var assets = Path.Combine(root, "src", "Ricochet.App", "Assets");
Directory.CreateDirectory(assets);

byte[] Render(string svgFile, int size)
{
    using var svg = new SKSvg();
    var picture = svg.Load(Path.Combine(branding, svgFile)) ?? throw new InvalidOperationException("Could not load " + svgFile);
    var info = new SKImageInfo(size, size, SKColorType.Rgba8888, SKAlphaType.Premul);
    using var surface = SKSurface.Create(info);
    var canvas = surface.Canvas;
    canvas.Clear(SKColors.Transparent);
    var bounds = picture.CullRect;
    canvas.Scale(size / bounds.Width, size / bounds.Height);
    canvas.DrawPicture(picture);
    canvas.Flush();
    using var image = surface.Snapshot();
    using var data = image.Encode(SKEncodedImageFormat.Png, 100);
    return data.ToArray();
}

string For(int size) => size < 48 ? "ricochet-small.svg" : "ricochet.svg";

int[] pngSizes = [16, 24, 32, 48, 64, 128, 256, 512, 1024];
foreach (var size in pngSizes)
{
    File.WriteAllBytes(Path.Combine(assets, $"ricochet-{size}.png"), Render(For(size), size));
}
File.Copy(Path.Combine(assets, "ricochet-1024.png"), Path.Combine(branding, "ricochet-1024.png"), overwrite: true);

WriteIco(Path.Combine(assets, "ricochet.ico"), [16, 20, 24, 32, 40, 48, 64, 128, 256], For);
WriteIco(Path.Combine(assets, "tray.ico"), [16, 20, 24, 32, 48], _ => "ricochet-tray.svg");
Console.WriteLine("Rendered icons into " + assets);

// An ICO whose images are PNGs, which every Windows since Vista reads.
void WriteIco(string path, int[] sizes, Func<int, string> svgFor)
{
    var images = sizes.Select(s => (Size: s, Png: Render(svgFor(s), s))).ToList();
    using var stream = File.Create(path);
    using var writer = new BinaryWriter(stream);
    writer.Write((short)0);
    writer.Write((short)1);
    writer.Write((short)images.Count);
    var offset = 6 + 16 * images.Count;
    foreach (var (size, png) in images)
    {
        writer.Write((byte)(size >= 256 ? 0 : size));
        writer.Write((byte)(size >= 256 ? 0 : size));
        writer.Write((byte)0);
        writer.Write((byte)0);
        writer.Write((short)1);
        writer.Write((short)32);
        writer.Write(png.Length);
        writer.Write(offset);
        offset += png.Length;
    }
    foreach (var (_, png) in images) writer.Write(png);
}
