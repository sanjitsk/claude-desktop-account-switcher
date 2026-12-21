// cprof.exe: the command line.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

class Args
{
    public List<string> Pos = new List<string>();
    public Dictionary<string, string> Opt = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    public HashSet<string> Flags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    static readonly string[] ValueOptions = { "color", "colour", "letter", "icon", "data-dir" };
    static readonly string[] KnownFlags = { "default", "yes", "delete-data", "size", "json", "no-desktop", "help", "debug" };

    public static Args Parse(string[] argv, int start)
    {
        var a = new Args();
        for (int i = start; i < argv.Length; i++)
        {
            string s = argv[i];
            if (s == "-y") { a.Flags.Add("yes"); continue; }
            if (s == "-h") { a.Flags.Add("help"); continue; }
            if (s.StartsWith("--") && s.Length > 2)
            {
                string key = s.Substring(2), val = null;
                int eq = key.IndexOf('=');
                if (eq > 0) { val = key.Substring(eq + 1); key = key.Substring(0, eq); }
                if (Array.IndexOf(ValueOptions, key.ToLowerInvariant()) >= 0)
                {
                    if (val == null)
                    {
                        if (i + 1 >= argv.Length) throw new UserError("--" + key + " needs a value.");
                        val = argv[++i];
                    }
                    a.Opt[key == "colour" ? "color" : key] = val;
                }
                else if (Array.IndexOf(KnownFlags, key.ToLowerInvariant()) >= 0) a.Flags.Add(key);
                else throw new UserError("Unknown option --" + key + ". Run 'cprof help' for the list.");
                continue;
            }
            a.Pos.Add(s);
        }
        return a;
    }
    public string P(int i) { return i < Pos.Count ? Pos[i] : null; }
    public string O(string k) { string v; return Opt.TryGetValue(k, out v) ? v : null; }
    public bool F(string k) { return Flags.Contains(k); }
}

static class Out
{
    static bool Plain { get { return Console.IsOutputRedirected; } }
    static void Colored(ConsoleColor c, string tag, string msg, bool err)
    {
        var w = err ? Console.Error : Console.Out;
        if (!Plain) Console.ForegroundColor = c;
        w.Write(tag);
        if (!Plain) Console.ResetColor();
        w.WriteLine(msg);
    }
    public static void Ok(string m) { Colored(ConsoleColor.Green, "ok  ", m, false); }
    public static void Warn(string m) { Colored(ConsoleColor.Yellow, "!   ", m, true); }
    public static void Error(string m) { Colored(ConsoleColor.Red, "error  ", m, true); }
    public static void Hint(string m)
    {
        if (!Plain) Console.ForegroundColor = ConsoleColor.DarkGray;
        Console.WriteLine("    " + m);
        if (!Plain) Console.ResetColor();
    }
    public static void Line(string m) { Console.WriteLine(m); }
}

static class Cli
{
    public const string Version = "0.1.1";

    [STAThread]
    public static int Main(string[] argv)
    {
        try { Console.OutputEncoding = new UTF8Encoding(false); } catch { }
        try { return Run(argv); }
        catch (UserError e) { Out.Error(e.Message); return 1; }
        catch (Exception e)
        {
            Out.Error("Something went wrong: " + e.Message);
            if (Array.IndexOf(argv, "--debug") >= 0) Console.Error.WriteLine(e);
            else Out.Hint("Add --debug to see the details, and 'cprof doctor' to check the setup.");
            return 1;
        }
    }

    static int Run(string[] argv)
    {
        if (argv.Length == 0) return Console.IsInputRedirected ? Help() : Menu();
        string cmd = argv[0].ToLowerInvariant();
        Args a = Args.Parse(argv, 1);
        if (a.F("help")) return Help();
        switch (cmd)
        {
            case "add": return Add(a);
            case "list": return List(a);
            case "menu": return Menu();
            case "open": return Open(a);
            case "icon": return Icon(a);
            case "rename": return Rename(a);
            case "remove": return Remove(a);
            case "helper": return Helper(a);
            case "doctor": Limit(a, 0, "cprof doctor"); return Doctor();
            case "repair": Limit(a, 0, "cprof repair"); return Repair();
            case "uninstall": return Uninstall(a);
            case "icon-preview":   // cprof icon-preview <colour> <letter> <out.png> : draw an icon without creating a profile
                if (a.Pos.Count != 3) throw new UserError("Use: cprof icon-preview <colour> <letter> <out.png>");
                IconMaker.MakePng(Path.GetFullPath(a.P(2)), Palette.Resolve(a.P(0)), CheckLetter(a.P(1)));
                return 0;
            case "version": case "--version": case "-v": Out.Line("cprof " + Version); return 0;
            case "help": case "--help": case "-h": case "/?": return Help();
            default: throw new UserError("Unknown command '" + argv[0] + "'. Run 'cprof help' for the list.");
        }
    }

    static int Help()
    {
        Out.Line(
@"cprof " + Version + @" - separate, clearly marked Claude Desktop profiles on Windows.
Each profile has its own sign-in, its own icon and its own taskbar button.

Usage
  cprof                          Menu: pick what to do, no commands to remember
  cprof add <name>               New profile with its own sign-in, icon and shortcuts
  cprof add <name> --default     Give the Claude you already use a name and icon too
  cprof list                     Show profiles   (--size: disk use, --json: for scripts)
  cprof open <name>              Open a profile's window, or bring it forward
  cprof icon <name> [options]    Change its colour or letter, or use your own .ico
  cprof rename <name> <new>      Rename it (sign-in and taskbar pin are kept)
  cprof remove <name>            Remove it   (--delete-data also deletes its sign-in and chats)
  cprof doctor                   Check that everything is set up
  cprof repair                   Recreate icons and shortcuts, restart the helper
  cprof helper [status|start|stop|install|uninstall]
  cprof uninstall                Remove everything cprof added

Options for add and icon
  --color <name|#hex>            " + Palette.Names() + @"
  --letter <A>                   One or two characters on the badge (none: no badge)
  --icon <file.ico>              Use your own icon file
  --data-dir <folder>            (add) Use an existing data folder instead of a new one
  --no-desktop                   (add) Do not put a shortcut on the Desktop

A profile can be named by its name, the start of its name, or its number in 'cprof list'.
--yes answers the confirmation questions for you.

Examples
  cprof add Work --color blue
  cprof add Personal --default --color orange
  cprof open work");
        return 0;
    }

    // ---------- helpers ----------

    static bool Confirm(Args a, string question)
    {
        if (a != null && a.F("yes")) return true;
        if (Console.IsInputRedirected) throw new UserError("This needs a yes. Run it again with --yes to confirm: " + question);
        Console.Write(question + " [y/N] ");
        string r = (Console.ReadLine() ?? "").Trim().ToLowerInvariant();
        return r == "y" || r == "yes";
    }

    // Refuse words the command would otherwise silently ignore (cprof add My Work -> profile "My").
    static void Limit(Args a, int max, string usage)
    {
        if (a.Pos.Count <= max) return;
        throw new UserError("Too many words after the command. A name with a space needs quotes, for example: cprof add \"My Work\"\nUse: " + usage);
    }

    // Two profiles may not share a name or a shortcut file ("Work" and "Claude Work" are both "Claude Work.lnk").
    static void CheckNameFree(List<Profile> list, string name, Profile except)
    {
        var probe = new Profile { Name = name };
        foreach (var x in list)
        {
            if (x == except) continue;
            if (string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(x.ShortcutName, probe.ShortcutName, StringComparison.OrdinalIgnoreCase))
                throw new UserError("There is already a profile called '" + x.Name + "'. To change its look: cprof icon " + Quote(x.Name));
        }
    }

    static string Ask(string prompt, string def)
    {
        Console.Write(def == null ? prompt + ": " : prompt + " [" + def + "]: ");
        string r = (Console.ReadLine() ?? "").Trim();
        return r.Length == 0 ? def : r;
    }

    static Profile Need(List<Profile> list, string token, string usage)
    {
        if (token == null) throw new UserError("Which profile? " + usage);
        if (list.Count == 0) throw new UserError("There are no profiles yet. Create one with: cprof add Work");
        Profile p = Store.Find(list, token);
        if (p == null)
        {
            var names = new List<string>(); foreach (var x in list) names.Add(x.Name);
            throw new UserError("No profile matches '" + token + "'. You have: " + string.Join(", ", names.ToArray()));
        }
        return p;
    }

    static string IconLabel(Profile p)
    {
        if (p.CustomIcon) return "custom icon";
        return Palette.NameOf(p.Color) + (string.IsNullOrEmpty(p.Letter) ? "" : " " + p.Letter);
    }

    static void EnsureHelper()
    {
        if (Service.Disabled) return;
        try { Service.Ensure(); }
        catch (Exception e)
        {
            Out.Warn("The taskbar helper could not be set up: " + e.Message);
            Out.Hint("Shortcut icons still work. Taskbar icons need the helper: cprof helper install");
        }
    }

    // ---------- commands ----------

    static int Add(Args a)
    {
        Limit(a, 1, "cprof add <name> [--default] [--color <c>] [--letter <A>]");
        string name = (a.P(0) ?? "").Trim();
        Profiles.ValidateName(name);
        var list = Store.Load();
        CheckNameFree(list, name, null);
        bool isDefault = a.F("default");
        if (isDefault)
        {
            foreach (var x in list)
                if (x.IsDefault) throw new UserError("Your normal Claude is already set up as '" + x.Name + "'. Use 'cprof rename' or 'cprof icon' to change it.");
            if (a.O("data-dir") != null) throw new UserError("--default is Claude's own data folder, so --data-dir does not apply.");
        }
        ClaudeInstall app = ClaudeApp.Require();

        var p = new Profile();
        p.Name = name;
        p.Slug = Profiles.MakeSlug(name, list);
        p.AppId = Profiles.MakeAppId(p.Slug, list);
        p.IsDefault = isDefault;
        p.Desktop = !a.F("no-desktop");
        p.Color = a.O("color") != null ? Palette.Resolve(a.O("color")) : Palette.NextUnused(list);
        p.Letter = a.O("letter") != null ? CheckLetter(a.O("letter")) : Profiles.DefaultLetter(name);
        bool adopted = false;
        if (!isDefault)
        {
            string dir = a.O("data-dir");
            if (dir != null)
            {
                try { dir = Path.GetFullPath(dir); }
                catch (Exception) { throw new UserError("--data-dir is not a valid folder path: " + dir + "\n(If it ends with a backslash inside quotes, remove the backslash.)"); }
                foreach (var x in list)
                    if (!x.IsDefault && Store.NormPath(x.DataDir) == Store.NormPath(dir))
                        throw new UserError("That folder already belongs to the profile '" + x.Name + "'.");
                adopted = Directory.Exists(dir) && Directory.GetFileSystemEntries(dir).Length > 0;
                // 'cprof remove --delete-data' deletes this folder, so only take one that is Claude's.
                if (adopted && !Directory.Exists(Path.Combine(dir, "Local Storage")))
                    throw new UserError("That folder has files in it but is not a Claude data folder: " + dir + "\nUse an empty or new folder, or leave --data-dir out.");
            }
            else dir = Path.Combine(Store.ProfilesDir, p.Slug);
            Directory.CreateDirectory(dir);
            p.DataDir = dir;
        }

        Profiles.ApplyIcon(p, a.O("icon"));
        Profiles.ApplyShortcuts(p, app);
        list.Add(p);
        Store.Save(list);
        EnsureHelper();

        Out.Ok("Added '" + p.Name + "' (" + IconLabel(p) + ")" + (isDefault ? " for your normal Claude." : "."));
        Out.Hint("Shortcut: \"" + p.ShortcutName + "\" in the Start menu" + (p.Desktop ? " and on the Desktop." : "."));
        if (isDefault) Out.Hint("Its sign-in and chats are untouched. Open windows pick up the new icon within a few seconds.");
        else if (adopted) Out.Hint("Using the existing data in " + p.DataDir + ", so it stays signed in.");
        else Out.Hint("Open it with 'cprof open " + Quote(p.Name) + "' and sign in once with the account for this profile.");
        Out.Hint("Tip: right-click the Start menu shortcut and choose 'Pin to taskbar'.");
        return 0;
    }

    static string Quote(string s) { return s.IndexOf(' ') >= 0 ? "\"" + s + "\"" : s; }

    static string CheckLetter(string s)
    {
        s = (s ?? "").Trim();
        if (s.Equals("none", StringComparison.OrdinalIgnoreCase)) return "";   // PowerShell drops an empty "" argument
        if (s.Length > 2) throw new UserError("--letter takes one or two characters.");
        return s;
    }

    static int List(Args a)
    {
        Limit(a, 0, "cprof list [--size] [--json]");
        var list = Store.Load();
        var running = ClaudeApp.Running();
        if (a.F("json"))
        {
            var sb = new StringBuilder("{\"schemaVersion\":1,\"helperRunning\":" + (Service.IsRunning() ? "true" : "false") + ",\"profiles\":[");
            for (int i = 0; i < list.Count; i++)
            {
                Profile p = list[i];
                if (i > 0) sb.Append(',');
                sb.Append("{\"number\":" + (i + 1) + ",\"name\":" + Store.Q(p.Name) + ",\"default\":" + (p.IsDefault ? "true" : "false") +
                    ",\"open\":" + (running == null ? "null" : (ClaudeApp.IsRunning(running, p) ? "true" : "false")) +
                    ",\"color\":" + Store.Q(p.Color) + ",\"letter\":" + Store.Q(p.Letter) + ",\"icon\":" + Store.Q(p.IconPath) +
                    ",\"dataDir\":" + Store.Q(p.DataDir));
                if (a.F("size") && !p.IsDefault) sb.Append(",\"sizeBytes\":" + Profiles.FolderSize(p.DataDir));
                sb.Append('}');
            }
            Out.Line(sb.Append("]}").ToString());
            return 0;
        }
        if (list.Count == 0)
        {
            Out.Line("No profiles yet.");
            Out.Hint("cprof add Work                  a new profile with its own sign-in");
            Out.Hint("cprof add Personal --default    name and colour the Claude you already use");
            return 0;
        }
        PrintTable(list, running, a.F("size"));
        Out.Line("");
        if (Service.Disabled) { }
        else if (Service.IsRunning()) Out.Line("Taskbar helper: running");
        else { Out.Warn("Taskbar helper: not running, so open windows share Claude's normal taskbar icon."); Out.Hint("Fix: cprof repair"); }
        return 0;
    }

    static void PrintTable(List<Profile> list, List<RunningCopy> running, bool size)
    {
        var rows = new List<string[]>();
        rows.Add(new[] { "#", "Profile", "Icon", "Window", size ? "Size" : null, "Data" });
        for (int i = 0; i < list.Count; i++)
        {
            Profile p = list[i];
            string state = running == null ? "?" : (ClaudeApp.IsRunning(running, p) ? "open" : "closed");
            string sz = !size ? null : (p.IsDefault ? "-" : Profiles.HumanSize(Profiles.FolderSize(p.DataDir)));
            rows.Add(new[] { (i + 1).ToString(), p.Name, IconLabel(p), state, sz, p.IsDefault ? "Claude's own (your normal app)" : p.DataDir });
        }
        int cols = rows[0].Length;
        var w = new int[cols];
        foreach (var r in rows) for (int c = 0; c < cols; c++) if (r[c] != null) w[c] = Math.Max(w[c], r[c].Length);
        foreach (var r in rows)
        {
            var sb = new StringBuilder("  ");
            for (int c = 0; c < cols; c++)
            {
                if (r[c] == null) continue;
                sb.Append(c == cols - 1 ? r[c] : r[c].PadRight(w[c] + 2));
            }
            Out.Line(sb.ToString().TrimEnd());
        }
    }

    static int Open(Args a)
    {
        Limit(a, 1, "cprof open <name>");
        var list = Store.Load();
        Profile p = Need(list, a.P(0), "For example: cprof open Work");
        ClaudeApp.Require();
        ClaudeApp.Open(p);
        EnsureHelper();
        Out.Ok("Opening '" + p.Name + "'.");
        return 0;
    }

    static int Icon(Args a)
    {
        Limit(a, 1, "cprof icon <name> [--color <c>] [--letter <A>] [--icon <file.ico>]");
        var list = Store.Load();
        Profile p = Need(list, a.P(0), "For example: cprof icon Work --color green");
        if (a.O("color") == null && a.O("letter") == null && a.O("icon") == null)
        {
            Out.Line("'" + p.Name + "' uses: " + IconLabel(p) + "   (" + p.IconPath + ")");
            Out.Hint("Change it: cprof icon " + Quote(p.Name) + " --color green --letter G   (--letter none: no badge)");
            Out.Hint("Colours: " + Palette.Names() + ", or a hex value like #2563EB");
            return 0;
        }
        ClaudeInstall app = ClaudeApp.Require();
        if (a.O("color") != null) p.Color = Palette.Resolve(a.O("color"));
        if (a.O("letter") != null) p.Letter = CheckLetter(a.O("letter"));
        if (a.O("icon") == null) p.CustomIcon = false;          // colour or letter asked for: draw a new one
        Profiles.ApplyIcon(p, a.O("icon"));
        Profiles.ApplyShortcuts(p, app);
        Store.Save(list);
        EnsureHelper();
        Out.Ok("'" + p.Name + "' now uses: " + IconLabel(p) + ".");
        Out.Hint("Open windows and shortcuts update within a few seconds.");
        return 0;
    }

    static int Rename(Args a)
    {
        var list = Store.Load();
        Profile p = Need(list, a.P(0), "For example: cprof rename Work Office");
        Limit(a, 2, "cprof rename <name> <new name>");
        string fresh = (a.P(1) ?? "").Trim();
        Profiles.ValidateName(fresh);
        CheckNameFree(list, fresh, p);
        ClaudeInstall app = ClaudeApp.Require();
        string old = p.Name;
        bool letterWasDefault = p.Letter == Profiles.DefaultLetter(old);
        Profiles.RemoveShortcuts(p);
        p.Name = fresh;
        if (letterWasDefault && !p.CustomIcon && a.O("letter") == null)
        {
            p.Letter = Profiles.DefaultLetter(fresh);
            Profiles.ApplyIcon(p, null);
        }
        Profiles.ApplyShortcuts(p, app);
        Store.Save(list);
        EnsureHelper();
        Out.Ok("Renamed '" + old + "' to '" + p.Name + "'. Its sign-in and chats are unchanged.");
        return 0;
    }

    static int Remove(Args a)
    {
        Limit(a, 1, "cprof remove <name> [--delete-data] [--yes]");
        var list = Store.Load();
        Profile p = Need(list, a.P(0), "For example: cprof remove Work");
        bool deleteData = a.F("delete-data");
        if (p.IsDefault && deleteData) throw new UserError("'" + p.Name + "' is your normal Claude. cprof never deletes its data; drop --delete-data to just remove the name and icon.");
        if (deleteData)
        {
            var running = ClaudeApp.Running();
            if (running == null) throw new UserError("Could not check whether '" + p.Name + "' is open, so nothing was deleted. Try again.");
            if (ClaudeApp.IsRunning(running, p))
                throw new UserError("'" + p.Name + "' is open. Quit it first (File > Exit in its window; closing the window is not enough), then run this again.");
        }
        string q = p.IsDefault
            ? "Remove the name and icon '" + p.Name + "' from your normal Claude? (Nothing else changes.)"
            : deleteData
                ? "Remove '" + p.Name + "' AND delete its sign-in and chats in " + p.DataDir + "? This cannot be undone."
                : "Remove '" + p.Name + "'? Its shortcuts go; its data stays in " + p.DataDir + ".";
        if (!Confirm(a, q)) { Out.Line("Nothing was changed."); return 0; }

        Profiles.RemoveShortcuts(p);
        list.Remove(p);
        Store.Save(list);                // first: the helper re-marks windows from this file
        Profiles.UntagWindows(p);
        try { if (p.IconPath != null && Store.NormPath(Path.GetDirectoryName(p.IconPath)) == Store.NormPath(Store.IconsDir)) File.Delete(p.IconPath); } catch { }
        if (deleteData && Directory.Exists(p.DataDir))
        {
            try { Directory.Delete(p.DataDir, true); }
            catch (Exception e) { Out.Warn("Some files could not be deleted (" + e.Message + "). Delete this folder by hand: " + p.DataDir); }
        }
        Out.Ok("Removed '" + p.Name + "'.");
        if (!p.IsDefault && !deleteData)
            Out.Hint("To bring it back signed in: cprof add " + Quote(p.Name) + " --data-dir \"" + p.DataDir + "\"");
        if (list.Count == 0 && !Service.Disabled) { Service.Uninstall(); Out.Hint("That was the last profile, so the taskbar helper was switched off."); }
        return 0;
    }

    static int Helper(Args a)
    {
        Limit(a, 1, "cprof helper status|start|stop|install|uninstall");
        string sub = (a.P(0) ?? "status").ToLowerInvariant();
        switch (sub)
        {
            case "status":
                Out.Line("Starts at sign-in: " + (Service.IsInstalled() ? "yes (scheduled task \"" + Service.TaskName + "\")" : "no"));
                Out.Line("Running now:       " + (Service.IsRunning() ? "yes" : "no"));
                Out.Line("Log:               " + Store.LogPath);
                return 0;
            case "install": Service.Install(); Service.Start(); Out.Ok("The helper starts at sign-in and is running now."); return 0;
            case "start":
                if (!Service.IsInstalled()) Service.Install();
                Service.Start();
                if (Service.IsRunning()) Out.Ok("The helper is running."); else throw new UserError("The helper did not start. See " + Store.LogPath);
                return 0;
            case "stop": Service.Stop(); Out.Ok("The helper is stopped. It starts again at the next sign-in; 'cprof helper uninstall' turns that off."); return 0;
            case "uninstall": Service.Uninstall(); Out.Ok("The helper is off and no longer starts at sign-in. Open windows share Claude's normal taskbar icon again."); return 0;
            default: throw new UserError("Use: cprof helper status|start|stop|install|uninstall");
        }
    }

    static void Check(bool ok, string what, string fix, ref int problems)
    {
        if (ok) Out.Ok(what);
        else { Out.Warn(what); if (fix != null) Out.Hint("Fix: " + fix); problems++; }
    }

    static int Doctor()
    {
        int problems = 0;
        ClaudeInstall app = ClaudeApp.Detect();
        Check(app.Kind != InstallKind.None, "Claude Desktop: " + app.Describe(), "install it from https://claude.ai/download and open it once", ref problems);
        if (app.Kind == InstallKind.PerUser) Out.Hint("Note: cprof was developed against the Microsoft Store version; the per-user install is supported but less tested.");
        var list = Store.Load();
        Out.Line("    Profiles: " + list.Count + "   (" + Store.ConfigPath + ")");
        foreach (var p in list)
        {
            bool icon = p.IconPath != null && File.Exists(p.IconPath);
            bool lnk = File.Exists(Path.Combine(Store.ShortcutsDir, p.ShortcutName + ".lnk")) && File.Exists(Path.Combine(Store.StartMenuDir, p.ShortcutName + ".lnk"));
            bool data = p.IsDefault || Directory.Exists(p.DataDir);
            Check(icon && lnk && data, "Profile '" + p.Name + "': " + (icon ? "icon ok" : "icon MISSING") + ", " + (lnk ? "shortcuts ok" : "shortcut MISSING") + ", " + (data ? "data ok" : "data folder MISSING"),
                data ? "cprof repair" : "the data folder " + p.DataDir + " is gone; 'cprof remove " + Quote(p.Name) + "' and add it again", ref problems);
        }
        if (!Service.Disabled && list.Count > 0)
        {
            Check(Service.IsInstalled(), "Helper starts at sign-in", "cprof repair", ref problems);
            Check(Service.IsRunning(), "Helper is running", "cprof repair", ref problems);
        }
        string path = Environment.GetEnvironmentVariable("Path", EnvironmentVariableTarget.User) ?? "";
        bool onPath = false;
        foreach (string part in path.Split(';')) if (Store.NormPath(part) == Store.NormPath(AppDomain.CurrentDomain.BaseDirectory)) onPath = true;
        if (!onPath) Out.Hint("Note: this cprof.exe is not on your PATH (" + AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\') + "). install.ps1 adds it.");
        Out.Line("");
        Out.Line(problems == 0 ? "Everything looks good." : problems + " thing(s) need attention.");
        return problems == 0 ? 0 : 1;
    }

    static int Repair()
    {
        ClaudeInstall app = ClaudeApp.Require();
        var list = Store.Load();
        foreach (var p in list)
        {
            if (!p.IsDefault) Directory.CreateDirectory(p.DataDir);
            if (p.IconPath == null || !File.Exists(p.IconPath)) { p.CustomIcon = false; Profiles.ApplyIcon(p, null); }
            Profiles.ApplyShortcuts(p, app);
        }
        Store.Save(list);
        if (!Service.Disabled && list.Count > 0)
        {
            Service.Stop();
            Service.Install();
            Service.Start();
        }
        Out.Ok("Recreated icons and shortcuts for " + list.Count + " profile(s)" + (list.Count > 0 && !Service.Disabled ? " and restarted the helper." : "."));
        return 0;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint msg, UIntPtr wParam, string lParam, uint flags, uint timeout, out UIntPtr result);

    static int Uninstall(Args a)
    {
        Limit(a, 0, "cprof uninstall [--delete-data] [--yes]");
        var list = Store.Load();
        bool deleteData = a.F("delete-data");
        var running = ClaudeApp.Running();
        if (deleteData)
        {
            if (running == null) throw new UserError("Could not check which profiles are open, so nothing was deleted. Try again.");
            foreach (var p in list)
                if (!p.IsDefault && ClaudeApp.IsRunning(running, p))
                    throw new UserError("'" + p.Name + "' is open. Quit it first (File > Exit in its window), then run this again.");
        }
        string q = deleteData
            ? "Remove cprof, its shortcuts and helper, AND delete the sign-ins and chats of every extra profile? This cannot be undone."
            : "Remove cprof, its shortcuts and its helper? Profile data (sign-ins, chats) is kept in " + Store.ProfilesDir + ".";
        if (!Confirm(a, q)) { Out.Line("Nothing was changed."); return 0; }

        if (!Service.Disabled) Service.Uninstall();       // first, or the helper would mark the windows again
        foreach (var p in list) { Profiles.RemoveShortcuts(p); Profiles.UntagWindows(p); }

        // Take our folder off the user's PATH. Read it raw so entries like %USERPROFILE%\bin stay as written,
        // and write nothing at all when our folder is not on it.
        try
        {
            using (RegistryKey key = Registry.CurrentUser.OpenSubKey("Environment", true))
            {
                string path = key.GetValue("Path", "", RegistryValueOptions.DoNotExpandEnvironmentNames) as string ?? "";
                var keep = new List<string>(); bool found = false;
                foreach (string part in path.Split(';'))
                {
                    if (part.Length == 0) continue;
                    if (Store.NormPath(Environment.ExpandEnvironmentVariables(part)) == Store.NormPath(Store.BinDir)) found = true;
                    else keep.Add(part);
                }
                if (found)
                {
                    key.SetValue("Path", string.Join(";", keep.ToArray()), key.GetValueKind("Path"));
                    UIntPtr r;   // tell Explorer and new terminals that PATH changed
                    SendMessageTimeout((IntPtr)0xffff, 0x1A, UIntPtr.Zero, "Environment", 2, 1000, out r);
                }
            }
        }
        catch { }

        var kept = new List<string>();
        foreach (var p in list)
        {
            if (p.IsDefault) continue;
            bool inside = Store.NormPath(p.DataDir).StartsWith(Store.NormPath(Store.ProfilesDir) + "\\");
            if (deleteData && inside) { try { Directory.Delete(p.DataDir, true); } catch { kept.Add(p.DataDir); } }
            else if (Directory.Exists(p.DataDir)) kept.Add(p.DataDir);
        }
        foreach (string f in new[] { Store.ConfigPath, Store.LogPath }) { try { File.Delete(f); } catch { } }
        foreach (string d in new[] { Store.IconsDir, Store.ShortcutsDir }) { try { if (Directory.Exists(d)) Directory.Delete(d, true); } catch { } }
        try { if (Directory.Exists(Store.ProfilesDir) && Directory.GetFileSystemEntries(Store.ProfilesDir).Length == 0) Directory.Delete(Store.ProfilesDir); } catch { }

        // cprof.exe cannot delete itself while it runs; a hidden cmd does it a moment later.
        if (Store.NormPath(AppDomain.CurrentDomain.BaseDirectory) == Store.NormPath(Store.BinDir))
        {
            try
            {
                string script = "/c ping -n 3 127.0.0.1 >nul & rd /s /q \"" + Store.BinDir + "\" & rd \"" + Store.Home + "\" 2>nul";
                var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"), script);
                psi.UseShellExecute = false; psi.CreateNoWindow = true;
                psi.WorkingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
                using (Process.Start(psi)) { }
            }
            catch { }
        }
        Out.Ok("cprof is removed. Your normal Claude is exactly as it was.");
        foreach (string k in kept) Out.Hint("Kept profile data: " + k);
        if (kept.Count > 0) Out.Hint("Delete those folders yourself if you no longer want the sign-ins and chats in them.");
        return 0;
    }

    // ---------- menu ----------

    static int Menu()
    {
        while (true)
        {
            var list = Store.Load();
            Out.Line("");
            Out.Line("Claude profiles");
            Out.Line("");
            if (list.Count == 0) Out.Line("  (none yet)");
            else PrintTable(list, ClaudeApp.Running(), false);
            Out.Line("");
            Console.Write("  [a] add   [o] open   [i] change icon   [n] rename   [r] remove   [d] doctor   [q] quit  > ");
            string c = (Console.ReadLine() ?? "q").Trim().ToLowerInvariant();
            try
            {
                if (c == "q" || c == "quit" || c == "exit") return 0;
                if (c == "a") MenuAdd(list);
                else if (c == "o") { string n = Ask("  Open which profile (name or number)", null); if (n != null) Run(new[] { "open", n }); }
                else if (c == "i")
                {
                    string n = Ask("  Change the icon of which profile (name or number)", null); if (n == null) continue;
                    Profile p = Need(list, n, "");
                    Out.Line("  '" + p.Name + "' uses now: " + IconLabel(p));
                    string keep = p.CustomIcon ? "keep" : Palette.NameOf(p.Color);
                    string col = PickColor(list, p, keep);
                    string oldLet = string.IsNullOrEmpty(p.Letter) ? "none" : p.Letter;
                    string let = Ask("  Letter on the badge (1-2 characters, or none)", oldLet);
                    bool sameColor = col == "keep" || (!p.CustomIcon && Palette.Resolve(col) == p.Color);
                    if (sameColor && let == oldLet) { Out.Line("  Nothing changed."); continue; }
                    var argv = new List<string>(new[] { "icon", p.Name, "--letter", let });
                    if (col != "keep") { argv.Add("--color"); argv.Add(col); }
                    Run(argv.ToArray());
                }
                else if (c == "n")
                {
                    string n = Ask("  Rename which profile", null); if (n == null) continue;
                    string to = Ask("  New name", null); if (to == null) continue;
                    Run(new[] { "rename", n, to });
                }
                else if (c == "r") { string n = Ask("  Remove which profile", null); if (n != null) Run(new[] { "remove", n }); }
                else if (c == "d") Doctor();
                else if (c.Length > 0)
                {
                    // a bare name or number opens that profile
                    if (Store.Find(list, c) != null) Run(new[] { "open", c });
                    else Out.Warn("Type one of the letters shown, or a profile's name or number to open it.");
                }
            }
            catch (UserError e) { Out.Error(e.Message); }
        }
    }

    static ConsoleColor Swatch(string colorName)
    {
        switch (colorName)
        {
            case "blue": return ConsoleColor.Blue;
            case "orange": return ConsoleColor.DarkYellow;
            case "green": return ConsoleColor.Green;
            case "purple": return ConsoleColor.DarkMagenta;
            case "red": return ConsoleColor.Red;
            case "teal": return ConsoleColor.DarkCyan;
            case "pink": return ConsoleColor.Magenta;
            case "yellow": return ConsoleColor.Yellow;
            case "black": return ConsoleColor.DarkGray;
            default: return ConsoleColor.Gray;
        }
    }

    // Show every colour as a numbered row (with who uses it) and read the choice:
    // a number, a name, a #hex value, or Enter for the suggestion.
    static string PickColor(List<Profile> list, Profile current, string suggestion)
    {
        int count = Palette.Named.GetLength(0);
        Out.Line("  Colours:");
        for (int i = 0; i < count; i++)
        {
            string name = Palette.Named[i, 0];
            var users = new List<string>();
            foreach (var x in list)
                if (!x.CustomIcon && string.Equals(x.Color, Palette.Named[i, 1], StringComparison.OrdinalIgnoreCase))
                    users.Add(x == current ? "this profile now" : "used by " + x.Name);
            Console.Write("    " + (i + 1).ToString().PadLeft(2) + "  ");
            if (!Console.IsOutputRedirected) { Console.ForegroundColor = Swatch(name); Console.Write("\u25A0\u25A0 "); Console.ResetColor(); }
            Console.WriteLine(name.PadRight(8) + (users.Count > 0 ? "(" + string.Join(", ", users.ToArray()) + ")" : ""));
        }
        string r = Ask("  Pick a number or name, or type a #hex value", suggestion);
        int k;
        return int.TryParse(r, out k) && k >= 1 && k <= count ? Palette.Named[k - 1, 0] : r;
    }

    static void MenuAdd(List<Profile> list)
    {
        bool hasDefault = list.Exists(delegate(Profile p) { return p.IsDefault; });
        bool makeDefault = false;
        if (!hasDefault)
        {
            Out.Line("  What is this profile for?");
            Out.Line("    1  A new, separate sign-in (a second account)");
            Out.Line("    2  The Claude I already use - just give it a name and colour");
            makeDefault = Ask("  Choose", "1") == "2";
        }
        string name = Ask("  Name (for example " + (makeDefault ? "Personal" : "Work") + ")", null);
        if (name == null) return;
        string col = PickColor(list, null, Palette.NameOf(Palette.NextUnused(list)));
        var argv = new List<string>(new[] { "add", name, "--color", col });
        if (makeDefault) argv.Add("--default");
        Run(argv.ToArray());
    }
}
