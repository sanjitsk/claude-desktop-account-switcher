// Where cprof keeps its things, and the list of profiles (config.json).
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

class UserError : Exception { public UserError(string m) : base(m) { } }

class Profile
{
    public string Name;        // what you see: shortcut name, taskbar tooltip
    public string Slug;        // folder/file-safe id, never changes
    public bool IsDefault;     // true = Claude's own normal install, just given a name and icon
    public string DataDir;     // null for the default profile
    public string Color;       // #RRGGBB
    public string Letter;      // badge text
    public string IconPath;    // .ico in use
    public bool CustomIcon;    // user-supplied .ico (not generated)
    public string AppId;       // taskbar identity, never changes
    public bool Desktop = true;

    public string ShortcutName { get { return Name.StartsWith("Claude", StringComparison.OrdinalIgnoreCase) ? Name : "Claude " + Name; } }
}

static class Store
{
    public static string Home
    {
        get
        {
            string env = Environment.GetEnvironmentVariable("CPROF_HOME");
            if (!string.IsNullOrEmpty(env)) return Path.GetFullPath(env);
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude-profiles");
        }
    }
    public static string ConfigPath { get { return Path.Combine(Home, "config.json"); } }
    public static string IconsDir { get { return Path.Combine(Home, "icons"); } }
    public static string ProfilesDir { get { return Path.Combine(Home, "profiles"); } }
    public static string ShortcutsDir { get { return Path.Combine(Home, "shortcuts"); } }
    public static string BinDir { get { return Path.Combine(Home, "bin"); } }
    public static string LogPath { get { return Path.Combine(Home, "helper.log"); } }

    public static string DesktopDir
    {
        get
        {
            string env = Environment.GetEnvironmentVariable("CPROF_DESKTOP_DIR");
            return string.IsNullOrEmpty(env) ? Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory) : env;
        }
    }
    public static string StartMenuDir
    {
        get
        {
            string env = Environment.GetEnvironmentVariable("CPROF_STARTMENU_DIR");
            return string.IsNullOrEmpty(env) ? Environment.GetFolderPath(Environment.SpecialFolder.Programs) : env;
        }
    }
    public static string TaskbarPinsDir
    {
        get
        {
            string env = Environment.GetEnvironmentVariable("CPROF_TASKBAR_DIR");
            return string.IsNullOrEmpty(env) ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar") : env;
        }
    }

    public static string NormPath(string p)
    {
        if (string.IsNullOrEmpty(p)) return "";
        try { p = Path.GetFullPath(p); } catch { }
        return p.TrimEnd('\\', '/').ToLowerInvariant();
    }

    static string S(Dictionary<string, object> d, string k)
    {
        object v; return d.TryGetValue(k, out v) && v != null ? v.ToString() : null;
    }
    static bool B(Dictionary<string, object> d, string k, bool def)
    {
        object v; return d.TryGetValue(k, out v) && v is bool ? (bool)v : def;
    }

    public static List<Profile> Load()
    {
        var list = new List<Profile>();
        if (!File.Exists(ConfigPath)) return list;
        string text = null;
        for (int i = 0; i < 5 && text == null; i++)
        {
            try { text = File.ReadAllText(ConfigPath, Encoding.UTF8); }
            catch (IOException) { System.Threading.Thread.Sleep(60); }
        }
        if (string.IsNullOrWhiteSpace(text)) return list;
        Dictionary<string, object> root;
        try { root = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(text); }
        catch (Exception e) { throw new UserError("config.json is not valid JSON (" + e.Message + "): " + ConfigPath); }
        object arr;
        if (root == null || !root.TryGetValue("profiles", out arr) || !(arr is IEnumerable)) return list;
        foreach (object o in (IEnumerable)arr)
        {
            var d = o as Dictionary<string, object>;
            if (d == null) continue;
            var p = new Profile();
            p.Name = S(d, "name"); p.Slug = S(d, "slug");
            p.IsDefault = B(d, "default", false);
            p.DataDir = S(d, "dataDir");
            p.Color = S(d, "color") ?? "#2563EB";
            p.Letter = S(d, "letter") ?? "";
            p.IconPath = S(d, "icon");
            p.CustomIcon = B(d, "customIcon", false);
            p.AppId = S(d, "appId");
            p.Desktop = B(d, "desktop", true);
            if (string.IsNullOrEmpty(p.Name) || string.IsNullOrEmpty(p.Slug) || string.IsNullOrEmpty(p.AppId)) continue;
            if (!p.IsDefault && string.IsNullOrEmpty(p.DataDir)) continue;   // would be mistaken for the default app
            list.Add(p);
        }
        return list;
    }

    public static string Q(string s)
    {
        if (s == null) return "null";
        var sb = new StringBuilder("\"");
        foreach (char c in s)
        {
            switch (c)
            {
                case '"': sb.Append("\\\""); break;
                case '\\': sb.Append("\\\\"); break;
                case '\n': sb.Append("\\n"); break;
                case '\r': sb.Append("\\r"); break;
                case '\t': sb.Append("\\t"); break;
                default:
                    if (c < 0x20) sb.Append("\\u" + ((int)c).ToString("x4")); else sb.Append(c);
                    break;
            }
        }
        return sb.Append('"').ToString();
    }

    public static void Save(List<Profile> list)
    {
        Directory.CreateDirectory(Home);
        var sb = new StringBuilder();
        sb.Append("{\n  \"version\": 1,\n  \"profiles\": [");
        for (int i = 0; i < list.Count; i++)
        {
            Profile p = list[i];
            sb.Append(i == 0 ? "\n" : ",\n");
            sb.Append("    {\n");
            sb.Append("      \"name\": " + Q(p.Name) + ",\n");
            sb.Append("      \"slug\": " + Q(p.Slug) + ",\n");
            sb.Append("      \"default\": " + (p.IsDefault ? "true" : "false") + ",\n");
            sb.Append("      \"dataDir\": " + Q(p.DataDir) + ",\n");
            sb.Append("      \"color\": " + Q(p.Color) + ",\n");
            sb.Append("      \"letter\": " + Q(p.Letter) + ",\n");
            sb.Append("      \"icon\": " + Q(p.IconPath) + ",\n");
            sb.Append("      \"customIcon\": " + (p.CustomIcon ? "true" : "false") + ",\n");
            sb.Append("      \"appId\": " + Q(p.AppId) + ",\n");
            sb.Append("      \"desktop\": " + (p.Desktop ? "true" : "false") + "\n");
            sb.Append("    }");
        }
        sb.Append(list.Count == 0 ? "]\n}\n" : "\n  ]\n}\n");
        string tmp = ConfigPath + ".tmp";
        File.WriteAllText(tmp, sb.ToString(), new UTF8Encoding(false));
        if (File.Exists(ConfigPath)) File.Replace(tmp, ConfigPath, null); else File.Move(tmp, ConfigPath);
    }

    public static Profile Find(List<Profile> list, string token)
    {
        if (string.IsNullOrEmpty(token)) return null;
        foreach (var p in list) if (string.Equals(p.Name, token, StringComparison.OrdinalIgnoreCase)) return p;
        int n;
        if (int.TryParse(token, out n) && n >= 1 && n <= list.Count) return list[n - 1];
        foreach (var p in list) if (string.Equals(p.Slug, token, StringComparison.OrdinalIgnoreCase)) return p;
        Profile hit = null; int hits = 0;
        foreach (var p in list) if (p.Name.StartsWith(token, StringComparison.OrdinalIgnoreCase)) { hit = p; hits++; }
        return hits == 1 ? hit : null;
    }
}
