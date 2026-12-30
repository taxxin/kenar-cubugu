using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Microsoft.Win32;

namespace KenarCubugu
{
    public class BarWindow : Window
    {
        const string DragFormat = "KenarCubugu.Item";
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const double Pad = 8, FooterSize = 34;

        readonly Store store;
        Settings S => store.S;

        readonly Border panel = new Border { BorderThickness = new Thickness(1), Padding = new Thickness(Pad) };
        readonly TranslateTransform slide = new TranslateTransform();
        readonly WrapPanel tiles = new WrapPanel();
        readonly ScrollViewer scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
        readonly TextBlock empty = new TextBlock
        {
            Text = "Kısayolları buraya sürükleyip bırakın.\n\nMasaüstündekilerin hepsini tek seferde almak için dişli simgesine tıklayın.",
            TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, FontSize = 13,
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10)
        };
        readonly StackPanel footer = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        /// Kapaliyken her ekranin kenarinda duran ince cizgiler (anahtar: ekran kimligi).
        readonly Dictionary<string, Window> hints = new Dictionary<string, Window>();

        IntPtr hwnd;
        Mon mon;                     // cubugun su an ait oldugu ekran
        List<Mon> mons = new List<Mon>(), targets = new List<Mon>();
        RECT barRect;
        bool open;
        int busy;                    // menu, pencere ya da surukleme varken cubuk kapanmaz
        int tick;
        DateTime? nearSince, awaySince;
        DateTime forcedUntil;
        ContextMenu menu;
        Point pressAt;
        Item pressItem, dragging;

        bool Vertical => S.Edge == Edge.Sol || S.Edge == Edge.Sag;

        public BarWindow(Store st)
        {
            store = st;
            Title = "Kenar Çubuğu";
            WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent;
            Topmost = true; ShowInTaskbar = false; ShowActivated = false; ResizeMode = ResizeMode.NoResize;
            FontFamily = new FontFamily("Segoe UI"); Width = 10; Height = 10;
            UseLayoutRounding = true;
            AllowDrop = true;

            panel.SetResourceReference(Border.BackgroundProperty, "Panel");
            panel.SetResourceReference(Border.BorderBrushProperty, "Line");
            this.SetResourceReference(ForegroundProperty, "Fg");
            panel.RenderTransform = slide;

            footer.Children.Add(FootButton("\uE710", "Program ekle", b => PickFile()));
            footer.Children.Add(FootButton("\uE713", "Ayarlar", ShowSettingsMenu));

            var dock = new DockPanel();
            dock.Children.Add(footer);
            var content = new Grid();
            content.Children.Add(scroll);
            content.Children.Add(empty);
            dock.Children.Add(content);
            scroll.Content = tiles;
            panel.Child = dock;
            var root = new Grid { ClipToBounds = true };
            root.Children.Add(panel);
            Content = root;

            MouseRightButtonUp += (s, e) => { e.Handled = true; ShowSettingsMenu(null); };
            DragEnter += OnDrag; DragOver += OnDrag; Drop += OnDrop;
        }

        Button FootButton(string glyph, string name, Action<FrameworkElement> act)
        {
            var b = new Button
            {
                Content = new TextBlock { Text = glyph, FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 14 },
                Width = FooterSize, Height = FooterSize, ToolTip = name, Style = (Style)Application.Current.Resources["Tile"]
            };
            AutomationProperties.SetName(b, name);
            b.Click += (s, e) => act(b);
            return b;
        }

        public void Begin()
        {
            UpdateKeptCopy();
            hwnd = new WindowInteropHelper(this).EnsureHandle();
            Native.ToolStyle(hwnd, false);
            Rebuild();
            var t = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(40) };
            t.Tick += (s, e) => Tick();
            t.Start();
            ForceOpen();
        }

        // ---------- Acilma / kapanma ----------

        void Tick()
        {
            if (tick++ % 25 == 0) RefreshMonitor();
            if (mon == null || !Native.GetCursorPos(out POINT p)) return;
            var now = DateTime.UtcNow;
            if (menu != null && Native.PressedOutside(p)) menu.IsOpen = false;

            if (!open)
            {
                FollowCursor(p);
                if (!NearEdge(p) || Native.MovingWindow()) { nearSince = null; return; }
                nearSince = nearSince ?? now;
                bool button = (Native.GetAsyncKeyState(1) & 0x8000) != 0;
                if ((now - nearSince.Value).TotalMilliseconds < (button ? 300 : 110)) return;
                if (Blocked(mon)) return;
                Open();
                return;
            }

            if (busy > 0 || KeepZone().Has(p)) { awaySince = null; if (KeepZone().Has(p)) forcedUntil = now; return; }
            if (now < forcedUntil) return;
            awaySince = awaySince ?? now;
            if ((now - awaySince.Value).TotalMilliseconds > 350) CloseBar();
        }

        bool Blocked(Mon m) => S.OnlyOnDesktop ? Native.ProgramOn(m) : Native.FullscreenOn(m);

        /// Kapaliyken cubugu farenin bulundugu ekrana baglar.
        void FollowCursor(POINT p)
        {
            var m = targets.FirstOrDefault(x => x.Bounds.Has(p));
            if (m != null && m.Id != mon.Id) SetMonitor(m);
        }

        void SetMonitor(Mon m)
        {
            bool sameScale = mon != null && mon.Scale == m.Scale;
            mon = m; nearSince = null;
            if (sameScale) LayoutBar(); else Rebuild(); // olcek degisince simgeler yeniden, net boyutta yuklenir
        }

        void RefreshMonitor()
        {
            if (busy > 0 && mon != null) return;
            mons = Mon.All();
            if (mons.Count == 0) return;
            var main = mons.FirstOrDefault(x => x.Primary) ?? mons[0];
            targets = S.Monitor == "" ? mons : new List<Mon> { mons.FirstOrDefault(x => x.Id == S.Monitor) ?? main };
            var m = (mon == null ? null : targets.FirstOrDefault(x => x.Id == mon.Id)) ?? targets.FirstOrDefault(x => x.Primary) ?? targets[0];
            if (mon == null || mon.Id != m.Id || mon.Scale != m.Scale || !mon.Bounds.Same(m.Bounds) || !mon.Work.Same(m.Work)) SetMonitor(m);
            else mon = m;
            UpdateHints();
        }

        void UpdateHints()
        {
            foreach (var id in hints.Keys.Where(k => targets.All(t => t.Id != k)).ToList()) { hints[id].Close(); hints.Remove(id); }
            foreach (var t in targets)
            {
                bool show = S.ShowHint && !(open && t.Id == mon.Id) && !Blocked(t);
                if (!hints.TryGetValue(t.Id, out var w))
                {
                    if (!show) continue;
                    w = new Window
                    {
                        WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent, Topmost = true,
                        ShowInTaskbar = false, ShowActivated = false, ResizeMode = ResizeMode.NoResize, Title = "Kenar Çubuğu işareti", Width = 4, Height = 4,
                        Content = new Border { CornerRadius = new CornerRadius(2), Background = SystemParameters.WindowGlassBrush, Opacity = 0.85 }
                    };
                    Native.ToolStyle(new WindowInteropHelper(w).EnsureHandle(), true);
                    hints[t.Id] = w;
                }
                if (!show) { w.Hide(); continue; }
                if (!w.IsVisible) w.Show();
                Native.Place(new WindowInteropHelper(w).Handle, HintRect(t));
            }
        }

        bool NearEdge(POINT p)
        {
            var b = mon.Bounds;
            if (!b.Has(p)) return false;
            int d = S.Edge == Edge.Sol ? p.X - b.L : S.Edge == Edge.Sag ? b.R - 1 - p.X : S.Edge == Edge.Ust ? p.Y - b.T : b.B - 1 - p.Y;
            // Yanda baska ekran varsa fare kenarda durmaz, bu yuzden orada daha genis bir alan gerekir.
            var beyond = p;
            if (S.Edge == Edge.Sol) beyond.X = b.L - 1; else if (S.Edge == Edge.Sag) beyond.X = b.R;
            else if (S.Edge == Edge.Ust) beyond.Y = b.T - 1; else beyond.Y = b.B;
            bool shared = mons.Any(m => m.Bounds.Has(beyond));
            if (d > (shared ? 14 : 3) * mon.Scale) return false;
            if (S.WholeEdge) return true;
            int slack = (int)(20 * mon.Scale);
            return Vertical ? p.Y >= barRect.T - slack && p.Y <= barRect.B + slack : p.X >= barRect.L - slack && p.X <= barRect.R + slack;
        }

        RECT KeepZone()
        {
            var r = barRect; int g = (int)(14 * mon.Scale);
            r.L -= g; r.T -= g; r.R += g; r.B += g;
            // Gorev cubugu ile ekran kenari arasindaki bosluk da cubuga ait sayilir.
            if (S.Edge == Edge.Sol) r.L = mon.Bounds.L; else if (S.Edge == Edge.Sag) r.R = mon.Bounds.R;
            else if (S.Edge == Edge.Ust) r.T = mon.Bounds.T; else r.B = mon.Bounds.B;
            // Fare kenarin cubuktan uzak bir yerindeyse, oradan cubuga gidebilmek icin kenar seridi de acik tutar.
            if (S.WholeEdge && Native.GetCursorPos(out POINT p) && mon != null && NearEdge(p))
            {
                if (Vertical) { r.T = Math.Min(r.T, p.Y); r.B = Math.Max(r.B, p.Y + 1); }
                else { r.L = Math.Min(r.L, p.X); r.R = Math.Max(r.R, p.X + 1); }
            }
            return r;
        }

        public void ForceOpen()
        {
            forcedUntil = DateTime.UtcNow.AddSeconds(5);
            if (open) return;
            if (Native.GetCursorPos(out POINT p)) FollowCursor(p);
            Open();
        }

        void Open()
        {
            open = true; awaySince = null;
            RefreshMonitor();
            LayoutBar();
            SetSlide(HiddenOffset());
            Show();
            Native.Place(hwnd, barRect);
            Animate(0, 170, null);
        }

        void CloseBar()
        {
            open = false; nearSince = null;
            Animate(HiddenOffset(), 140, () => { if (!open) { Hide(); RefreshMonitor(); } });
        }

        double HiddenOffset()
        {
            double w = barRect.W / mon.Scale, h = barRect.H / mon.Scale;
            return S.Edge == Edge.Sol ? -w : S.Edge == Edge.Sag ? w : S.Edge == Edge.Ust ? -h : h;
        }

        DependencyProperty SlideAxis => Vertical ? TranslateTransform.XProperty : TranslateTransform.YProperty;

        void SetSlide(double v)
        {
            slide.BeginAnimation(TranslateTransform.XProperty, null);
            slide.BeginAnimation(TranslateTransform.YProperty, null);
            slide.X = Vertical ? v : 0; slide.Y = Vertical ? 0 : v;
        }

        void Animate(double to, int ms, Action done)
        {
            var a = new DoubleAnimation(to, TimeSpan.FromMilliseconds(SystemParameters.ClientAreaAnimation ? ms : 1))
            { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
            if (done != null) a.Completed += (s, e) => done();
            slide.BeginAnimation(SlideAxis, a);
        }

        // ---------- Yerlesim ----------

        enum Names { Yok, Altta, Yanda }

        /// Tek siranin bir ekrana sigdirilmis hali.
        struct Fit { public double Icon, W, H; public Names Names; public int Shown; }

        const double MinCell = 24; // bundan kucugu secilemez; daha fazlasi kaydirilir
        Fit fit;

        /// Oge hep tek sirada durur: once cubuk uzar, ekran dolunca simgeler kuculur.
        Fit FitTo(Mon m)
        {
            int n = Math.Max(1, S.Items.Count);
            double room = Math.Floor(Vertical ? m.Work.H / m.Scale - 8 - Pad * 2 - 2 - FooterSize - 4
                                              : m.Work.W / m.Scale - 8 - Pad * 2 - 2 - FooterSize - 4 - 2);
            double each = Math.Floor(room / n), icon = S.IconSize;
            var f = new Fit();
            if (Vertical)
            {
                if (S.ShowNames && each >= Math.Min(icon, 32) + 50)
                {
                    f.Names = Names.Altta; f.Icon = Math.Min(icon, each - 50); f.H = f.Icon + 50; f.W = Math.Max(f.Icon + 40, 84);
                }
                else
                {
                    // Adlar alta sigmiyorsa simgenin yanina gecer.
                    f.Names = S.ShowNames ? Names.Yanda : Names.Yok;
                    f.H = Math.Max(MinCell, Math.Min(icon + (S.ShowNames ? 12 : 20), each));
                    f.Icon = Math.Min(icon, f.H - (f.H < 36 ? 8 : 12));
                    f.W = S.ShowNames ? f.Icon + 150 : f.Icon + 20;
                }
            }
            else if (S.ShowNames && each >= 72)
            {
                f.Names = Names.Altta; f.W = Math.Min(Math.Max(icon + 40, 84), each); f.Icon = Math.Min(icon, f.W - 24); f.H = f.Icon + 50;
            }
            else
            {
                f.W = Math.Max(MinCell, Math.Min(icon + 20, each)); f.Icon = Math.Min(icon, f.W - (f.W < 36 ? 8 : 12)); f.H = f.Icon + 20;
            }
            f.Shown = Math.Max(1, Math.Min(n, (int)(room / (Vertical ? f.H : f.W))));
            return f;
        }

        void Rebuild()
        {
            if (mon == null) { RefreshMonitor(); return; }
            fit = FitTo(mon);
            tiles.Children.Clear();
            foreach (var it in S.Items) tiles.Children.Add(MakeTile(it));
            empty.Visibility = S.Items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            LayoutBar();
        }

        RECT Measure(Mon m)
        {
            var f = FitTo(m);
            bool more = f.Shown < S.Items.Count;
            double w, h;
            if (S.Items.Count == 0) { w = 200; h = 150; }
            else if (Vertical) { w = Math.Max(f.W + 2 + (more ? 18 : 0), FooterSize * 2); h = f.Shown * f.H; }
            else { w = f.Shown * f.W + 2; h = Math.Max(f.H + (more ? 18 : 0), FooterSize * 2); }
            w += Pad * 2 + 2; h += Pad * 2 + 2;
            if (Vertical) h += FooterSize + 4; else w += FooterSize + 4;
            return AlongEdge((int)Math.Ceiling(w * m.Scale), (int)Math.Ceiling(h * m.Scale), m);
        }

        void LayoutBar()
        {
            if (mon == null) return;
            var f = FitTo(mon);
            if (!f.Equals(fit)) { Rebuild(); return; } // bu ekrana baska simge boyutu sigiyor
            barRect = Measure(mon);
            // +2: kesirli olcekte yuvarlama yuzunden oge sigmazsa WrapPanel bir sonrakini atliyor.
            tiles.Width = (Vertical ? 1 : Math.Max(1, S.Items.Count)) * f.W + 2; tiles.ItemWidth = f.W; tiles.ItemHeight = f.H;
            tiles.HorizontalAlignment = HorizontalAlignment.Left;
            tiles.VerticalAlignment = VerticalAlignment.Center;
            bool more = f.Shown < S.Items.Count;
            scroll.VerticalScrollBarVisibility = Vertical && more ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled;
            scroll.HorizontalScrollBarVisibility = !Vertical && more ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled;
            footer.Orientation = Vertical ? Orientation.Horizontal : Orientation.Vertical;
            DockPanel.SetDock(footer, Vertical ? Dock.Bottom : Dock.Right);
            footer.Margin = Vertical ? new Thickness(0, 4, 0, 0) : new Thickness(4, 0, 0, 0);
            const double r = 14;
            panel.CornerRadius = S.Edge == Edge.Sol ? new CornerRadius(0, r, r, 0) : S.Edge == Edge.Sag ? new CornerRadius(r, 0, 0, r)
                : S.Edge == Edge.Ust ? new CornerRadius(0, 0, r, r) : new CornerRadius(r, r, 0, 0);
            Native.Place(hwnd, barRect);
        }

        /// Cizgi, cubugun acilacagi yerin ortasina denk gelir.
        RECT HintRect(Mon m)
        {
            var b = Measure(m);
            int thin = Math.Max(2, (int)(4 * m.Scale)), len = (int)(90 * m.Scale);
            if (Vertical)
            {
                b.T = (b.T + b.B - len) / 2; b.B = b.T + len;
                if (S.Edge == Edge.Sol) b.R = b.L + thin; else b.L = b.R - thin;
            }
            else
            {
                b.L = (b.L + b.R - len) / 2; b.R = b.L + len;
                if (S.Edge == Edge.Ust) b.B = b.T + thin; else b.T = b.B - thin;
            }
            return b;
        }

        RECT AlongEdge(int w, int h, Mon m)
        {
            var a = m.Work;
            int gap = (int)(4 * m.Scale);
            int Pos(int lo, int hi, int size) => S.Align == Align.Bas ? lo + gap : S.Align == Align.Son ? hi - gap - size : (lo + hi - size) / 2;
            int x = S.Edge == Edge.Sol ? a.L : S.Edge == Edge.Sag ? a.R - w : Pos(a.L, a.R, w);
            int y = S.Edge == Edge.Ust ? a.T : S.Edge == Edge.Alt ? a.B - h : Pos(a.T, a.B, h);
            return new RECT { L = x, T = y, R = x + w, B = y + h };
        }

        FrameworkElement MakeTile(Item it)
        {
            string path = store.FullPath(it);
            bool side = fit.Names == Names.Yanda;
            var img = new Image { Width = fit.Icon, Height = fit.Icon, RenderTransformOrigin = new Point(0.5, 0.5) };
            var zoom = new ScaleTransform(1, 1);
            img.RenderTransform = zoom;
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            Icons.Get(path, (int)Math.Round(fit.Icon * mon.Scale), b => img.Source = b);

            var sp = new StackPanel { Orientation = side ? Orientation.Horizontal : Orientation.Vertical };
            sp.Children.Add(img);
            if (side)
                sp.Children.Add(new TextBlock
                {
                    Text = it.Name, FontSize = 12, Width = fit.W - fit.Icon - 22, Margin = new Thickness(8, 0, 0, 0),
                    VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis
                });
            else if (fit.Names == Names.Altta)
                sp.Children.Add(new TextBlock
                {
                    Text = it.Name, FontSize = 11.5, Width = fit.W - 10, Height = 31, LineHeight = 15, Margin = new Thickness(0, 5, 0, 0),
                    LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
                    TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis, TextAlignment = TextAlignment.Center
                });
            var btn = new Button
            {
                Content = sp, Tag = it, ToolTip = it.Name, Style = (Style)Application.Current.Resources["Tile"],
                Opacity = it.Stored || File.Exists(path) || Directory.Exists(path) ? 1 : 0.4
            };
            AutomationProperties.SetName(btn, it.Name);
            void Zoom(double v)
            {
                var a = new DoubleAnimation(v, TimeSpan.FromMilliseconds(110));
                zoom.BeginAnimation(ScaleTransform.ScaleXProperty, a);
                zoom.BeginAnimation(ScaleTransform.ScaleYProperty, a);
            }
            btn.MouseEnter += (s, e) => Zoom(1.14);
            btn.MouseLeave += (s, e) => Zoom(1);
            btn.Click += (s, e) => Launch(it, false);
            btn.MouseRightButtonUp += (s, e) => { e.Handled = true; ItemMenu(it, btn); };
            btn.PreviewMouseLeftButtonDown += (s, e) => { pressAt = e.GetPosition(this); pressItem = it; };
            btn.PreviewMouseMove += (s, e) =>
            {
                if (e.LeftButton != MouseButtonState.Pressed || pressItem != it || dragging != null) return;
                var d = e.GetPosition(this) - pressAt;
                if (Math.Abs(d.X) < 6 && Math.Abs(d.Y) < 6) return;
                dragging = it; busy++; pressItem = null;
                try { DragDrop.DoDragDrop(this, new DataObject(DragFormat, "1"), DragDropEffects.Move); }
                finally { dragging = null; busy--; store.Save(); Rebuild(); }
            };
            return btn;
        }

        // ---------- Calistirma ----------

        void Launch(Item it, bool admin)
        {
            string path = store.FullPath(it);
            var target = mon;
            forcedUntil = DateTime.MinValue;
            CloseBar();
            Native.AllowSetForegroundWindow(-1);
            var t = new Thread(() =>
            {
                try
                {
                    Launcher.Run(path, !it.Stored && File.Exists(path) ? Path.GetDirectoryName(path) : null, admin, target);
                }
                catch (Win32Exception ex) when (ex.NativeErrorCode == 1223) { }
                catch (Exception ex)
                {
                    Dispatcher.BeginInvoke(new Action(() => Say("“" + it.Name + "” açılamadı.\n\n" + ex.Message, MessageBoxButton.OK, MessageBoxImage.Warning)));
                }
            }) { IsBackground = true };
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
        }

        MessageBoxResult Say(string text, MessageBoxButton b, MessageBoxImage i)
        {
            busy++;
            try
            {
                Native.SetForegroundWindow(hwnd);
                return IsVisible ? MessageBox.Show(this, text, "Kenar Çubuğu", b, i)
                    : MessageBox.Show(text, "Kenar Çubuğu", b, i, MessageBoxResult.None, MessageBoxOptions.DefaultDesktopOnly);
            }
            finally { busy--; }
        }

        // ---------- Ekleme ----------

        int IndexAt(Point p)
        {
            double at = Vertical ? p.Y / fit.H : p.X / fit.W;
            return Math.Max(0, Math.Min(S.Items.Count, (int)at));
        }

        void OnDrag(object s, DragEventArgs e)
        {
            e.Handled = true;
            if (dragging != null && e.Data.GetDataPresent(DragFormat))
            {
                e.Effects = DragDropEffects.Move;
                int from = S.Items.IndexOf(dragging), to = Math.Min(IndexAt(e.GetPosition(tiles)), S.Items.Count - 1);
                if (from >= 0 && from != to)
                {
                    S.Items.RemoveAt(from); S.Items.Insert(to, dragging);
                    var el = tiles.Children[from]; tiles.Children.RemoveAt(from); tiles.Children.Insert(to, el);
                }
                return;
            }
            bool ok = e.Data.GetDataPresent(DataFormats.FileDrop) || e.Data.GetDataPresent("Shell IDList Array") || e.Data.GetDataPresent("UniformResourceLocatorW");
            e.Effects = !ok ? DragDropEffects.None
                : (e.AllowedEffects & DragDropEffects.Link) != 0 ? DragDropEffects.Link : e.AllowedEffects & DragDropEffects.Copy;
        }

        void OnDrop(object s, DragEventArgs e)
        {
            OnDrag(s, e);
            if (dragging != null) return;
            int index = IndexAt(e.GetPosition(tiles));
            if (e.Data.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0)
            {
                // Kaynak pencereyi bekletmemek icin birakma bittikten sonra islenir.
                Dispatcher.BeginInvoke(new Action(() => Import(files, index)));
                return;
            }
            if (e.Data.GetData("UniformResourceLocatorW") is MemoryStream us)
            {
                string url = Encoding.Unicode.GetString(us.ToArray()).Split('\0')[0];
                if (Uri.TryCreate(url, UriKind.Absolute, out var u) && (u.Scheme == "http" || u.Scheme == "https"))
                {
                    string p = store.NewLinkPath(u.Host, ".url");
                    File.WriteAllText(p, "[InternetShortcut]\r\nURL=" + u.AbsoluteUri + "\r\n");
                    store.AddStored(p, u.Host, ref index);
                }
            }
            else if (e.Data.GetData("Shell IDList Array") is MemoryStream ms) Native.AddShellItems(ms.ToArray(), store, ref index);
            store.Save(); Rebuild();
        }

        static string[] DesktopDirs => new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory)
        };

        void ImportDesktop()
        {
            var files = DesktopDirs.Where(Directory.Exists).SelectMany(Directory.GetFiles).Where(Store.IsLink).OrderBy(Path.GetFileName).ToArray();
            if (files.Length == 0) { Say("Masaüstünde kısayol bulunamadı.", MessageBoxButton.OK, MessageBoxImage.Information); return; }
            Import(files, S.Items.Count);
        }

        void Import(string[] files, int index)
        {
            var failed = new List<string>(); var onDesktop = new List<string>();
            foreach (var f in files)
            {
                try
                {
                    store.Add(f, ref index);
                    if (Store.IsLink(f) && DesktopDirs.Any(d => string.Equals(d, Path.GetDirectoryName(f), StringComparison.OrdinalIgnoreCase))) onDesktop.Add(f);
                }
                catch (Exception ex) { failed.Add(Path.GetFileName(f) + ": " + ex.Message); }
            }
            store.Save(); Rebuild();
            if (failed.Count > 0) Say("Eklenemeyenler:\n\n" + string.Join("\n", failed), MessageBoxButton.OK, MessageBoxImage.Warning);
            if (onDesktop.Count == 0 || S.OnDesktop == DesktopAction.Birak) return;
            if (S.OnDesktop == DesktopAction.Sor)
            {
                string q = (onDesktop.Count == 1 ? "“" + Path.GetFileNameWithoutExtension(onDesktop[0]) + "” çubuğa eklendi." : onDesktop.Count + " kısayol çubuğa eklendi.")
                    + "\n\nMasaüstündeki kopyası kaldırılsın mı? (Geri Dönüşüm Kutusu’na gider, programın kendisi silinmez.)";
                if (Say(q, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            }
            busy++;
            try { Native.Recycle(hwnd, onDesktop); } finally { busy--; }
        }

        void PickFile()
        {
            var d = new OpenFileDialog
            {
                Title = "Çubuğa eklenecek programı seçin", Multiselect = true, DereferenceLinks = false,
                Filter = "Programlar ve kısayollar|*.exe;*.lnk;*.url;*.bat;*.cmd;*.msc|Tüm dosyalar|*.*",
                InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms)
            };
            busy++;
            try { Native.SetForegroundWindow(hwnd); if (d.ShowDialog(this) == true) Import(d.FileNames, S.Items.Count); }
            finally { busy--; }
        }

        // ---------- Menuler ----------

        static MenuItem MI(string text, Action act, bool check = false)
        {
            var m = new MenuItem { Header = new TextBlock { Text = text }, IsChecked = check };
            AutomationProperties.SetName(m, text);
            if (act != null) m.Click += (s, e) => { e.Handled = true; act(); };
            return m;
        }

        static MenuItem Sub(string text, params MenuItem[] items)
        {
            var m = MI(text, null);
            foreach (var i in items) m.Items.Add(i);
            return m;
        }

        void ShowMenu(ContextMenu m, FrameworkElement target)
        {
            busy++;
            menu = m;
            m.Closed += (s, e) => { busy--; if (menu == m) menu = null; };
            m.PlacementTarget = target ?? this;
            m.Placement = PlacementMode.MousePoint;
            Native.SetForegroundWindow(hwnd); // disari tiklaninca menu kapansin
            m.IsOpen = true;
            m.Focus(); // Esc ve ok tuslari calissin
        }

        void Change(Action a)
        {
            a();
            store.Save();
            Rebuild();
            RefreshMonitor();
            SetSlide(0);
            forcedUntil = DateTime.UtcNow.AddSeconds(3); // yeni yerini gorebilsin
        }

        public void ShowSettingsMenu(FrameworkElement target)
        {
            if (!open) ForceOpen();
            var m = new ContextMenu();
            m.Items.Add(MI("Program ekle…", PickFile));
            m.Items.Add(MI("Masaüstündeki tüm kısayolları ekle", ImportDesktop));
            m.Items.Add(new Separator());

            MenuItem E(string t, Edge v) => MI(t, () => Change(() => S.Edge = v), S.Edge == v);
            m.Items.Add(Sub("Kenar", E("Sol", Edge.Sol), E("Sağ", Edge.Sag), E("Üst", Edge.Ust), E("Alt", Edge.Alt)));
            MenuItem A(string t, Align v) => MI(t, () => Change(() => S.Align = v), S.Align == v);
            m.Items.Add(Sub("Kenardaki yeri", A(Vertical ? "Yukarıda" : "Solda", Align.Bas), A("Ortada", Align.Orta), A(Vertical ? "Aşağıda" : "Sağda", Align.Son)));
            if (mons.Count > 1)
                m.Items.Add(Sub("Ekran", new[] { MI("Tüm ekranlar", () => Change(() => S.Monitor = ""), S.Monitor == "") }.Concat(mons.Select((x, i) => MI(
                    "Soldan " + (i + 1) + ". ekran, " + x.Bounds.W + " × " + x.Bounds.H + (x.Primary ? " (ana ekran)" : ""),
                    () => Change(() => S.Monitor = x.Id), x.Id == S.Monitor))).ToArray()));
            MenuItem Z(string t, int v) => MI(t, () => Change(() => S.IconSize = v), S.IconSize == v);
            m.Items.Add(Sub("Simge boyutu", Z("Küçük", 32), Z("Orta", 40), Z("Büyük", 56)));
            m.Items.Add(MI("Adları göster", () => Change(() => S.ShowNames = !S.ShowNames), S.ShowNames));
            m.Items.Add(MI("Kapalıyken kenarda ince çizgi göster", () => Change(() => S.ShowHint = !S.ShowHint), S.ShowHint));
            m.Items.Add(Sub("Açılma alanı",
                MI("Kenarın tamamı", () => Change(() => S.WholeEdge = true), S.WholeEdge),
                MI("Yalnızca çubuğun hizası", () => Change(() => S.WholeEdge = false), !S.WholeEdge)));
            m.Items.Add(Sub("Ne zaman açılsın",
                MI("Yalnızca masaüstü görünürken", () => Change(() => S.OnlyOnDesktop = true), S.OnlyOnDesktop),
                MI("Program açıkken de", () => Change(() => S.OnlyOnDesktop = false), !S.OnlyOnDesktop)));
            MenuItem D(string t, DesktopAction v) => MI(t, () => Change(() => S.OnDesktop = v), S.OnDesktop == v);
            m.Items.Add(Sub("Eklenen kısayolu masaüstünden", D("Kaldırmadan önce sor", DesktopAction.Sor), D("Hep kaldır", DesktopAction.Kaldir), D("Hiç kaldırma", DesktopAction.Birak)));
            m.Items.Add(new Separator());
            m.Items.Add(MI("Windows açılınca başlat", ToggleAutostart, AutostartOn));
            m.Items.Add(MI("Çıkış", () => Application.Current.Shutdown()));
            ShowMenu(m, target);
        }

        void ItemMenu(Item it, FrameworkElement target)
        {
            string path = store.FullPath(it);
            var m = new ContextMenu();
            m.Items.Add(MI("Aç", () => Launch(it, false)));
            m.Items.Add(MI("Yönetici olarak çalıştır", () => Launch(it, true)));
            m.Items.Add(new Separator());
            m.Items.Add(MI("Yeniden adlandır…", () =>
            {
                string n = Ask("Yeni ad", it.Name);
                if (!string.IsNullOrWhiteSpace(n)) { it.Name = n.Trim(); store.Save(); Rebuild(); }
            }));
            if (it.Stored) m.Items.Add(MI("Masaüstüne geri koy", () => Remove(it, true)));
            else m.Items.Add(MI("Bulunduğu klasörü aç", () => Process.Start("explorer.exe", "/select,\"" + path + "\"")));
            m.Items.Add(MI("Çubuktan kaldır", () => Remove(it, false)));
            ShowMenu(m, target);
        }

        void Remove(Item it, bool toDesktop)
        {
            if (it.Stored)
            {
                string src = store.FullPath(it);
                if (toDesktop)
                {
                    string ext = Path.GetExtension(src), name = Path.GetFileNameWithoutExtension(src);
                    string dst = Path.Combine(DesktopDirs[0], name + ext);
                    for (int n = 2; File.Exists(dst); n++) dst = Path.Combine(DesktopDirs[0], name + " (" + n + ")" + ext);
                    try { File.Move(src, dst); }
                    catch (Exception ex) { Say("Masaüstüne konamadı.\n\n" + ex.Message, MessageBoxButton.OK, MessageBoxImage.Warning); return; }
                }
                else if (File.Exists(src) && !Native.Recycle(hwnd, new[] { src })) return;
            }
            S.Items.Remove(it);
            store.Save(); Rebuild();
        }

        string Ask(string title, string value)
        {
            var box = new TextBox { Text = value, Width = 280, Padding = new Thickness(5), FontSize = 13 };
            var ok = new Button { Content = "Kaydet", IsDefault = true, MinWidth = 80, Padding = new Thickness(8, 4, 8, 4) };
            var no = new Button { Content = "Vazgeç", IsCancel = true, MinWidth = 80, Padding = new Thickness(8, 4, 8, 4), Margin = new Thickness(8, 0, 0, 0) };
            var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
            row.Children.Add(ok); row.Children.Add(no);
            var sp = new StackPanel { Margin = new Thickness(16) };
            sp.Children.Add(box); sp.Children.Add(row);
            var w = new Window
            {
                Title = title, Content = sp, SizeToContent = SizeToContent.WidthAndHeight, ResizeMode = ResizeMode.NoResize, Topmost = true,
                ShowInTaskbar = false, Owner = this, WindowStartupLocation = WindowStartupLocation.CenterScreen, FontFamily = FontFamily
            };
            ok.Click += (s, e) => w.DialogResult = true;
            w.Loaded += (s, e) => { w.Activate(); box.Focus(); box.SelectAll(); };
            busy++;
            try { return w.ShowDialog() == true ? box.Text : null; } finally { busy--; }
        }

        // ---------- Windows ile baslama ----------

        static bool AutostartOn
        {
            get { using (var k = Registry.CurrentUser.OpenSubKey(RunKey)) return k?.GetValue("KenarCubugu") != null; }
        }

        /// Kurulum dosyasiyla kurulmus surum kendi yerinden baslar; ayrica kopya gerekmez.
        static bool Installed => File.Exists(Path.Combine(Path.GetDirectoryName(typeof(App).Assembly.Location), "unins000.exe"));

        /// Baslangic icin saklanan kopya, yeni surum elle acilinca kendiliginden yenilenir.
        void UpdateKeptCopy()
        {
            string me = typeof(App).Assembly.Location, keep = Path.Combine(store.Root, "KenarCubugu.exe");
            if (Installed)
            {
                if (AutostartOn) using (var k = Registry.CurrentUser.CreateSubKey(RunKey)) k.SetValue("KenarCubugu", "\"" + me + "\"");
                return;
            }
            try { if (AutostartOn && File.Exists(keep) && !string.Equals(me, keep, StringComparison.OrdinalIgnoreCase)) File.Copy(me, keep, true); }
            catch (Exception) { } // kopya kullanimdaysa eski surum kalir, cubuk yine calisir
        }

        void ToggleAutostart()
        {
            using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
            {
                if (AutostartOn) { k.DeleteValue("KenarCubugu", false); return; }
                // Indirilen/tasinan exe kaybolsa da calissin diye kalici klasore bir kopya konur.
                string me = typeof(App).Assembly.Location, keep = Installed ? me : Path.Combine(store.Root, "KenarCubugu.exe");
                try { if (!string.Equals(me, keep, StringComparison.OrdinalIgnoreCase)) File.Copy(me, keep, true); }
                catch (Exception ex) { Say("Başlangıca eklenemedi.\n\n" + ex.Message, MessageBoxButton.OK, MessageBoxImage.Warning); return; }
                k.SetValue("KenarCubugu", "\"" + keep + "\"");
            }
        }
    }
}
