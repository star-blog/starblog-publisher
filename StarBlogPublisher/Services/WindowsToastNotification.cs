using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32;

namespace StarBlogPublisher.Services;

/// <summary>
/// Unpackaged Win32 notification. Sets an AppUserModelID and shows a notification-center
/// balloon through the tray icon API, which Windows 10/11 surfaces in the OS flyout.
/// </summary>
[SupportedOSPlatform("windows")]
internal static class WindowsToastNotification {
    private const uint NimAdd = 0;
    private const uint NimModify = 1;
    private const uint NimDelete = 2;
    private const uint NifMessage = 0x00000001;
    private const uint NifIcon = 0x00000002;
    private const uint NifTip = 0x00000004;
    private const uint NifState = 0x00000008;
    private const uint NifInfo = 0x00000010;
    private const uint NisHidden = 0x00000001;
    private const uint NiifInfo = 0x00000001;
    private const uint NotifyId = 0x5142;
    private static readonly IntPtr HwndMessage = new(-3);
    private static bool _initialized;
    private static bool _iconAdded;
    private static IntPtr _hwnd;
    private static IntPtr _icon;

    public static void Initialize() {
        if (_initialized) return;
        SetCurrentProcessExplicitAppUserModelID(SystemNotificationService.AppUserModelId);
        EnsureAppUserModelRegistration();
        EnsureStartMenuShortcut();
        _initialized = true;
    }

    public static void Show(string title, string body) {
        Initialize();
        EnsureNotifyIcon();

        var data = CreateNotifyData();
        data.uFlags = NifInfo | NifState;
        data.dwState = NisHidden;
        data.dwStateMask = NisHidden;
        data.szInfoTitle = Truncate(title, 63);
        data.szInfo = Truncate(body, 255);
        data.dwInfoFlags = NiifInfo;
        if (!Shell_NotifyIcon(NimModify, ref data) && !_iconAdded) {
            throw new InvalidOperationException("Shell_NotifyIcon modify failed.");
        }
    }

    public static void Shutdown() {
        if (!_iconAdded) return;
        var data = CreateNotifyData();
        Shell_NotifyIcon(NimDelete, ref data);
        _iconAdded = false;
        if (_icon != IntPtr.Zero) {
            DestroyIcon(_icon);
            _icon = IntPtr.Zero;
        }
        if (_hwnd != IntPtr.Zero) {
            DestroyWindow(_hwnd);
            _hwnd = IntPtr.Zero;
        }
    }

    private static void EnsureNotifyIcon() {
        if (_iconAdded) return;

        _hwnd = CreateWindowEx(0, "STATIC", "StarBlogPublisherNotify", 0, 0, 0, 0, 0, HwndMessage, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        if (_hwnd == IntPtr.Zero) {
            throw new InvalidOperationException("CreateWindowEx failed: 0x" + Marshal.GetLastPInvokeError().ToString("X8"));
        }

        _icon = ExtractAppIcon();
        var data = CreateNotifyData();
        data.uFlags = NifMessage | NifIcon | NifTip | NifState;
        data.dwState = NisHidden;
        data.dwStateMask = NisHidden;
        data.szTip = SystemNotificationService.AppDisplayName;
        if (!Shell_NotifyIcon(NimAdd, ref data)) {
            throw new InvalidOperationException("Shell_NotifyIcon add failed.");
        }

        _iconAdded = true;
    }

    private static NOTIFYICONDATA CreateNotifyData() => new() {
        cbSize = Marshal.SizeOf<NOTIFYICONDATA>(),
        hWnd = _hwnd,
        uID = NotifyId,
        hIcon = _icon,
        szTip = string.Empty,
        szInfo = string.Empty,
        szInfoTitle = string.Empty
    };

    private static IntPtr ExtractAppIcon() {
        var path = GetApplicationPath();
        if (string.IsNullOrEmpty(path) || !File.Exists(path)) return IntPtr.Zero;
        var large = new IntPtr[1];
        if (ExtractIconEx(path, 0, large, null, 1) > 0) return large[0];
        return IntPtr.Zero;
    }

    private static void EnsureAppUserModelRegistration() {
        using var key = Registry.CurrentUser.CreateSubKey(@"Software\Classes\AppUserModelId\" + SystemNotificationService.AppUserModelId);
        if (key == null) return;
        key.SetValue("DisplayName", SystemNotificationService.AppDisplayName);
        var icon = GetApplicationPath();
        if (!string.IsNullOrEmpty(icon)) key.SetValue("IconUri", icon);
    }

    private static void EnsureStartMenuShortcut() {
        var exePath = GetApplicationPath();
        if (string.IsNullOrEmpty(exePath) || !File.Exists(exePath)) return;

        var programs = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.StartMenu), "Programs");
        Directory.CreateDirectory(programs);
        var shortcutPath = Path.Combine(programs, SystemNotificationService.AppDisplayName + ".lnk");

        var link = (IShellLinkW)new ShellLink();
        link.SetPath(exePath);
        var directory = Path.GetDirectoryName(exePath);
        if (!string.IsNullOrEmpty(directory)) link.SetWorkingDirectory(directory);
        link.SetDescription(SystemNotificationService.AppDisplayName);
        link.SetIconLocation(exePath, 0);

        var store = (IPropertyStore)link;
        var key = AppUserModelIdPropertyKey;
        var variant = PropVariantFromString(SystemNotificationService.AppUserModelId);
        try {
            store.SetValue(ref key, ref variant);
            store.Commit();
        }
        finally {
            PropVariantClear(ref variant);
        }

        ((IPersistFile)link).Save(shortcutPath, true);
    }

    private static string GetApplicationPath() {
        var apphost = Path.Combine(AppContext.BaseDirectory, "StarBlogPublisher.exe");
        if (File.Exists(apphost)) return apphost;
        return Environment.ProcessPath ?? apphost;
    }

    private static string Truncate(string value, int maxChars) {
        if (string.IsNullOrEmpty(value) || value.Length <= maxChars) return value ?? string.Empty;
        return value[..maxChars];
    }

    private static PROPERTYKEY AppUserModelIdPropertyKey => new() {
        fmtid = new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"),
        pid = 5
    };

    private static PROPVARIANT PropVariantFromString(string value) => new() {
        vt = 31,
        pointerValue = Marshal.StringToCoTaskMemUni(value)
    };

    [DllImport("ole32.dll")]
    private static extern int PropVariantClear(ref PROPVARIANT pvar);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SetCurrentProcessExplicitAppUserModelID(string appID);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern bool Shell_NotifyIcon(uint dwMessage, ref NOTIFYICONDATA lpData);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern uint ExtractIconEx(string lpszFile, int nIconIndex, [Out] IntPtr[]? phiconLarge, [Out] IntPtr[]? phiconSmall, uint nIcons);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyWindow(IntPtr hWnd);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateWindowEx(
        int dwExStyle, string lpClassName, string lpWindowName, int dwStyle,
        int x, int y, int nWidth, int nHeight,
        IntPtr hWndParent, IntPtr hMenu, IntPtr hInstance, IntPtr lpParam);

    [ComImport]
    [Guid("00021401-0000-0000-C000-000000000046")]
    private class ShellLink { }

    [ComImport]
    [Guid("000214F9-0000-0000-C000-000000000046")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellLinkW {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] char[] pszFile, int cchMaxPath, IntPtr pfd, int fFlags);
        void GetIDList(out IntPtr ppidl);
        void SetIDList(IntPtr pidl);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] char[] pszName, int cchMaxName);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string pszName);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] char[] pszDir, int cchMaxPath);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string pszDir);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] char[] pszArgs, int cchMaxPath);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string pszArgs);
        void GetHotkey(out short pwHotkey);
        void SetHotkey(short wHotkey);
        void GetShowCmd(out int piShowCmd);
        void SetShowCmd(int iShowCmd);
        void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] char[] pszIconPath, int cchIconPath, out int piIcon);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string pszIconPath, int iIcon);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string pszPathRel, int dwReserved);
        void Resolve(IntPtr hwnd, int fFlags);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string pszFile);
    }

    [ComImport]
    [Guid("0000010b-0000-0000-C000-000000000046")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPersistFile {
        void GetClassID(out Guid pClassID);
        [PreserveSig] int IsDirty();
        void Load([MarshalAs(UnmanagedType.LPWStr)] string pszFileName, int dwMode);
        void Save([MarshalAs(UnmanagedType.LPWStr)] string pszFileName, [MarshalAs(UnmanagedType.Bool)] bool fRemember);
        void SaveCompleted([MarshalAs(UnmanagedType.LPWStr)] string pszFileName);
        void GetCurFile([MarshalAs(UnmanagedType.LPWStr)] out string ppszFileName);
    }

    [ComImport]
    [Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore {
        void GetCount(out uint cProps);
        void GetAt(uint iProp, out PROPERTYKEY pkey);
        void GetValue(ref PROPERTYKEY key, out PROPVARIANT pv);
        void SetValue(ref PROPERTYKEY key, ref PROPVARIANT pv);
        void Commit();
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NOTIFYICONDATA {
        public int cbSize;
        public IntPtr hWnd;
        public uint uID;
        public uint uFlags;
        public uint uCallbackMessage;
        public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string szTip;
        public uint dwState;
        public uint dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string szInfo;
        public uint uTimeoutOrVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
        public string szInfoTitle;
        public uint dwInfoFlags;
        public Guid guidItem;
        public IntPtr hBalloonIcon;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct PROPERTYKEY {
        public Guid fmtid;
        public uint pid;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PROPVARIANT {
        public ushort vt;
        public ushort wReserved1;
        public ushort wReserved2;
        public ushort wReserved3;
        public IntPtr pointerValue;
    }
}
