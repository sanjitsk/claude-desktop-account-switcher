// What it takes to make a profile real on this computer: its icon file, its shortcuts, its windows.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

static class Profiles
{
    public static string MakeSlug(string name, List<Profile> existing)
    {
        var sb = new StringBuilder();
        foreach (char c in name.ToLowerInvariant())
        {
            if ((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9')) sb.Append(c);
            else if (sb.Length > 0 && sb[sb.Length - 1] != '-') sb.Append('-');
        }
        string slug = sb.ToString().Trim('-');
        if (slug.Length == 0) slug = "profile";
        string candidate = slug; int n = 2;
        while (existing.Exists(delegate(Profile p) { return p.Slug == candidate; })) candidate = slug + "-" + (n++);
        return candidate;
    }

    public static string MakeAppId(string slug, List<Profile> existing)
    {
        var sb = new StringBuilder("ClaudeProfiles.");
        bool up = true;
        foreach (char c in slug)
        {
            if (c == '-') { up = true; continue; }
            sb.Append(up ? char.ToUpperInvariant(c) : c); up = false;
        }
        string id = sb.ToString(), candidate = id; int n = 2;
        while (existing.Exists(delegate(Profile p) { return string.Equals(p.AppId, candidate, StringComparison.OrdinalIgnoreCase); })) candidate = id + (n++);
        return candidate;
    }

    public static void ValidateName(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new UserError("A profile needs a name, for example: cprof add Work");
        if (name.Length > 30) throw new UserError("Keep the name to 30 characters or fewer.");
        if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) throw new UserError("The name cannot contain any of: \\ / : * ? \" < > |");
        if (name.StartsWith("-")) throw new UserError("The name cannot start with '-'.");
        if (name.Equals("Claude", StringComparison.OrdinalIgnoreCase)) throw new UserError("'Claude' alone would clash with the app's own shortcut. Pick a name such as Work or Personal.");
    }

    public static string DefaultLetter(string name)
    {
        foreach (char c in name) if (char.IsLetterOrDigit(c)) return char.ToUpperInvariant(c).ToString();
        return "";
    }

    /// (Re)create the profile's .ico. A fresh file name each time, so Windows never shows a cached old picture.
    public static void ApplyIcon(Profile p, string customIconFile)
    {
        Directory.CreateDirectory(Store.IconsDir);
        string old = p.IconPath;
        string fresh = Path.Combine(Store.IconsDir, p.Slug + "-" + DateTime.UtcNow.Ticks.ToString("x").Substring(6) + ".ico");
        if (customIconFile != null)
        {
            if (!File.Exists(customIconFile)) throw new UserError("Icon file not found: " + customIconFile);
            if (!customIconFile.EndsWith(".ico", StringComparison.OrdinalIgnoreCase)) throw new UserError("The icon must be a .ico file.");
            File.Copy(customIconFile, fresh, true);
            p.CustomIcon = true;
        }
        else if (p.CustomIcon && old != null && File.Exists(old))
        {
            File.Copy(old, fresh, true);        // keep the user's own picture
        }
        else
        {
            IconMaker.Make(fresh, p.Color, p.Letter);
            p.CustomIcon = false;
        }
        p.IconPath = fresh;
        if (old != null && !string.Equals(old, fresh, StringComparison.OrdinalIgnoreCase) &&
            Store.NormPath(Path.GetDirectoryName(old)) == Store.NormPath(Store.IconsDir))
        {
            try { File.Delete(old); } catch { }
        }
    }

    static List<string> ShortcutFolders(Profile p)
    {
        var l = new List<string>();
        l.Add(Store.ShortcutsDir);
        l.Add(Store.StartMenuDir);
        if (p.Desktop) l.Add(Store.DesktopDir);
        return l;
    }

    public static void ApplyShortcuts(Profile p, ClaudeInstall app)
    {
        string target, args;
        ClaudeApp.LaunchCommand(app, p, out target, out args);
        foreach (string dir in ShortcutFolders(p))
            Shell.WriteShortcut(Path.Combine(dir, p.ShortcutName + ".lnk"), target, args, p.IconPath, "Claude - " + p.Name + " profile", p.AppId);
        // Copies the user pinned to the taskbar keep their own icon path; point them at the new file.
        try
        {
            if (Directory.Exists(Store.TaskbarPinsDir))
                foreach (string lnk in Directory.GetFiles(Store.TaskbarPinsDir, "*.lnk"))
                    if (Shell.GetShortcutAppId(lnk) == p.AppId) Shell.SetShortcutIcon(lnk, p.IconPath);
        }
        catch { }
        Shell.RefreshIcons();
    }

    public static void RemoveShortcuts(Profile p)
    {
        var dirs = ShortcutFolders(p);
        if (!dirs.Contains(Store.DesktopDir)) dirs.Add(Store.DesktopDir);
        foreach (string dir in dirs)
        {
            string lnk = Path.Combine(dir, p.ShortcutName + ".lnk");
            try { if (File.Exists(lnk) && Shell.GetShortcutAppId(lnk) == p.AppId) File.Delete(lnk); } catch { }
        }
        Shell.RefreshIcons();
    }

    /// Hand a profile's open windows back to Claude's own taskbar button.
    public static void UntagWindows(Profile p)
    {
        try
        {
            var running = ClaudeApp.Running();
            if (running == null) return;
            string want = p.IsDefault ? "" : Store.NormPath(p.DataDir);
            var pids = new List<int>();
            foreach (var r in running) if (r.DataDir == want) pids.Add(r.Pid);
            if (pids.Count == 0) return;
            foreach (IntPtr h in Shell.FindWindows(pids))
                if (Shell.GetWindowAppId(h) == p.AppId) Shell.SetWindowAppId(h, null, null, null, null);
        }
        catch { }
    }

    public static long FolderSize(string dir)
    {
        long total = 0;
        try
        {
            foreach (string f in Directory.GetFiles(dir)) { try { total += new FileInfo(f).Length; } catch { } }
            foreach (string d in Directory.GetDirectories(dir))
            {
                try { if ((File.GetAttributes(d) & FileAttributes.ReparsePoint) != 0) continue; } catch { continue; }
                total += FolderSize(d);
            }
        }
        catch { }
        return total;
    }

    public static string HumanSize(long bytes)
    {
        if (bytes >= 1L << 30) return (bytes / (double)(1L << 30)).ToString("0.0") + " GB";
        if (bytes >= 1L << 20) return (bytes / (double)(1L << 20)).ToString("0") + " MB";
        return (bytes / 1024.0).ToString("0") + " KB";
    }
}
