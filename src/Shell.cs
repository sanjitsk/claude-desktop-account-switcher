// Windows shell plumbing: shortcuts, taskbar identity (AppUserModelID) of windows and shortcuts.
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;

static class Shell
{
    [StructLayout(LayoutKind.Sequential)]
    struct PROPERTYKEY { public Guid fmtid; public uint pid; public PROPERTYKEY(Guid g, uint p) { fmtid = g; pid = p; } }

    [StructLayout(LayoutKind.Explicit, Size = 24)]
    struct PROPVARIANT
    {
        [FieldOffset(0)] public ushort vt;
        [FieldOffset(8)] public IntPtr p;
        public static PROPVARIANT FromString(string s) { var v = new PROPVARIANT(); v.vt = 31; v.p = Marshal.StringToCoTaskMemUni(s); return v; }
        public string AsString() { return vt == 31 ? Marshal.PtrToStringUni(p) : null; }
    }

    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IPropertyStore
    {
        void GetCount(out uint c);
        void GetAt(uint i, out PROPERTYKEY k);
        void GetValue(ref PROPERTYKEY k, out PROPVARIANT v);
        void SetValue(ref PROPERTYKEY k, ref PROPVARIANT v);
        void Commit();
    }

    [ComImport, Guid("00021401-0000-0000-C000-000000000046")] class CShellLink { }

    [DllImport("shell32.dll")] static extern int SHGetPropertyStoreForWindow(IntPtr hwnd, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out IPropertyStore ps);
    [DllImport("shell32.dll")] static extern void SHChangeNotify(int eventId, uint flags, IntPtr a, IntPtr b);
    [DllImport("ole32.dll")] static extern int PropVariantClear(ref PROPVARIANT v);
    delegate bool EnumProc(IntPtr h, IntPtr l);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc f, IntPtr l);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h, uint cmd);

    static readonly Guid FMT = new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3");
    static PROPERTYKEY K_ID = new PROPERTYKEY(FMT, 5);       // System.AppUserModel.ID
    static PROPERTYKEY K_CMD = new PROPERTYKEY(FMT, 2);      // RelaunchCommand
    static PROPERTYKEY K_ICON = new PROPERTYKEY(FMT, 3);     // RelaunchIconResource
    static PROPERTYKEY K_NAME = new PROPERTYKEY(FMT, 4);     // RelaunchDisplayNameResource
    static Guid IID_PS = new Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99");

    /// Visible, unowned top-level windows that belong to any of the given process ids.
    public static List<IntPtr> FindWindows(ICollection<int> pids)
    {
        var set = new HashSet<uint>(); foreach (var p in pids) set.Add((uint)p);
        var res = new List<IntPtr>();
        EnumWindows(delegate(IntPtr h, IntPtr l) {
            uint pid; GetWindowThreadProcessId(h, out pid);
            if (set.Contains(pid) && IsTaskbarWindow(h)) res.Add(h);
            return true;
        }, IntPtr.Zero);
        return res;
    }

    public static bool IsTaskbarWindow(IntPtr h) { return IsWindowVisible(h) && GetWindow(h, 4) == IntPtr.Zero; }

    public static uint WindowPid(IntPtr h) { uint pid; GetWindowThreadProcessId(h, out pid); return pid; }

    static void Set(IPropertyStore ps, PROPERTYKEY k, string val)
    {
        var v = string.IsNullOrEmpty(val) ? new PROPVARIANT() : PROPVARIANT.FromString(val);
        ps.SetValue(ref k, ref v);
        PropVariantClear(ref v);
    }

    static string Get(IPropertyStore ps, PROPERTYKEY k)
    {
        PROPVARIANT v; ps.GetValue(ref k, out v);
        string s = v.AsString(); PropVariantClear(ref v); return s;
    }

    public static string GetWindowAppId(IntPtr h)
    {
        IPropertyStore ps; if (SHGetPropertyStoreForWindow(h, ref IID_PS, out ps) != 0) return null;
        try { return Get(ps, K_ID); } finally { Marshal.ReleaseComObject(ps); }
    }

    public static string GetWindowIcon(IntPtr h)
    {
        IPropertyStore ps; if (SHGetPropertyStoreForWindow(h, ref IID_PS, out ps) != 0) return null;
        try { return Get(ps, K_ICON); } finally { Marshal.ReleaseComObject(ps); }
    }

    /// Give one window its own taskbar identity. Pass appId = null to hand it back to the app's own.
    public static void SetWindowAppId(IntPtr h, string appId, string relaunchCmd, string icon, string name)
    {
        IPropertyStore ps; int hr = SHGetPropertyStoreForWindow(h, ref IID_PS, out ps);
        if (hr != 0) throw new COMException("SHGetPropertyStoreForWindow failed", hr);
        try
        {
            Set(ps, K_ID, null);              // clear first so the relaunch properties are picked up
            Set(ps, K_CMD, relaunchCmd);
            Set(ps, K_ICON, icon);
            Set(ps, K_NAME, name);
            Set(ps, K_ID, appId);
        }
        finally { Marshal.ReleaseComObject(ps); }
    }

    public static string GetShortcutAppId(string lnkPath)
    {
        var link = new CShellLink();
        try
        {
            ((IPersistFile)link).Load(lnkPath, 0);
            return Get((IPropertyStore)link, K_ID);
        }
        catch { return null; }
        finally { Marshal.ReleaseComObject(link); }
    }

    static void SetShortcutAppId(string lnkPath, string appId)
    {
        var link = new CShellLink();
        try
        {
            var pf = (IPersistFile)link;
            pf.Load(lnkPath, 2);
            var ps = (IPropertyStore)link;
            Set(ps, K_ID, appId);
            ps.Commit();
            pf.Save(lnkPath, true);
        }
        finally { Marshal.ReleaseComObject(link); }
    }

    static object Com(object o, string member, BindingFlags how, params object[] args)
    {
        return o.GetType().InvokeMember(member, how, null, o, args);
    }

    /// Create or overwrite a .lnk. appId ties it to the windows the helper tags with the same id.
    public static void WriteShortcut(string lnkPath, string target, string arguments, string iconFile, string description, string appId)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(lnkPath));
        Type t = Type.GetTypeFromProgID("WScript.Shell");
        object sh = Activator.CreateInstance(t);
        try
        {
            object sc = Com(sh, "CreateShortcut", BindingFlags.InvokeMethod, lnkPath);
            Com(sc, "TargetPath", BindingFlags.SetProperty, target);
            Com(sc, "Arguments", BindingFlags.SetProperty, arguments ?? "");
            Com(sc, "IconLocation", BindingFlags.SetProperty, iconFile + ",0");
            Com(sc, "Description", BindingFlags.SetProperty, description ?? "");
            Com(sc, "WorkingDirectory", BindingFlags.SetProperty, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
            Com(sc, "Save", BindingFlags.InvokeMethod);
            Marshal.ReleaseComObject(sc);
        }
        finally { Marshal.ReleaseComObject(sh); }
        SetShortcutAppId(lnkPath, appId);
    }

    /// Change only the icon of an existing shortcut (used for copies pinned to the taskbar).
    public static void SetShortcutIcon(string lnkPath, string iconFile)
    {
        Type t = Type.GetTypeFromProgID("WScript.Shell");
        object sh = Activator.CreateInstance(t);
        try
        {
            object sc = Com(sh, "CreateShortcut", BindingFlags.InvokeMethod, lnkPath);
            Com(sc, "IconLocation", BindingFlags.SetProperty, iconFile + ",0");
            Com(sc, "Save", BindingFlags.InvokeMethod);
            Marshal.ReleaseComObject(sc);
        }
        finally { Marshal.ReleaseComObject(sh); }
    }

    /// Ask Explorer to re-read icons.
    public static void RefreshIcons() { try { SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero); } catch { } }
}
