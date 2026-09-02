namespace PsCircle;

/// <summary>
/// Tree node with the Buchheim/Walker "improved tidy tree" layout state.
/// Direct port of pscircle's node.c (which follows Bill Mill's pymag-trees write-up).
/// After <see cref="Arrange"/>, every node has <see cref="X"/> in [0, 1) which the
/// visualiser maps onto an angle.
/// </summary>
public class Node
{
    public Node? Parent;
    public Node? First;
    public Node? Last;
    public Node? Prev;
    public Node? Next;

    public double X;

    internal Node? Link;      // "thread" pointer
    internal Node? Ancestor;
    internal double Mod;
    internal double Shift;
    internal double Change;
    internal int Id;

    public IEnumerable<Node> Children
    {
        get
        {
            for (var n = First; n != null; n = n.Next)
                yield return n;
        }
    }

    public IEnumerable<Node> ChildrenReversed
    {
        get
        {
            for (var n = Last; n != null; n = n.Prev)
                yield return n;
        }
    }

    public bool IsLeaf => First == null;

    public int ChildCount
    {
        get
        {
            if (First == null) return 0;
            if (Last == First) return 1;
            return Last!.Id - First.Id + 1;
        }
    }

    public void Add(Node child)
    {
        child.Parent = this;
        child.Next = null;
        child.Prev = null;
        // NOTE: unlike node.c we deliberately do NOT reset child.First/Last here,
        // so a node can be attached to its parent after its own children were added.

        if (First == null)
        {
            child.Id = 1;
            First = child;
            Last = child;
            return;
        }

        child.Id = Last!.Id + 1;
        Last.Next = child;
        child.Prev = Last;
        Last = child;
    }

    public void Unlink()
    {
        if (Prev != null) Prev.Next = Next;
        if (Next != null) Next.Prev = Prev;

        var parent = Parent;
        if (parent != null)
        {
            if (parent.First == this) parent.First = Next;
            if (parent.Last == this) parent.Last = Prev;
            parent.Renumber();
        }
        Parent = null;
        Prev = null;
        Next = null;
    }

    public void ClearChildren()
    {
        First = null;
        Last = null;
    }

    private void Renumber()
    {
        int id = 1;
        foreach (var n in Children)
            n.Id = id++;
    }

    // ------------------------------------------------------------------
    // Reorder children so that subtrees with the most leaves sit in the
    // middle and the smallest at both ends. Returns leaf count.
    // ------------------------------------------------------------------
    public int ReorderByLeaves()
    {
        if (First == null)
            return 1;

        var kids = new List<(int leaves, Node node)>();
        int total = 0;
        foreach (var n in Children)
        {
            int l = n.ReorderByLeaves();
            total += l;
            kids.Add((l, n));
        }

        kids.Sort((a, b) => a.leaves.CompareTo(b.leaves));

        // even indices go to the front in order, odd indices go to the back reversed
        var order = new List<Node>();
        for (int i = 0; i < kids.Count; i += 2) order.Add(kids[i].node);
        for (int i = (kids.Count % 2 == 0 ? kids.Count - 1 : kids.Count - 2); i >= 1; i -= 2) order.Add(kids[i].node);

        First = null;
        Last = null;
        foreach (var n in order)
        {
            n.Prev = null;
            n.Next = null;
            if (First == null)
            {
                First = n;
                Last = n;
            }
            else
            {
                Last!.Next = n;
                n.Prev = Last;
                Last = n;
            }
        }
        Renumber();
        return total;
    }

    // ------------------------------------------------------------------
    // Layout
    // ------------------------------------------------------------------
    public void Arrange()
    {
        ResetLayout();
        ArrangeRec();

        double minx = double.MaxValue;
        double maxx = double.MinValue;
        MoveAndFindMinMax(ref minx, ref maxx, 0);
        Normalize(minx, maxx);
    }

    /// <summary>Clear per-layout scratch state so the tree can be arranged more than once.</summary>
    private void ResetLayout()
    {
        X = 0;
        Mod = 0;
        Shift = 0;
        Change = 0;
        Link = null;
        Ancestor = null;
        foreach (var n in Children)
            n.ResetLayout();
    }

    private Node? LeftMost() => Link ?? First;
    private Node? RightMost() => Link ?? Last;

    private Node? FirstBrother()
    {
        if (Parent == null) return null;
        if (Parent.First == this) return null;
        return Parent.First;
    }

    private Node? AncestorOf(Node v)
    {
        if (Parent == null) return null;
        foreach (var n in Parent.Children)
            if (n == v.Ancestor)
                return n;
        return null;
    }

    private void ShiftChildren()
    {
        double shift = 0;
        double change = 0;
        foreach (var n in ChildrenReversed)
        {
            n.X += shift;
            n.Mod += shift;
            change += n.Change;
            shift += n.Shift + change;
        }
    }

    private static void Move(Node wr, Node wl, double shift)
    {
        int subtrees = wr.Id - wl.Id;
        if (subtrees == 0) subtrees = 1;
        wl.Change += shift / subtrees;
        wr.Change -= shift / subtrees;
        wr.X += shift;
        wr.Shift += shift;
        wr.Mod += shift;
    }

    private void Normalize(double minx, double maxx)
    {
        X -= minx;
        if (minx != maxx)
            X /= maxx - minx + 1;
        foreach (var n in Children)
            n.Normalize(minx, maxx);
    }

    private void MoveAndFindMinMax(ref double minx, ref double maxx, double mod)
    {
        X += mod;
        if (X < minx) minx = X;
        if (X > maxx) maxx = X;
        foreach (var n in Children)
            n.MoveAndFindMinMax(ref minx, ref maxx, mod + Mod);
    }

    private void ArrangeRec()
    {
        if (First == null)
        {
            X = 0;
            if (FirstBrother() != null)
                X = Prev!.X + 1;
            return;
        }

        Node defaultAncestor = First;
        foreach (var n in Children)
        {
            n.ArrangeRec();
            defaultAncestor = n.Apportion(defaultAncestor);
        }

        ShiftChildren();

        double midpoint = (First.X + Last!.X) / 2;
        if (Prev != null)
        {
            X = Prev.X + 1;
            Mod = X - midpoint;
        }
        else
        {
            X = midpoint;
        }
    }

    private Node Apportion(Node defaultAncestor)
    {
        var w = Prev;
        if (w == null)
            return defaultAncestor;

        Node vir = this;
        Node vor = this;
        Node vil = w;
        Node vol = FirstBrother()!;
        double sir = Mod;
        double sor = Mod;
        double sil = vil.Mod;
        double sol = vol.Mod;

        while (vil.RightMost() != null && vir.LeftMost() != null)
        {
            vil = vil.RightMost()!;
            vir = vir.LeftMost()!;
            vol = vol.LeftMost()!;
            vor = vor.RightMost()!;
            vor.Ancestor = this;

            double shift = (vil.X + sil) - (vir.X + sir) + 1;
            if (shift > 0)
            {
                var an = AncestorOf(vil) ?? defaultAncestor;
                Move(this, an, shift);
                sir += shift;
                sor += shift;
            }

            sil += vil.Mod;
            sir += vir.Mod;
            sol += vol.Mod;
            sor += vor.Mod;
        }

        if (vil.RightMost() != null && vor.RightMost() == null)
        {
            vor.Link = vil.RightMost();
            vor.Mod += sil - sor;
        }
        else
        {
            if (vir.LeftMost() != null && vol.LeftMost() == null)
            {
                vol.Link = vir.LeftMost();
                vol.Mod += sir - sol;
            }
            defaultAncestor = this;
        }

        return defaultAncestor;
    }

    /// <summary>Node whose children span the widest angular range, weighted by depth.</summary>
    public Node? WidestChild()
    {
        double max = 0;
        Node? argmax = First;
        FindWidestRec(ref max, ref argmax, 1);
        return argmax;
    }

    private void FindWidestRec(ref double max, ref Node? argmax, double depth)
    {
        double w = 0;
        if (First != null)
            w = Math.Abs(First.X - Last!.X) * depth;
        if (w > max)
        {
            max = w;
            argmax = this;
        }
        foreach (var n in Children)
            n.FindWidestRec(ref max, ref argmax, depth + 1);
    }
}
