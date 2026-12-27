using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Threading;
using Microsoft.Win32;

public class LumenTaskbarGlass : IDisposable
{
    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TOOLWINDOW = 0x00000080;
    private const uint MONITOR_DEFAULTTOPRIMARY = 1;
    private const uint MONITOR_DEFAULTTONEAREST = 2;
    private const uint MONITORINFOF_PRIMARY = 1;
    private const int DWMWA_EXTENDED_FRAME_BOUNDS = 9;
    private const int DWMWA_CLOAKED = 14;

    private static readonly DateTime UnixEpoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    public const string TransparentBrush = "<SolidColorBrush Color=\"Transparent\"/>";
    public const string GlassBg = "<WindhawkBlur BlurAmount=\"14\" TintColor=\"#182438\" TintOpacity=\"0.28\" FallbackColor=\"#FF252D3C\" />";
    private const string PanelEdge = "<LinearGradientBrush StartPoint=\"0,0\" EndPoint=\"0,1\"><GradientStop Color=\"#54FFFFFF\" Offset=\"0\"/><GradientStop Color=\"#20E7F6FF\" Offset=\"0.45\"/><GradientStop Color=\"#32D5EDFF\" Offset=\"1\"/></LinearGradientBrush>";
    public const string TrayBg = "<WindhawkBlur BlurAmount=\"12\" TintColor=\"#182438\" TintOpacity=\"0.30\" FallbackColor=\"#FF252D3C\" />";
    public const string SearchGlassBg = "<WindhawkBlur BlurAmount=\"16\" TintColor=\"#141F32\" TintOpacity=\"0.38\" FallbackColor=\"#FF252D3C\" />";
    public const string GlassEdge = "<LinearGradientBrush StartPoint=\"0,0\" EndPoint=\"0.35,1\"><GradientStop Color=\"#A6FFFFFF\" Offset=\"0\"/><GradientStop Color=\"#38E7F6FF\" Offset=\"0.32\"/><GradientStop Color=\"#24FFFFFF\" Offset=\"0.8\"/><GradientStop Color=\"#65D5EDFF\" Offset=\"1\"/></LinearGradientBrush>";
    public const string GlassHoverEdge = "<LinearGradientBrush StartPoint=\"0,0\" EndPoint=\"1,1\"><GradientStop Color=\"#E8FFFFFF\" Offset=\"0\"/><GradientStop Color=\"#CC9DE8FF\" Offset=\"0.5\"/><GradientStop Color=\"#E0FFFFFF\" Offset=\"1\"/></LinearGradientBrush>";
    public const string TopStroke = "<LinearGradientBrush StartPoint=\"0,0\" EndPoint=\"1,0\"><GradientStop Color=\"#24FFFFFF\" Offset=\"0\"/><GradientStop Color=\"#62E6F5FF\" Offset=\"0.5\"/><GradientStop Color=\"#24FFFFFF\" Offset=\"1\"/></LinearGradientBrush>";
    public const string SearchPillBg = "<SolidColorBrush Color=\"#26FFFFFF\"/>";
    public const string SearchPillHoverBg = "<SolidColorBrush Color=\"#34FFFFFF\"/>";
    public const string SearchPillFocusBg = "<SolidColorBrush Color=\"#2EFFFFFF\"/>";
    public const string SearchPillEdge = "<LinearGradientBrush StartPoint=\"0,0\" EndPoint=\"0.35,1\"><GradientStop Color=\"#8CE6F5FF\" Offset=\"0\"/><GradientStop Color=\"#38FFFFFF\" Offset=\"0.45\"/><GradientStop Color=\"#58C8EAFF\" Offset=\"1\"/></LinearGradientBrush>";
    private const string SearchHostExe = "SearchHost.exe";

    private static readonly HashSet<string> ShellClasses = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "Progman",
        "WorkerW",
        "Shell_TrayWnd",
        "Shell_SecondaryTrayWnd",
        "Windows.UI.Core.CoreWindow",
        "DummyDWMListenerWindow",
        "EdgeUiInputTopWndClass",
        "ForegroundStaging"
    };

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);
    private delegate bool MonitorEnumProc(IntPtr hMonitor, IntPtr hdcMonitor, IntPtr lprcMonitor, IntPtr dwData);

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int L, T, R, B; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc cb, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr lprcClip, MonitorEnumProc lpfnEnum, IntPtr dwData);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool IsZoomed(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromPoint(POINT pt, uint dwFlags);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

    [DllImport("user32.dll")]
    private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attr, out int value, int size);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attr, out RECT value, int size);

    private readonly LumenSettings _settings;
    private readonly DispatcherTimer _timer;
    private readonly WindowEventCallback _windowEvent;
    private readonly List<IntPtr> _eventHooks = new List<IntPtr>();
    private static readonly TimeSpan FastCheck = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan IdleCheck = TimeSpan.FromSeconds(4);
    private delegate void WindowEventCallback(IntPtr hook, uint kind, IntPtr hwnd, int obj, int child, uint thread, uint time);
    [DllImport("user32.dll")]
    private static extern IntPtr SetWinEventHook(uint first, uint last, IntPtr module, WindowEventCallback callback, uint pid, uint thread, uint flags);
    [DllImport("user32.dll")]
    private static extern bool UnhookWinEvent(IntPtr hook);
    [DllImport("user32.dll")]
    private static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);
    private readonly string _taskbarIni;
    private readonly string _notifIni;
    private readonly string _engineIni;
    private readonly string _windhawkExe;
    private readonly uint _currentPid;
    private bool? _lastPrimaryMax;
    private bool? _lastSecondaryMax;
    private long _lastTs;
    private bool _disposed;

    public bool? LastMaximizedState { get { return _lastPrimaryMax; } }

    private static Dictionary<string, string> ReadStorage(string path)
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        bool inStorage = false;
        foreach (string raw in File.ReadLines(path))
        {
            string line = raw.Trim();
            if (line.StartsWith("["))
                inStorage = line.Equals("[Storage]", StringComparison.OrdinalIgnoreCase);
            int separator = line.IndexOf('=');
            if (inStorage && separator > 0)
                values[line.Substring(0, separator).Trim()] = line.Substring(separator + 1).Trim().Trim('"');
        }
        return values;
    }

    private static string StoragePath(string root, string value)
    {
        string path = Environment.ExpandEnvironmentVariables(value);
        return Path.GetFullPath(Path.Combine(root, path));
    }

    private static string FindSystemWindhawkRoot()
    {
        try
        {
            string[] regChecks = new string[]
            {
                @"SOFTWARE\Windhawk",
                @"Software\Windhawk",
                @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Windhawk",
                @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\Windhawk",
                @"Software\Microsoft\Windows\CurrentVersion\Uninstall\Windhawk"
            };
            RegistryKey[] hives = new RegistryKey[]
            {
                Registry.LocalMachine,
                Registry.CurrentUser,
                Registry.LocalMachine,
                Registry.LocalMachine,
                Registry.CurrentUser
            };
            for (int i = 0; i < regChecks.Length; i++)
            {
                try
                {
                    using (var key = hives[i].OpenSubKey(regChecks[i]))
                    {
                        if (key == null) continue;
                        string loc = key.GetValue("InstallLocation") as string;
                        if (string.IsNullOrWhiteSpace(loc))
                        {
                            string uninst = key.GetValue("UninstallString") as string;
                            if (!string.IsNullOrWhiteSpace(uninst))
                            {
                                string cleaned = uninst.Trim().Trim('"');
                                int exeIdx = cleaned.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
                                if (exeIdx > 0) cleaned = cleaned.Substring(0, exeIdx + 4).Trim().Trim('"');
                                loc = Path.GetDirectoryName(cleaned);
                            }
                        }
                        if (!string.IsNullOrWhiteSpace(loc) && File.Exists(Path.Combine(loc.Trim().Trim('"'), "windhawk.exe")))
                            return Path.GetFullPath(loc.Trim().Trim('"'));
                    }
                }
                catch { }
            }
        }
        catch { }

        string[] fallbacks = new string[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Windhawk"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Windhawk")
        };
        foreach (string dir in fallbacks)
        {
            if (!string.IsNullOrEmpty(dir) && File.Exists(Path.Combine(dir, "windhawk.exe")))
                return Path.GetFullPath(dir);
        }
        return null;
    }

    // A null root disables integration. A null engine alone means Windhawk owns
    // its settings (installed edition), so START must not write portable INIs.
    internal static string ResolveWindhawkRoot(string appDir, out string engine)
    {
        engine = null;
        string marker = Path.Combine(appDir, "windhawk-path.txt");
        string root = Path.Combine(appDir, "Windhawk");
        if (File.Exists(marker))
        {
            root = File.ReadAllText(marker).Trim().Trim('\uFEFF', '"');
            if (root.Equals("disabled", StringComparison.OrdinalIgnoreCase)) return null;
            if (root.Length < 3 || !char.IsLetter(root[0]) || root[1] != ':' ||
                (root[2] != '\\' && root[2] != '/')) return null;
            root = Path.GetFullPath(root);
        }
        else if (!File.Exists(Path.Combine(root, "windhawk.exe")))
        {
            root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Windhawk");
            if (!File.Exists(Path.Combine(root, "windhawk.exe")))
            {
                string sysRoot = FindSystemWindhawkRoot();
                if (sysRoot == null) return null;
                root = sysRoot;
            }
        }

        if (!File.Exists(Path.Combine(root, "windhawk.exe"))) return null;
        string config = Path.Combine(root, "windhawk.ini");
        if (!File.Exists(config))
        {
            string legacy = Path.Combine(root, @"AppData\Engine");
            if (!Directory.Exists(legacy)) return null;
            engine = legacy;
            return root;
        }

        var storage = ReadStorage(config);
        string value;
        if (!storage.TryGetValue("Portable", out value) || value != "1") return root;
        string dataDir = storage.TryGetValue("AppDataPath", out value) ? value : "AppData";
        string portableEngine = Path.Combine(StoragePath(root, dataDir), "Engine");
        if (storage.TryGetValue("EnginePath", out value))
        {
            string engineDir = StoragePath(root, value);
            string engineConfig = Path.Combine(engineDir, "engine.ini");
            if (File.Exists(engineConfig))
            {
                var engineStorage = ReadStorage(engineConfig);
                if (engineStorage.TryGetValue("Portable", out value) && value != "1") return root;
                if (engineStorage.TryGetValue("AppDataPath", out value))
                    portableEngine = StoragePath(engineDir, value);
            }
        }
        engine = portableEngine;
        return root;
    }

    public LumenTaskbarGlass(Dispatcher dispatcher, LumenSettings settings)
    {
        _settings = settings;
        _currentPid = (uint)Process.GetCurrentProcess().Id;
        try
        {
            string engineDir;
            string root = ResolveWindhawkRoot(AppDomain.CurrentDomain.BaseDirectory, out engineDir);
            if (root != null) _windhawkExe = Path.Combine(root, "windhawk.exe");
            if (engineDir != null)
            {
                string modsDir = Path.Combine(engineDir, "Mods");
                _engineIni = Path.Combine(engineDir, "settings.ini");
                _taskbarIni = Path.Combine(modsDir, "windows-11-taskbar-styler.ini");
                _notifIni = Path.Combine(modsDir, "windows-11-notification-center-styler.ini");
            }
        }
        catch (Exception ex)
        {
            Trace.WriteLine(ex);
        }

        _timer = new DispatcherTimer(DispatcherPriority.Background, dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(300)
        };
        _windowEvent = WindowChanged;
        _timer.Tick += delegate
        {
            if (_eventHooks.Count != 0 && _timer.Interval != IdleCheck) _timer.Interval = IdleCheck;
            Poll(false);
        };

        ApplyEnabledState();
    }

    // Out-of-context events arrive on the registering WPF thread. Keep the
    // first deadline during resize bursts so dragging cannot starve updates.
    private void WindowChanged(IntPtr hook, uint kind, IntPtr hwnd, int obj, int child, uint thread, uint time)
    {
        if (_disposed || obj != 0 || child != 0 || hwnd == IntPtr.Zero ||
            !_timer.IsEnabled || _timer.Interval == FastCheck) return;
        if (kind >= 0x8000)
        {
            IntPtr root = GetAncestor(hwnd, 2);
            // A closing top-level window may already be gone at delivery.
            if (root != hwnd && !(kind == 0x8003 && root == IntPtr.Zero)) return;
        }
        _timer.Interval = FastCheck;
    }

    private bool Watch(uint first, uint last)
    {
        const uint skipOwnProcess = 2;
        IntPtr hook = SetWinEventHook(first, last, IntPtr.Zero, _windowEvent, 0, 0, skipOwnProcess);
        if (hook == IntPtr.Zero) return false;
        _eventHooks.Add(hook);
        return true;
    }

    private void StopWatching()
    {
        _timer.Stop();
        foreach (IntPtr hook in _eventHooks) UnhookWinEvent(hook);
        _eventHooks.Clear();
    }

    private void EnsureWindhawkRunning()
    {
        try
        {
            if (string.IsNullOrEmpty(_windhawkExe) || !File.Exists(_windhawkExe)) return;
            if (Process.GetProcessesByName("windhawk").Length > 0) return;
            var psi = new ProcessStartInfo(_windhawkExe, "-tray-only")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden,
                WorkingDirectory = Path.GetDirectoryName(_windhawkExe)
            };
            Process.Start(psi);
        }
        catch { }
    }

    private bool _pendingNotification;
    private DateTime _nextCheck;

    public void ApplyEnabledState()
    {
        if (_disposed) return;
        if (!_settings.DynamicTaskbarGlass || !File.Exists(_windhawkExe))
        {
            StopWatching();
            return;
        }
        if (_engineIni == null)
        {
            EnsureWindhawkRunning();
            return;
        }
        if (_timer.IsEnabled || (!File.Exists(_taskbarIni) && !File.Exists(_notifIni))) return;
        EnsureWindhawkRunning();
        _lastPrimaryMax = _lastSecondaryMax = null;
        _nextCheck = DateTime.MinValue;
        // Foreground, minimize/restore, show/hide, location and desktop cloaking.
        if (Watch(3, 3) && Watch(0x16, 0x17) && Watch(0x8002, 0x8003) &&
            Watch(0x800B, 0x800B) && Watch(0x8017, 0x8018))
            _timer.Interval = IdleCheck;
        else
        {
            StopWatching();
            _timer.Interval = TimeSpan.FromMilliseconds(300);
        }
        _timer.Start();
        Poll(true);
    }

    private void Poll(bool updateNotif)
    {
        if (_disposed || !_settings.DynamicTaskbarGlass || DateTime.UtcNow < _nextCheck) return;
        try
        {
            if (!File.Exists(_windhawkExe))
            {
                StopWatching();
                return;
            }
            _pendingNotification |= updateNotif;
            if (_pendingNotification)
            {
                if (File.Exists(_notifIni))
                {
                    long timestamp = NextTimestamp();
                    UpdateConfig(_notifIni, ini => BuildNotificationIniContent(ini, timestamp));
                    if (File.Exists(_engineIni))
                        UpdateConfig(_engineIni, ini => EnsureEngineInclude(ini, SearchHostExe));
                }
                _pendingNotification = false;
            }
            if (!File.Exists(_taskbarIni))
            {
                StopWatching();
                return;
            }
            bool pMax, sMax;
            GetMonitorMaximizedStates(_currentPid, out pMax, out sMax);
            if (_lastPrimaryMax == pMax && _lastSecondaryMax == sMax) return;
            long ts = NextTimestamp();
            UpdateConfig(_taskbarIni, ini => BuildTaskbarIniContent(ini, pMax, sMax, ts));
            _lastPrimaryMax = pMax;
            _lastSecondaryMax = sMax;
        }
        catch (Exception ex)
        {
            Trace.WriteLine(ex);
            _nextCheck = DateTime.UtcNow.AddSeconds(10);
        }
    }

    public static bool HasMaximizedWindowOnPrimaryMonitor()
    {
        bool pMax, sMax;
        GetMonitorMaximizedStates((uint)Process.GetCurrentProcess().Id, out pMax, out sMax);
        return pMax;
    }

    public static void GetMonitorMaximizedStates(out bool primaryMaximized, out bool secondaryMaximized)
    {
        GetMonitorMaximizedStates((uint)Process.GetCurrentProcess().Id, out primaryMaximized, out secondaryMaximized);
    }

    private static void GetMonitorMaximizedStates(uint skipPid, out bool primaryMaximized, out bool secondaryMaximized)
    {
        primaryMaximized = false;
        secondaryMaximized = false;

        var monitors = new Dictionary<IntPtr, MONITORINFO>();
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, delegate(IntPtr hMon, IntPtr hdc, IntPtr lprc, IntPtr data)
        {
            var info = new MONITORINFO { cbSize = Marshal.SizeOf(typeof(MONITORINFO)) };
            if (GetMonitorInfo(hMon, ref info))
            {
                monitors[hMon] = info;
            }
            return true;
        }, IntPtr.Zero);

        if (monitors.Count == 0) return;

        bool hasSecondary = false;
        foreach (var kv in monitors)
        {
            if ((kv.Value.dwFlags & MONITORINFOF_PRIMARY) == 0)
            {
                hasSecondary = true;
                break;
            }
        }

        bool foundPrimary = false;
        bool foundSecondary = false;

        EnumWindows(delegate(IntPtr h, IntPtr lp)
        {
            if (!IsWindowVisible(h) || IsIconic(h)) return true;

            uint pid;
            GetWindowThreadProcessId(h, out pid);
            if (pid == skipPid) return true;

            int exStyle = GetWindowLong(h, GWL_EXSTYLE);
            if ((exStyle & WS_EX_TOOLWINDOW) != 0) return true;

            int cloaked;
            if (DwmGetWindowAttribute(h, DWMWA_CLOAKED, out cloaked, 4) == 0 && cloaked != 0) return true;

            var cls = new StringBuilder(128);
            GetClassName(h, cls, cls.Capacity);
            if (ShellClasses.Contains(cls.ToString())) return true;

            IntPtr hMon = MonitorFromWindow(h, MONITOR_DEFAULTTONEAREST);
            MONITORINFO mi;
            if (!monitors.TryGetValue(hMon, out mi)) return true;

            bool isPrimary = (mi.dwFlags & MONITORINFOF_PRIMARY) != 0;
            if (isPrimary && foundPrimary) return true;
            if (!isPrimary && foundSecondary) return true;

            bool isMax = IsZoomed(h);
            if (!isMax)
            {
                int workW = mi.rcWork.R - mi.rcWork.L;
                int workH = mi.rcWork.B - mi.rcWork.T;
                if (workW > 0 && workH > 0)
                {
                    RECT bounds;
                    if (GetWindowRect(h, out bounds))
                    {
                        int bw = bounds.R - bounds.L;
                        int bh = bounds.B - bounds.T;
                        if (bw >= workW * 0.95 && bh >= workH * 0.95)
                        {
                            isMax = true;
                        }
                    }
                }
            }

            if (isMax)
            {
                if (isPrimary) foundPrimary = true;
                else foundSecondary = true;
            }

            if (foundPrimary && (!hasSecondary || foundSecondary))
            {
                return false;
            }
            return true;
        }, IntPtr.Zero);

        primaryMaximized = foundPrimary;
        secondaryMaximized = foundSecondary;
    }

    // Only update the two dynamic rules if they still have START's values.
    // Keep foreign targets, user edits, comments and unrelated sections verbatim.
    private static string MergeStyles(string existing, List<string> defaults, long changeTime, bool notification)
    {
        string original = existing ?? "";
        string newline = original.Contains("\r\n") || !original.Contains("\n") ? "\r\n" : "\n";
        var lines = original.Replace("\r\n", "\n").Split('\n').ToList();
        if (lines.Last() == "") lines.RemoveAt(lines.Count - 1);
        int mod = lines.FindIndex(x => x.Trim().Equals("[Mod]", StringComparison.OrdinalIgnoreCase));
        if (mod < 0) lines.Insert(0, "[Mod]");
        int settings = lines.FindIndex(x => x.Trim().Equals("[Settings]", StringComparison.OrdinalIgnoreCase));
        if (settings < 0)
        {
            lines.Add("");
            lines.Add("[Settings]");
            settings = lines.Count - 1;
        }
        int end = SectionEnd(lines, settings);
        var body = lines.GetRange(settings + 1, end - settings - 1);
        if (body.Any(x => x.Trim().StartsWith("theme=", StringComparison.OrdinalIgnoreCase) && x.Trim().Length > 6))
            return original;
        if (!body.Any(x => x.TrimStart().StartsWith("controlStyles[", StringComparison.OrdinalIgnoreCase)))
        {
            bool hasResources = body.Any(x => x.TrimStart().StartsWith("themeResourceVariables[", StringComparison.OrdinalIgnoreCase));
            lines.InsertRange(end, defaults.Where(x => x.StartsWith("controlStyles[") ||
                (!hasResources && x.StartsWith("themeResourceVariables["))));
        }
        else if (!notification)
        {
            int fill = body.IndexOf(defaults[0]);
            if (fill < 0) return original;
            // Match a complete known variant, including any optional stroke.
            var previous = new List<string>();
            for (int state = 0; state < 4; state++)
            {
                previous = DynamicRules((state & 1) != 0, (state & 2) != 0);
                if (body.Skip(fill).Take(previous.Count).SequenceEqual(previous)) break;
                previous.Clear();
            }
            if (previous.Count == 0 || body.Count(x => x.StartsWith("controlStyles[0].") ||
                    x.StartsWith("controlStyles[1].")) != previous.Count) return original;
            int offset = settings + 1 + fill;
            lines.RemoveRange(offset, previous.Count);
            lines.InsertRange(offset, defaults.TakeWhile(x => !x.StartsWith("controlStyles[2]")));
        }
        mod = lines.FindIndex(x => x.Trim().Equals("[Mod]", StringComparison.OrdinalIgnoreCase));
        if (notification)
        {
            if (body.Any(x => x.TrimStart().StartsWith("controlStyles[", StringComparison.OrdinalIgnoreCase)) &&
                !body.Contains(defaults[0])) return original;
            int count = SectionEnd(lines, mod) - mod;
            var header = lines.GetRange(mod, count);
            EnsureIncludeInHeader(header, SearchHostExe);
            lines.RemoveRange(mod, count);
            lines.InsertRange(mod, header);
        }
        if (string.Join(newline, lines).TrimEnd('\n', '\r') == original.TrimEnd('\n', '\r')) return original;
        int index = lines.FindIndex(mod + 1, SectionEnd(lines, mod) - mod - 1,
            x => x.TrimStart().StartsWith("SettingsChangeTime=", StringComparison.OrdinalIgnoreCase));
        string stamp = "SettingsChangeTime=" + changeTime;
        if (index < 0) lines.Insert(mod + 1, stamp);
        else lines[index] = stamp;
        return string.Join(newline, lines) + newline;
    }

    private static int SectionEnd(List<string> lines, int section)
    {
        int next = lines.FindIndex(section + 1, x => x.TrimStart().StartsWith("["));
        return next == -1 ? lines.Count : next;
    }

    private static List<string> DynamicRules(bool primaryMaximized, bool secondaryMaximized)
    {
        var lines = new List<string>();
        lines.Add("controlStyles[0].target=Taskbar.TaskbarFrame > Grid#RootGrid > Taskbar.TaskbarBackground > Grid > Rectangle#BackgroundFill");
        if (primaryMaximized && secondaryMaximized)
        {
            lines.Add("controlStyles[0].styles[0]=Fill:=" + GlassBg);
        }
        else if (!primaryMaximized && !secondaryMaximized)
        {
            lines.Add("controlStyles[0].styles[0]=Fill:=" + TransparentBrush);
        }
        else if (primaryMaximized)
        {
            lines.Add("controlStyles[0].styles[0]=Fill:={{isPrimaryMonitor?`" + GlassBg + "`:`" + TransparentBrush + "`}}");
        }
        else
        {
            lines.Add("controlStyles[0].styles[0]=Fill:={{isPrimaryMonitor?`" + TransparentBrush + "`:`" + GlassBg + "`}}");
        }

        lines.Add("controlStyles[1].target=Rectangle#BackgroundStroke");
        if (primaryMaximized && secondaryMaximized)
        {
            lines.Add("controlStyles[1].styles[0]=Visibility=Visible");
            lines.Add("controlStyles[1].styles[1]=Fill:=" + TopStroke);
        }
        else if (!primaryMaximized && !secondaryMaximized)
        {
            lines.Add("controlStyles[1].styles[0]=Visibility=Collapsed");
        }
        else if (primaryMaximized)
        {
            lines.Add("controlStyles[1].styles[0]=Visibility={{isPrimaryMonitor?`Visible`:`Collapsed`}}");
            lines.Add("controlStyles[1].styles[1]=Fill:=" + TopStroke);
        }
        else
        {
            lines.Add("controlStyles[1].styles[0]=Visibility={{isPrimaryMonitor?`Collapsed`:`Visible`}}");
            lines.Add("controlStyles[1].styles[1]=Fill:=" + TopStroke);
        }

        return lines;
    }

    public static string BuildTaskbarIniContent(string existingIni, bool maximized, long changeTime)
    {
        return BuildTaskbarIniContent(existingIni, maximized, maximized, changeTime);
    }

    public static string BuildTaskbarIniContent(string existingIni, bool primaryMaximized, bool secondaryMaximized, long changeTime)
    {
        var lines = DynamicRules(primaryMaximized, secondaryMaximized);
        lines.Add("controlStyles[2].target=Border#OverflowFlyoutBackgroundBorder");
        lines.Add("controlStyles[2].styles[0]=Background:=" + TrayBg);
        lines.Add("controlStyles[2].styles[1]=BorderBrush:=" + GlassEdge);
        lines.Add("controlStyles[2].styles[2]=BorderThickness=1");
        lines.Add("controlStyles[2].styles[3]=CornerRadius=15");

        lines.Add("controlStyles[3].target=Taskbar.TaskbarBackground#HoverFlyoutBackgroundControl > Grid > Rectangle#BackgroundFill");
        lines.Add("controlStyles[3].styles[0]=Fill:=" + TrayBg);

        lines.Add("controlStyles[4].target=Grid#HoverFlyoutGrid > Border#HoverFlyoutBackground");
        lines.Add("controlStyles[4].styles[0]=Background:=<SolidColorBrush Color=\"Transparent\"/>");
        lines.Add("controlStyles[4].styles[1]=BorderBrush:=" + GlassEdge);
        lines.Add("controlStyles[4].styles[2]=BorderThickness=1");
        lines.Add("controlStyles[4].styles[3]=CornerRadius=14");

        lines.Add("controlStyles[5].target=WindowsInternal.ComposableShell.Experiences.Switcher.VirtualDesktopBarElement > Grid#GridElement > Border#VirtualDesktopSwitcherBackground, WindowsInternal.ComposableShell.Experiences.Switcher.VirtualDesktopBarElement > Grid > Border");
        lines.Add("controlStyles[5].styles[0]=Background:=" + TrayBg);
        lines.Add("controlStyles[5].styles[1]=BorderBrush:=" + GlassEdge);
        lines.Add("controlStyles[5].styles[2]=BorderThickness=1");
        lines.Add("controlStyles[5].styles[3]=CornerRadius=15");

        lines.Add("controlStyles[6].target=Border#VirtualDesktopBarBackground, Border#VirtualDesktopSwitcherBackground");
        lines.Add("controlStyles[6].styles[0]=Background:=" + TrayBg);
        lines.Add("controlStyles[6].styles[1]=BorderBrush:=" + GlassEdge);
        lines.Add("controlStyles[6].styles[2]=BorderThickness=1");
        lines.Add("controlStyles[6].styles[3]=CornerRadius=15");

        lines.Add("controlStyles[7].target=Windows.UI.Xaml.Controls.ToolTip > Windows.UI.Xaml.Controls.ContentPresenter#LayoutRoot");
        lines.Add("controlStyles[7].styles[0]=Background:=" + TrayBg);
        lines.Add("controlStyles[7].styles[1]=BorderBrush:=" + GlassEdge);
        lines.Add("controlStyles[7].styles[2]=BorderThickness=1");
        lines.Add("controlStyles[7].styles[3]=CornerRadius=10");
        lines.Add("controlStyles[7].styles[4]=Foreground=#FFF7FBFF");

        lines.Add("controlStyles[8].target=Windows.UI.Xaml.Controls.ToolTip");
        lines.Add("controlStyles[8].styles[0]=RequestedTheme=2");
        lines.Add("controlStyles[8].styles[1]=Foreground=#FFF7FBFF");

        lines.Add("controlStyles[9].target=WindowsInternal.ComposableShell.Experiences.Switcher.VirtualDesktopElementThemed > Grid#MainGrid > Border#MainBorder, WindowsInternal.ComposableShell.Experiences.Switcher.NewVirtualDesktopElementThemed#NewVirtualDesktopButtonThemed > Grid#MainGrid > Border#MainBorder");
        lines.Add("controlStyles[9].styles[0]=Background:=<SolidColorBrush Color=\"#20FFFFFF\"/>");
        lines.Add("controlStyles[9].styles[1]=CornerRadius=10");

        lines.Add("controlStyles[10].target=TextBlock#VirtualDesktopNameBlock");
        lines.Add("controlStyles[10].styles[0]=Foreground=#FFF7FBFF");

        lines.Add("controlStyles[11].target=WindowsInternal.ComposableShell.Experiences.Switcher.DynamicFlowPanel#DFCPanel > WindowsInternal.ComposableShell.Experiences.Switcher.SwitchItemListViewItem > Grid#Root@CommonStates > Border#BackgroundBorder");
        lines.Add("controlStyles[11].styles[0]=Background:=" + TrayBg);
        lines.Add("controlStyles[11].styles[1]=CornerRadius=14,14,12,12");
        lines.Add("controlStyles[11].styles[2]=BorderThickness=1");
        lines.Add("controlStyles[11].styles[3]=BorderBrush@Normal:=" + GlassEdge);
        lines.Add("controlStyles[11].styles[4]=BorderBrush@PointerOver:=" + GlassHoverEdge);

        lines.Add("controlStyles[12].target=WindowsInternal.ComposableShell.Experiences.Switcher.SwitchItemElement > Grid#RootGrid > Grid#TitleGrid > TextBlock#DisplayName");
        lines.Add("controlStyles[12].styles[0]=Foreground=#FFF7FBFF");

        lines.Add("controlStyles[13].target=WindowsInternal.ComposableShell.Experiences.Switcher.SwitchItemElement > Grid#RootGrid > WindowsInternal.ComposableShell.Experiences.Switcher.SwitchItemThumbnailButton#ThumbnailHost > Grid#RootGrid");
        lines.Add("controlStyles[13].styles[0]=CornerRadius=10");

        lines.Add("controlStyles[14].target=WindowsInternal.ComposableShell.Experiences.Switcher.DynamicFlowPanel#DFCPanel > WindowsInternal.ComposableShell.Experiences.Switcher.SwitchItemListViewItem > Grid#Root > ContentPresenter > WindowsInternal.ComposableShell.Experiences.Switcher.SwitchItemElement > Grid#RootGrid > Grid#TitleGrid > Button#SwitchItemElementCloseButton");
        lines.Add("controlStyles[14].styles[0]=Background:=<SolidColorBrush Color=\"Transparent\"/>");

        lines.Add("controlStyles[15].target=WindowsInternal.ComposableShell.Experiences.Switcher.DynamicFlowPanel#DFCPanel > WindowsInternal.ComposableShell.Experiences.Switcher.SwitchItemListViewItem > Grid#Root > ContentPresenter > WindowsInternal.ComposableShell.Experiences.Switcher.SwitchItemElement > Grid#RootGrid > Grid#TitleGrid > Button#SwitchItemElementCloseButton > ContentPresenter#ContentPresenter");
        lines.Add("controlStyles[15].styles[0]=CornerRadius=8");
        lines.Add("controlStyles[15].styles[1]=Margin=4");

        lines.Add("controlStyles[16].target=WindowsInternal.ComposableShell.Experiences.Switcher.AltTab > Grid#ModalRootGrid > Border#BackgroundElement");
        lines.Add("controlStyles[16].styles[0]=Background:=<SolidColorBrush Color=\"Transparent\"/>");
        lines.Add("controlStyles[16].styles[1]=BorderThickness=0");
        lines.Add("controlStyles[16].styles[2]=CornerRadius=16");

        lines.Add("controlStyles[17].target=WindowsInternal.ComposableShell.Experiences.Switcher.AltTab > Grid#ModalRootGrid > Border#BackgroundElement > WindowsInternal.ComposableShell.Experiences.Switcher.SwitchItemList");
        lines.Add("controlStyles[17].styles[0]=Background:=" + TrayBg);
        lines.Add("controlStyles[17].styles[1]=BorderBrush:=" + GlassEdge);
        lines.Add("controlStyles[17].styles[2]=BorderThickness=1");
        lines.Add("controlStyles[17].styles[3]=CornerRadius=16");

        lines.Add("controlStyles[18].target=WindowsInternal.ComposableShell.Experiences.Switcher.AltTab > Grid#ModalRootGrid > Border#BackgroundElement > WindowsInternal.ComposableShell.Experiences.Switcher.SwitchItemList > Border > ScrollViewer > Border > Grid > ScrollContentPresenter > ItemsPresenter > WindowsInternal.ComposableShell.Experiences.Switcher.DynamicFlowPanel > WindowsInternal.ComposableShell.Experiences.Switcher.SwitchItemListViewItem > Grid#Root@CommonStates > Border#BackgroundBorder");
        lines.Add("controlStyles[18].styles[0]=Background:=<SolidColorBrush Color=\"#20FFFFFF\"/>");
        lines.Add("controlStyles[18].styles[1]=CornerRadius=12");
        lines.Add("controlStyles[18].styles[2]=BorderThickness=1");
        lines.Add("controlStyles[18].styles[3]=BorderBrush@Normal:=" + GlassEdge);
        lines.Add("controlStyles[18].styles[4]=BorderBrush@PointerOver:=" + GlassHoverEdge);

        lines.Add("themeResourceVariables[0]=VirtualDesktopBarBackgroundAcrylicBrushThemed:=" + TrayBg);
        lines.Add("themeResourceVariables[1]=VirtualDesktopBarBackgroundBrushThemed:=" + TrayBg);
        lines.Add("themeResourceVariables[2]=TaskViewTimelineItemTitleBackgroundBrush:=<SolidColorBrush Color=\"Transparent\"/>");
        lines.Add("themeResourceVariables[3]=TaskViewTimelineItemTitleForegroundBrush:=<SolidColorBrush Color=\"#FFF7FBFF\"/>");

        return MergeStyles(existingIni, lines, changeTime, false);
    }

    private static string AppendIncludeValue(string existingValue, string requiredExe)
    {
        var items = new List<string>();
        bool found = false;
        if (!string.IsNullOrEmpty(existingValue))
        {
            string[] parts = existingValue.Split(new char[] { '|' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < parts.Length; i++)
            {
                string part = parts[i].Trim();
                if (part.Length == 0) continue;
                bool dup = false;
                for (int j = 0; j < items.Count; j++)
                {
                    if (string.Equals(items[j], part, StringComparison.OrdinalIgnoreCase))
                    {
                        dup = true;
                        break;
                    }
                }
                if (!dup) items.Add(part);
                if (string.Equals(part, requiredExe, StringComparison.OrdinalIgnoreCase)) found = true;
            }
        }
        if (!found) items.Add(requiredExe);
        return string.Join("|", items.ToArray());
    }

    public static void EnsureIncludeInHeader(List<string> header, string requiredExe)
    {
        for (int i = 0; i < header.Count; i++)
        {
            string line = header[i];
            if (line.StartsWith("Include=", StringComparison.OrdinalIgnoreCase))
            {
                string val = line.Substring("Include=".Length);
                header[i] = "Include=" + AppendIncludeValue(val, requiredExe);
                return;
            }
        }
        int insertAt = header.Count;
        for (int i = 0; i < header.Count; i++)
        {
            if (header[i].StartsWith("SettingsChangeTime=", StringComparison.OrdinalIgnoreCase))
            {
                insertAt = i;
                break;
            }
        }
        header.Insert(insertAt, "Include=" + requiredExe);
    }

    public static string EnsureEngineInclude(string existingIni, string requiredExe)
    {
        if (string.IsNullOrEmpty(existingIni))
        {
            return "[Settings]\r\nInclude=" + requiredExe + "\r\n";
        }
        string[] rawLines = existingIni.Replace("\r\n", "\n").Replace("\r", "\n").Split('\n');
        var lines = new List<string>(rawLines);
        while (lines.Count > 0 && lines[lines.Count - 1].Length == 0)
        {
            lines.RemoveAt(lines.Count - 1);
        }

        int settingsStart = -1;
        int settingsEnd = lines.Count;
        for (int i = 0; i < lines.Count; i++)
        {
            string trimmed = lines[i].Trim();
            if (trimmed.StartsWith("[") && trimmed.EndsWith("]"))
            {
                if (settingsStart == -1)
                {
                    if (string.Equals(trimmed, "[Settings]", StringComparison.OrdinalIgnoreCase))
                    {
                        settingsStart = i;
                    }
                }
                else
                {
                    settingsEnd = i;
                    break;
                }
            }
        }

        if (settingsStart == -1)
        {
            lines.Add("");
            lines.Add("[Settings]");
            lines.Add("Include=" + requiredExe);
        }
        else
        {
            bool updated = false;
            for (int i = settingsStart + 1; i < settingsEnd; i++)
            {
                string trimmed = lines[i].Trim();
                if (trimmed.StartsWith("Include=", StringComparison.OrdinalIgnoreCase))
                {
                    string val = trimmed.Substring("Include=".Length);
                    lines[i] = "Include=" + AppendIncludeValue(val, requiredExe);
                    updated = true;
                    break;
                }
            }
            if (!updated)
            {
                lines.Insert(settingsEnd, "Include=" + requiredExe);
            }
        }

        return string.Join("\r\n", lines.ToArray()) + "\r\n";
    }

    public static string BuildNotificationIniContent(string existingIni, long changeTime)
    {
        var lines = new List<string>();
        string[] targets = new string[]
        {
            "Grid#NotificationCenterGrid",
            "Grid#CalendarCenterGrid",
            "Grid#ControlCenterRegion"
        };
        for (int i = 0; i < targets.Length; i++)
        {
            lines.Add("controlStyles[" + i + "].target=" + targets[i]);
            lines.Add("controlStyles[" + i + "].styles[0]=Background:=" + TrayBg);
            bool isPanel = targets[i] == "Grid#NotificationCenterGrid" || targets[i] == "Grid#CalendarCenterGrid";
            string edge = isPanel ? PanelEdge : GlassEdge;
            lines.Add("controlStyles[" + i + "].styles[1]=BorderBrush:=" + edge);
            lines.Add("controlStyles[" + i + "].styles[2]=BorderThickness=1");
            lines.Add("controlStyles[" + i + "].styles[3]=CornerRadius=" + (isPanel ? "12" : "17"));
        }

        // SearchHost.exe liquid-glass rules (scoped strictly to SearchHost XAML elements)
        lines.Add("controlStyles[3].target=Cortana.UI.Views.TaskbarSearchPage > * > Border#AppBorder, Cortana.UI.Views.TaskbarSearchPage > * > Border#AccentAppBorder");
        lines.Add("controlStyles[3].styles[0]=Background:=" + SearchGlassBg);
        lines.Add("controlStyles[3].styles[1]=BorderBrush:=" + GlassEdge);
        lines.Add("controlStyles[3].styles[2]=BorderThickness=1");
        lines.Add("controlStyles[3].styles[3]=CornerRadius=16");

        lines.Add("controlStyles[4].target=Cortana.UI.Views.TaskbarSearchPage > * > Border#LayerBorder, Cortana.UI.Views.TaskbarSearchPage > * > Border#AccentLayerBorder");
        lines.Add("controlStyles[4].styles[0]=Background:=<SolidColorBrush Color=\"Transparent\"/>");
        lines.Add("controlStyles[4].styles[1]=BorderThickness=0");
        lines.Add("controlStyles[4].styles[2]=CornerRadius=16");

        lines.Add("controlStyles[5].target=Cortana.UI.Views.TaskbarSearchPage > * > Border#dropshadow");
        lines.Add("controlStyles[5].styles[0]=CornerRadius=16");

        lines.Add("controlStyles[6].target=Cortana.UI.Views.TaskbarSearchPage > * > Border#TaskbarSearchBackground");
        lines.Add("controlStyles[6].styles[0]=Background:=" + SearchPillFocusBg);
        lines.Add("controlStyles[6].styles[1]=BorderBrush:=" + SearchPillEdge);
        lines.Add("controlStyles[6].styles[2]=BorderThickness=1");
        lines.Add("controlStyles[6].styles[3]=CornerRadius=18");

        lines.Add("controlStyles[7].target=Cortana.UI.Views.RichSearchBoxControl#SearchBoxControl");
        lines.Add("controlStyles[7].styles[0]=RequestedTheme=2");

        lines.Add("controlStyles[8].target=Cortana.UI.Views.RichSearchBoxControl#SearchBoxControl > * > Cortana.UI.Views.CortanaRichSearchBox#SearchTextBox");
        lines.Add("controlStyles[8].styles[0]=Foreground=#F4F8FF");
        lines.Add("controlStyles[8].styles[1]=Background:=<SolidColorBrush Color=\"Transparent\"/>");
        lines.Add("controlStyles[8].styles[2]=BorderBrush:=<SolidColorBrush Color=\"Transparent\"/>");

        lines.Add("controlStyles[9].target=Cortana.UI.Views.RichSearchBoxControl#SearchBoxControl > * > Border#BorderElement");
        lines.Add("controlStyles[9].styles[0]=Background:=<SolidColorBrush Color=\"Transparent\"/>");
        lines.Add("controlStyles[9].styles[1]=BorderBrush:=<SolidColorBrush Color=\"Transparent\"/>");

        lines.Add("controlStyles[10].target=Cortana.UI.Views.RichSearchBoxControl#SearchBoxControl > * > FontIcon#SearchGlyph, Cortana.UI.Views.RichSearchBoxControl#SearchBoxControl > * > TextBlock#SearchGlyph");
        lines.Add("controlStyles[10].styles[0]=Foreground=#E6F2FF");

        lines.Add("controlStyles[11].target=Cortana.UI.Views.RichSearchBoxControl#SearchBoxControl > * > ContentControl#PlaceholderTextContentPresenter");
        lines.Add("controlStyles[11].styles[0]=Foreground=#B8D0EC");

        string[] resVars = new string[]
        {
            "SearchBoxTextControlBackground:=<SolidColorBrush Color=\"#24FFFFFF\"/>",
            "SearchBoxTextControlBackgroundPointerOver:=<SolidColorBrush Color=\"#32FFFFFF\"/>",
            "SearchBoxTextControlBackgroundFocused:=<SolidColorBrush Color=\"#2EFFFFFF\"/>",
            "CustomThemeSearchBoxTextControlBackground:=<SolidColorBrush Color=\"#24FFFFFF\"/>",
            "CustomThemeSearchBoxTextControlBackgroundPointerOver:=<SolidColorBrush Color=\"#32FFFFFF\"/>",
            "CustomThemeSearchBoxTextControlBackgroundFocused:=<SolidColorBrush Color=\"#2EFFFFFF\"/>",
            "SearchBoxTextControlBorderBrush:=<SolidColorBrush Color=\"#4CE6F5FF\"/>",
            "SearchBoxTextControlBorderBrushPointerOver:=<SolidColorBrush Color=\"#75E6F5FF\"/>",
            "SearchBoxTextControlBorderBrushFocused:=<SolidColorBrush Color=\"#99D8F0FF\"/>",
            "CustomThemeSearchBoxTextControlBorderBrush:=<SolidColorBrush Color=\"#4CE6F5FF\"/>",
            "CustomThemeSearchBoxTextControlBorderBrushPointerOver:=<SolidColorBrush Color=\"#75E6F5FF\"/>",
            "CustomThemeSearchBoxTextControlBorderBrushFocused:=<SolidColorBrush Color=\"#99D8F0FF\"/>",
            "SearchBoxActiveInputForegroundBrush:=<SolidColorBrush Color=\"#FFF4F8FF\"/>",
            "SearchBoxZeroInputForegroundBrush:=<SolidColorBrush Color=\"#FFDCEBFF\"/>",
            "SearchBoxNoFocusForegroundBrush:=<SolidColorBrush Color=\"#FFDCEBFF\"/>",
            "DesktopSearchBoxUnfocusedInputForegroundBrush:=<SolidColorBrush Color=\"#FFDCEBFF\"/>",
            "PlaceHolderForegroundBrush:=<SolidColorBrush Color=\"#B8D0EC\"/>"
        };
        for (int i = 0; i < resVars.Length; i++)
        {
            lines.Add("themeResourceVariables[" + i + "]=" + resVars[i]);
        }

        return MergeStyles(existingIni, lines, changeTime, true);
    }

    private long NextTimestamp()
    {
        long now = (long)(DateTime.UtcNow - UnixEpoch).TotalSeconds;
        _lastTs = Math.Max(_lastTs + 1, now);
        return _lastTs;
    }

    private static void UpdateConfig(string path, Func<string, string> transform)
    {
        byte[] bytes = File.ReadAllBytes(path);
        if (bytes.Length < 2 || bytes[0] != 0xff || bytes[1] != 0xfe)
            throw new InvalidDataException("Expected a UTF-16LE Windhawk configuration: " + path);
        string original = Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
        string next = transform(original);
        if (original == next) return;
        string backup = path + ".before-START.bak";
        if (!File.Exists(backup)) File.Copy(path, backup);
        string tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(tmp, next, Encoding.Unicode);
            if (!File.ReadAllBytes(path).SequenceEqual(bytes))
                throw new IOException("Windhawk configuration was modified concurrently.");
            File.Replace(tmp, path, null);
        }
        finally
        {
            if (File.Exists(tmp)) File.Delete(tmp);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_timer != null) StopWatching();
    }
}
