using System;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;
using WF = System.Windows.Forms;

namespace KenarCubugu
{
    public partial class App : Application
    {
        Mutex mutex;
        EventWaitHandle showSignal;
        WF.NotifyIcon tray;

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            string data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "KenarCubugu");
            for (int i = 0; i < e.Args.Length - 1; i++)
                if (e.Args[i] == "--data") data = Path.GetFullPath(e.Args[i + 1]);

            // Ikinci kez calistirilirsa yeni kopya acma, mevcut cubugu goster.
            string id = "KenarCubugu_" + data.ToLowerInvariant().Replace('\\', '_').Replace(':', '_');
            showSignal = new EventWaitHandle(false, EventResetMode.AutoReset, id + "_goster");
            mutex = new Mutex(true, id, out bool first);
            if (!first) { showSignal.Set(); Shutdown(); return; }

            DispatcherUnhandledException += (s, a) =>
            {
                try { File.AppendAllText(Path.Combine(data, "hata.log"), DateTime.Now + " " + a.Exception + "\r\n\r\n"); } catch { }
                a.Handled = true;
            };

            Theme.Apply();
            SystemEvents.UserPreferenceChanged += (s, a) => Dispatcher.BeginInvoke(new Action(Theme.Apply));

            var store = new Store(data);
            var bar = new BarWindow(store);

            tray = new WF.NotifyIcon
            {
                Text = "Kenar Çubuğu",
                Icon = System.Drawing.Icon.ExtractAssociatedIcon(typeof(App).Assembly.Location),
                Visible = true
            };
            tray.MouseUp += (s, a) =>
            {
                if (a.Button == WF.MouseButtons.Right) bar.ShowSettingsMenu(null);
                else bar.ForceOpen();
            };
            Exit += (s, a) => { tray.Visible = false; tray.Dispose(); };

            var t = new Thread(() =>
            {
                while (showSignal.WaitOne()) Dispatcher.BeginInvoke(new Action(bar.ForceOpen));
            }) { IsBackground = true };
            t.Start();

            bar.Begin();
        }
    }

    static class Theme
    {
        public static void Apply()
        {
            bool light = false;
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                    light = k?.GetValue("AppsUseLightTheme") is int v && v == 1;
            }
            catch { }
            Set("Panel", light ? "#FAF6F7F9" : "#FA1E2126");
            Set("MenuBg", light ? "#FFFCFCFD" : "#FF26292F");
            Set("Line", light ? "#26000000" : "#33FFFFFF");
            Set("Fg", light ? "#FF1B1D21" : "#FFF2F2F2");
            Set("Hover", light ? "#14000000" : "#26FFFFFF");
            Set("Press", light ? "#26000000" : "#40FFFFFF");
        }
        static void Set(string key, string color) =>
            Application.Current.Resources[key] = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
    }
}
