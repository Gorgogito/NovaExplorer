// Genera el icono de NovaExplorer (assets/NovaExplorer.ico y NovaExplorer-512.png) dibujándolo como vector en cada tamaño.
// Uso: dotnet run --project tools/icon -- assets [hoja-de-revisión.png]
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

var outDir = args.Length > 0 ? args[0] : "out";
Directory.CreateDirectory(outDir);
// Tamaños que pide Windows con escalas de 100 a 300 %: así nunca tiene que estirar ni reducir otro.
int[] sizes = [16, 20, 24, 28, 32, 36, 40, 48, 56, 60, 64, 72, 80, 96, 128, 256];
var frames = new List<(int Size, byte[] Png)>();
foreach (var s in sizes)
{
    using var bmp = Render(s);
    using var ms = new MemoryStream();
    bmp.Save(ms, ImageFormat.Png);
    frames.Add((s, ms.ToArray()));
}
using (var big = Render(512)) big.Save(Path.Combine(outDir, "NovaExplorer-512.png"), ImageFormat.Png);
WriteIco(Path.Combine(outDir, "NovaExplorer.ico"), frames);
if (args.Length > 1) ContactSheet(args[1]);
Console.WriteLine("icono generado en " + Path.GetFullPath(outDir));

static Bitmap Render(int size)
{
    // Se dibuja a 8x y se reduce: bordes suaves en todos los tamaños.
    const int K = 8;
    using var hi = new Bitmap(size * K, size * K, PixelFormat.Format32bppPArgb);
    using (var g = Graphics.FromImage(hi))
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        // Coordenadas del diseño original (icono.png): el dibujo ocupa 98..829 x 78..849.
        var scale = size * K / 785f;
        g.TranslateTransform(size * K / 2f, size * K / 2f);
        g.ScaleTransform(scale, scale);
        g.TranslateTransform(-464, -464);

        // En tamaños pequeños la estrella es más ancha y la órbita más gruesa, para que no se deshagan.
        var small = size <= 24 ? 1f : size <= 48 ? 0.5f : 0f;
        var v = 107 + 28 * small;
        PointF top = new(464, 78), right = new(821, 464), bottom = new(464, 849), left = new(107, 464);
        PointF tr = new(464 + v, 464 - v), br = new(464 + v, 464 + v), bl = new(464 - v, 464 + v), tl = new(464 - v, 464 - v);
        var all = new RectangleF(90, 70, 750, 790);
        using (var light = new LinearGradientBrush(all, Color.FromArgb(255, 140, 26), Color.FromArgb(255, 84, 20), 90f))
            g.FillPolygon(light, [top, new(466, 78), new(466, 849), bottom, bl, left, tl]);
        using (var dark = new LinearGradientBrush(all, Color.FromArgb(255, 74, 28), Color.FromArgb(214, 24, 36), 90f))
            g.FillPolygon(dark, [top, tr, right, br, bottom]);

        // Órbita, separada de la estrella por un hueco transparente.
        using var orbit = Orbit();
        var extra = 26 * small;
        g.CompositingMode = CompositingMode.SourceCopy;
        using (var gap = new Pen(Color.Transparent, 2 * (16 + 4 * small) + extra)) g.DrawPath(gap, orbit);
        g.CompositingMode = CompositingMode.SourceOver;
        using var amber = new LinearGradientBrush(all, Color.FromArgb(255, 190, 40), Color.FromArgb(255, 150, 10), 45f);
        g.FillPath(amber, orbit);
        if (extra > 0) { using var pen = new Pen(amber, extra); g.DrawPath(pen, orbit); }
    }
    var res = new Bitmap(size, size, PixelFormat.Format32bppArgb);
    using var g2 = Graphics.FromImage(res);
    g2.InterpolationMode = InterpolationMode.HighQualityBicubic;
    g2.PixelOffsetMode = PixelOffsetMode.HighQuality;
    g2.CompositingQuality = CompositingQuality.HighQuality;
    g2.DrawImage(hi, 0, 0, size, size);
    return res;
}

static GraphicsPath Orbit()
{
    var p = new GraphicsPath();
    p.AddBeziers(Points(340,302, 280,283, 225,270, 180,270, 130,270, 98,290, 98,322, 98,352, 125,395, 166,437, 205,477, 250,512, 305,547,
        355,580, 410,612, 464,638, 488,650, 510,660, 534,669, 615,702, 690,720, 747,720, 800,720, 829,702, 829,668, 829,630, 795,585, 740,532));
    p.AddBeziers(Points(724,538, 757,572, 777,602, 777,630, 777,658, 750,672, 707,672, 660,672, 605,658, 547,635, 520,625, 492,613, 464,600,
        365,553, 272,485, 209,419, 182,389, 167,362, 167,341, 167,312, 192,297, 235,297, 265,297, 300,303, 336,314));
    p.CloseFigure();
    return p;
}

static PointF[] Points(params float[] xy) => xy.Chunk(2).Select(c => new PointF(c[0], c[1])).ToArray();

// Hoja de revisión: tamaños reales y ampliados sobre fondo oscuro y claro.
static void ContactSheet(string path)
{
    using var sheet = new Bitmap(1240, 640);
    using var g = Graphics.FromImage(sheet);
    for (var row = 0; row < 2; row++)
    {
        using var bg = new SolidBrush(row == 0 ? Color.FromArgb(32, 32, 32) : Color.FromArgb(243, 243, 243));
        g.FillRectangle(bg, 0, row * 320, 1240, 320);
        g.InterpolationMode = InterpolationMode.NearestNeighbor;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        var x = 10; var x1 = 10;
        foreach (var s in new[] { 16, 24, 32, 48 })
        {
            using var b = Render(s);
            g.DrawImage(b, x, row * 320 + 10, s * 5, s * 5); x += s * 5 + 15;
            g.DrawImage(b, x1, row * 320 + 262, s, s); x1 += s + 20;
        }
        using var big = Render(256);
        g.DrawImage(big, 960, row * 320 + 30, 256, 256);
    }
    sheet.Save(path, ImageFormat.Png);
}

static void WriteIco(string path, List<(int Size, byte[] Png)> frames)
{
    using var fs = File.Create(path);
    using var w = new BinaryWriter(fs);
    w.Write((short)0); w.Write((short)1); w.Write((short)frames.Count);
    var offset = 6 + 16 * frames.Count;
    foreach (var (size, png) in frames)
    {
        w.Write((byte)(size >= 256 ? 0 : size)); w.Write((byte)(size >= 256 ? 0 : size));
        w.Write((byte)0); w.Write((byte)0); w.Write((short)1); w.Write((short)32);
        w.Write(png.Length); w.Write(offset);
        offset += png.Length;
    }
    foreach (var (_, png) in frames) w.Write(png);
}
