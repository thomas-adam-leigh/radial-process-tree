using System.Drawing;

namespace PsCircle;

/// <summary>Port of toplist_visualizer.c: the "CPU" and "MEM" top-N tables.</summary>
public sealed class ToplistVisualizer
{
    private readonly Config _cfg;
    private readonly Painter _p;
    private readonly double _pad;
    private readonly double _barw;
    private readonly bool _offsetHeaders;

    public ToplistVisualizer(Config cfg, Painter painter)
    {
        _cfg = cfg;
        _p = painter;
        _pad = cfg.Toplists.ColumnPadding;
        _barw = cfg.Toplists.Bar.Width;
        _offsetHeaders = cfg.Toplists.CpuList.ShowHeader || cfg.Toplists.MemList.ShowHeader;
    }

    public void Draw(ProcSnapshot snap)
    {
        var t = _cfg.Toplists;
        if (!t.CpuList.Show && !t.MemList.Show)
            return;

        _p.Save();
        _p.SetFont(t.FontFace, t.FontSize);

        int nrows = t.Rows + (_offsetHeaders ? 1 : 0);
        double rh = t.RowHeight;
        double h = rh * (nrows - 1);

        var off = AnchorOffset(t.Anchor);
        var cpuPos = new Pt(off.X + t.CpuList.Center.X, off.Y + t.CpuList.Center.Y + rh / 2 - h / 2);
        DrawToplist(t.CpuList, snap.CpuTop, cpuPos,
            t.CpuList.Label ?? snap.CpuLabel,
            t.CpuList.BarValue >= 0 ? t.CpuList.BarValue : snap.CpuUtilization);

        var memPos = new Pt(off.X + t.MemList.Center.X, off.Y + t.MemList.Center.Y + rh / 2 - h / 2);
        DrawToplist(t.MemList, snap.MemTop, memPos,
            t.MemList.Label ?? snap.MemLabel,
            t.MemList.BarValue >= 0 ? t.MemList.BarValue : snap.MemUtilization);

        _p.Restore();
    }

    /// <summary>Offset of the chosen anchor corner from the canvas centre.</summary>
    private Pt AnchorOffset(string anchor)
    {
        double hw = _p.Width / 2.0, hh = _p.Height / 2.0;
        return anchor.ToLowerInvariant().Replace("_", "-") switch
        {
            "top-left" => new Pt(-hw, -hh),
            "top-right" => new Pt(hw, -hh),
            "bottom-left" => new Pt(-hw, hh),
            "bottom-right" => new Pt(hw, hh),
            _ => new Pt(0, 0),
        };
    }

    private void DrawToplist(Config.ToplistConfig cfg, ProcNode[] list, Pt pos, string label, double barValue)
    {
        if (!cfg.Show) return;

        if (cfg.ShowHeader)
            DrawHeader(cfg, pos, label, barValue);

        if (_offsetHeaders)
            pos = pos with { Y = pos.Y + _cfg.Toplists.RowHeight };

        double pidWidth = list.Length == 0 ? 0 : list.Max(n => _p.TextSize(n.Pid.ToString()).X);

        foreach (var n in list)
        {
            DrawRow(cfg, n, pos, pidWidth);
            pos = pos with { Y = pos.Y + _cfg.Toplists.RowHeight };
        }
    }

    private void DrawHeader(Config.ToplistConfig cfg, Pt pos, string label, double barValue)
    {
        var p = new Pt(pos.X - _barw / 2 - _pad, pos.Y);
        var ndim = _p.TextSize(cfg.Name);

        p = p with { X = p.X - ndim.X };
        DrawText(cfg.Name, p);

        p = new Pt(p.X + ndim.X + _pad, p.Y - ndim.Y / 2);
        DrawBar(barValue, p);

        p = new Pt(p.X + _barw + _pad, p.Y + ndim.Y / 2);
        if (!string.IsNullOrEmpty(label))
            DrawText(label, p);
    }

    private string FormatValue(Config.ToplistConfig cfg, ProcNode node) =>
        cfg.ValueFormat
            .Replace("{cpu}", $"{node.Cpu:0.0}%")
            .Replace("{mem}", ProcessTree.Human(node.Mem))
            .Replace("{pid}", node.Pid.ToString())
            .Replace("{name}", node.Name);

    private void DrawRow(Config.ToplistConfig cfg, ProcNode node, Pt pos, double pidWidth)
    {
        string value = FormatValue(cfg, node);
        var vdim = _p.TextSize(value);

        pos = pos with { X = pos.X - (_barw / 2 + _pad + vdim.X) };
        DrawText(value, pos);

        pos = new Pt(pos.X + vdim.X + _pad, pos.Y - vdim.Y / 2);
        DrawDotRow(node, pos);

        pos = new Pt(pos.X + _barw + _pad, pos.Y + vdim.Y / 2);
        _p.DrawText(pos, 0, _cfg.Toplists.PidFontColor, node.Pid.ToString());

        pos = pos with { X = pos.X + pidWidth + _pad };
        DrawText(node.Name, pos);
    }

    private void DrawDotRow(ProcNode node, Pt pos)
    {
        double mem = node.MemFraction(_cfg);
        double cpu = node.CpuFraction(_cfg);

        _p.DrawLine(pos, new Pt(pos.X + _barw, pos.Y), _cfg.Link.Width,
            ColorUtil.Between(_cfg.Link.ColorMin, _cfg.Link.ColorMax, mem));

        _p.DrawCircle(new Pt(pos.X + _barw / 2, pos.Y), _cfg.Dot.Radius, _cfg.Dot.Border,
            ColorUtil.Between(_cfg.Dot.ColorMin, _cfg.Dot.ColorMax, cpu),
            ColorUtil.Between(_cfg.Dot.BorderColorMin, _cfg.Dot.BorderColorMax, mem));
    }

    private void DrawText(string text, Pt pos) => _p.DrawText(pos, 0, _cfg.Toplists.FontColor, text);

    private void DrawBar(double value, Pt pos)
    {
        value = Math.Clamp(value, 0, 1);
        var bar = _cfg.Toplists.Bar;
        _p.DrawLine(pos, new Pt(pos.X + bar.Width, pos.Y), bar.Height, bar.Background);
        if (value > 0)
            _p.DrawLine(pos, new Pt(pos.X + value * bar.Width, pos.Y), bar.Height, bar.Color);
    }
}
