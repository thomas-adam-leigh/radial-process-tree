using System.Drawing;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PsCircle;

/// <summary>
/// All tunables, mirroring pscircle's config.h / command line options.
/// Sizes are expressed for a 3200x1800 reference canvas (like upstream) and are
/// multiplied by <see cref="Scale"/> at render time (auto = height / 1800).
/// </summary>
public sealed class Config
{
    // --- sampling / loop ------------------------------------------------
    /// <summary>Seconds over which per-process CPU usage is measured.</summary>
    public double Interval { get; set; } = 1.0;
    /// <summary>Seconds between wallpaper refreshes in daemon mode.</summary>
    public double LoopDelay { get; set; } = 10.0;

    // --- output -----------------------------------------------------------
    /// <summary>0 = automatic (monitor height / 1800).</summary>
    public double Scale { get; set; } = 0;
    public int OutputWidth { get; set; } = 0;
    public int OutputHeight { get; set; } = 0;
    /// <summary>Directory where wallpaper PNGs are written. Null = %LOCALAPPDATA%\PsCircle\out.</summary>
    public string? OutputDir { get; set; }

    // --- process tree -----------------------------------------------------
    /// <summary>PID used as the tree root. 0 = synthetic root holding every top-level process.</summary>
    public int RootPid { get; set; } = 0;
    public int MaxChildren { get; set; } = 90;
    /// <summary>Merge same-named leaf siblings into one "N * name" node.</summary>
    public bool CollapseDuplicates { get; set; } = true;
    public int MaxNameLength { get; set; } = 20;
    /// <summary>Process names (without .exe) to hide, together with their subtrees.</summary>
    public List<string> HideProcesses { get; set; } = new();

    public ulong MemMin { get; set; } = 200UL * 1024 * 1024;
    public ulong MemMax { get; set; } = 800UL * 1024 * 1024;
    public double CpuMin { get; set; } = 0;
    public double CpuMax { get; set; } = 15;

    // --- background -------------------------------------------------------
    public Color Background { get; set; } = Color.FromArgb(0, 0, 0); // #000000
    public string? BackgroundImage { get; set; }
    /// <summary>"fill" (cover the canvas) or "tile".</summary>
    public string BackgroundImageMode { get; set; } = "fill";
    public double BackgroundImageScale { get; set; } = 1;

    public TreeConfig Tree { get; set; } = new();
    public DotConfig Dot { get; set; } = new();
    public LinkConfig Link { get; set; } = new();
    public ToplistsConfig Toplists { get; set; } = new();

    public sealed class TreeConfig
    {
        public string FontFace { get; set; } = "Segoe UI";
        public double FontSize { get; set; } = 20;
        public Color FontColor { get; set; } = Color.FromArgb(200, 199, 196); // #C8C7C4
        /// <summary>Radius added per depth level; the last value repeats for deeper levels.</summary>
        public List<double> RadiusIncrement { get; set; } = new() { 200, 160, 130, 110, 100 };
        public int HideLevels { get; set; } = 0;
        /// <summary>Angular extent of the tree in radians. 0 = full circle.</summary>
        public double Sector { get; set; } = 0;
        public bool Rotate { get; set; } = false;
        public double Rotation { get; set; } = 0;
        public bool ShowRoot { get; set; } = false;
        public double RootLinkSector { get; set; } = Math.PI / 2;
        public double RootLabelAngle { get; set; } = Math.PI * 2;
        /// <summary>Process placed at <see cref="AnchorProcAngle"/> (upstream default: kthreadd).</summary>
        public string? AnchorProcName { get; set; } = "services";
        public double AnchorProcAngle { get; set; } = 0;
        public Pt Center { get; set; } = new Pt(0, 0);
    }

    public sealed class DotConfig
    {
        public double Radius { get; set; } = 6;
        public double Border { get; set; } = 2;
        public Color ColorMin { get; set; } = Color.FromArgb(240, 239, 236); // #F0EFEC
        public Color ColorMax { get; set; } = Color.FromArgb(193, 42, 42);
        public Color BorderColorMin { get; set; } = Color.FromArgb(61, 91, 99);
        public Color BorderColorMax { get; set; } = Color.FromArgb(155, 104, 104);
    }

    public sealed class LinkConfig
    {
        public double Width { get; set; } = 2.5;
        public double Convexity { get; set; } = 0.4;
        public Color ColorMin { get; set; } = Color.FromArgb(217, 119, 87); // #D97757 (pscircle: #3d5b63)
        public Color ColorMax { get; set; } = Color.FromArgb(155, 104, 104);
    }

    public sealed class BarConfig
    {
        public double Width { get; set; } = 60;
        public double Height { get; set; } = 7;
        public Color Background { get; set; } = Color.FromArgb(68, 68, 68);
        public Color Color { get; set; } = Color.FromArgb(221, 221, 221);
    }

    public sealed class ToplistConfig
    {
        public bool Show { get; set; } = true;
        public bool ShowHeader { get; set; } = true;
        public Pt Center { get; set; }
        public string Name { get; set; } = "";
        /// <summary>Header text. Null = computed (CPU: utilisation summary, MEM: used / total).</summary>
        public string? Label { get; set; }
        /// <summary>Row value template. Placeholders: {cpu}, {mem}, {pid}, {name}.</summary>
        public string ValueFormat { get; set; } = "{cpu}";
        /// <summary>Header bar fill 0..1. Negative = computed.</summary>
        public double BarValue { get; set; } = -1;
    }

    public sealed class ToplistsConfig
    {
        /// <summary>
        /// Where list centres are measured from: "center", "top-left", "top-right",
        /// "bottom-left" or "bottom-right" of the canvas.
        /// </summary>
        public string Anchor { get; set; } = "top-right";
        public int Rows { get; set; } = 5;
        public double RowHeight { get; set; } = 30;
        public double FontSize { get; set; } = 20;
        public Color FontColor { get; set; } = Color.FromArgb(200, 199, 196); // #C8C7C4
        public Color PidFontColor { get; set; } = Color.FromArgb(130, 130, 130);
        public string FontFace { get; set; } = "Segoe UI";
        public double ColumnPadding { get; set; } = 15;
        public BarConfig Bar { get; set; } = new();
        public ToplistConfig CpuList { get; set; } = new() { Center = new Pt(-420, 300), Name = "CPU", ValueFormat = "{cpu}" };
        public ToplistConfig MemList { get; set; } = new() { Center = new Pt(-420, 530), Name = "MEM", ValueFormat = "{mem}" };
    }

    // --------------------------------------------------------------------
    // (de)serialisation
    // --------------------------------------------------------------------
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        IncludeFields = true,
        Converters = { new ColorJsonConverter() },
    };

    public static Config Load(string path)
    {
        var json = File.ReadAllText(path);
        return JsonSerializer.Deserialize<Config>(json, JsonOpts) ?? new Config();
    }

    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, JsonSerializer.Serialize(this, JsonOpts));
    }

    public Config Clone() =>
        JsonSerializer.Deserialize<Config>(JsonSerializer.Serialize(this, JsonOpts), JsonOpts)!;

    /// <summary>Returns a copy with every pixel-sized value multiplied by <paramref name="s"/>.</summary>
    public Config Scaled(double s)
    {
        var c = Clone();
        c.Scale = s;

        c.Tree.FontSize *= s;
        c.Tree.RadiusIncrement = c.Tree.RadiusIncrement.Select(r => r * s).ToList();
        c.Tree.Center = new Pt(c.Tree.Center.X * s, c.Tree.Center.Y * s);

        c.Dot.Radius *= s;
        c.Dot.Border *= s;

        c.Link.Width *= s;

        c.Toplists.RowHeight *= s;
        c.Toplists.FontSize *= s;
        c.Toplists.ColumnPadding *= s;
        c.Toplists.Bar.Width *= s;
        c.Toplists.Bar.Height *= s;
        c.Toplists.CpuList.Center = new Pt(c.Toplists.CpuList.Center.X * s, c.Toplists.CpuList.Center.Y * s);
        c.Toplists.MemList.Center = new Pt(c.Toplists.MemList.Center.X * s, c.Toplists.MemList.Center.Y * s);

        return c;
    }

    public double EffectiveScale(int height) => Scale > 0 ? Scale : height / 1800.0;

    public static string DefaultDataDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PsCircle");

    public static string DefaultConfigPath => Path.Combine(DefaultDataDir, "pscircle.json");
}

/// <summary>Colours as "#rrggbb" / "#rrggbbaa" / "#rgb" strings in JSON.</summary>
public sealed class ColorJsonConverter : JsonConverter<Color>
{
    public override Color Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var s = reader.GetString() ?? throw new JsonException("colour must be a string");
        return Parse(s);
    }

    public override void Write(Utf8JsonWriter writer, Color value, JsonSerializerOptions options)
    {
        writer.WriteStringValue(value.A == 255
            ? $"#{value.R:x2}{value.G:x2}{value.B:x2}"
            : $"#{value.R:x2}{value.G:x2}{value.B:x2}{value.A:x2}");
    }

    public static Color Parse(string s)
    {
        s = s.Trim().TrimStart('#');
        int r, g, b, a = 255;
        switch (s.Length)
        {
            case 3:
                r = Hex(s[0]) * 0x11; g = Hex(s[1]) * 0x11; b = Hex(s[2]) * 0x11;
                break;
            case 6:
                r = Hex2(s, 0); g = Hex2(s, 2); b = Hex2(s, 4);
                break;
            case 8:
                r = Hex2(s, 0); g = Hex2(s, 2); b = Hex2(s, 4); a = Hex2(s, 6);
                break;
            default:
                throw new FormatException($"cannot parse colour '{s}'");
        }
        return Color.FromArgb(a, r, g, b);
    }

    private static int Hex(char c) => int.Parse(c.ToString(), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
    private static int Hex2(string s, int i) => int.Parse(s.AsSpan(i, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
}

public static class ColorUtil
{
    public static Color Between(Color a, Color b, double k)
    {
        k = Math.Clamp(k, 0, 1);
        return Color.FromArgb(
            (int)Math.Round(a.A + k * (b.A - a.A)),
            (int)Math.Round(a.R + k * (b.R - a.R)),
            (int)Math.Round(a.G + k * (b.G - a.G)),
            (int)Math.Round(a.B + k * (b.B - a.B)));
    }
}
