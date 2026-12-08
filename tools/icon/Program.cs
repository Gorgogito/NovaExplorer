// Genera el icono de NovaExplorer (assets/NovaExplorer.ico y PNG de vista previa) dibujándolo con GDI+.
// Uso: dotnet run -- <carpeta de salida>
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

var outDir = args.Length > 0 ? args[0] : "out";
Directory.CreateDirectory(outDir);
int[] sizes = [16, 24, 32, 48, 64, 128, 256];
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
if (args.Length > 1)   // hoja de contacto (tamaños pequeños ampliados) para revisar el diseño
{
    using var sheet = new Bitmap(900, 220);
    using var gs = Graphics.FromImage(sheet);
    gs.Clear(Color.FromArgb(32, 32, 36));
    int x = 10;
    foreach (var s in new[] { 16, 24, 32, 48, 64, 128 })
    {
        using var b = Render(s);
        var z = s <= 48 ? 4 : 1;
        gs.InterpolationMode = z > 1 ? InterpolationMode.NearestNeighbor : InterpolationMode.HighQualityBicubic;
        gs.PixelOffsetMode = PixelOffsetMode.Half;
        gs.DrawImage(b, x, 10, s * z, s * z);
        x += s * z + 12;
    }
    sheet.Save(args[1], ImageFormat.Png);
}
Console.WriteLine("icono generado en " + Path.GetFullPath(outDir));

static Bitmap Render(int size)
{
    // Se dibuja a 4x y se reduce: bordes suaves en todos los tamaños.
    const int K = 4;
    var S = size * K;
    using var hi = new Bitmap(S, S, PixelFormat.Format32bppPArgb);
    using (var g = Graphics.FromImage(hi))
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.Clear(Color.Transparent);
        float f = S;
        var small = size <= 32;

        // Baldosa redondeada con degradado diagonal violeta → magenta → naranja
        var r = f * 0.225f; var m = f * 0.03f;
        using var tile = Rounded(new RectangleF(m, m, f - 2 * m, f - 2 * m), r);
        using (var br = new LinearGradientBrush(new PointF(0, 0), new PointF(f, f), Color.FromArgb(255, 36, 14, 120), Color.FromArgb(255, 255, 94, 58)))
        {
            br.InterpolationColors = new ColorBlend
            {
                Positions = [0f, 0.45f, 0.78f, 1f],
                Colors = [Color.FromArgb(255, 28, 12, 104), Color.FromArgb(255, 106, 38, 224), Color.FromArgb(255, 226, 52, 168), Color.FromArgb(255, 255, 122, 56)],
            };
            g.FillPath(br, tile);
        }
        // Brillo suave arriba-izquierda
        g.SetClip(tile);
        using (var gp = new GraphicsPath())
        {
            gp.AddEllipse(-f * 0.25f, -f * 0.35f, f * 1.1f, f * 0.95f);
            using var pg = new PathGradientBrush(gp)
            {
                CenterColor = Color.FromArgb(70, 255, 255, 255),
                SurroundColors = [Color.FromArgb(0, 255, 255, 255)],
            };
            g.FillPath(pg, gp);
        }
        g.ResetClip();

        var c = new PointF(f / 2, f / 2);

        // Anillo de brújula (se omite en tamaños pequeños, donde solo estorba)
        if (!small)
        {
            using var pen = new Pen(Color.FromArgb(150, 255, 255, 255), f * 0.022f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            var rr = f * 0.385f;
            for (var i = 0; i < 4; i++)
                g.DrawArc(pen, c.X - rr, c.Y - rr, 2 * rr, 2 * rr, i * 90 + 14, 62);
            using var tick = new Pen(Color.FromArgb(190, 255, 255, 255), f * 0.018f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            for (var i = 0; i < 4; i++)
            {
                var a = (i * 90 + 45) * Math.PI / 180;
                g.DrawLine(tick, c.X + (float)Math.Cos(a) * f * 0.345f, c.Y + (float)Math.Sin(a) * f * 0.345f,
                                 c.X + (float)Math.Cos(a) * f * 0.41f, c.Y + (float)Math.Sin(a) * f * 0.41f);
            }
        }

        // Resplandor de la estrella
        var longR = f * (small ? 0.43f : 0.355f);
        using (var glow = new GraphicsPath())
        {
            glow.AddEllipse(c.X - longR * 1.05f, c.Y - longR * 1.05f, longR * 2.1f, longR * 2.1f);
            using var pg = new PathGradientBrush(glow)
            {
                CenterColor = Color.FromArgb(small ? 150 : 175, 255, 236, 170),
                SurroundColors = [Color.FromArgb(0, 255, 160, 90)],
            };
            g.FillPath(pg, glow);
        }

        // Estrella principal de cuatro puntas (la «nova») y destellos diagonales
        using (var diag = Star(c, longR * 0.58f, longR * 0.15f, 45))
        using (var db = new SolidBrush(Color.FromArgb(small ? 0 : 235, 255, 255, 255)))
            g.FillPath(db, diag);
        using (var star = Star(c, longR, longR * (small ? 0.2f : 0.15f), 0))
        using (var sb = new PathGradientBrush(star)
        {
            CenterColor = Color.White,
            SurroundColors = [Color.FromArgb(255, 255, 233, 150)],
        })
            g.FillPath(sb, star);

        // Núcleo cian
        var core = f * (small ? 0.065f : 0.05f);
        using (var cb = new SolidBrush(Color.FromArgb(255, 40, 220, 255)))
            g.FillEllipse(cb, c.X - core, c.Y - core, 2 * core, 2 * core);
        using (var hl = new SolidBrush(Color.FromArgb(220, 255, 255, 255)))
            g.FillEllipse(hl, c.X - core * 0.45f, c.Y - core * 0.5f, core * 0.7f, core * 0.7f);
    }
    var res = new Bitmap(size, size, PixelFormat.Format32bppArgb);
    using var g2 = Graphics.FromImage(res);
    g2.InterpolationMode = InterpolationMode.HighQualityBicubic;
    g2.PixelOffsetMode = PixelOffsetMode.HighQuality;
    g2.CompositingQuality = CompositingQuality.HighQuality;
    g2.DrawImage(hi, 0, 0, size, size);
    return res;
}

static GraphicsPath Rounded(RectangleF rc, float r)
{
    var p = new GraphicsPath(); var d = r * 2;
    p.AddArc(rc.X, rc.Y, d, d, 180, 90); p.AddArc(rc.Right - d, rc.Y, d, d, 270, 90);
    p.AddArc(rc.Right - d, rc.Bottom - d, d, d, 0, 90); p.AddArc(rc.X, rc.Bottom - d, d, d, 90, 90);
    p.CloseFigure(); return p;
}

// Estrella de 4 puntas con lados cóncavos (curvas hacia el centro).
static GraphicsPath Star(PointF c, float outer, float inner, float rotDeg)
{
    var pts = new List<PointF>();
    for (var i = 0; i < 4; i++)
    {
        var a = (rotDeg + i * 90 - 90) * Math.PI / 180;
        var b = a + Math.PI / 4;
        pts.Add(new PointF(c.X + (float)Math.Cos(a) * outer, c.Y + (float)Math.Sin(a) * outer));
        pts.Add(new PointF(c.X + (float)Math.Cos(b) * inner, c.Y + (float)Math.Sin(b) * inner));
    }
    var p = new GraphicsPath();
    // Curvas de Bézier suaves: cada punta se une al valle siguiente pasando cerca del centro
    for (var i = 0; i < pts.Count; i++)
    {
        var p0 = pts[i]; var p3 = pts[(i + 1) % pts.Count];
        var p1 = new PointF(p0.X + (c.X - p0.X) * 0.34f, p0.Y + (c.Y - p0.Y) * 0.34f);
        var p2 = new PointF(p3.X + (c.X - p3.X) * 0.34f, p3.Y + (c.Y - p3.Y) * 0.34f);
        p.AddBezier(p0, p1, p2, p3);
    }
    p.CloseFigure(); return p;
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
