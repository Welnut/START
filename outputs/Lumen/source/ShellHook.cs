using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Forms;
using System.Windows.Interop;
using System.Windows.Threading;
using Microsoft.Win32;

public static class LumenTaskbarActions
{
    private const string EpGuiDll = @"C:\Program Files\ExplorerPatcher\ep_gui.dll";

    private static void InvokeShellMethod(string methodName)
    {
        object shell = null;
        try
        {
            Type t = Type.GetTypeFromProgID("Shell.Application");
            if (t == null) return;
            shell = Activator.CreateInstance(t);
            t.InvokeMember(methodName, BindingFlags.InvokeMethod, null, shell, null);
        }
        catch { }
        finally
        {
            if (shell != null && Marshal.IsComObject(shell))
            {
                try { Marshal.ReleaseComObject(shell); } catch { }
            }
        }
    }

    public static void CascadeWindows() { InvokeShellMethod("CascadeWindows"); }
    public static void TileHorizontally() { InvokeShellMethod("TileHorizontally"); }
    public static void TileVertically() { InvokeShellMethod("TileVertically"); }
    public static void ToggleDesktop() { InvokeShellMethod("ToggleDesktop"); }

    public static void OpenTaskManager()
    {
        try { Process.Start(new ProcessStartInfo("taskmgr.exe") { UseShellExecute = true }); }
        catch { }
    }

    public static bool HasExplorerPatcher()
    {
        return File.Exists(EpGuiDll);
    }

    public static void OpenExplorerPatcherProperties()
    {
        try
        {
            if (!HasExplorerPatcher()) return;
            Process.Start(new ProcessStartInfo("rundll32.exe", "\"" + EpGuiDll + "\",ZZGUI") { UseShellExecute = false });
        }
        catch { }
    }
}

public static class LumenPower
{
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool LockWorkStation();

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool ExitWindowsEx(uint uFlags, uint dwReason);

    [DllImport("PowrProf.dll", SetLastError = true)]
    private static extern bool SetSuspendState(bool hibernate, bool forceCritical, bool disableWakeEvent);

    public static void Lock()
    {
        try { LockWorkStation(); } catch { }
    }

    public static void SignOut()
    {
        try { ExitWindowsEx(0, 0); } catch { }
    }

    public static void Sleep()
    {
        try { SetSuspendState(false, false, false); } catch { }
    }

    public static void Hibernate()
    {
        try { SetSuspendState(true, false, false); } catch { }
    }

    public static void ShutDown()
    {
        try
        {
            Process.Start(new ProcessStartInfo("shutdown.exe", "/s /t 0")
            {
                CreateNoWindow = true,
                UseShellExecute = false
            });
        }
        catch { }
    }

    public static void Restart()
    {
        try
        {
            Process.Start(new ProcessStartInfo("shutdown.exe", "/r /t 0")
            {
                CreateNoWindow = true,
                UseShellExecute = false
            });
        }
        catch { }
    }

    public static void OpenNativeShutdownDialog()
    {
        object shell = null;
        try
        {
            Type t = Type.GetTypeFromProgID("Shell.Application");
            if (t == null) return;
            shell = Activator.CreateInstance(t);
            t.InvokeMember("ShutdownWindows", BindingFlags.InvokeMethod, null, shell, null);
        }
        catch
        {
        }
        finally
        {
            if (shell != null && Marshal.IsComObject(shell))
            {
                try { Marshal.ReleaseComObject(shell); } catch { }
            }
        }
    }

    public static void OpenUri(string uri)
    {
        try
        {
            Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show(ex.Message, "START");
        }
    }
}

public static class LumenShortcut
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValueName = "START";

    public static string GetStartMenuShortcutPath()
    {
        string programs = Environment.GetFolderPath(Environment.SpecialFolder.Programs);
        return Path.Combine(programs, "START.lnk");
    }

    public static bool HasStartMenuShortcut()
    {
        return File.Exists(GetStartMenuShortcutPath());
    }

    public static void CreateStartMenuShortcut(string exePath)
    {
        object shell = null;
        object shortcut = null;
        try
        {
            Type t = Type.GetTypeFromProgID("WScript.Shell");
            if (t == null) throw new InvalidOperationException("无法创建 WScript.Shell 对象。");
            shell = Activator.CreateInstance(t);
            string lnkPath = GetStartMenuShortcutPath();
            shortcut = t.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { lnkPath });
            Type st = shortcut.GetType();
            st.InvokeMember("TargetPath", BindingFlags.SetProperty, null, shortcut, new object[] { exePath });
            st.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, shortcut, new object[] { Path.GetDirectoryName(exePath) });
            st.InvokeMember("IconLocation", BindingFlags.SetProperty, null, shortcut, new object[] { exePath + ",0" });
            st.InvokeMember("Description", BindingFlags.SetProperty, null, shortcut, new object[] { "START 开始菜单" });
            st.InvokeMember("Save", BindingFlags.InvokeMethod, null, shortcut, null);
        }
        finally
        {
            if (shortcut != null && Marshal.IsComObject(shortcut))
            {
                try { Marshal.ReleaseComObject(shortcut); } catch { }
            }
            if (shell != null && Marshal.IsComObject(shell))
            {
                try { Marshal.ReleaseComObject(shell); } catch { }
            }
        }
    }

    public static void RemoveStartMenuShortcut()
    {
        string path = GetStartMenuShortcutPath();
        if (File.Exists(path)) File.Delete(path);
    }

    private static dynamic LogonTask(string exePath)
    {
        string sid = System.Security.Principal.WindowsIdentity.GetCurrent().User.Value;
        dynamic scheduler = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service", true));
        scheduler.Connect();
        dynamic task;
        try
        {
            task = scheduler.GetFolder(@"\").GetTask("START-Logon-" + sid);
        }
        catch (System.IO.FileNotFoundException) { return null; }
        catch (COMException ex)
        {
            if (ex.ErrorCode == unchecked((int)0x80070002)) return null;
            throw;
        }
        dynamic actions = task.Definition.Actions;
        if (actions.Count != 1) return null;
        dynamic action = actions.Item(1);
        if (!string.Equals((string)action.Path, exePath, StringComparison.OrdinalIgnoreCase)
            || action.Arguments != "--background") return null;
        return task;
    }

    private static bool HasLogonTrigger(dynamic task)
    {
        dynamic triggers = task.Definition.Triggers;
        for (int i = 1; i <= triggers.Count; i++)
        {
            dynamic trigger = triggers.Item(i);
            if (trigger.Type == 9 && trigger.Enabled) return true;
        }
        return false;
    }

    private static bool OwnsRunEntry(string command, string exePath)
    {
        if (string.IsNullOrWhiteSpace(command)) return false;
        string path = command.Trim();
        if (path.StartsWith("\""))
        {
            int end = path.IndexOf('"', 1);
            if (end < 0) return false;
            path = path.Substring(1, end - 1);
        }
        else if (path.EndsWith(" --background", StringComparison.OrdinalIgnoreCase))
            path = path.Substring(0, path.Length - " --background".Length);
        return string.Equals(Environment.ExpandEnvironmentVariables(path), exePath, StringComparison.OrdinalIgnoreCase);
    }

    public static bool GetAutoStart()
    {
        return GetAutoStartForPath(Assembly.GetExecutingAssembly().Location);
    }

    internal static bool GetAutoStartForPath(string exe)
    {
        try
        {
            dynamic task = LogonTask(exe);
            if (task != null && task.Enabled && HasLogonTrigger(task)) return true;
        }
        catch (Exception ex) { Debug.WriteLine(ex); }
        try
        {
            string command = Registry.GetValue(@"HKEY_CURRENT_USER\" + RunKeyPath, RunValueName, null) as string;
            if (!OwnsRunEntry(command, exe)) return false;
            var approval = Registry.GetValue(
                @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run",
                RunValueName, null) as byte[];
            return approval == null || approval.Length == 0 || (approval[0] & 1) == 0;
        }
        catch (Exception ex) { Debug.WriteLine(ex); return false; }
    }

    public static bool SetAutoStart(bool enable, string exePath)
    {
        return SetAutoStartCore(enable, exePath, false);
    }

    public static bool SetAutoStartQuiet(bool enable, string exePath)
    {
        return SetAutoStartCore(enable, exePath, true);
    }

    private static bool SetAutoStartCore(bool enable, string exePath, bool quiet)
    {
        try
        {
            dynamic task = LogonTask(exePath);
            using (var key = Registry.CurrentUser.CreateSubKey(RunKeyPath))
            {
                string existing = key.GetValue(RunValueName) as string;
                bool ours = OwnsRunEntry(existing, exePath);
                if (task != null)
                {
                    if (enable && !HasLogonTrigger(task))
                        throw new InvalidOperationException("请先在任务计划程序中启用 START 的登录触发器。");
                    task.Enabled = enable;
                }
                else if (enable && existing != null && !ours)
                    throw new InvalidOperationException("已有其他程序使用 START 启动项。");
                if (enable && task == null)
                    key.SetValue(RunValueName, "\"" + exePath + "\" --background", RegistryValueKind.String);
                else if (ours)
                    key.DeleteValue(RunValueName, false);
            }
            if (GetAutoStartForPath(exePath) != enable)
                throw new InvalidOperationException("请在系统启动应用中检查 START 的启用状态。");
            return true;
        }
        catch (Exception ex)
        {
            Debug.WriteLine(ex);
            if (!quiet) System.Windows.MessageBox.Show("无法更改登录启动设置。请检查任务计划程序。\n" + ex.Message, "START");
            return false;
        }
    }
}

public class LumenShellIntegration : IDisposable
{
    private const int WH_KEYBOARD_LL = 13;
    private const int WH_MOUSE_LL = 14;

    private const int WM_KEYDOWN = 0x0100;
    private const int WM_KEYUP = 0x0101;
    private const int WM_SYSKEYDOWN = 0x0104;
    private const int WM_SYSKEYUP = 0x0105;
    private const int WM_LBUTTONDOWN = 0x0201;
    private const int WM_LBUTTONUP = 0x0202;
    private const int WM_RBUTTONDOWN = 0x0204;
    private const int WM_RBUTTONUP = 0x0205;
    private const int WM_MBUTTONDOWN = 0x0207;
    private const int WM_HOTKEY = 0x0312;

    private const int VK_SHIFT = 0x10;
    private const int VK_CONTROL = 0x11;
    private const int VK_MENU = 0x12;
    private const int VK_ESCAPE = 0x1B;
    private const int VK_LWIN = 0x5B;
    private const int VK_RWIN = 0x5C;
    private const int VK_L = 0x4C;
    private const int VK_SPACE = 0x20;
    private const ushort VK_MASK = 0xE8;

    private const uint LLKHF_INJECTED = 0x10;
    private const uint INPUT_KEYBOARD = 1;
    private const uint KEYEVENTF_EXTENDEDKEY = 0x0001;
    private const uint KEYEVENTF_KEYUP = 0x0002;
    private const uint GA_ROOT = 2;

    private const int HotkeyId = 0x5101;
    private const uint MOD_ALT = 0x0001;
    private const uint MOD_CONTROL = 0x0002;
    private const uint MOD_NOREPEAT = 0x4000;

    private static readonly IntPtr MaskTag = new IntPtr(0x4C554D45);

    private delegate IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X, Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int L, T, R, B;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KBDLLHOOKSTRUCT
    {
        public uint vkCode;
        public uint scanCode;
        public uint flags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSLLHOOKSTRUCT
    {
        public POINT pt;
        public uint mouseData;
        public uint flags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MOUSEINPUT
    {
        public int dx;
        public int dy;
        public uint mouseData;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KEYBDINPUT
    {
        public ushort wVk;
        public ushort wScan;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct INPUTUNION
    {
        [FieldOffset(0)] public MOUSEINPUT mi;
        [FieldOffset(0)] public KEYBDINPUT ki;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT
    {
        public uint type;
        public INPUTUNION u;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, HookProc lpfn, IntPtr hMod, uint dwThreadId);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnhookWindowsHookEx(IntPtr hhk);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr GetModuleHandle(string lpModuleName);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

    [DllImport("user32.dll")]
    private static extern IntPtr WindowFromPoint(POINT pt);

    [DllImport("user32.dll")]
    private static extern IntPtr GetAncestor(IntPtr hwnd, uint gaFlags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindow(string lpClassName, string lpWindowName);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindowEx(IntPtr parentHandle, IntPtr childAfter, string className, string windowTitle);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint RegisterWindowMessage(string lpString);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    [DllImport("user32.dll")]
    private static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool fAttach);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool BringWindowToTop(IntPtr hWnd);

    private readonly Window _owner;
    private readonly Dispatcher _dispatcher;
    private readonly LumenSettings _settings;
    private readonly Action<Rect?> _onToggle;
    private readonly Action _onOpenProperties;
    private readonly Action _onReload;
    private readonly Action _onExit;
    private readonly Action _onTrayToggle;
    private readonly Action _onOutsideClick;
    private readonly Action<System.Windows.Point> _onTaskbarRightClick;
    private readonly uint _currentPid;

    // Keep delegates alive on instance fields so GC never collects them
    private readonly HookProc _kbdProc;
    private readonly HookProc _mouseProc;

    private IntPtr _kbdHook = IntPtr.Zero;
    private IntPtr _mouseHook = IntPtr.Zero;
    private IntPtr _hwnd = IntPtr.Zero;
    private HwndSource _hwndSource;
    private bool _hotkeyRegistered;
    private string _hotkeyLabel = "未注册";
    private bool _winDown;
    private bool _winCombo;
    private bool _ctrlEscSwallowed;
    private bool _swallowStartUp;
    private bool _swallowTaskbarRUp;
    private int _bypassUntil;
    private bool _disposed;
    private readonly uint _wmTaskbarCreated;

    private volatile RECT[] _taskbarOccupied = new RECT[0];
    private System.Threading.Timer _taskbarCacheTimer;
    private int _refreshingCache;

    private NotifyIcon _trayIcon;
    private Icon _ownedIcon;

    public bool IsKeyboardHookActive { get { return _kbdHook != IntPtr.Zero; } }
    public bool IsMouseHookActive { get { return _mouseHook != IntPtr.Zero; } }
    public bool IsHotkeyRegistered { get { return _hotkeyRegistered; } }
    public string RegisteredHotkeyLabel { get { return _hotkeyRegistered ? _hotkeyLabel : "未注册"; } }
    public bool IsTrayVisible { get { return _trayIcon != null && _trayIcon.Visible; } }
    public int CachedTaskbarButtonCount { get { return _taskbarOccupied.Length; } }

    public LumenShellIntegration(
        Window owner,
        Dispatcher dispatcher,
        LumenSettings settings,
        Action<Rect?> onToggle,
        Action onOpenProperties,
        Action onReload,
        Action onExit,
        Action onTrayToggle = null,
        Action onOutsideClick = null,
        Action<System.Windows.Point> onTaskbarRightClick = null)
    {
        _owner = owner;
        _dispatcher = dispatcher;
        _settings = settings;
        _onToggle = onToggle;
        _onOpenProperties = onOpenProperties;
        _onReload = onReload;
        _onExit = onExit;
        _onTrayToggle = onTrayToggle;
        _onOutsideClick = onOutsideClick;
        _onTaskbarRightClick = onTaskbarRightClick;
        _currentPid = (uint)Process.GetCurrentProcess().Id;

        _kbdProc = KeyboardHookCallback;
        _mouseProc = MouseHookCallback;
        _wmTaskbarCreated = RegisterWindowMessage("TaskbarCreated");

        EnsureTrayIcon();
    }

    private void EnsureTrayIcon()
    {
        if (_trayIcon != null) return;
        try
        {
            string exePath = Assembly.GetExecutingAssembly().Location;
            if (!string.IsNullOrEmpty(exePath) && File.Exists(exePath))
            {
                _ownedIcon = Icon.ExtractAssociatedIcon(exePath);
            }
        }
        catch { }

        if (_ownedIcon == null)
        {
            _ownedIcon = CreateFallbackIcon();
        }

        var menu = new ContextMenuStrip();
        var itemToggle = new ToolStripMenuItem("打开 / 收起 START");
        itemToggle.Font = new Font(itemToggle.Font, System.Drawing.FontStyle.Bold);
        itemToggle.Click += delegate
        {
            _dispatcher.BeginInvoke(new Action(delegate
            {
                if (_onTrayToggle != null) _onTrayToggle();
                else if (_onToggle != null) _onToggle(null);
            }));
        };

        var itemProps = new ToolStripMenuItem("属性...");
        itemProps.Click += delegate { _dispatcher.BeginInvoke(new Action(delegate { if (_onOpenProperties != null) _onOpenProperties(); })); };

        var itemNative = new ToolStripMenuItem("打开系统原版开始菜单");
        itemNative.Click += delegate { _dispatcher.BeginInvoke(new Action(OpenNativeStartMenu)); };

        var itemReload = new ToolStripMenuItem("重新加载应用列表");
        itemReload.Click += delegate { _dispatcher.BeginInvoke(new Action(delegate { if (_onReload != null) _onReload(); })); };

        var itemExit = new ToolStripMenuItem("退出 START");
        itemExit.Click += delegate { _dispatcher.BeginInvoke(new Action(delegate { if (_onExit != null) _onExit(); })); };

        menu.Items.Add(itemToggle);
        menu.Items.Add(itemProps);
        menu.Items.Add(itemNative);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(itemReload);
        menu.Items.Add(itemExit);

        _trayIcon = new NotifyIcon
        {
            Icon = _ownedIcon,
            Text = "START 开始菜单",
            ContextMenuStrip = menu,
            Visible = false
        };
        _trayIcon.MouseClick += delegate(object sender, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                _dispatcher.BeginInvoke(new Action(delegate
                {
                    if (_onTrayToggle != null) _onTrayToggle();
                    else if (_onToggle != null) _onToggle(null);
                }));
            }
        };
    }

    private static Icon CreateFallbackIcon()
    {
        using (var bmp = new Bitmap(32, 32))
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.Clear(Color.Transparent);

            float pad = 2f;
            float sz = 28f;
            float rad = 7f;
            using (var bg = new GraphicsPath())
            {
                float d = rad * 2f;
                bg.AddArc(pad, pad, d, d, 180, 90);
                bg.AddArc(pad + sz - d, pad, d, d, 270, 90);
                bg.AddArc(pad + sz - d, pad + sz - d, d, d, 0, 90);
                bg.AddArc(pad, pad + sz - d, d, d, 90, 90);
                bg.CloseFigure();
                using (var br = new LinearGradientBrush(new PointF(pad, pad), new PointF(pad + sz, pad + sz), Color.FromArgb(255, 29, 55, 92), Color.FromArgb(255, 10, 20, 38)))
                    g.FillPath(br, bg);
                using (var rim = new Pen(Color.FromArgb(190, 210, 240, 255), 1.2f))
                    g.DrawPath(rim, bg);
            }

            float cx = 16f, cy = 16f, r = 9.5f, w = r * 0.085f, t = r * 0.24f;
            using (var star = new GraphicsPath())
            {
                star.StartFigure();
                star.AddBezier(cx, cy - r, cx + w, cy - t, cx + t, cy - w, cx + r, cy);
                star.AddBezier(cx + r, cy, cx + t, cy + w, cx + w, cy + t, cx, cy + r);
                star.AddBezier(cx, cy + r, cx - w, cy + t, cx - t, cy + w, cx - r, cy);
                star.AddBezier(cx - r, cy, cx - t, cy - w, cx - w, cy - t, cx, cy - r);
                star.CloseFigure();
                using (var pen = new Pen(Color.FromArgb(255, 224, 245, 255), 1.8f))
                {
                    pen.LineJoin = LineJoin.Round;
                    pen.StartCap = LineCap.Round;
                    pen.EndCap = LineCap.Round;
                    g.DrawPath(pen, star);
                }
            }
            IntPtr hIcon = bmp.GetHicon();
            return Icon.FromHandle(hIcon);
        }
    }

    public void AttachWindow(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return;
        if (_hwnd != hwnd)
        {
            DetachHwndHook();
            _hwnd = hwnd;
            _hwndSource = HwndSource.FromHwnd(hwnd);
            if (_hwndSource != null)
            {
                _hwndSource.AddHook(WndProc);
            }
        }
        ApplySettings(_hwnd);
    }

    private void DetachHwndHook()
    {
        if (_hotkeyRegistered && _hwnd != IntPtr.Zero)
        {
            try { UnregisterHotKey(_hwnd, HotkeyId); } catch { }
            _hotkeyRegistered = false;
            _hotkeyLabel = "未注册";
        }
        if (_hwndSource != null)
        {
            try { _hwndSource.RemoveHook(WndProc); } catch { }
            _hwndSource = null;
        }
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_HOTKEY && wParam.ToInt32() == HotkeyId)
        {
            handled = true;
            _dispatcher.BeginInvoke(new Action(delegate { if (_onToggle != null) _onToggle(null); }));
        }
        else if (_wmTaskbarCreated != 0 && (uint)msg == _wmTaskbarCreated)
        {
            ThreadPool.QueueUserWorkItem(delegate
            {
                Thread.Sleep(450);
                if (!_disposed) RefreshTaskbarCache();
            });
        }
        return IntPtr.Zero;
    }

    public void ApplySettings(IntPtr hwnd)
    {
        if (_disposed) return;
        if (hwnd != IntPtr.Zero) _hwnd = hwnd;

        // Keyboard hook
        if (_settings.InterceptWinKey && _kbdHook == IntPtr.Zero)
        {
            using (var proc = Process.GetCurrentProcess())
            using (var mod = proc.MainModule)
            {
                _kbdHook = SetWindowsHookEx(WH_KEYBOARD_LL, _kbdProc, GetModuleHandle(mod.ModuleName), 0);
            }
        }
        else if (!_settings.InterceptWinKey && _kbdHook != IntPtr.Zero)
        {
            UnhookWindowsHookEx(_kbdHook);
            _kbdHook = IntPtr.Zero;
            _winDown = false;
            _winCombo = false;
        }

        // Mouse hook (needed for Start button click, outside-click dismiss, or taskbar context menu)
        bool needMouse = _settings.InterceptStartButton || _settings.HideOnDeactivate || _settings.HookTaskbarContextMenu;
        if (needMouse && _mouseHook == IntPtr.Zero)
        {
            using (var proc = Process.GetCurrentProcess())
            using (var mod = proc.MainModule)
            {
                _mouseHook = SetWindowsHookEx(WH_MOUSE_LL, _mouseProc, GetModuleHandle(mod.ModuleName), 0);
            }
        }
        else if (!needMouse && _mouseHook != IntPtr.Zero)
        {
            UnhookWindowsHookEx(_mouseHook);
            _mouseHook = IntPtr.Zero;
            _swallowStartUp = false;
            _swallowTaskbarRUp = false;
        }

        // Background UIA cache timer for taskbar empty-space hit testing
        if (_settings.HookTaskbarContextMenu)
        {
            if (_taskbarCacheTimer == null)
            {
                _taskbarCacheTimer = new System.Threading.Timer(delegate { RefreshTaskbarCache(); }, null, 0, 2500);
            }
            else
            {
                _taskbarCacheTimer.Change(0, 2500);
            }
        }
        else if (_taskbarCacheTimer != null)
        {
            _taskbarCacheTimer.Change(Timeout.Infinite, Timeout.Infinite);
        }

        // Global hotkey: try Ctrl+Alt+L first, fall back to Ctrl+Alt+Space if occupied
        if (_hwnd != IntPtr.Zero)
        {
            if (_settings.EnableGlobalHotkey && !_hotkeyRegistered)
            {
                if (RegisterHotKey(_hwnd, HotkeyId, MOD_CONTROL | MOD_ALT | MOD_NOREPEAT, VK_L))
                {
                    _hotkeyRegistered = true;
                    _hotkeyLabel = "Ctrl+Alt+L";
                }
                else if (RegisterHotKey(_hwnd, HotkeyId, MOD_CONTROL | MOD_ALT | MOD_NOREPEAT, VK_SPACE))
                {
                    _hotkeyRegistered = true;
                    _hotkeyLabel = "Ctrl+Alt+Space";
                }
            }
            else if (!_settings.EnableGlobalHotkey && _hotkeyRegistered)
            {
                UnregisterHotKey(_hwnd, HotkeyId);
                _hotkeyRegistered = false;
                _hotkeyLabel = "未注册";
            }
        }

        // Tray icon (hidden by default so START behaves like an integrated system component)
        if (_trayIcon != null)
        {
            _trayIcon.Visible = _settings.ResidentInTray && _settings.ShowTrayIcon;
        }
    }

    private IntPtr KeyboardHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && _settings.InterceptWinKey)
        {
            int msg = wParam.ToInt32();
            bool isDown = (msg == WM_KEYDOWN || msg == WM_SYSKEYDOWN);
            bool isUp = (msg == WM_KEYUP || msg == WM_SYSKEYUP);

            if (isDown || isUp)
            {
                var info = (KBDLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(KBDLLHOOKSTRUCT));
                bool isInjected = (info.flags & LLKHF_INJECTED) != 0 || info.dwExtraInfo == MaskTag;
                int now = Environment.TickCount;
                bool bypassed = (_bypassUntil != 0 && unchecked(_bypassUntil - now) > 0);

                if (!isInjected && !bypassed)
                {
                    if (info.vkCode == VK_ESCAPE)
                    {
                        bool ctrlHeld = (GetAsyncKeyState(VK_CONTROL) & 0x8000) != 0;
                        bool shiftHeld = (GetAsyncKeyState(VK_SHIFT) & 0x8000) != 0;
                        bool altHeld = (GetAsyncKeyState(VK_MENU) & 0x8000) != 0;
                        if (isDown && ctrlHeld && !shiftHeld && !altHeld)
                        {
                            _ctrlEscSwallowed = true;
                            _dispatcher.BeginInvoke(new Action(delegate
                            {
                                if (_onToggle != null) _onToggle(null);
                            }));
                            return (IntPtr)1;
                        }
                        if (isUp && _ctrlEscSwallowed)
                        {
                            _ctrlEscSwallowed = false;
                            return (IntPtr)1;
                        }
                    }

                    bool isWinKey = (info.vkCode == VK_LWIN || info.vkCode == VK_RWIN);
                    if (isWinKey)
                    {
                        if (isDown)
                        {
                            bool modifiersHeld =
                                (GetAsyncKeyState(VK_SHIFT) & 0x8000) != 0 ||
                                (GetAsyncKeyState(VK_CONTROL) & 0x8000) != 0 ||
                                (GetAsyncKeyState(VK_MENU) & 0x8000) != 0;
                            if (modifiersHeld)
                            {
                                _winCombo = true;
                            }
                            else if (!_winDown)
                            {
                                _winDown = true;
                                _winCombo = false;
                            }
                        }
                        else if (isUp)
                        {
                            if (_winDown && !_winCombo)
                            {
                                _winDown = false;
                                _winCombo = false;
                                if (!SendMaskAndReleaseWin((ushort)info.vkCode))
                                    return CallNextHookEx(_kbdHook, nCode, wParam, lParam);
                                _dispatcher.BeginInvoke(new Action(delegate
                                {
                                    if (_onToggle != null) _onToggle(null);
                                }));
                                // Swallow raw Win KEYUP so 0xE8 mask arrives strictly before the synthetic Win KEYUP
                                return (IntPtr)1;
                            }
                            else
                            {
                                _winDown = false;
                                _winCombo = false;
                            }
                        }
                    }
                    else if (_winDown && isDown)
                    {
                        _winCombo = true;
                    }
                }
            }
        }
        return CallNextHookEx(_kbdHook, nCode, wParam, lParam);
    }

    private IntPtr MouseHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            int msg = wParam.ToInt32();
            if (msg == WM_LBUTTONDOWN)
            {
                if (_winDown) _winCombo = true;
                var info = (MSLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(MSLLHOOKSTRUCT));
                if (_settings.InterceptStartButton && (GetAsyncKeyState(VK_SHIFT) & 0x8000) == 0)
                {
                    RECT btnRect;
                    if (TryHitStartButton(info.pt, out btnRect))
                    {
                        _swallowStartUp = true;
                        Rect captured = new Rect(btnRect.L, btnRect.T, btnRect.R - btnRect.L, btnRect.B - btnRect.T);
                        _dispatcher.BeginInvoke(new Action(delegate
                        {
                            if (_onToggle != null) _onToggle(captured);
                        }));
                        return (IntPtr)1;
                    }
                }
                NotifyIfOutsideClick(info.pt);
            }
            else if (msg == WM_RBUTTONDOWN)
            {
                var info = (MSLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(MSLLHOOKSTRUCT));
                if (_settings.HookTaskbarContextMenu && _onTaskbarRightClick != null &&
                    (GetAsyncKeyState(VK_SHIFT) & 0x8000) == 0 && IsEmptyTaskbarPoint(info.pt))
                {
                    _swallowTaskbarRUp = true;
                    return (IntPtr)1;
                }
                NotifyIfOutsideClick(info.pt);
            }
            else if (msg == WM_RBUTTONUP && _swallowTaskbarRUp)
            {
                _swallowTaskbarRUp = false;
                var info = (MSLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(MSLLHOOKSTRUCT));
                POINT logical;
                if(!GetCursorPos(out logical))logical=info.pt;
                System.Windows.Point pt = new System.Windows.Point(logical.X,logical.Y);
                _dispatcher.BeginInvoke(new Action(delegate
                {
                    if (_onTaskbarRightClick != null) _onTaskbarRightClick(pt);
                }));
                return (IntPtr)1;
            }
            else if (msg == WM_MBUTTONDOWN)
            {
                var info = (MSLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(MSLLHOOKSTRUCT));
                NotifyIfOutsideClick(info.pt);
            }
            else if (msg == WM_LBUTTONUP && _swallowStartUp)
            {
                _swallowStartUp = false;
                return (IntPtr)1;
            }
        }
        return CallNextHookEx(_mouseHook, nCode, wParam, lParam);
    }

    [DllImport("user32.dll")] private static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT pt);
    // MSLLHOOKSTRUCT carries physical pixels. Keep WPF on its original DPI context.
    private struct PhysicalPixels : IDisposable
    {
        private IntPtr old;
        public static PhysicalPixels Enter(){
            var scope=new PhysicalPixels();
            try{scope.old=SetThreadDpiAwarenessContext(new IntPtr(-4));}catch(EntryPointNotFoundException){}
            return scope;
        }
        public void Dispose(){if(old!=IntPtr.Zero)SetThreadDpiAwarenessContext(old);}
    }

    public void RefreshTaskbarCache()
    {
        if (_disposed) return;
        if (Interlocked.Exchange(ref _refreshingCache, 1) != 0) return;
        try
        {
            using(PhysicalPixels.Enter()){
            var rects = new List<RECT>();
            IntPtr primary = FindWindow("Shell_TrayWnd", null);
            if (primary != IntPtr.Zero) CollectTaskbarRects(primary, rects);

            IntPtr sec = IntPtr.Zero;
            while ((sec = FindWindowEx(IntPtr.Zero, sec, "Shell_SecondaryTrayWnd", null)) != IntPtr.Zero)
            {
                CollectTaskbarRects(sec, rects);
            }

            _taskbarOccupied = rects.ToArray();
            }
        }
        catch { }
        finally
        {
            Interlocked.Exchange(ref _refreshingCache, 0);
        }
    }

    private static void CollectTaskbarRects(IntPtr trayHwnd, List<RECT> rects)
    {
        RECT trayRect;
        if (!GetWindowRect(trayHwnd, out trayRect)) return;
        int trayW = trayRect.R - trayRect.L;

        try
        {
            var trayEl = AutomationElement.FromHandle(trayHwnd);
            var cond = new PropertyCondition(AutomationElement.ControlTypeProperty, System.Windows.Automation.ControlType.Button);
            var els = trayEl.FindAll(TreeScope.Descendants, cond);
            for (int i = 0; i < els.Count; i++)
            {
                try
                {
                    Rect r = els[i].Current.BoundingRectangle;
                    if (r.IsEmpty || r.Width <= 0 || r.Height <= 0 || r.Width >= trayW * 0.8) continue;
                    rects.Add(new RECT
                    {
                        L = (int)Math.Floor(r.Left),
                        T = (int)Math.Floor(r.Top),
                        R = (int)Math.Ceiling(r.Right),
                        B = (int)Math.Ceiling(r.Bottom)
                    });
                }
                catch { }
            }
        }
        catch { }

        IntPtr notify = FindWindowEx(trayHwnd, IntPtr.Zero, "TrayNotifyWnd", null);
        RECT nr;
        if (notify != IntPtr.Zero && GetWindowRect(notify, out nr) && nr.R > nr.L)
        {
            rects.Add(nr);
        }
    }

    private static bool PointInRect(POINT pt, RECT r)
    {
        return pt.X >= r.L && pt.X < r.R && pt.Y >= r.T && pt.Y < r.B;
    }

    private bool IsEmptyTaskbarPoint(POINT pt)
    {
        using(PhysicalPixels.Enter())return IsEmptyPhysicalPoint(pt);
    }

    private bool IsEmptyPhysicalPoint(POINT pt)
    {
        IntPtr hit = WindowFromPoint(pt);
        if (hit == IntPtr.Zero) return false;
        IntPtr root = GetAncestor(hit, GA_ROOT);
        if (root == IntPtr.Zero) return false;

        var cls = new StringBuilder(64);
        GetClassName(root, cls, cls.Capacity);
        string name = cls.ToString();
        if (name != "Shell_TrayWnd" && name != "Shell_SecondaryTrayWnd") return false;

        IntPtr startBtn = FindWindowEx(root, IntPtr.Zero, "Start", null);
        RECT sr;
        if (startBtn != IntPtr.Zero && GetWindowRect(startBtn, out sr) && PointInRect(pt, sr)) return false;

        IntPtr notify = FindWindowEx(root, IntPtr.Zero, "TrayNotifyWnd", null);
        RECT nr;
        if (notify != IntPtr.Zero && GetWindowRect(notify, out nr) && PointInRect(pt, nr)) return false;

        RECT[] occ = _taskbarOccupied;
        for (int i = 0; i < occ.Length; i++)
        {
            if (PointInRect(pt, occ[i])) return false;
        }
        return true;
    }

    public bool IsEmptyTaskbarPointPublic(int x, int y)
    {
        return IsEmptyTaskbarPoint(new POINT { X = x, Y = y });
    }

    public static string StartButtonStatus()
    {
        int total=0, ready=0;
        IntPtr tray=FindWindow("Shell_TrayWnd",null);
        IntPtr secondary=IntPtr.Zero;
        while(tray!=IntPtr.Zero){
            total++;
            RECT r;
            var start=FindWindowEx(tray,IntPtr.Zero,"Start",null);
            if(start!=IntPtr.Zero&&GetWindowRect(start,out r)&&r.R>r.L&&r.B>r.T)ready++;
            secondary=FindWindowEx(IntPtr.Zero,secondary,"Shell_SecondaryTrayWnd",null);
            tray=secondary;
        }
        return total==0?"未找到任务栏":"已识别 "+ready+"/"+total;
    }

    private static bool TryHitStartButton(POINT pt, out RECT btnRect)
    {
        btnRect = new RECT();
        IntPtr button;
        using (PhysicalPixels.Enter())
        {
            var root = GetAncestor(WindowFromPoint(pt), GA_ROOT);
            if (root == IntPtr.Zero) return false;
            var cls = new StringBuilder(64);
            GetClassName(root, cls, cls.Capacity);
            string name = cls.ToString();
            if (name != "Shell_TrayWnd" && name != "Shell_SecondaryTrayWnd") return false;
            button = FindWindowEx(root, IntPtr.Zero, "Start", null);
            RECT physical;
            if (button == IntPtr.Zero || !GetWindowRect(button, out physical) || !PointInRect(pt, physical))
                return false;
        }
        // PositionWindow expects the same coordinate space as Screen.WorkingArea.
        return GetWindowRect(button, out btnRect);
    }

    internal static bool CheckStartButtonHits(out int covered)
    {
        covered = 0;
        IntPtr tray = FindWindow("Shell_TrayWnd", null);
        if (tray == IntPtr.Zero) return false;
        IntPtr secondary = IntPtr.Zero;
        while (tray != IntPtr.Zero)
        {
            var button = FindWindowEx(tray, IntPtr.Zero, "Start", null);
            RECT expected, actual, physical;
            if (button == IntPtr.Zero || !GetWindowRect(button, out expected)) return false;
            IntPtr hitRoot;
            using (PhysicalPixels.Enter())
            {
                if (!GetWindowRect(button, out physical) || physical.R <= physical.L || physical.B <= physical.T) return false;
                var probe = new POINT { X = (physical.L + physical.R) / 2, Y = (physical.T + physical.B) / 2 };
                hitRoot = GetAncestor(WindowFromPoint(probe), GA_ROOT);
            }
            var center = new POINT { X = (physical.L + physical.R) / 2, Y = (physical.T + physical.B) / 2 };
            if (hitRoot != tray) covered++;
            else if (!TryHitStartButton(center, out actual) || !actual.Equals(expected)) return false;
            secondary = FindWindowEx(IntPtr.Zero, secondary, "Shell_SecondaryTrayWnd", null);
            tray = secondary;
        }
        return true;
    }

    private void NotifyIfOutsideClick(POINT pt)
    {
        if (_onOutsideClick == null || !_settings.HideOnDeactivate || !_settings.ResidentInTray) return;
        if (_hwnd == IntPtr.Zero || !IsWindowVisible(_hwnd)) return;

        using (PhysicalPixels.Enter())
        {
            if (IsInsideApplication(pt)) return;
        }
        _dispatcher.BeginInvoke(new Action(delegate
        {
            if (_onOutsideClick != null) _onOutsideClick();
        }));
    }

    private bool IsInsideApplication(POINT pt)
    {
        IntPtr hit = WindowFromPoint(pt);
        uint hitPid;
        if (hit != IntPtr.Zero && GetWindowThreadProcessId(hit, out hitPid) != 0)
            return hitPid == _currentPid;
        RECT bounds;
        return !GetWindowRect(_hwnd, out bounds) || PointInRect(pt, bounds);
    }

    private static bool SendMaskAndReleaseWin(ushort winVk)
    {
        INPUT[] inputs = new INPUT[3];
        inputs[0].type = INPUT_KEYBOARD;
        inputs[0].u.ki.wVk = VK_MASK;
        inputs[0].u.ki.dwFlags = 0;
        inputs[0].u.ki.dwExtraInfo = MaskTag;

        inputs[1].type = INPUT_KEYBOARD;
        inputs[1].u.ki.wVk = VK_MASK;
        inputs[1].u.ki.dwFlags = KEYEVENTF_KEYUP;
        inputs[1].u.ki.dwExtraInfo = MaskTag;

        inputs[2].type = INPUT_KEYBOARD;
        inputs[2].u.ki.wVk = winVk;
        inputs[2].u.ki.dwFlags = KEYEVENTF_EXTENDEDKEY | KEYEVENTF_KEYUP;
        inputs[2].u.ki.dwExtraInfo = MaskTag;

        int size = Marshal.SizeOf(typeof(INPUT));
        uint sent = SendInput(3, inputs, size);
        if (sent == 1) SendInput(1, new[] { inputs[1] }, size);
        return sent == 3;
    }

    public void OpenNativeStartMenu()
    {
        _bypassUntil = Environment.TickCount + 400;
        INPUT[] inputs = new INPUT[2];
        inputs[0].type = INPUT_KEYBOARD;
        inputs[0].u.ki.wVk = VK_LWIN;
        inputs[0].u.ki.dwFlags = 0;
        inputs[0].u.ki.dwExtraInfo = MaskTag;

        inputs[1].type = INPUT_KEYBOARD;
        inputs[1].u.ki.wVk = VK_LWIN;
        inputs[1].u.ki.dwFlags = KEYEVENTF_KEYUP;
        inputs[1].u.ki.dwExtraInfo = MaskTag;

        int size = Marshal.SizeOf(typeof(INPUT));
        if (SendInput(2, inputs, size) == 1)
            SendInput(1, new[] { inputs[1] }, size);
    }

    public static void ForceForeground(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return;
        IntPtr fg = GetForegroundWindow();
        uint dummy;
        uint fgThread = fg != IntPtr.Zero ? GetWindowThreadProcessId(fg, out dummy) : 0;
        uint curThread = GetCurrentThreadId();
        bool attached = false;
        try
        {
            if (fgThread != 0 && fgThread != curThread)
            {
                attached = AttachThreadInput(curThread, fgThread, true);
            }
            BringWindowToTop(hwnd);
            SetForegroundWindow(hwnd);
        }
        finally
        {
            if (attached) AttachThreadInput(curThread, fgThread, false);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        if (_taskbarCacheTimer != null)
        {
            try { _taskbarCacheTimer.Dispose(); } catch { }
            _taskbarCacheTimer = null;
        }

        if (_kbdHook != IntPtr.Zero)
        {
            try { UnhookWindowsHookEx(_kbdHook); } catch { }
            _kbdHook = IntPtr.Zero;
        }
        if (_mouseHook != IntPtr.Zero)
        {
            try { UnhookWindowsHookEx(_mouseHook); } catch { }
            _mouseHook = IntPtr.Zero;
        }
        DetachHwndHook();

        if (_trayIcon != null)
        {
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
            _trayIcon = null;
        }
        if (_ownedIcon != null)
        {
            _ownedIcon.Dispose();
            _ownedIcon = null;
        }
    }
}

