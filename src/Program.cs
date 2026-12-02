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
                               the daemon watches it and redraws as soon as it changes
          --write-config       write the default config to %LOCALAPPDATA%\PsCircle\pscircle.json
          --theme <name>       copy %LOCALAPPDATA%\PsCircle\themes\<name>.json over pscircle.json
                               (a running daemon redraws with it immediately)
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
        string? output = null, configPath = null, theme = null;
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
                case "--theme": theme = Next(); break;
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

        if (theme != null)
        {
            string src = Path.Combine(Config.DefaultDataDir, "themes", theme + ".json");
            if (!File.Exists(src))
            {
                Console.Error.WriteLine("no such theme: " + src);
                return 2;
            }
            var dst = configPath ?? Config.DefaultConfigPath;
            File.Copy(src, dst, true);
            Console.WriteLine($"theme {theme} -> {dst}");
            return 0;
        }

        // The daemon watches this path even when the file does not exist yet, so a
        // config (or theme) dropped in later is picked up without a restart.
        string watchedPath = Path.GetFullPath(configPath ?? Config.DefaultConfigPath);
        bool explicitConfig = configPath != null;

        // CLI overrides are re-applied on every (re)load so they keep winning.
        Config LoadConfig()
        {
            Config c;
            if (explicitConfig || File.Exists(watchedPath))
            {
                c = Config.Load(watchedPath);
                Log.Info("config: " + watchedPath);
            }
            else
            {
                c = new Config();
            }
            if (scale is > 0) c.Scale = scale.Value;
            if (interval != null) c.Interval = interval.Value;
            if (delay != null) c.LoopDelay = delay.Value;
            return c;
        }

        Config cfg = LoadConfig();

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

        // Live config: a change to the config file wakes the loop early, so a theme
        // switch (e.g. from a terminal's light/dark toggle) shows within a second or
        // two instead of waiting out LoopDelay. The stamp check below is what decides
        // whether to reload, so a missed or duplicate watcher event is harmless.
        using var wake = new AutoResetEvent(false);
        using var watcher = WatchConfig(watchedPath, wake);
        var loadedStamp = ConfigStamp(watchedPath);

        int tick = 0;
        while (true)
        {
            var stamp = ConfigStamp(watchedPath);
            if (stamp != loadedStamp)
            {
                try
                {
                    cfg = LoadConfig();
                    Log.Info("config changed; reloaded");
                }
                catch (Exception ex)
                {
                    // Keep drawing with the last good config; the next save retries.
                    Log.Error("config reload failed, keeping previous: " + ex.Message);
                }
                loadedStamp = stamp;
            }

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
            if (remaining > 0 && wake.WaitOne(TimeSpan.FromSeconds(remaining)))
            {
                // Writers often save in several steps; let them finish first.
                Thread.Sleep(250);
                wake.Reset();
            }
        }
    }

    /// <summary>Existence, size and mtime of the config file: changes iff it was rewritten.</summary>
    private static (bool, long, DateTime) ConfigStamp(string path)
    {
        var fi = new FileInfo(path);
        return fi.Exists ? (true, fi.Length, fi.LastWriteTimeUtc) : (false, 0, default);
    }

    private static FileSystemWatcher? WatchConfig(string path, AutoResetEvent wake)
    {
        try
        {
            var dir = Path.GetDirectoryName(path)!;
            Directory.CreateDirectory(dir);
            var w = new FileSystemWatcher(dir, Path.GetFileName(path))
            {
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size | NotifyFilters.CreationTime,
            };
            FileSystemEventHandler signal = (_, _) => wake.Set();
            w.Changed += signal;
            w.Created += signal;
            w.Deleted += signal;
            w.Renamed += (_, _) => wake.Set();
            w.EnableRaisingEvents = true;
            return w;
        }
        catch (Exception ex)
        {
            // Without the watcher, changes still apply on the next LoopDelay tick.
            Log.Warn("cannot watch config for changes: " + ex.Message);
            return null;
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
