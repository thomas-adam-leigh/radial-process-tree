using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;

namespace PsCircle;

/// <summary>GDI+ drawing surface (replaces painter.c, which used cairo).</summary>
public sealed class Painter : IDisposable
{
    private readonly Bitmap _bmp;
    private readonly Graphics _g;
    private readonly Stack<GraphicsState> _states = new();
    private Font _font;
    private float _ascent;
    private static readonly StringFormat Typographic = MakeFormat();

    public int Width { get; }
    public int Height { get; }

    private static StringFormat MakeFormat()
    {
        var f = (StringFormat)StringFormat.GenericTypographic.Clone();
        f.FormatFlags |= StringFormatFlags.MeasureTrailingSpaces | StringFormatFlags.NoWrap;
        return f;
    }

    public Painter(int width, int height, Config cfg)
    {
        Width = width;
        Height = height;
        _bmp = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        _g = Graphics.FromImage(_bmp);
        _g.SmoothingMode = SmoothingMode.AntiAlias;
        _g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        _g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        _g.CompositingQuality = CompositingQuality.HighQuality;
        _g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;

        _g.Clear(cfg.Background);
        if (!string.IsNullOrEmpty(cfg.BackgroundImage))
            FillBackgroundImage(cfg);

        _font = new Font(cfg.Tree.FontFace, (float)Math.Max(1, cfg.Tree.FontSize), GraphicsUnit.Pixel);
        _ascent = Ascent(_font);

        // origin at canvas centre, like painter_center()
        _g.TranslateTransform(width / 2f, height / 2f);
    }

    private void FillBackgroundImage(Config cfg)
    {
        using var img = Image.FromFile(cfg.BackgroundImage!);
        if (string.Equals(cfg.BackgroundImageMode, "tile", StringComparison.OrdinalIgnoreCase))
        {
            using var tb = new TextureBrush(img, WrapMode.Tile);
            tb.ScaleTransform((float)cfg.BackgroundImageScale, (float)cfg.BackgroundImageScale);
            _g.FillRectangle(tb, 0, 0, Width, Height);
        }
        else
        {
            // "fill": scale to cover the canvas, centred
            double s = Math.Max((double)Width / img.Width, (double)Height / img.Height) * cfg.BackgroundImageScale;
            float w = (float)(img.Width * s), h = (float)(img.Height * s);
            _g.DrawImage(img, (Width - w) / 2f, (Height - h) / 2f, w, h);
        }
    }

    private static float Ascent(Font f)
    {
        var fam = f.FontFamily;
        return f.Size * fam.GetCellAscent(f.Style) / fam.GetEmHeight(f.Style);
    }

    public void Save() => _states.Push(_g.Save());
    public void Restore() => _g.Restore(_states.Pop());

    public void Translate(Pt p) => _g.TranslateTransform((float)p.X, (float)p.Y);

    public void SetFont(string face, double sizePx)
    {
        _font.Dispose();
        _font = new Font(face, (float)Math.Max(1, sizePx), GraphicsUnit.Pixel);
        _ascent = Ascent(_font);
    }

    /// <summary>Width and (ascent) height of the string, matching painter_text_size semantics.</summary>
    public Pt TextSize(string s)
    {
        var sz = _g.MeasureString(s, _font, PointF.Empty, Typographic);
        return new Pt(sz.Width, _ascent);
    }

    public void DrawCircle(Pt center, double radius, double border, Color background, Color foreground)
    {
        float r = (float)radius;
        var rect = new RectangleF((float)(center.X - r), (float)(center.Y - r), 2 * r, 2 * r);
        using (var b = new SolidBrush(background))
            _g.FillEllipse(b, rect);
        if (border > 0)
        {
            using var p = new Pen(foreground, (float)border);
            _g.DrawEllipse(p, rect);
        }
    }

    public void DrawLine(Pt a, Pt b, double width, Color color)
    {
        using var p = new Pen(color, (float)Math.Max(0.1, width));
        _g.DrawLine(p, (float)a.X, (float)a.Y, (float)b.X, (float)b.Y);
    }

    public void DrawCurve(Pt a, Pt ac, Pt bc, Pt b, double width, Color color)
    {
        using var p = new Pen(color, (float)Math.Max(0.1, width));
        _g.DrawBezier(p,
            (float)a.X, (float)a.Y,
            (float)ac.X, (float)ac.Y,
            (float)bc.X, (float)bc.Y,
            (float)b.X, (float)b.Y);
    }

    /// <summary>Draw text with its baseline starting at <paramref name="refpoint"/>, rotated by <paramref name="angle"/> radians.</summary>
    public void DrawText(Pt refpoint, double angle, Color color, string s)
    {
        var st = _g.Save();
        _g.TranslateTransform((float)refpoint.X, (float)refpoint.Y);
        _g.RotateTransform((float)(angle * 180.0 / Math.PI));
        using (var b = new SolidBrush(color))
            _g.DrawString(s, _font, b, 0, -_ascent, Typographic);
        _g.Restore(st);
    }

    public void SavePng(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        _bmp.Save(path, ImageFormat.Png);
    }

    public void Dispose()
    {
        _font.Dispose();
        _g.Dispose();
        _bmp.Dispose();
    }
}
