using System.Diagnostics;
using System.Runtime.InteropServices;

namespace PsCircle;

public static class Log
{
    public static string? FilePath;
    private static readonly object Gate = new();

    public static void Info(string msg) => Write("INFO", msg);
    public static void Warn(string msg) => Write("WARN", msg);
    public static void Error(string msg) => Write("ERROR", msg);

    private static void Write(string level, string msg)
    {
        string line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} [{level}] {msg}";
        lock (Gate)
        {
            try { Console.Error.WriteLine(line); } catch { /* no console */ }
            if (FilePath != null)
            {
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
                    if (File.Exists(FilePath) && new FileInfo(FilePath).Length > 1_000_000)
                        File.Move(FilePath, FilePath + ".old", true);
                    File.AppendAllText(FilePath, line + Environment.NewLine);
                }
                catch { /* ignore */ }
            }
        }
    }
}

public static class Program
{
    private const string Usage = """
        PsCircle - radial process-tree wallpaper for Windows (port of pscircle)

        usage: PsCircle.exe [options]

          (no option)          render once and set as wallpaper on every monitor
          --daemon             keep refreshing the wallpaper every LoopDelay seconds
          --output <file.png>  write a single PNG instead of setting the wallpaper
          --width <px>         canvas width for --output   (default: primary monitor)
          --height <px>        canvas height for --output  (default: primary monitor)
          --scale <f>          size multiplier (default: height / 1800)
          --interval <sec>     CPU sampling interval (default 1)
          --delay <sec>        seconds between refreshes in daemon mode (default 10)
          --config <file>      JSON config (default: %LOCALAPPDATA%\PsCircle\pscircle.json if present)
          --write-config       write the default config to %LOCALAPPDATA%\PsCircle\pscircle.json
          --install-startup    create a Startup-folder shortcut that runs "PsCircle.exe --daemon" at logon
          --uninstall-startup  remove that shortcut
          --help               this text

        Log file: %LOCALAPPDATA%\PsCircle\pscircle.log
        """;

    [STAThread]
    public static int Main(string[] args)
    {
        AttachConsole(ATTACH_PARENT_PROCESS);
        try
        {
            return Run(args);
        }
        catch (Exception ex)
        {
            Log.Error(ex.ToString());
            return 1;
        }
    }

    private static int Run(string[] args)
    {
        bool daemon = false, writeConfig = false, installStartup = false, uninstallStartup = false;
        string? output = null, configPath = null;
        int width = 0, height = 0;
        double? scale = null, interval = null, delay = null;

        for (int i = 0; i < args.Length; i++)
        {
            string a = args[i];
            string Next() => i + 1 < args.Length ? args[++i] : throw new ArgumentException($"{a} needs a value");
            switch (a.ToLowerInvariant())
            {
                case "--help": case "-h": case "/?":
                    Console.WriteLine(Usage);
                    return 0;
                case "--daemon": case "--daemonize": daemon = true; break;
                case "--once": daemon = false; break;
                case "--output": output = Next(); break;
                case "--width": case "--output-width": width = int.Parse(Next()); break;
                case "--height": case "--output-height": height = int.Parse(Next()); break;
                case "--scale": scale = double.Parse(Next(), System.Globalization.CultureInfo.InvariantCulture); break;
                case "--interval": interval = double.Parse(Next(), System.Globalization.CultureInfo.InvariantCulture); break;
                case "--delay": case "--loop-delay": delay = double.Parse(Next(), System.Globalization.CultureInfo.InvariantCulture); break;
                case "--config": configPath = Next(); break;
                case "--write-config": writeConfig = true; break;
                case "--install-startup": installStartup = true; break;
                case "--uninstall-startup": uninstallStartup = true; break;
                default:
                    Console.Error.WriteLine("unknown option: " + a);
                    Console.Error.WriteLine(Usage);
                    return 2;
            }
        }

        Directory.CreateDirectory(Config.DefaultDataDir);
        Log.FilePath = Path.Combine(Config.DefaultDataDir, "pscircle.log");

        if (writeConfig)
        {
            var path = configPath ?? Config.DefaultConfigPath;
            new Config().Save(path);
            Console.WriteLine("wrote " + path);
            return 0;
        }

        if (installStartup) return InstallStartup(true);
        if (uninstallStartup) return InstallStartup(false);

        Config cfg;
        configPath ??= File.Exists(Config.DefaultConfigPath) ? Config.DefaultConfigPath : null;
        if (configPath != null)
        {
            cfg = Config.Load(configPath);
            Log.Info("config: " + configPath);
        }
        else
        {
            cfg = new Config();
        }
        if (scale is > 0) cfg.Scale = scale.Value;
        if (interval != null) cfg.Interval = interval.Value;
        if (delay != null) cfg.LoopDelay = delay.Value;

        if (output != null)
        {
            var mon = Wallpaper.Monitors().FirstOrDefault(m => m.Primary) ?? Wallpaper.Monitors().FirstOrDefault();
            int w = width > 0 ? width : (cfg.OutputWidth > 0 ? cfg.OutputWidth : mon?.Width ?? 1920);
            int h = height > 0 ? height : (cfg.OutputHeight > 0 ? cfg.OutputHeight : mon?.Height ?? 1080);
            var snap = ProcessTree.Collect(cfg);
            RenderTo(cfg, snap, w, h, Path.GetFullPath(output));
            Console.WriteLine("wrote " + Path.GetFullPath(output));
            return 0;
        }

        if (!daemon)
        {
            RefreshAll(cfg, 0);
            return 0;
        }

        using var mutex = new Mutex(true, @"Local\PsCircle.daemon", out bool created);
        if (!created)
        {
            Log.Warn("another PsCircle daemon is already running; exiting");
            return 0;
        }

        Log.Info($"daemon started (pid {Environment.ProcessId}), delay {cfg.LoopDelay}s, interval {cfg.Interval}s");
        Wallpaper.SetFillPosition();
        int tick = 0;
        while (true)
        {
            var sw = Stopwatch.StartNew();
            try
            {
                RefreshAll(cfg, tick);
            }
            catch (Exception ex)
            {
                Log.Error("refresh failed: " + ex);
            }
            tick++;
            double remaining = cfg.LoopDelay - sw.Elapsed.TotalSeconds;
            if (remaining > 0)
                Thread.Sleep(TimeSpan.FromSeconds(remaining));
        }
    }

    /// <summary>Sample once, render one image per monitor at its native size, set them.</summary>
    private static void RefreshAll(Config cfg, int tick)
    {
        var monitors = Wallpaper.Monitors();
        if (monitors.Count == 0)
            throw new InvalidOperationException("no monitors found");

        var snap = ProcessTree.Collect(cfg);
        string outDir = cfg.OutputDir ?? Path.Combine(Config.DefaultDataDir, "out");
        Directory.CreateDirectory(outDir);

        foreach (var mon in monitors)
        {
            int w = cfg.OutputWidth > 0 ? cfg.OutputWidth : mon.Width;
            int h = cfg.OutputHeight > 0 ? cfg.OutputHeight : mon.Height;
            // alternate file names so the shell notices the change even though the path repeats
            string path = Path.Combine(outDir, $"wallpaper-{mon.Index}-{tick % 2}.png");
            var t = Stopwatch.StartNew();
            RenderTo(cfg, snap, w, h, path);
            Wallpaper.Set(mon, path);
            Log.Info($"monitor {mon.Index} {w}x{h}: {snap.All.Count} procs, rendered+set in {t.ElapsedMilliseconds} ms");
        }
    }

    private static void RenderTo(Config cfg, ProcSnapshot snap, int width, int height, string path)
    {
        var scaled = cfg.Scaled(cfg.EffectiveScale(height));
        using var painter = new Painter(width, height, scaled);
        new TreeVisualizer(scaled, painter).Draw(snap);
        new ToplistVisualizer(scaled, painter).Draw(snap);
        painter.SavePng(path);
    }

    // ------------------------------------------------------------------
    private static int InstallStartup(bool install)
    {
        string startup = Environment.GetFolderPath(Environment.SpecialFolder.Startup);
        string lnk = Path.Combine(startup, "PsCircle.lnk");
        if (!install)
        {
            if (File.Exists(lnk)) { File.Delete(lnk); Console.WriteLine("removed " + lnk); }
            else Console.WriteLine("no startup shortcut found");
            return 0;
        }

        string exe = Environment.ProcessPath ?? throw new InvalidOperationException("cannot determine exe path");
        var shellType = Type.GetTypeFromProgID("WScript.Shell") ?? throw new InvalidOperationException("WScript.Shell unavailable");
        dynamic shell = Activator.CreateInstance(shellType)!;
        dynamic sc = shell.CreateShortcut(lnk);
        sc.TargetPath = exe;
        sc.Arguments = "--daemon";
        sc.WorkingDirectory = Path.GetDirectoryName(exe);
        sc.Description = "PsCircle process-tree wallpaper";
        sc.WindowStyle = 7; // minimised
        sc.Save();
        Console.WriteLine("created " + lnk + " -> " + exe + " --daemon");
        return 0;
    }

    private const int ATTACH_PARENT_PROCESS = -1;

    [DllImport("kernel32.dll")]
    private static extern bool AttachConsole(int dwProcessId);
}
