namespace PsCircle;

/// <summary>Cartesian point (pixels, y down, origin at tree centre).</summary>
public record struct Pt(double X, double Y);

/// <summary>
/// Polar-ish point as used by pscircle: a unit direction (Nx, Ny) and a radius R.
/// Port of ppoint.c.
/// </summary>
public struct PPoint
{
    public const double Eps = 1e-6;

    public double Nx;
    public double Ny;
    public double R;

    public static PPoint FromRadial(double phi, double rho) =>
        new PPoint { Nx = Math.Cos(phi), Ny = Math.Sin(phi), R = rho };

    public static bool Codirectional(PPoint a, PPoint b)
    {
        if (Math.Abs(a.R) < Eps || Math.Abs(b.R) < Eps)
            return true;
        return Math.Abs(a.Nx - b.Nx) < Eps && Math.Abs(a.Ny - b.Ny) < Eps;
    }

    /// <summary>Unit normal to <paramref name="a"/>, same radius. Port of ppoint_normal.</summary>
    public static PPoint Normal(PPoint a, bool up)
    {
        var p = new PPoint { R = a.R };
        if (up) { p.Nx = -a.Ny; p.Ny = a.Nx; }
        else    { p.Nx =  a.Ny; p.Ny = -a.Nx; }
        return p;
    }

    public static PPoint Add(PPoint a, PPoint b)
    {
        double x = a.R * a.Nx + b.R * b.Nx;
        double y = a.R * a.Ny + b.R * b.Ny;
        double r = Math.Sqrt(x * x + y * y);
        if (Math.Abs(r) > Eps)
            return new PPoint { R = r, Nx = x / r, Ny = y / r };
        return default;
    }

    public Pt ToPt() => new Pt(R * Nx, R * Ny);
}
