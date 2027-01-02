using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Threading;

public sealed class ForegroundAppInfo
{
    public string ExePath;
    public string Aumid;
    public string ClassName;
    public string WindowTitle;
}

public sealed class LumenUsageTracker : IDisposable
{
    private const uint EVENT_SYSTEM_FOREGROUND = 0x0003;
    private const uint WINEVENT_OUTOFCONTEXT = 0x0000;
    private const uint WINEVENT_SKIPOWNPROCESS = 0x0002;
    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TOOLWINDOW = 0x00000080;
    private const int DWMWA_CLOAKED = 14;
    private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
    private const int ERROR_INSUFFICIENT_BUFFER = 122;

    private static readonly HashSet<string> IgnoredClasses = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "Shell_TrayWnd",
        "Shell_SecondaryTrayWnd",
        "Progman",
        "WorkerW",
        "NotifyIconOverflowWindow",
        "TaskListThumbnailWnd",
        "MultitaskingViewFrame",
        "XamlExplorerHostIslandWindow",
        "Windows.UI.Core.CoreWindow",
        "ForegroundStaging",
        "EdgeUiInputTopWndClass",
        "Shell_InputSwitchTopLevelWindow",
        "PopupHost",
        "CEF-OSC-WIDGET",
        "ApplicationManager_ImmersiveShellWindow"
    };

    private static readonly HashSet<string> IgnoredExeNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "SearchHost.exe",
        "ShellExperienceHost.exe",
        "ShellHost.exe",
        "StartMenuExperienceHost.exe",
        "TextInputHost.exe",
        "LockApp.exe",
        "ApplicationFrameHost.exe",
        "dwm.exe",
        "csrss.exe",
        "sihost.exe",
        "PickerHost.exe",
        "CredentialUIBroker.exe",
        "Consent.exe",
        "NVIDIA Overlay.exe",
        "codex-computer-use-swift.exe",
        "Lumen.exe",
        "START.exe"
    };

    private delegate void WinEventDelegate(
        IntPtr hWinEventHook,
        uint eventType,
        IntPtr hwnd,
        int idObject,
        int idChild,
        uint dwEventThread,
        uint dwmsEventTime);

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern IntPtr SetWinEventHook(
        uint eventMin,
        uint eventMax,
        IntPtr hmodWinEventProc,
        WinEventDelegate lpfnWinEventProc,
        uint idProcess,
        uint idThread,
        uint dwFlags);

    [DllImport("user32.dll")]
    private static extern bool UnhookWinEvent(IntPtr hWinEventHook);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool EnumChildWindows(IntPtr hWndParent, EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint dwDesiredAccess, bool bInheritHandle, uint dwProcessId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr hObject);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool QueryFullProcessImageName(IntPtr hProcess, int dwFlags, StringBuilder lpExeName, ref int lpdwSize);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetApplicationUserModelId(IntPtr hProcess, ref uint applicationUserModelIdLength, StringBuilder applicationUserModelId);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr hwnd, int dwAttribute, out int pvAttribute, int cbAttribute);

    private readonly Dispatcher _dispatcher;
    private readonly Action<ForegroundAppInfo> _onForegroundApp;
    private readonly WinEventDelegate _winEventDelegate;
    private readonly DispatcherTimer _debounceTimer;
    private readonly uint _ownPid;
    private const uint EVENT_OBJECT_UNCLOAKED = 0x8018;
    private IntPtr _uncloakHook;
    private IntPtr _hook;
    private IntPtr _pendingHwnd;
    private bool _disposed;

    public bool IsHookActive { get { return _hook != IntPtr.Zero; } }

    public LumenUsageTracker(Dispatcher dispatcher, Action<ForegroundAppInfo> onForegroundApp)
    {
        _dispatcher = dispatcher;
        _onForegroundApp = onForegroundApp;
        _ownPid = (uint)System.Diagnostics.Process.GetCurrentProcess().Id;
        _winEventDelegate = OnWinEvent;

        _debounceTimer = new DispatcherTimer(DispatcherPriority.Background, _dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(350)
        };
        _debounceTimer.Tick += OnDebounceTick;

        _uncloakHook = SetWinEventHook(EVENT_OBJECT_UNCLOAKED, EVENT_OBJECT_UNCLOAKED,
            IntPtr.Zero, _winEventDelegate, 0, 0, WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS);
        _hook = SetWinEventHook(
            EVENT_SYSTEM_FOREGROUND,
            EVENT_SYSTEM_FOREGROUND,
            IntPtr.Zero,
            _winEventDelegate,
            0,
            0,
            WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS);
    }

    internal event Action<IntPtr> WindowPresented;

    private void OnWinEvent(
        IntPtr hWinEventHook,
        uint eventType,
        IntPtr hwnd,
        int idObject,
        int idChild,
        uint dwEventThread,
        uint dwmsEventTime)
    {
        if (_disposed || hwnd == IntPtr.Zero) return;
        if (eventType == EVENT_OBJECT_UNCLOAKED)
        {
            _dispatcher.BeginInvoke(new Action(delegate {
                var presented = WindowPresented;
                if (!_disposed && presented != null) presented(hwnd);
            }));
            return;
        }
        if (eventType != EVENT_SYSTEM_FOREGROUND) return;
        _pendingHwnd = hwnd;
        _dispatcher.BeginInvoke(new Action(delegate
        {
            if (_disposed) return;
            var changed = WindowPresented;
            if (changed != null) changed(hwnd);
            _debounceTimer.Stop();
            _debounceTimer.Start();
        }), DispatcherPriority.Background);
    }

    private void OnDebounceTick(object sender, EventArgs e)
    {
        _debounceTimer.Stop();
        if (_disposed || _onForegroundApp == null) return;
        try
        {
            IntPtr hwnd = GetForegroundWindow();
            ForegroundAppInfo info = TryInspectWindow(hwnd, _ownPid);
            if (info == null && _pendingHwnd != IntPtr.Zero && _pendingHwnd != hwnd)
            {
                info = TryInspectWindow(_pendingHwnd, _ownPid);
            }
            if (info != null)
            {
                _onForegroundApp(info);
            }
        }
        catch { }
    }

    private static bool QueryProcessInfo(uint pid, out string exePath, out string aumid)
    {
        exePath = "";
        aumid = "";
        if (pid == 0) return false;

        IntPtr hProc = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (hProc == IntPtr.Zero) return false;
        try
        {
            var sbPath = new StringBuilder(1024);
            int size = sbPath.Capacity;
            if (QueryFullProcessImageName(hProc, 0, sbPath, ref size) && size > 0)
            {
                exePath = sbPath.ToString();
            }

            uint len = 0;
            int rc = GetApplicationUserModelId(hProc, ref len, null);
            if (rc == ERROR_INSUFFICIENT_BUFFER && len > 0 && len < 512)
            {
                var sbAumid = new StringBuilder((int)len);
                if (GetApplicationUserModelId(hProc, ref len, sbAumid) == 0)
                {
                    aumid = sbAumid.ToString();
                }
            }
            return exePath.Length > 0 || aumid.Length > 0;
        }
        finally
        {
            CloseHandle(hProc);
        }
    }

    public static ForegroundAppInfo TryInspectWindow(IntPtr hwnd, uint skipPid)
    {
        if (hwnd == IntPtr.Zero || !IsWindowVisible(hwnd)) return null;

        int exStyle = GetWindowLong(hwnd, GWL_EXSTYLE);
        if ((exStyle & WS_EX_TOOLWINDOW) != 0) return null;

        int cloaked;
        if (DwmGetWindowAttribute(hwnd, DWMWA_CLOAKED, out cloaked, 4) == 0 && cloaked != 0) return null;

        var clsSb = new StringBuilder(128);
        GetClassName(hwnd, clsSb, clsSb.Capacity);
        string className = clsSb.ToString();
        if (IgnoredClasses.Contains(className)) return null;

        uint pid;
        GetWindowThreadProcessId(hwnd, out pid);
        if (pid == 0 || pid == skipPid) return null;

        string exePath, aumid;
        if (!QueryProcessInfo(pid, out exePath, out aumid)) return null;

        string exeName = string.IsNullOrEmpty(exePath) ? "" : Path.GetFileName(exePath);
        if (string.Equals(exeName, "ApplicationFrameHost.exe", StringComparison.OrdinalIgnoreCase))
        {
            uint childPid = 0;
            EnumChildWindows(hwnd, delegate(IntPtr ch, IntPtr lp)
            {
                uint cPid;
                GetWindowThreadProcessId(ch, out cPid);
                if (cPid != 0 && cPid != pid)
                {
                    childPid = cPid;
                    return false;
                }
                return true;
            }, IntPtr.Zero);

            if (childPid == 0 || childPid == skipPid) return null;
            if (!QueryProcessInfo(childPid, out exePath, out aumid)) return null;
            exeName = string.IsNullOrEmpty(exePath) ? "" : Path.GetFileName(exePath);
        }

        if (string.Equals(exeName, "explorer.exe", StringComparison.OrdinalIgnoreCase))
        {
            if (!string.Equals(className, "CabinetWClass", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }
            aumid = "Microsoft.Windows.Explorer";
        }
        else if (IgnoredExeNames.Contains(exeName))
        {
            return null;
        }

        if (string.IsNullOrEmpty(exePath) && string.IsNullOrEmpty(aumid)) return null;

        var titleSb = new StringBuilder(256);
        GetWindowText(hwnd, titleSb, titleSb.Capacity);

        return new ForegroundAppInfo
        {
            ExePath = exePath,
            Aumid = aumid,
            ClassName = className,
            WindowTitle = titleSb.ToString()
        };
    }

    public static List<ForegroundAppInfo> EnumerateOpenWindowsInZOrder(uint skipPid, int maxItems)
    {
        var results = new List<ForegroundAppInfo>();
        if (maxItems <= 0) return results;

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        EnumWindows(delegate(IntPtr h, IntPtr lp)
        {
            ForegroundAppInfo info = TryInspectWindow(h, skipPid);
            if (info == null) return true;

            string dedupKey = !string.IsNullOrEmpty(info.Aumid) ? ("aumid:" + info.Aumid) : ("exe:" + info.ExePath);
            if (!seen.Add(dedupKey)) return true;

            results.Add(info);
            if (results.Count >= maxItems) return false;
            return true;
        }, IntPtr.Zero);

        return results;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_debounceTimer != null) _debounceTimer.Stop();
        if (_uncloakHook != IntPtr.Zero)
        {
            UnhookWinEvent(_uncloakHook);
            _uncloakHook = IntPtr.Zero;
        }
        if (_hook != IntPtr.Zero)
        {
            UnhookWinEvent(_hook);
            _hook = IntPtr.Zero;
        }
    }
}
