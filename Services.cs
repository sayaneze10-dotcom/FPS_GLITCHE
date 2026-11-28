using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.Diagnostics.Tracing.Session;

namespace FpsGlitche
{
    // ---------- Settings & restore state (everything we change is recorded here) ----------
    public class AppSettings
    {
        public string Accent1 { get; set; } = "#A855F7";
        public string Accent2 { get; set; } = "#3B82F6";
        public string Accent3 { get; set; } = "#EF4444";
        public string Wallpaper { get; set; } = "Nebula";
        public string ProfileImage { get; set; } = "";
        public string CustomBackground { get; set; } = "";
        public bool CompactSidebar { get; set; } = false;
        public List<string> ApprovedApps { get; set; } = new List<string>();
        public bool SwitchPowerPlan { get; set; } = true;
        public bool RaiseEmulatorPriority { get; set; } = true;
        public bool TrimMemory { get; set; } = true;
        public bool StartWithWindows { get; set; } = false;
        public bool StartMinimized { get; set; } = false;
        public bool AutoGamingMode { get; set; } = false;
    }

    public class RestoreState
    {
        public string PowerPlanGuid { get; set; }
        public Dictionary<int, string> Priorities { get; set; } = new Dictionary<int, string>();
    }

    public static class Store
    {
        public static readonly string Dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "FPSGlitche");

        public static T Load<T>(string file) where T : new()
        {
            try
            {
                Directory.CreateDirectory(Dir);
                var p = Path.Combine(Dir, file);
                if (File.Exists(p)) return JsonSerializer.Deserialize<T>(File.ReadAllText(p)) ?? new T();
            }
            catch { }
            return new T();
        }

        public static void Save<T>(string file, T obj)
        {
            try
            {
                Directory.CreateDirectory(Dir);
                File.WriteAllText(Path.Combine(Dir, file),
                    JsonSerializer.Serialize(obj, new JsonSerializerOptions { WriteIndented = true }));
            }
            catch { }
        }
    }

    // ---------- Real system metrics ----------
    public class Metrics
    {
        public double Cpu, RamPercent, RamUsedGb, RamTotalGb;
        public double? Gpu, CpuTemp;
    }

    public class SystemMonitor : IDisposable
    {
        private PerformanceCounter _cpu;
        private readonly List<PerformanceCounter> _gpu = new List<PerformanceCounter>();
        private DateTime _gpuRefresh = DateTime.MinValue;

        public SystemMonitor()
        {
            try { _cpu = new PerformanceCounter("Processor", "% Processor Time", "_Total"); _cpu.NextValue(); } catch { }
        }

        public Metrics Read()
        {
            var m = new Metrics();
            try { m.Cpu = _cpu != null ? Math.Min(100, _cpu.NextValue()) : 0; } catch { }
            var mem = Native.Memory();
            m.RamTotalGb = mem.ullTotalPhys / 1073741824.0;
            m.RamUsedGb = (mem.ullTotalPhys - mem.ullAvailPhys) / 1073741824.0;
            m.RamPercent = mem.dwMemoryLoad;
            m.Gpu = ReadGpu();
            m.CpuTemp = ReadCpuTemp();
            return m;
        }

        private double? ReadGpu()
        {
            try
            {
                if ((DateTime.Now - _gpuRefresh).TotalSeconds > 15)
                {
                    foreach (var c in _gpu) c.Dispose();
                    _gpu.Clear();
                    var cat = new PerformanceCounterCategory("GPU Engine");
                    foreach (var n in cat.GetInstanceNames())
                        if (n.EndsWith("engtype_3D", StringComparison.OrdinalIgnoreCase))
                        {
                            var c = new PerformanceCounter("GPU Engine", "Utilization Percentage", n);
                            c.NextValue();
                            _gpu.Add(c);
                        }
                    _gpuRefresh = DateTime.Now;
                }
                if (_gpu.Count == 0) return null;
                double s = 0;
                foreach (var c in _gpu) { try { s += c.NextValue(); } catch { } }
                return Math.Min(100, s);
            }
            catch { return null; }
        }

        // ACPI thermal zone: only available on some PCs, and it is not always the CPU die. Returns null if unsupported.
        private double? ReadCpuTemp()
        {
            try
            {
                using (var s = new ManagementObjectSearcher(@"root\WMI", "SELECT CurrentTemperature FROM MSAcpi_ThermalZoneTemperature"))
                {
                    double max = 0;
                    foreach (ManagementBaseObject o in s.Get())
                    {
                        double t = Convert.ToDouble(o["CurrentTemperature"]) / 10.0 - 273.15;
                        if (t > max) max = t;
                    }
                    return (max > 0 && max < 130) ? max : (double?)null;
                }
            }
            catch { return null; }
        }

        public void Dispose()
        {
            try { _cpu?.Dispose(); } catch { }
            foreach (var c in _gpu) c.Dispose();
        }
    }

    // ---------- Real FPS: counts DXGI Present() calls of the emulator process via ETW (needs admin) ----------
    public class FpsMonitor : IDisposable
    {
        private static readonly Guid Dxgi = new Guid("CA11C036-0102-4A2D-A6AD-F03CFED5D3C9");
        private TraceEventSession _session;
        private readonly ConcurrentDictionary<int, long> _counts = new ConcurrentDictionary<int, long>();
        private readonly Dictionary<int, long> _last = new Dictionary<int, long>();
        private DateTime _t = DateTime.UtcNow;
        public bool Running { get; private set; }
        public string Error { get; private set; }

        public void Start()
        {
            if (Running) return;
            try
            {
                _session = new TraceEventSession("FPSGlitcheFpsSession");
                _session.EnableProvider(Dxgi);
                var s = _session;
                Running = true;
                Task.Run(() =>
                {
                    try
                    {
                        s.Source.AllEvents += d =>
                        {
                            if (d.ProviderGuid == Dxgi && (int)d.ID == 42) // IDXGISwapChain::Present start
                                _counts.AddOrUpdate(d.ProcessID, 1, (k, v) => v + 1);
                        };
                        s.Source.Process();
                    }
                    catch { }
                });
            }
            catch (Exception e) { Error = e.Message; Running = false; }
        }

        // Returns real presented frames/second of the busiest emulator process, or null when nothing is measurable.
        public double? Sample(IEnumerable<int> pids)
        {
            var now = DateTime.UtcNow;
            double dt = Math.Max(0.1, (now - _t).TotalSeconds);
            _t = now;
            if (!Running) return null;
            double best = 0;
            foreach (var pid in pids)
            {
                _counts.TryGetValue(pid, out long c);
                if (!_last.TryGetValue(pid, out long l)) { _last[pid] = c; continue; }
                best = Math.Max(best, (c - l) / dt);
                _last[pid] = c;
            }
            return best > 0 ? best : (double?)null;
        }

        public void Stop()
        {
            try { _session?.Dispose(); } catch { }
            _session = null;
            _counts.Clear(); _last.Clear();
            Running = false;
        }

        public void Dispose() { Stop(); }
    }

    // ---------- Emulator detection ----------
    public static class Emulator
    {
        private static readonly string[] Names = { "HD-Player", "MSIAppPlayer", "MSI App Player", "HD-Frontend", "BlueStacks" };

        public static List<Process> Find()
        {
            var list = new List<Process>();
            foreach (var p in Process.GetProcesses())
            {
                try
                {
                    string n = p.ProcessName;
                    bool byName = Names.Any(x => n.IndexOf(x, StringComparison.OrdinalIgnoreCase) >= 0);
                    bool byTitle = (p.MainWindowTitle ?? "").IndexOf("MSI App Player", StringComparison.OrdinalIgnoreCase) >= 0;
                    if (byName || byTitle) list.Add(p);
                }
                catch { }
            }
            return list;
        }
    }

    public static class Hw
    {
        public static string Query(string cls, string prop)
        {
            try
            {
                using (var s = new ManagementObjectSearcher("SELECT " + prop + " FROM " + cls))
                    foreach (ManagementBaseObject o in s.Get()) return Convert.ToString(o[prop]);
            }
            catch { }
            return "Unknown";
        }
        public static string Gpu() { return Query("Win32_VideoController", "Name"); }
        public static string Cpu() { return Query("Win32_Processor", "Name"); }
    }

    // ---------- Windows power plan (reversible) ----------
    public static class Power
    {
        public const string HighPerformance = "8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c";

        private static string Run(string args)
        {
            var psi = new ProcessStartInfo("powercfg", args)
            { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true };
            using (var p = Process.Start(psi))
            {
                string o = p.StandardOutput.ReadToEnd();
                p.WaitForExit(5000);
                return o;
            }
        }

        public static string Active()
        {
            var m = Regex.Match(Run("/getactivescheme"), @"[0-9a-fA-F]{8}(-[0-9a-fA-F]{4}){3}-[0-9a-fA-F]{12}");
            return m.Success ? m.Value : null;
        }
        public static bool HighAvailable() { return Run("/list").IndexOf(HighPerformance, StringComparison.OrdinalIgnoreCase) >= 0; }
        public static bool Set(string guid)
        {
            Run("/setactive " + guid);
            return string.Equals(Active(), guid, StringComparison.OrdinalIgnoreCase);
        }
    }

    // ---------- Optimizer: only safe, reversible actions. Never kills anything. ----------
    public static class Booster
    {
        private static readonly string[] NeverTrim =
        {
            "system", "idle", "registry", "smss", "csrss", "wininit", "winlogon", "services", "lsass",
            "dwm", "explorer", "msmpeng", "fpsglitche", "memory compression"
        };

        public static List<string> Apply(AppSettings s, RestoreState st)
        {
            var r = new List<string>();
            var emu = Emulator.Find();
            var emuIds = new HashSet<int>(emu.Select(p => p.Id));
            r.Add(emu.Count > 0 ? "MSI App Player detected (" + emu.Count + " process(es))."
                                : "MSI App Player not detected: only power/memory steps were applied.");

            if (s.SwitchPowerPlan)
            {
                try
                {
                    string cur = Power.Active();
                    if (st.PowerPlanGuid == null) st.PowerPlanGuid = cur;
                    if (string.Equals(cur, Power.HighPerformance, StringComparison.OrdinalIgnoreCase))
                        r.Add("Power plan already High performance.");
                    else if (!Power.HighAvailable())
                        r.Add("High performance power plan not available on this PC (skipped).");
                    else
                        r.Add(Power.Set(Power.HighPerformance) ? "Power plan switched to High performance (previous plan saved)."
                                                               : "Could not change the power plan.");
                }
                catch (Exception e) { r.Add("Power plan step failed: " + e.Message); }
            }

            if (s.RaiseEmulatorPriority)
            {
                int n = 0;
                foreach (var p in emu)
                {
                    try
                    {
                        if (!st.Priorities.ContainsKey(p.Id)) st.Priorities[p.Id] = p.PriorityClass.ToString();
                        if (p.PriorityClass != ProcessPriorityClass.High) { p.PriorityClass = ProcessPriorityClass.High; n++; }
                    }
                    catch { }
                }
                r.Add("Emulator process priority set to High for " + n + " process(es) (original values saved).");
            }

            Store.Save("restore.json", st);

            foreach (var name in s.ApprovedApps)
            {
                foreach (var p in Process.GetProcessesByName(name))
                {
                    try
                    {
                        if (emuIds.Contains(p.Id) || p.MainWindowHandle == IntPtr.Zero) continue;
                        p.CloseMainWindow();               // polite close request, never a kill
                        r.Add(p.WaitForExit(4000) ? "Closed approved app: " + name
                                                  : "Asked " + name + " to close; it is still running (not force-killed).");
                    }
                    catch { }
                }
            }

            if (s.TrimMemory)
            {
                long before = (long)Native.Memory().ullAvailPhys;
                int n = 0;
                foreach (var p in Process.GetProcesses())
                {
                    try
                    {
                        if (emuIds.Contains(p.Id) || p.Id == Process.GetCurrentProcess().Id) continue;
                        if (NeverTrim.Contains(p.ProcessName.ToLowerInvariant())) continue;
                        if (Native.EmptyWorkingSet(p.Handle)) n++;
                    }
                    catch { }
                }
                System.Threading.Thread.Sleep(600);
                long freed = (long)Native.Memory().ullAvailPhys - before;
                r.Add("Memory working sets trimmed on " + n + " processes; available RAM change: " +
                      (freed / 1048576) + " MB (pages are reloaded on demand, so the gain is temporary).");
            }
            return r;
        }

        public static List<string> Restore(RestoreState st)
        {
            var r = new List<string>();
            try
            {
                if (!string.IsNullOrEmpty(st.PowerPlanGuid))
                {
                    r.Add(Power.Set(st.PowerPlanGuid) ? "Power plan restored." : "Could not restore power plan.");
                    st.PowerPlanGuid = null;
                }
            }
            catch (Exception e) { r.Add("Power restore failed: " + e.Message); }

            foreach (var kv in st.Priorities.ToList())
            {
                try
                {
                    var p = Process.GetProcessById(kv.Key);
                    p.PriorityClass = (ProcessPriorityClass)Enum.Parse(typeof(ProcessPriorityClass), kv.Value);
                }
                catch { }
            }
            if (st.Priorities.Count > 0) r.Add("Process priorities restored.");
            st.Priorities.Clear();
            Store.Save("restore.json", st);
            return r;
        }
    }
}
