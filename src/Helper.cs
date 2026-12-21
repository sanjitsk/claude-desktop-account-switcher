// cprof-helper.exe: the background piece. It gives each profile's windows their own taskbar button
// and icon. Windows tells it when a taskbar window is created or activated, so it is idle otherwise.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

static class HelperMain
{
    public const string MutexName = "Local\\ClaudeProfiles.Helper";

    [STAThread]
    public static void Main(string[] args)
    {
        bool created;
        using (var m = new Mutex(true, MutexName, out created))
        {
            if (!created) return;                      // already running
            Application.Run(new HookWindow());
        }
    }
}

class HookWindow : Form
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern uint RegisterWindowMessage(string s);
    [DllImport("user32.dll")] static extern bool RegisterShellHookWindow(IntPtr h);
    [DllImport("user32.dll")] static extern bool DeregisterShellHookWindow(IntPtr h);
    [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageName(IntPtr h, uint flags, StringBuilder sb, ref uint size);
    [DllImport("kernel32.dll")] static extern bool GetProcessTimes(IntPtr h, out long create, out long exit, out long kernel, out long user);

    const int HSHELL_WINDOWCREATED = 1, HSHELL_WINDOWACTIVATED = 4, HSHELL_REDRAW = 6;

    uint shellMsg;
    List<Profile> profiles = new List<Profile>();
    ClaudeInstall app = new ClaudeInstall();
    // pid -> (process start time, profile or null)
    readonly Dictionary<uint, KeyValuePair<long, Profile>> cache = new Dictionary<uint, KeyValuePair<long, Profile>>();
    System.Windows.Forms.Timer timer, reloadTimer;
    FileSystemWatcher watcher;

    public HookWindow()
    {
        ShowInTaskbar = false;
        FormBorderStyle = FormBorderStyle.None;
        Opacity = 0;
    }

    protected override void SetVisibleCore(bool value)
    {
        if (!IsHandleCreated) CreateHandle();
        base.SetVisibleCore(false);                                    // never shown
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Log("started");
        Reload();
        shellMsg = RegisterWindowMessage("SHELLHOOK");
        RegisterShellHookWindow(Handle);

        timer = new System.Windows.Forms.Timer();                      // cheap safety net
        timer.Interval = 30000;
        timer.Tick += delegate { ScanAll(false); };
        timer.Start();

        reloadTimer = new System.Windows.Forms.Timer();                // debounce for config changes
        reloadTimer.Interval = 400;
        reloadTimer.Tick += delegate { reloadTimer.Stop(); Reload(); };

        try
        {
            Directory.CreateDirectory(Store.Home);
            watcher = new FileSystemWatcher(Store.Home, "config.json");
            watcher.NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size;
            FileSystemEventHandler changed = delegate { try { BeginInvoke((MethodInvoker)delegate { reloadTimer.Stop(); reloadTimer.Start(); }); } catch { } };
            watcher.Changed += changed; watcher.Created += changed;
            watcher.Renamed += delegate { try { BeginInvoke((MethodInvoker)delegate { reloadTimer.Stop(); reloadTimer.Start(); }); } catch { } };
            watcher.EnableRaisingEvents = true;
        }
        catch { }
    }

    protected override void OnHandleDestroyed(EventArgs e)
    {
        DeregisterShellHookWindow(Handle);
        base.OnHandleDestroyed(e);
    }

    protected override void WndProc(ref Message m)
    {
        if (shellMsg != 0 && (uint)m.Msg == shellMsg)
        {
            int code = m.WParam.ToInt32() & 0x7FFF;
            if (code == HSHELL_WINDOWCREATED || code == HSHELL_WINDOWACTIVATED || code == HSHELL_REDRAW)
            {
                try { TagWindow(m.LParam, false); } catch { }
            }
        }
        base.WndProc(ref m);
    }

    void Reload()
    {
        try { profiles = Store.Load(); } catch { return; }             // keep the old list on a bad read
        try { app = ClaudeApp.Detect(); } catch { }
        cache.Clear();
        ScanAll(true);
    }

    void ScanAll(bool force)
    {
        try
        {
            var pids = new List<int>();
            foreach (var p in Process.GetProcessesByName("Claude")) { pids.Add(p.Id); p.Dispose(); }
            foreach (var p in Process.GetProcessesByName("claude-desktop")) { pids.Add(p.Id); p.Dispose(); }
            if (pids.Count == 0) { cache.Clear(); return; }
            foreach (IntPtr h in Shell.FindWindows(pids))
            {
                try { TagWindow(h, force); } catch { }
            }
        }
        catch { }
    }

    void TagWindow(IntPtr hwnd, bool force)
    {
        if (hwnd == IntPtr.Zero) return;
        uint pid = Shell.WindowPid(hwnd);
        if (pid == 0) return;
        Profile p = profiles.Count == 0 ? null : Lookup(pid);
        if (p == null)
        {
            // After a profile is removed its open windows still carry our mark; hand them back.
            if (force)
            {
                string id = Shell.GetWindowAppId(hwnd);
                if (id != null && id.StartsWith("ClaudeProfiles.", StringComparison.Ordinal)) Shell.SetWindowAppId(hwnd, null, null, null, null);
            }
            return;
        }
        if (!Shell.IsTaskbarWindow(hwnd)) return;
        string icon = p.IconPath + ",0";
        if (!force && Shell.GetWindowAppId(hwnd) == p.AppId && string.Equals(Shell.GetWindowIcon(hwnd), icon, StringComparison.OrdinalIgnoreCase)) return;
        string target, args;
        ClaudeApp.LaunchCommand(app, p, out target, out args);
        string cmd = string.IsNullOrEmpty(target) ? null : ("\"" + target + "\"" + (string.IsNullOrEmpty(args) ? "" : " " + args));
        Shell.SetWindowAppId(hwnd, p.AppId, cmd, icon, p.ShortcutName);
        Log("tagged a '" + p.Name + "' window (pid " + pid + ")");
    }

    // Which profile does this process belong to? null = not a Claude window we manage.
    Profile Lookup(uint pid)
    {
        IntPtr hp = OpenProcess(0x1000 /*PROCESS_QUERY_LIMITED_INFORMATION*/, false, pid);
        if (hp == IntPtr.Zero) return null;
        try
        {
            long create, x1, x2, x3;
            if (!GetProcessTimes(hp, out create, out x1, out x2, out x3)) return null;
            KeyValuePair<long, Profile> hit;
            if (cache.TryGetValue(pid, out hit) && hit.Key == create) return hit.Value;

            Profile result = null;
            var sb = new StringBuilder(1024);
            uint size = (uint)sb.Capacity;
            if (QueryFullProcessImageName(hp, 0, sb, ref size) && ClaudeApp.IsAppExe(sb.ToString()))
            {
                string cmd = ClaudeApp.CommandLineOf((int)pid);
                if (cmd == null) return null;                          // try again on the next event
                result = ClaudeApp.Match(profiles, cmd);
            }
            if (cache.Count > 500) cache.Clear();
            cache[pid] = new KeyValuePair<long, Profile>(create, result);
            return result;
        }
        finally { CloseHandle(hp); }
    }

    static void Log(string msg)
    {
        try
        {
            Directory.CreateDirectory(Store.Home);
            var fi = new FileInfo(Store.LogPath);
            if (fi.Exists && fi.Length > 64 * 1024) File.Delete(Store.LogPath);
            File.AppendAllText(Store.LogPath, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + msg + Environment.NewLine);
        }
        catch { }
    }
}
