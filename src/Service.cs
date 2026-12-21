// Keeps cprof-helper.exe running: a per-user scheduled task that starts it at sign-in and checks
// every 10 minutes that it is still there. No administrator rights are needed.
using System;
using System.Diagnostics;
using System.IO;
using System.Security;
using System.Security.Principal;
using System.Text;
using System.Threading;

static class Service
{
    public const string TaskName = "Claude Profiles Helper";
    public const string HelperExe = "cprof-helper.exe";

    public static bool Disabled { get { return Environment.GetEnvironmentVariable("CPROF_NO_HELPER") == "1"; } }

    /// The helper that sits next to the cprof.exe being run.
    public static string HelperPath
    {
        get { return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, HelperExe); }
    }

    static int Run(string exe, string args, out string output)
    {
        var psi = new ProcessStartInfo(exe, args);
        psi.UseShellExecute = false; psi.CreateNoWindow = true;
        psi.RedirectStandardOutput = true; psi.RedirectStandardError = true;
        using (Process p = Process.Start(psi))
        {
            string o = p.StandardOutput.ReadToEnd();
            string e = p.StandardError.ReadToEnd();
            p.WaitForExit();
            output = (o + e).Trim();
            return p.ExitCode;
        }
    }

    static string Schtasks { get { return Path.Combine(Environment.SystemDirectory, "schtasks.exe"); } }

    public static bool IsInstalled()
    {
        string o; return Run(Schtasks, "/Query /TN \"" + TaskName + "\"", out o) == 0;
    }

    /// The exe the installed task starts, or null.
    public static string InstalledCommand()
    {
        string o;
        if (Run(Schtasks, "/Query /TN \"" + TaskName + "\" /XML", out o) != 0) return null;
        int a = o.IndexOf("<Command>", StringComparison.OrdinalIgnoreCase), b = o.IndexOf("</Command>", StringComparison.OrdinalIgnoreCase);
        return a >= 0 && b > a ? o.Substring(a + 9, b - a - 9).Trim().Trim('"') : null;
    }

    public static bool IsRunning()
    {
        // The helper holds this mutex for as long as it lives.
        try { using (Mutex m = Mutex.OpenExisting(HelperMain.MutexName)) return true; }
        catch { return false; }
    }

    public static void Install()
    {
        if (!File.Exists(HelperPath)) throw new UserError("Cannot find " + HelperExe + " next to cprof.exe (" + HelperPath + ").");
        string user = WindowsIdentity.GetCurrent().Name;
        string xml =
            "<?xml version=\"1.0\" encoding=\"UTF-16\"?>\n" +
            "<Task version=\"1.2\" xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\">\n" +
            "  <RegistrationInfo><Description>Keeps each Claude Desktop profile on its own taskbar button and icon (claude-profiles).</Description></RegistrationInfo>\n" +
            "  <Triggers>\n" +
            "    <LogonTrigger><Enabled>true</Enabled><UserId>" + SecurityElement.Escape(user) + "</UserId></LogonTrigger>\n" +
            "    <TimeTrigger><Repetition><Interval>PT10M</Interval><StopAtDurationEnd>false</StopAtDurationEnd></Repetition>" +
                 "<StartBoundary>2025-01-01T00:00:00</StartBoundary><Enabled>true</Enabled></TimeTrigger>\n" +
            "  </Triggers>\n" +
            "  <Principals><Principal id=\"Author\"><UserId>" + SecurityElement.Escape(user) + "</UserId><LogonType>InteractiveToken</LogonType><RunLevel>LeastPrivilege</RunLevel></Principal></Principals>\n" +
            "  <Settings>\n" +
            "    <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>\n" +
            "    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>\n" +
            "    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>\n" +
            "    <StartWhenAvailable>true</StartWhenAvailable>\n" +
            "    <AllowStartOnDemand>true</AllowStartOnDemand>\n" +
            "    <Enabled>true</Enabled>\n" +
            "    <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>\n" +
            "    <RestartOnFailure><Interval>PT1M</Interval><Count>3</Count></RestartOnFailure>\n" +
            "  </Settings>\n" +
            "  <Actions Context=\"Author\"><Exec><Command>" + SecurityElement.Escape(HelperPath) + "</Command></Exec></Actions>\n" +
            "</Task>\n";
        string tmp = Path.Combine(Path.GetTempPath(), "cprof-task-" + Guid.NewGuid().ToString("N") + ".xml");
        File.WriteAllText(tmp, xml, Encoding.Unicode);
        try
        {
            string o;
            int rc = Run(Schtasks, "/Create /TN \"" + TaskName + "\" /XML \"" + tmp + "\" /F", out o);
            if (rc != 0) throw new UserError("Windows refused to register the helper task: " + o);
        }
        finally { try { File.Delete(tmp); } catch { } }
    }

    public static void Start()
    {
        if (IsRunning()) return;
        string o;
        // Started by Task Scheduler, so it belongs to Windows and not to this terminal.
        if (IsInstalled()) Run(Schtasks, "/Run /TN \"" + TaskName + "\"", out o);
        for (int i = 0; i < 30 && !IsRunning(); i++) Thread.Sleep(100);
    }

    public static void Stop()
    {
        string o;
        if (IsInstalled()) Run(Schtasks, "/End /TN \"" + TaskName + "\"", out o);
        foreach (Process p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(HelperExe)))
        {
            try { p.Kill(); p.WaitForExit(3000); } catch { } finally { p.Dispose(); }
        }
    }

    public static void Uninstall()
    {
        Stop();
        string o;
        if (IsInstalled()) Run(Schtasks, "/Delete /TN \"" + TaskName + "\" /F", out o);
    }

    /// Make sure the task exists, points at this copy of the helper, and the helper is running.
    public static void Ensure()
    {
        if (Disabled) return;
        string cmd = InstalledCommand();
        if (cmd == null || !string.Equals(Store.NormPath(cmd), Store.NormPath(HelperPath), StringComparison.Ordinal))
        {
            if (cmd != null) Stop();
            Install();
        }
        Start();
    }
}
