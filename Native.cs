using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using System.Threading;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace KenarCubugu
{
    [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)]
    public struct RECT
    {
        public int L, T, R, B;
        public int W => R - L;
        public int H => B - T;
        public bool Has(POINT p) => p.X >= L && p.X < R && p.Y >= T && p.Y < B;
        public bool Same(RECT o) => L == o.L && T == o.T && R == o.R && B == o.B;
    }

    public class Mon
    {
        public IntPtr H;
        public string Id;
        public RECT Bounds, Work;
        public bool Primary;
        public double Scale;

        public static List<Mon> All()
        {
            var list = new List<Mon>();
            Native.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr h, IntPtr dc, ref RECT r, IntPtr l) =>
            {
                var mi = new Native.MONITORINFOEX { cbSize = Marshal.SizeOf(typeof(Native.MONITORINFOEX)) };
                if (!Native.GetMonitorInfo(h, ref mi)) return true;
                // \\.\DISPLAY1 gibi adlar ekran takilip cikinca degisir; monitorun kendi kimligi degismez.
                var dd = new Native.DISPLAY_DEVICE { cb = Marshal.SizeOf(typeof(Native.DISPLAY_DEVICE)) };
                string id = Native.EnumDisplayDevices(mi.szDevice, 0, ref dd, 1) && !string.IsNullOrEmpty(dd.DeviceID) ? dd.DeviceID : mi.szDevice;
                Native.GetDpiForMonitor(h, 0, out uint dx, out uint dy);
                list.Add(new Mon { H = h, Id = id, Bounds = mi.rcMonitor, Work = mi.rcWork, Primary = (mi.dwFlags & 1) != 0, Scale = dx == 0 ? 1 : dx / 96.0 });
                return true;
            }, IntPtr.Zero);
            return list.OrderBy(m => m.Bounds.L).ThenBy(m => m.Bounds.T).ToList();
        }
    }

    static class Native
    {
        public delegate bool MonProc(IntPtr h, IntPtr dc, ref RECT r, IntPtr l);
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct MONITORINFOEX
        {
            public int cbSize; public RECT rcMonitor, rcWork; public int dwFlags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string szDevice;
        }
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct DISPLAY_DEVICE
        {
            public int cb;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceString;
            public int StateFlags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceID;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceKey;
        }
        [StructLayout(LayoutKind.Sequential)]
        struct GUITHREADINFO { public int cbSize, flags; public IntPtr a, f, c, mo, ms, ca; public RECT rc; }

        [DllImport("user32.dll")] public static extern bool EnumDisplayMonitors(IntPtr dc, IntPtr clip, MonProc p, IntPtr l);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern bool GetMonitorInfo(IntPtr h, ref MONITORINFOEX mi);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern bool EnumDisplayDevices(string dev, int n, ref DISPLAY_DEVICE dd, int flags);
        [DllImport("shcore.dll")] public static extern int GetDpiForMonitor(IntPtr h, int type, out uint x, out uint y);
        [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT p);
        [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int hh, int flags);
        [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetClassName(IntPtr h, StringBuilder s, int n);
        [DllImport("user32.dll")] static extern bool GetGUIThreadInfo(int thread, ref GUITHREADINFO g);
        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] public static extern IntPtr GetWindowLong(IntPtr h, int i);
        [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] public static extern IntPtr SetWindowLong(IntPtr h, int i, IntPtr v);
        [DllImport("user32.dll")] public static extern bool AllowSetForegroundWindow(int pid);
        [DllImport("user32.dll")] public static extern short GetAsyncKeyState(int k);

        public static void Place(IntPtr h, RECT r)
        {
            // Iki kez: ilk cagri pencereyi baska olcekli ekrana gecirirse WPF boyutu kendisi degistiriyor.
            for (int i = 0; i < 2; i++) SetWindowPos(h, new IntPtr(-1), r.L, r.T, r.W, r.H, 0x10 | 0x200);
        }

        public static void ToolStyle(IntPtr h, bool clickThrough)
        {
            long ex = GetWindowLong(h, -20).ToInt64() | 0x80 | 0x08000000; // TOOLWINDOW | NOACTIVATE
            if (clickThrough) ex |= 0x20;
            SetWindowLong(h, -20, new IntPtr(ex));
        }

        public static bool MovingWindow()
        {
            var g = new GUITHREADINFO { cbSize = Marshal.SizeOf(typeof(GUITHREADINFO)) };
            return GetGUIThreadInfo(0, ref g) && (g.flags & 2) != 0;
        }

        /// Oyun, video gibi bu ekrani tamamen kaplayan bir pencere onde mi?
        public static bool FullscreenOn(Mon m)
        {
            IntPtr h = GetForegroundWindow();
            if (h == IntPtr.Zero || !GetWindowRect(h, out RECT r)) return false;
            if (r.L > m.Bounds.L || r.T > m.Bounds.T || r.R < m.Bounds.R || r.B < m.Bounds.B) return false;
            long st = GetWindowLong(h, -16).ToInt64();
            if ((st & 0x40000) != 0 || (st & 0xC00000) == 0xC00000) return false; // normal pencere, yalnizca buyutulmus
            var sb = new StringBuilder(64);
            GetClassName(h, sb, 64);
            string c = sb.ToString();
            return c != "Progman" && c != "WorkerW" && c != "XamlExplorerHostIslandWindow" && c != "Windows.UI.Core.CoreWindow";
        }

        public delegate bool WndProc(IntPtr h, IntPtr l);
        [DllImport("user32.dll")] public static extern bool EnumWindows(WndProc p, IntPtr l);
        [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr h);
        [DllImport("user32.dll")] static extern int GetWindowTextLength(IntPtr h);
        [DllImport("user32.dll")] static extern int GetWindowThreadProcessId(IntPtr h, out int pid);
        [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int a, out int v, int cb);
        [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(POINT p);

        public static bool PressedOutside(POINT p)
        {
            if (((GetAsyncKeyState(1) | GetAsyncKeyState(2)) & 0x8000) == 0) return false;
            GetWindowThreadProcessId(WindowFromPoint(p), out int pid);
            return pid != Me;
        }

        static readonly int Me = System.Diagnostics.Process.GetCurrentProcess().Id;

        /// Bu ekranda simge durumuna kucultulmemis bir program penceresi var mi?
        public static bool ProgramOn(Mon m)
        {
            bool found = false;
            EnumWindows((h, l) =>
            {
                if (!IsProgram(h) || !GetWindowRect(h, out RECT r)) return true;
                int w = Math.Min(r.R, m.Bounds.R) - Math.Max(r.L, m.Bounds.L), hh = Math.Min(r.B, m.Bounds.B) - Math.Max(r.T, m.Bounds.T);
                if (w < 40 || hh < 40) return true; // yandaki ekrandan tasan golge payi
                found = true;
                return false;
            }, IntPtr.Zero);
            return found;
        }

        /// Ekranda gercekten gorunen, siradan bir program penceresi mi?
        public static bool IsProgram(IntPtr h)
        {
            if (!IsWindowVisible(h) || IsIconic(h) || GetWindowTextLength(h) == 0) return false;
            // Arac pencereleri, tiklanamayan katmanlar ve odak almayan paneller program sayilmaz.
            if ((GetWindowLong(h, -20).ToInt64() & (0x80 | 0x20 | 0x08000000)) != 0) return false;
            // Baska sanal masaustundeki ya da askiya alinmis pencereler gorunur sayilir ama gizlidir.
            if (DwmGetWindowAttribute(h, 14, out int cloaked, 4) == 0 && cloaked != 0) return false;
            GetWindowThreadProcessId(h, out int pid);
            if (pid == Me) return false;
            var sb = new StringBuilder(64);
            GetClassName(h, sb, 64);
            string c = sb.ToString();
            return c != "Progman" && c != "WorkerW" && c != "Windows.UI.Core.CoreWindow";
        }

        // ---- Geri donusum kutusu ----
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct SHFILEOPSTRUCT
        {
            public IntPtr hwnd; public uint wFunc; public string pFrom, pTo; public ushort fFlags;
            public bool aborted; public IntPtr map; public string title;
        }
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHFileOperation(ref SHFILEOPSTRUCT o);

        public static bool Recycle(IntPtr owner, IEnumerable<string> paths)
        {
            var o = new SHFILEOPSTRUCT
            {
                hwnd = owner, wFunc = 3, pFrom = string.Join("\0", paths) + "\0\0",
                fFlags = 0x40 | 0x10 | 0x4000 // ALLOWUNDO | NOCONFIRMATION | WANTNUKEWARNING
            };
            return SHFileOperation(ref o) == 0 && !o.aborted;
        }

        // ---- Bu Bilgisayar, Geri Donusum Kutusu gibi dosya olmayan ogeler icin kisayol olusturma ----
        [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellLinkW
        {
            void GetPath(IntPtr f, int c, IntPtr d, int fl); void GetIDList(out IntPtr p); void SetIDList(IntPtr p);
        }
        [ComImport, Guid("00021401-0000-0000-C000-000000000046")] class ShellLink { }
        [DllImport("shell32.dll")] static extern IntPtr ILCombine(IntPtr a, IntPtr b);
        [DllImport("shell32.dll")] static extern void ILFree(IntPtr p);
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHGetNameFromIDList(IntPtr p, int sigdn, out IntPtr name);

        public static int AddShellItems(byte[] cida, Store store, ref int index)
        {
            int added = 0;
            var pin = GCHandle.Alloc(cida, GCHandleType.Pinned);
            try
            {
                IntPtr b = pin.AddrOfPinnedObject();
                int n = BitConverter.ToInt32(cida, 0);
                IntPtr folder = b + BitConverter.ToInt32(cida, 4);
                for (int i = 0; i < n; i++)
                {
                    IntPtr pidl = ILCombine(folder, b + BitConverter.ToInt32(cida, 8 + 4 * i));
                    try
                    {
                        string name = "Kısayol";
                        if (SHGetNameFromIDList(pidl, 0, out IntPtr s) == 0) { name = Marshal.PtrToStringUni(s); Marshal.FreeCoTaskMem(s); }
                        string path = store.NewLinkPath(name, ".lnk");
                        var link = new ShellLink();
                        ((IShellLinkW)link).SetIDList(pidl);
                        ((IPersistFile)link).Save(path, true);
                        store.AddStored(path, name, ref index);
                        added++;
                    }
                    finally { ILFree(pidl); }
                }
            }
            finally { pin.Free(); }
            return added;
        }
    }

    /// Simgeleri arka planda yukler; ulasilamayan ag yollari arayuzu dondurmasin.
    static class Icons
    {
        [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellItemImageFactory { [PreserveSig] int GetImage(SIZE size, int flags, out IntPtr hbm); }
        [StructLayout(LayoutKind.Sequential)] struct SIZE { public int cx, cy; }
        [StructLayout(LayoutKind.Sequential)]
        struct BITMAPINFOHEADER { public int size, w, h; public short planes, bpp; public int comp, img, xp, yp, used, imp; public int c0, c1, c2; }
        [StructLayout(LayoutKind.Sequential)] struct BITMAP { public int type, w, h, wb; public short planes, bpp; public IntPtr bits; }
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        static extern int SHCreateItemFromParsingName(string p, IntPtr bc, [MarshalAs(UnmanagedType.LPStruct)] Guid iid, [MarshalAs(UnmanagedType.Interface)] out IShellItemImageFactory o);
        [DllImport("gdi32.dll")] static extern int GetObject(IntPtr h, int c, out BITMAP b);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr h);
        [DllImport("gdi32.dll")] static extern int GetDIBits(IntPtr dc, IntPtr bmp, uint start, uint lines, byte[] bits, ref BITMAPINFOHEADER bi, uint usage);
        [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr h);
        [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h, IntPtr dc);

        static readonly BlockingCollection<Action> queue = new BlockingCollection<Action>();
        static readonly ConcurrentDictionary<string, BitmapSource> cache = new ConcurrentDictionary<string, BitmapSource>();

        static Icons()
        {
            var t = new Thread(() => { foreach (var a in queue.GetConsumingEnumerable()) try { a(); } catch { } }) { IsBackground = true };
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
        }

        public static void Get(string path, int px, Action<BitmapSource> done)
        {
            string key = px + "|" + path;
            if (cache.TryGetValue(key, out var hit)) { done(hit); return; }
            var ui = System.Windows.Threading.Dispatcher.CurrentDispatcher;
            queue.Add(() =>
            {
                var b = Load(path, px);
                if (b == null) return;
                cache[key] = b;
                ui.BeginInvoke(new Action(() => done(b)));
            });
        }

        static BitmapSource Load(string path, int px)
        {
            if (SHCreateItemFromParsingName(path, IntPtr.Zero, typeof(IShellItemImageFactory).GUID, out var f) != 0) return null;
            IntPtr hbm = IntPtr.Zero;
            try
            {
                if (f.GetImage(new SIZE { cx = px, cy = px }, 4 /* ICONONLY */, out hbm) != 0) return null;
                GetObject(hbm, Marshal.SizeOf(typeof(BITMAP)), out BITMAP bm);
                var bi = new BITMAPINFOHEADER { size = 40, w = bm.w, h = -bm.h, planes = 1, bpp = 32 };
                var bits = new byte[bm.w * bm.h * 4];
                IntPtr dc = GetDC(IntPtr.Zero);
                GetDIBits(dc, hbm, 0, (uint)bm.h, bits, ref bi, 0);
                ReleaseDC(IntPtr.Zero, dc);
                bool alpha = false;
                for (int i = 3; i < bits.Length && !alpha; i += 4) alpha = bits[i] != 0;
                var src = BitmapSource.Create(bm.w, bm.h, 96, 96, alpha ? PixelFormats.Pbgra32 : PixelFormats.Bgr32, null, bits, bm.w * 4);
                src.Freeze();
                return src;
            }
            finally { if (hbm != IntPtr.Zero) DeleteObject(hbm); Marshal.ReleaseComObject(f); }
        }
    }
}
