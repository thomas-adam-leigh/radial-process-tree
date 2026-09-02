using System.Drawing;

namespace PsCircle;

/// <summary>Port of tree_visualizer.c: places nodes on concentric circles and draws dots, links and labels.</summary>
public sealed class TreeVisualizer
{
    private readonly Config _cfg;
    private readonly Painter _p;
    private double _rotation;
    private double _sector;
    private double _labelOffset;
    private double _linkOffset;

    public TreeVisualizer(Config cfg, Painter painter)
    {
        _cfg = cfg;
        _p = painter;
    }

    public void Draw(ProcSnapshot snap)
    {
        var root = snap.Root;
        root.ReorderByLeaves();
        root.Arrange();

        _sector = _cfg.Tree.Sector > 0 ? _cfg.Tree.Sector : 2 * Math.PI;
        CalcRotation(root);
        _labelOffset = 2 * _cfg.Dot.Radius + _cfg.Dot.Border / 2;
        _linkOffset = _cfg.Dot.Radius + _cfg.Dot.Border / 2;

        _p.Save();
        _p.SetFont(_cfg.Tree.FontFace, _cfg.Tree.FontSize);
        _p.Translate(_cfg.Tree.Center);

        if (_cfg.Tree.ShowRoot)
            DrawTreeRoot(root);
        else
            DrawTreeRec(root, 0);

        DrawLabelsRec(root, 0);
        _p.Restore();
    }

    private void CalcRotation(ProcNode root)
    {
        if (_cfg.Tree.Rotate)
        {
            _rotation = -_cfg.Tree.Rotation;
            return;
        }

        if (!string.IsNullOrEmpty(_cfg.Tree.AnchorProcName))
        {
            var found = ProcessTree.FindByName(root, _cfg.Tree.AnchorProcName);
            if (found != null)
            {
                _rotation = -_sector * found.X + _cfg.Tree.AnchorProcAngle;
                return;
            }
        }

        var w = root.WidestChild();
        if (w != null && w != root)
            _rotation = -_sector * w.X;
    }

    private double RadiusIncAtDepth(int depth)
    {
        var inc = _cfg.Tree.RadiusIncrement;
        if (inc.Count == 0) return 210;
        return depth < inc.Count ? inc[depth] : inc[^1];
    }

    private void DrawTreeRec(ProcNode parent, int depth)
    {
        double radiusInc = 0;
        double radius = 0;
        for (int d = 0; d <= depth; d++)
        {
            radiusInc = RadiusIncAtDepth(d);
            radius += radiusInc;
        }

        foreach (var n in parent.Children)
        {
            var child = (ProcNode)n;
            double angle = _sector * n.X + _rotation;
            child.Position = PPoint.FromRadial(angle, radius);

            DrawTreeRec(child, depth + 1);

            if (depth < _cfg.Tree.HideLevels)
                continue;

            DrawDot(child);

            if (depth > 0 && depth > _cfg.Tree.HideLevels)
                DrawLink(parent, child, radiusInc);
        }
    }

    private void DrawLabelsRec(ProcNode parent, int depth)
    {
        if (_cfg.Tree.ShowRoot && depth == 0)
        {
            double a = SetRootAngle(parent);
            DrawLabel(parent, a);
        }

        foreach (var n in parent.Children)
        {
            var child = (ProcNode)n;
            double angle = _sector * n.X + _rotation;
            DrawLabelsRec(child, depth + 1);
            if (depth >= _cfg.Tree.HideLevels)
                DrawLabel(child, angle);
        }
    }

    private double SetRootAngle(ProcNode root)
    {
        double angle = _cfg.Tree.RootLabelAngle;
        if (Math.Abs(angle - 2 * Math.PI) < PPoint.Eps && root.First != null)
        {
            double x = (root.First.X + root.Last!.X) / 2;
            angle = _sector * x + _rotation;
        }
        root.Position = PPoint.FromRadial(angle, 0);
        return angle;
    }

    private void DrawTreeRoot(ProcNode root)
    {
        DrawDot(root);

        int sd = 0;
        if (_sector < _cfg.Tree.RootLinkSector)
            SetRootAngle(root);
        else
            sd = (int)(_sector / _cfg.Tree.RootLinkSector);

        double radius = RadiusIncAtDepth(1);

        foreach (var n in root.Children)
        {
            var child = (ProcNode)n;
            double angle = _sector * n.X + _rotation;
            child.Position = PPoint.FromRadial(angle, radius);

            if (sd > 0)
            {
                double si = (int)(n.X * sd);
                double ra = _sector * (si + 0.5) / sd + _rotation;
                root.Position = PPoint.FromRadial(ra, 0);
            }

            DrawTreeRec(child, 1);
            DrawDot(child);
            DrawLink(root, child, radius);
        }
    }

    private void DrawDot(ProcNode node)
    {
        double mem = node.MemFraction(_cfg);
        double cpu = node.CpuFraction(_cfg);
        var bg = ColorUtil.Between(_cfg.Dot.ColorMin, _cfg.Dot.ColorMax, cpu);
        var fg = ColorUtil.Between(_cfg.Dot.BorderColorMin, _cfg.Dot.BorderColorMax, mem);
        _p.DrawCircle(node.Position.ToPt(), _cfg.Dot.Radius, _cfg.Dot.Border, bg, fg);
    }

    private void DrawLink(ProcNode parent, ProcNode child, double length)
    {
        var a = parent.Position; a.R += _linkOffset;
        var b = child.Position;  b.R -= _linkOffset;

        double mem = child.MemFraction(_cfg);
        var col = ColorUtil.Between(_cfg.Link.ColorMin, _cfg.Link.ColorMax, mem);

        if (PPoint.Codirectional(a, b))
        {
            _p.DrawLine(a.ToPt(), b.ToPt(), _cfg.Link.Width, col);
            return;
        }

        double conv = _cfg.Link.Convexity * length;
        var ac = parent.Position; ac.R += conv;
        var bc = child.Position;  bc.R -= conv;

        _p.DrawCurve(a.ToPt(), ac.ToPt(), bc.ToPt(), b.ToPt(), _cfg.Link.Width, col);
    }

    private void DrawLabel(ProcNode child, double angle)
    {
        var dim = _p.TextSize(child.Name);
        var p = child.Position;

        if (p.Nx < 0)
        {
            angle += Math.PI;
            p.R += dim.X;
        }

        PPoint np;
        if (dim.Y < 0)
        {
            np = PPoint.Normal(p, p.Nx < 0);
            np.R = -dim.Y / 2;
        }
        else
        {
            np = PPoint.Normal(p, p.Nx > 0);
            np.R = dim.Y / 2;
        }

        p.R += _labelOffset;
        p = PPoint.Add(p, np);

        _p.DrawText(p.ToPt(), angle, _cfg.Tree.FontColor, child.Name);
    }
}
