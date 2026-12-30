using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace KenarCubugu
{
    /// Programi baslatir ve acilan penceresini istenen ekrana tasir.
    static class Launcher
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct SHELLEXECUTEINFO
        {
            public int cbSize; public uint fMask; public IntPtr hwnd; public string verb, file, args, dir;
            public int nShow; public IntPtr inst, idList; public string cls; public IntPtr hkey; public uint hotkey;
            public IntPtr hMonitor, hProcess;
        }
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct PROCESSENTRY32
        {
            public int size, usage, pid; public IntPtr heap; public int module, threads, parent, pri, flags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string exe;
        }
        [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "ShellExecuteExW")] static extern bool ShellExecuteEx(ref SHELLEXECUTEINFO i);
        [DllImport("kernel32.dll")] static extern int GetProcessId(IntPtr h);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32.dll")] static extern IntPtr CreateToolhelp32Snapshot(int flags, int pid);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "Process32FirstW")] static extern bool Process32First(IntPtr s, ref PROCESSENTRY32 e);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "Process32NextW")] static extern bool Process32Next(IntPtr s, ref PROCESSENTRY32 e);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageName(IntPtr h, int f, StringBuilder s, ref int n);
        [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr h, int f);
        [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h, int c);
        [DllImport("user32.dll")] static extern bool IsZoomed(IntPtr h);
        [DllImport("user32.dll")] static extern bool ShowWindowAsync(IntPtr h, int c);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
        [DllImport("user32.dll")] static extern int GetWindowThreadProcessId(IntPtr h, out int pid);

        /// Ayni program yeniden baslatilinca onceki takip biter; yoksa iki takip pencereyi farkli ekranlara ceker.
        static readonly ConcurrentDictionary<string, object> latest = new ConcurrentDictionary<string, object>();

        static HashSet<IntPtr> Windows()
        {
            var s = new HashSet<IntPtr>();
            Native.EnumWindows((h, l) => { if (GetWindow(h, 4) == IntPtr.Zero && Native.IsProgram(h)) s.Add(h); return true; }, IntPtr.Zero);
            return s;
        }

        /// Arka plan is parcaciginda cagrilir; pencere takibi bitene kadar doner.
        public static void Run(string path, string dir, bool admin, Mon m)
        {
            var before = Windows();
            var related = new Dictionary<int, bool>(); // surec bu baslatmadan mi dogdu? Onceden acik olanlar: hayir
            foreach (var w in Visible(true)) related[w.Value] = false;
            object turn = latest[path] = new object();
            var si = new SHELLEXECUTEINFO
            {
                cbSize = Marshal.SizeOf(typeof(SHELLEXECUTEINFO)),
                fMask = 0x40 | 0x100 | 0x400 | 0x200000, // NOCLOSEPROCESS | NOASYNC | NO_UI | HMONITOR
                verb = admin ? "runas" : null, file = path, dir = dir, nShow = 1, hMonitor = m.H
            };
            if (!ShellExecuteEx(ref si)) throw new Win32Exception(Marshal.GetLastWin32Error());

            int root = 0; string exe = null;
            if (si.hProcess != IntPtr.Zero)
            {
                root = GetProcessId(si.hProcess);
                var sb = new StringBuilder(1024); int n = 1024;
                if (QueryFullProcessImageName(si.hProcess, 0, sb, ref n)) exe = Path.GetFileName(sb.ToString());
            }
            try { Follow(before, related, root, exe, m, () => latest[path] == turn); }
            finally { if (si.hProcess != IntPtr.Zero) CloseHandle(si.hProcess); }
        }

        static void Follow(HashSet<IntPtr> before, Dictionary<int, bool> related, int root, string exe, Mon m, Func<bool> current)
        {
            var family = new HashSet<int> { root };
            if (root != 0) related[root] = true;
            var moved = new Dictionary<IntPtr, Track>();
            var hidden = new HashSet<IntPtr>();
            var start = DateTime.UtcNow;
            while ((DateTime.UtcNow - start).TotalSeconds < 20 && current())
            {
                // Yukleme ekrani yanlis yerde goze carpmasin diye ilk saniyelerde sik bakilir.
                bool early = (DateTime.UtcNow - start).TotalSeconds < 10;
                Thread.Sleep(early ? 10 : 80);
                if (root != 0) MoveSplash(related, moved, hidden, m);
                var now = Windows();
                before.IntersectWith(now); // kapanan ya da kucultulen pencere geri gelirse yeni sayilsin
                foreach (var h in now)
                {
                    if (before.Contains(h)) continue;
                    if (moved.TryGetValue(h, out var t))
                    {
                        t.Keep(h, m);
                        continue;
                    }
                    GetWindowThreadProcessId(h, out int pid);
                    // Surec bilgisi yoksa (klasor, web adresi, magaza uygulamasi) ilk yeni pencere kabul edilir.
                    bool ours = root == 0 ? moved.Count == 0 && (DateTime.UtcNow - start).TotalSeconds < 8 : Ours(pid, family, exe);
                    if (!ours) { if (root != 0) continue; before.Add(h); continue; }
                    moved[h] = t = new Track();
                    t.Keep(h, m);
                }
            }
        }

        /// Bir pencerenin tasinma gecmisi.
        class Track
        {
            readonly DateTime first = DateTime.UtcNow;
            DateTime next = DateTime.MinValue;
            int tries;

            /// Bazi programlar acildiktan hemen sonra eski yerine doner; ilk saniyelerde birkac kez duzeltilir.
            /// Buyutme ve tam ekran gecisi zaman alir: bitmeden yeniden tasimak pencereyi ve gorev cubugunu titretir.
            public void Keep(IntPtr h, Mon m)
            {
                var now = DateTime.UtcNow;
                if (tries >= 3 || now < next || (now - first).TotalSeconds > 2.5) return;
                if (!MoveTo(h, m)) return;
                tries++;
                next = now.AddMilliseconds(600);
            }
        }

        /// Yukleme ekranlari cogunlukla basliksiz ya da arac penceresidir; IsProgram onlari saymaz.
        /// Yalnizca bizim baslattigimiz surecten dogan pencerelere bakilir.
        static void MoveSplash(Dictionary<int, bool> related, Dictionary<IntPtr, Track> moved, HashSet<IntPtr> hidden, Mon m)
        {
            foreach (var w in Visible(true))
            {
                if (!related.TryGetValue(w.Value, out bool ours))
                {
                    var parent = Parents(out _, 0);
                    for (int p = w.Value, i = 0; !ours && i < 16 && parent.TryGetValue(p, out p); i++) related.TryGetValue(p, out ours);
                    related[w.Value] = ours;
                }
                if (!ours) continue;
                if (!Native.IsWindowVisible(w.Key))
                {
                    // Pencere cogu kez once gizli hazirlanir. O anda tasinirsa dogrudan dogru ekranda belirir.
                    if (hidden.Add(w.Key)) MoveTo(w.Key, m);
                    continue;
                }
                if (!moved.TryGetValue(w.Key, out var t)) moved[w.Key] = t = new Track();
                t.Keep(w.Key, m);
            }
        }

        static List<KeyValuePair<IntPtr, int>> Visible(bool withHidden = false)
        {
            var list = new List<KeyValuePair<IntPtr, int>>();
            Native.EnumWindows((h, l) =>
            {
                if ((!withHidden && !Native.IsWindowVisible(h)) || Native.IsIconic(h) || !GetWindowRect(h, out RECT r) || r.W < 80 || r.H < 40) return true;
                var sb = new StringBuilder(64);
                Native.GetClassName(h, sb, 64);
                string c = sb.ToString();
                if (c == "#32768" || c == "tooltips_class32" || c == "ComboLBox" || c == "SysShadow") return true; // menu, ipucu, acilir liste
                GetWindowThreadProcessId(h, out int pid);
                list.Add(new KeyValuePair<IntPtr, int>(h, pid));
                return true;
            }, IntPtr.Zero);
            return list;
        }

        static Dictionary<int, int> Parents(out string name, int pid)
        {
            var parent = new Dictionary<int, int>(); name = null;
            IntPtr s = CreateToolhelp32Snapshot(2, 0);
            var e = new PROCESSENTRY32 { size = Marshal.SizeOf(typeof(PROCESSENTRY32)) };
            for (bool ok = Process32First(s, ref e); ok; ok = Process32Next(s, ref e))
            {
                parent[e.pid] = e.parent;
                if (e.pid == pid) name = e.exe;
            }
            CloseHandle(s);
            return parent;
        }

        static bool Ours(int pid, HashSet<int> family, string exe)
        {
            if (family.Contains(pid)) return true;
            var parent = Parents(out string name, pid);
            // Acik Chrome gibi tek kopya calisan programlarda pencereyi eski surec acar; adi ayni olur.
            bool ours = exe != null && string.Equals(name, exe, StringComparison.OrdinalIgnoreCase);
            for (int p = pid, i = 0; !ours && i < 16 && parent.TryGetValue(p, out p); i++) ours = family.Contains(p);
            if (ours) family.Add(pid);
            return ours;
        }

        /// Pencere baska ekrandaysa tasir ve true doner.
        static bool MoveTo(IntPtr h, Mon m)
        {
            IntPtr cur = MonitorFromWindow(h, 2);
            if (cur == m.H || !GetWindowRect(h, out RECT r)) return false;
            const int flags = 0x4 | 0x10 | 0x4000 | 0x200; // NOZORDER | NOACTIVATE | ASYNC | NOOWNERZORDER
            bool max = IsZoomed(h);
            var a = m.Work;
            foreach (var o in Mon.All())
            {
                if (o.H != cur) continue;
                if (!max && r.L <= o.Bounds.L && r.T <= o.Bounds.T && r.R >= o.Bounds.R && r.B >= o.Bounds.B)
                {
                    Native.SetWindowPos(h, IntPtr.Zero, m.Bounds.L, m.Bounds.T, m.Bounds.W, m.Bounds.H, flags);
                    return true;
                }
                r.L -= o.Work.L; r.R -= o.Work.L; r.T -= o.Work.T; r.B -= o.Work.T; // ekran icindeki yeri korunur
            }
            if (max)
            {
                ShowWindowAsync(h, 9);
                Native.SetWindowPos(h, IntPtr.Zero, a.L + a.W / 8, a.T + a.H / 8, a.W * 3 / 4, a.H * 3 / 4, flags);
                ShowWindowAsync(h, 3);
                return true;
            }
            bool fits = r.W <= a.W && r.H <= a.H;
            int w = Math.Min(r.W, a.W), hh = Math.Min(r.H, a.H);
            int x = a.L + Math.Max(0, Math.Min(r.L, a.W - w)), y = a.T + Math.Max(0, Math.Min(r.T, a.H - hh));
            Native.SetWindowPos(h, IntPtr.Zero, x, y, w, hh, flags | (fits ? 1 : 0));
            return true;
        }
    }
}
