using System.Diagnostics;
using System.Runtime.InteropServices;

namespace PsCircle;

/// <summary>A process in the tree (port of pnode_t).</summary>
public sealed class ProcNode : Node
{
    public int Pid;
    public int Ppid;
    public string Name = "";
    /// <summary>Percent of one core over the sampling interval.</summary>
    public double Cpu;
    /// <summary>Working set in bytes.</summary>
    public ulong Mem;
    public long CreationTime;   // FILETIME ticks; 0 = unknown
    public long CpuTime;        // kernel + user FILETIME ticks at first sample
    public PPoint Position;

    public double MemFraction(Config c)
    {
        if (Mem < c.MemMin) return 0;
        if (Mem > c.MemMax) return 1;
        return (double)(Mem - c.MemMin) / (c.MemMax - c.MemMin);
    }

    public double CpuFraction(Config c)
    {
        if (Cpu < c.CpuMin) return 0;
        if (Cpu > c.CpuMax) return 1;
        return (Cpu - c.CpuMin) / (c.CpuMax - c.CpuMin);
    }
}

/// <summary>Result of one sampling pass.</summary>
public sealed class ProcSnapshot
{
    public required ProcNode Root;
    public required List<ProcNode> All;
    public required ProcNode[] CpuTop;
    public required ProcNode[] MemTop;
    public double CpuUtilization;        // 0..1
    public string CpuLabel = "";
    public double MemUtilization;        // 0..1
    public string MemLabel = "";
}

/// <summary>Windows process enumeration and CPU/memory sampling (replaces proc_linux.c).</summary>
public static class ProcessTree
{
    public static ProcSnapshot Collect(Config cfg)
    {
        var sw = Stopwatch.StartNew();
        Native.GetSystemTimes(out long idle0, out long kern0, out long user0);

        var procs = ReadSnapshot();
        foreach (var p in procs)
            SampleTimes(p, out p.CreationTime, out p.CpuTime, out p.Mem);

        if (cfg.Interval > 0)
            Thread.Sleep(TimeSpan.FromSeconds(cfg.Interval));

        Native.GetSystemTimes(out long idle1, out long kern1, out long user1);
        double elapsedTicks = sw.Elapsed.Ticks; // 100ns units, same as FILETIME
        int cores = Environment.ProcessorCount;

        foreach (var p in procs)
        {
            if (cfg.Interval > 0 && SampleTimes(p, out _, out long t1, out ulong mem1))
            {
                p.Mem = mem1;
                double dt = t1 - p.CpuTime;
                p.Cpu = elapsedTicks > 0 ? 100.0 * dt / elapsedTicks / cores : 0;
                if (p.Cpu < 0) p.Cpu = 0;
            }
            else if (cfg.Interval <= 0 && p.CreationTime > 0)
            {
                // like pscircle --interval=0: average since process start
                long now = DateTime.UtcNow.ToFileTimeUtc();
                double alive = now - p.CreationTime;
                p.Cpu = alive > 0 ? 100.0 * p.CpuTime / alive / cores : 0;
            }
        }

        double sysTotal = (kern1 - kern0) + (user1 - user0);
        double sysIdle = idle1 - idle0;
        double cpuUtil = sysTotal > 0 ? 1.0 - sysIdle / sysTotal : 0;

        Native.MEMORYSTATUSEX ms = new() { dwLength = (uint)Marshal.SizeOf<Native.MEMORYSTATUSEX>() };
        Native.GlobalMemoryStatusEx(ref ms);
        ulong memTotal = ms.ullTotalPhys;
        ulong memUsed = ms.ullTotalPhys - ms.ullAvailPhys;

        // Top lists use detached copies taken before collapsing/stubbing rewrites names and values
        // (pscircle copies pnodes for the same reason).
        var forLists = procs
            .Where(p => p.Pid != cfg.RootPid)
            .Select(p => new ProcNode { Pid = p.Pid, Ppid = p.Ppid, Name = CleanName(p.Name, cfg.MaxNameLength), Cpu = p.Cpu, Mem = p.Mem })
            .ToList();
        var byCpu = forLists.OrderByDescending(p => p.Cpu).ThenBy(p => p.Pid).Take(cfg.Toplists.Rows).ToArray();
        var byMem = forLists.OrderByDescending(p => p.Mem).ThenBy(p => p.Pid).Take(cfg.Toplists.Rows).ToArray();

        var root = BuildTree(cfg, procs);

        return new ProcSnapshot
        {
            Root = root,
            All = procs,
            CpuTop = byCpu,
            MemTop = byMem,
            CpuUtilization = cpuUtil,
            CpuLabel = $"{cpuUtil * 100:0}%  {cores} cores  {procs.Count} procs",
            MemUtilization = memTotal > 0 ? (double)memUsed / memTotal : 0,
            MemLabel = $"{Human(memUsed)} / {Human(memTotal)}",
        };
    }

    public static string Human(double bytes)
    {
        string[] units = { "B", "K", "M", "G", "T", "P" };
        int i = 0;
        while (bytes >= 1024 && i < units.Length - 1) { bytes /= 1024; i++; }
        return $"{bytes:0.0}{units[i]}";
    }

    // ------------------------------------------------------------------

    private static List<ProcNode> ReadSnapshot()
    {
        var list = new List<ProcNode>();
        IntPtr snap = Native.CreateToolhelp32Snapshot(Native.TH32CS_SNAPPROCESS, 0);
        if (snap == IntPtr.Zero || snap == Native.INVALID_HANDLE_VALUE)
            throw new InvalidOperationException("CreateToolhelp32Snapshot failed: " + Marshal.GetLastWin32Error());
        try
        {
            var e = new Native.PROCESSENTRY32W { dwSize = (uint)Marshal.SizeOf<Native.PROCESSENTRY32W>() };
            if (Native.Process32FirstW(snap, ref e))
            {
                do
                {
                    if (e.th32ProcessID == 0) continue; // System Idle Process
                    list.Add(new ProcNode
                    {
                        Pid = (int)e.th32ProcessID,
                        Ppid = (int)e.th32ParentProcessID,
                        Name = e.szExeFile,
                    });
                } while (Native.Process32NextW(snap, ref e));
            }
        }
        finally
        {
            Native.CloseHandle(snap);
        }
        return list;
    }

    private static bool SampleTimes(ProcNode p, out long creation, out long cpu, out ulong mem)
    {
        creation = 0; cpu = 0; mem = 0;
        IntPtr h = Native.OpenProcess(Native.PROCESS_QUERY_LIMITED_INFORMATION, false, (uint)p.Pid);
        if (h == IntPtr.Zero)
            return false;
        try
        {
            bool ok = false;
            if (Native.GetProcessTimes(h, out long c, out _, out long k, out long u))
            {
                creation = c;
                cpu = k + u;
                ok = true;
            }
            var pmc = new Native.PROCESS_MEMORY_COUNTERS { cb = (uint)Marshal.SizeOf<Native.PROCESS_MEMORY_COUNTERS>() };
            if (Native.K32GetProcessMemoryInfo(h, ref pmc, pmc.cb))
                mem = (ulong)pmc.WorkingSetSize;
            return ok;
        }
        finally
        {
            Native.CloseHandle(h);
        }
    }

    private static string CleanName(string exe, int maxLen)
    {
        if (exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            exe = exe[..^4];
        if (exe.Length > maxLen)
            exe = exe[..maxLen];
        return exe;
    }

    private static ProcNode BuildTree(Config cfg, List<ProcNode> procs)
    {
        var hidden = new HashSet<string>(cfg.HideProcesses.Select(n => n.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? n[..^4] : n),
            StringComparer.OrdinalIgnoreCase);

        foreach (var p in procs)
            p.Name = CleanName(p.Name, cfg.MaxNameLength);

        if (hidden.Count > 0)
        {
            // drop hidden processes and everything descending from them
            var byPidTmp = procs.ToDictionary(p => p.Pid);
            bool IsHidden(ProcNode p, int depth)
            {
                if (depth > 64) return false;
                if (hidden.Contains(p.Name)) return true;
                return byPidTmp.TryGetValue(p.Ppid, out var parent) && parent != p && IsHidden(parent, depth + 1);
            }
            procs.RemoveAll(p => IsHidden(p, 0));
        }

        var byPid = new Dictionary<int, ProcNode>();
        foreach (var p in procs)
            byPid[p.Pid] = p;

        ProcNode root;
        if (byPid.TryGetValue(cfg.RootPid, out var found))
        {
            root = found;
        }
        else
        {
            root = new ProcNode { Pid = cfg.RootPid, Name = cfg.RootPid == 0 ? "root" : $"PID {cfg.RootPid} not found" };
        }

        foreach (var p in procs)
        {
            if (p == root) continue;

            ProcNode? parent = null;
            if (p.Ppid != p.Pid && byPid.TryGetValue(p.Ppid, out var candidate))
            {
                // guard against PID reuse: a parent must have started before its child
                bool plausible = candidate.CreationTime == 0 || p.CreationTime == 0 || candidate.CreationTime <= p.CreationTime;
                if (plausible) parent = candidate;
            }
            (parent ?? root).Add(p);
        }

        if (cfg.RootPid != 0 && found == null)
        {
            // nothing attaches to an unknown root; keep the tree meaningful anyway
        }

        if (cfg.CollapseDuplicates)
            CollapseDuplicates(root, cfg);

        CreateStubs(root, cfg);

        return root;
    }

    /// <summary>Port of collapse_threads_rec: merge same-named leaf siblings into "N * name".</summary>
    private static void CollapseDuplicates(ProcNode p, Config cfg)
    {
        foreach (var n in p.Children.ToList())
            CollapseDuplicates((ProcNode)n, cfg);

        foreach (var n in p.Children.ToList())
        {
            if (n.Parent != p) continue; // already unlinked
            var pn = (ProcNode)n;
            int count = 1;
            for (var m = n.Next; m != null;)
            {
                var next = m.Next;
                if (m.ChildCount == 0)
                {
                    var pm = (ProcNode)m;
                    if (pm.Name == pn.Name)
                    {
                        if (pm.Mem > pn.Mem) pn.Mem = pm.Mem;
                        if (pm.Cpu > pn.Cpu) pn.Cpu = pm.Cpu;
                        count++;
                        m.Unlink();
                    }
                }
                m = next;
            }
            if (count > 1)
            {
                var name = $"{count} * {pn.Name}";
                pn.Name = name.Length > cfg.MaxNameLength ? name[..cfg.MaxNameLength] : name;
            }
        }
    }

    /// <summary>Port of create_stubs_rec: replace surplus children with a single "&lt;N omitted&gt;" node.</summary>
    private static void CreateStubs(ProcNode p, Config cfg)
    {
        foreach (var n in p.Children.ToList())
            CreateStubs((ProcNode)n, cfg);

        int nchildren = p.ChildCount;
        if (nchildren <= cfg.MaxChildren + 1)
            return;

        ProcNode? stub = null;
        int left = nchildren - cfg.MaxChildren;

        for (int pass = 0; pass < 2 && left > 0; pass++)
        {
            bool leavesOnly = pass == 0;
            foreach (var n in p.ChildrenReversed.ToList())
            {
                if (left == 0) break;
                bool isLeaf = n.ChildCount == 0;
                if (leavesOnly && !isLeaf) continue;
                if (!leavesOnly && isLeaf) continue;

                var pn = (ProcNode)n;
                stub ??= pn;
                if (pn.Mem > stub.Mem) stub.Mem = pn.Mem;
                if (pn.Cpu > stub.Cpu) stub.Cpu = pn.Cpu;
                n.Unlink();
                left--;
            }
        }

        if (stub == null) return;
        stub.ClearChildren();
        stub.Name = $"<{nchildren - cfg.MaxChildren} omitted>";
        p.Add(stub);
    }

    public static ProcNode? FindByName(ProcNode root, string name)
    {
        if (string.Equals(root.Name, name, StringComparison.OrdinalIgnoreCase))
            return root;
        foreach (var n in root.Children)
        {
            var f = FindByName((ProcNode)n, name);
            if (f != null) return f;
        }
        return null;
    }

    // ------------------------------------------------------------------
    private static class Native
    {
        public const uint TH32CS_SNAPPROCESS = 0x2;
        public const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
        public static readonly IntPtr INVALID_HANDLE_VALUE = new(-1);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct PROCESSENTRY32W
        {
            public uint dwSize;
            public uint cntUsage;
            public uint th32ProcessID;
            public UIntPtr th32DefaultHeapID;
            public uint th32ModuleID;
            public uint cntThreads;
            public uint th32ParentProcessID;
            public int pcPriClassBase;
            public uint dwFlags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
            public string szExeFile;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct PROCESS_MEMORY_COUNTERS
        {
            public uint cb;
            public uint PageFaultCount;
            public UIntPtr PeakWorkingSetSize;
            public UIntPtr WorkingSetSize;
            public UIntPtr QuotaPeakPagedPoolUsage;
            public UIntPtr QuotaPagedPoolUsage;
            public UIntPtr QuotaPeakNonPagedPoolUsage;
            public UIntPtr QuotaNonPagedPoolUsage;
            public UIntPtr PagefileUsage;
            public UIntPtr PeakPagefileUsage;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct MEMORYSTATUSEX
        {
            public uint dwLength;
            public uint dwMemoryLoad;
            public ulong ullTotalPhys;
            public ulong ullAvailPhys;
            public ulong ullTotalPageFile;
            public ulong ullAvailPageFile;
            public ulong ullTotalVirtual;
            public ulong ullAvailVirtual;
            public ulong ullAvailExtendedVirtual;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern IntPtr CreateToolhelp32Snapshot(uint dwFlags, uint th32ProcessID);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        public static extern bool Process32FirstW(IntPtr hSnapshot, ref PROCESSENTRY32W lppe);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        public static extern bool Process32NextW(IntPtr hSnapshot, ref PROCESSENTRY32W lppe);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool CloseHandle(IntPtr hObject);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern IntPtr OpenProcess(uint dwDesiredAccess, bool bInheritHandle, uint dwProcessId);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool GetProcessTimes(IntPtr hProcess, out long lpCreationTime, out long lpExitTime, out long lpKernelTime, out long lpUserTime);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool GetSystemTimes(out long lpIdleTime, out long lpKernelTime, out long lpUserTime);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool K32GetProcessMemoryInfo(IntPtr hProcess, ref PROCESS_MEMORY_COUNTERS ppsmemCounters, uint cb);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);
    }
}
