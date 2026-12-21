// Finding the installed Claude Desktop app, starting it on a profile, and telling which copies run.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Management;
using System.Text.RegularExpressions;

enum InstallKind { None, Store, PerUser, Custom }

class ClaudeInstall
{
    public InstallKind Kind = InstallKind.None;
    public string Launcher;        // exe that accepts --user-data-dir
    public string PackageFamily;   // Store install only, e.g. Claude_pzs8sxrjxfjjc

    public string Describe()
    {
        switch (Kind)
        {
            case InstallKind.Store: return "Microsoft Store / MSIX package (" + PackageFamily + ")";
            case InstallKind.PerUser: return "per-user install (" + Launcher + ")";
            case InstallKind.Custom: return "custom path from CPROF_CLAUDE_EXE (" + Launcher + ")";
            default: return "not found";
        }
    }
}

class RunningCopy { public int Pid; public string DataDir; /* normalized; "" = Claude's own default folder */ }

static class ClaudeApp
{
    static string Local { get { return Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData); } }

    public static ClaudeInstall Detect()
    {
        var r = new ClaudeInstall();
        string custom = Environment.GetEnvironmentVariable("CPROF_CLAUDE_EXE");
        if (!string.IsNullOrEmpty(custom))
        {
            if (!File.Exists(custom)) throw new UserError("CPROF_CLAUDE_EXE points to a file that does not exist: " + custom);
            r.Kind = InstallKind.Custom; r.Launcher = Path.GetFullPath(custom); return r;
        }
        // Store / MSIX: Windows puts an "app execution alias" here that takes command-line switches.
        string aliasDir = Path.Combine(Local, @"Microsoft\WindowsApps");
        string alias = Path.Combine(aliasDir, "claude-desktop.exe");
        if (File.Exists(alias) && Directory.Exists(aliasDir))
        {
            foreach (string d in Directory.GetDirectories(aliasDir, "Claude_*"))
            {
                if (File.Exists(Path.Combine(d, "claude-desktop.exe")))
                {
                    r.Kind = InstallKind.Store; r.Launcher = alias; r.PackageFamily = Path.GetFileName(d); return r;
                }
            }
        }
        // Per-user installer.
        string perUser = Path.Combine(Local, @"AnthropicClaude\claude.exe");
        if (File.Exists(perUser)) { r.Kind = InstallKind.PerUser; r.Launcher = perUser; return r; }
        return r;
    }

    public static ClaudeInstall Require()
    {
        var app = Detect();
        if (app.Kind == InstallKind.None)
            throw new UserError("Claude Desktop was not found on this computer.\n" +
                "Install it from https://claude.ai/download (or the Microsoft Store), open it once, then try again.\n" +
                "If it is installed from the Store, check that its alias is on: Settings > Apps > Advanced app settings > App execution aliases > Claude.\n" +
                "If it is installed somewhere unusual, set CPROF_CLAUDE_EXE to the full path of its exe.");
        return app;
    }

    /// The command a shortcut for this profile runs.
    public static void LaunchCommand(ClaudeInstall app, Profile p, out string target, out string args)
    {
        if (p.IsDefault)
        {
            if (app.Kind == InstallKind.Store)
            {
                target = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
                args = "shell:AppsFolder\\" + app.PackageFamily + "!Claude";
            }
            else { target = app.Launcher; args = ""; }
        }
        else
        {
            target = app.Launcher;
            args = "--user-data-dir=\"" + p.DataDir + "\"";
        }
    }

    public static bool IsAppExe(string path)
    {
        if (string.IsNullOrEmpty(path)) return false;
        string custom = Environment.GetEnvironmentVariable("CPROF_CLAUDE_EXE");
        if (!string.IsNullOrEmpty(custom) && string.Equals(Path.GetFullPath(custom), path, StringComparison.OrdinalIgnoreCase)) return true;
        string file = Path.GetFileName(path);
        if (!file.Equals("claude.exe", StringComparison.OrdinalIgnoreCase) && !file.Equals("claude-desktop.exe", StringComparison.OrdinalIgnoreCase)) return false;
        return path.IndexOf("\\WindowsApps\\", StringComparison.OrdinalIgnoreCase) >= 0
            || path.IndexOf("\\AnthropicClaude\\", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    static readonly Regex DataDirRx = new Regex("--user-data-dir=(?:\"([^\"]+)\"|(\\S+))", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// The data folder a copy was started on; null when it runs on Claude's own default folder.
    public static string ParseUserDataDir(string commandLine)
    {
        if (string.IsNullOrEmpty(commandLine)) return null;
        Match m = DataDirRx.Match(commandLine);
        if (!m.Success) return null;
        return m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value;
    }

    /// Which profile a main Claude process belongs to; null when it is none of ours.
    public static Profile Match(List<Profile> profiles, string commandLine)
    {
        string dir = ParseUserDataDir(commandLine);
        if (dir == null)
        {
            foreach (var p in profiles) if (p.IsDefault) return p;
            return null;
        }
        string n = Store.NormPath(dir);
        foreach (var p in profiles) if (!p.IsDefault && Store.NormPath(p.DataDir) == n) return p;
        return null;
    }

    public static string CommandLineOf(int pid)
    {
        try
        {
            using (var s = new ManagementObjectSearcher("SELECT CommandLine FROM Win32_Process WHERE ProcessId=" + pid))
            using (var col = s.Get())
                foreach (ManagementObject o in col)
                    using (o) return (o["CommandLine"] as string) ?? "";
        }
        catch { }
        return null;
    }

    /// Main processes of every running copy of the app. null when Windows would not tell us.
    public static List<RunningCopy> Running()
    {
        var res = new List<RunningCopy>();
        try
        {
            using (var s = new ManagementObjectSearcher("SELECT ProcessId, ExecutablePath, CommandLine FROM Win32_Process WHERE Name='Claude.exe' OR Name='claude-desktop.exe'"))
            using (var col = s.Get())
            {
                foreach (ManagementObject o in col)
                {
                    using (o)
                    {
                        string path = o["ExecutablePath"] as string;
                        string cmd = (o["CommandLine"] as string) ?? "";
                        if (!IsAppExe(path)) continue;
                        if (cmd.IndexOf("--type=", StringComparison.OrdinalIgnoreCase) >= 0) continue;   // helper process
                        string dir = ParseUserDataDir(cmd);
                        res.Add(new RunningCopy { Pid = Convert.ToInt32(o["ProcessId"]), DataDir = dir == null ? "" : Store.NormPath(dir) });
                    }
                }
            }
        }
        catch { return null; }
        return res;
    }

    public static bool IsRunning(List<RunningCopy> running, Profile p)
    {
        if (running == null) return false;
        string want = p.IsDefault ? "" : Store.NormPath(p.DataDir);
        foreach (var r in running) if (r.DataDir == want) return true;
        return false;
    }

    /// Open (or bring forward) a profile's window. It is started through Explorer, the same way a
    /// double-click on the shortcut is, so nothing from this terminal's environment leaks into the app.
    public static void Open(Profile p)
    {
        string lnk = Path.Combine(Store.ShortcutsDir, p.ShortcutName + ".lnk");
        if (!File.Exists(lnk)) throw new UserError("The shortcut for '" + p.Name + "' is missing. Run: cprof repair");
        var psi = new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), "\"" + lnk + "\"");
        psi.UseShellExecute = false;
        using (Process.Start(psi)) { }
    }
}
