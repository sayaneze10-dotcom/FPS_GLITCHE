using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using WF = System.Windows.Forms;

namespace FpsGlitche
{
    public partial class MainWindow : Window
    {
        private AppSettings _s;
        private RestoreState _rs;
        private SystemMonitor _mon;
        private FpsMonitor _fps = new FpsMonitor();
        private DispatcherTimer _timer;
        private WF.NotifyIcon _tray;
        private bool _exiting, _gaming, _applied, _busy;
        private DateTime? _sess;
        private int _tick;
        private readonly Dictionary<string, FrameworkElement> _pages = new Dictionary<string, FrameworkElement>();
        private readonly List<Button> _navButtons = new List<Button>();
        private readonly string[] _candidates =
        {
            "chrome", "msedge", "firefox", "discord", "spotify", "OneDrive", "Teams", "ms-teams", "Skype",
            "Telegram", "WhatsApp", "steam", "EpicGamesLauncher", "Dropbox", "GoogleDriveFS", "Zoom"
        };
        private string _msiText = "";

        public MainWindow()
        {
            InitializeComponent();
            _s = Store.Load<AppSettings>("settings.json");
            _rs = Store.Load<RestoreState>("restore.json");

            // Crash recovery: if a previous session left changes behind, undo them silently.
            if (_rs.PowerPlanGuid != null || _rs.Priorities.Count > 0) Booster.Restore(_rs);

            _pages["dash"] = PageDash; _pages["msi"] = PageMsi; _pages["style"] = PageStyle; _pages["live"] = PageLive; _pages["settings"] = PageSettings; _pages["about"] = PageAbout;
            BuildNav();
            BuildAppList();
            BuildThemePresets();
            CmbWall.ItemsSource = new[] { "Nebula", "Crimson Grid", "Deep Ocean", "Custom image" };
            CmbWall.SelectedItem = _s.Wallpaper;
            ChkCompact.IsChecked = _s.CompactSidebar;
            TbA1.Text = _s.Accent1; TbA2.Text = _s.Accent2; TbA3.Text = _s.Accent3;
            ApplyTheme();
            ApplyWallpaper();
            LoadAvatar();
            ApplyCompact();
            SideAdmin.Text = IsAdmin() ? "Running as administrator" : "Not admin: FPS measurement and power plan need admin rights";

            var spin = new DoubleAnimation(0, 360, TimeSpan.FromSeconds(1)) { RepeatBehavior = RepeatBehavior.Forever };
            SpinRot.BeginAnimation(RotateTransform.AngleProperty, spin);

            _mon = new SystemMonitor();
            InitTray();
            _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            _timer.Tick += Tick;
            _timer.Start();
            ChkAutostart.IsChecked = _s.StartWithWindows; ChkMinStart.IsChecked = _s.StartMinimized; ChkAutoGame.IsChecked = _s.AutoGamingMode;
            ShowPage("dash");
            FillMsi();
            Loaded += (s2, e2) =>
            {
                if (_s.StartMinimized) Hide();
                if (_s.AutoGamingMode) StartGaming_Click(null, null);
            };
        }

        // ---------------- helpers ----------------
        private static bool IsAdmin()
        {
            using (var id = System.Security.Principal.WindowsIdentity.GetCurrent())
                return new System.Security.Principal.WindowsPrincipal(id)
                    .IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
        }

        private bool Ask(string msg)
        {
            return MessageBox.Show(this, msg, "FPS GLITCHE — permission", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;
        }

        private void SyncOptions()
        {
            _s.SwitchPowerPlan = ChkPower.IsChecked == true;
            _s.RaiseEmulatorPriority = ChkPrio.IsChecked == true;
            _s.TrimMemory = ChkTrim.IsChecked == true;
            _s.ApprovedApps = AppList.Children.OfType<CheckBox>().Where(c => c.IsChecked == true).Select(c => (string)c.Tag).ToList();
            Store.Save("settings.json", _s);
        }

        private string Describe()
        {
            var sb = new StringBuilder("FPS GLITCHE will make these reversible changes:\n\n");
            if (_s.SwitchPowerPlan) sb.AppendLine("• Switch Windows power plan to High performance (old plan restored later)");
            if (_s.RaiseEmulatorPriority) sb.AppendLine("• Raise MSI App Player process priority to High (restored later)");
            if (_s.TrimMemory) sb.AppendLine("• Trim memory of background apps (harmless, nothing is closed)");
            sb.AppendLine(_s.ApprovedApps.Count > 0 ? "• Politely close ONLY: " + string.Join(", ", _s.ApprovedApps) : "• No apps will be closed");
            sb.AppendLine("\nMSI App Player and Free Fire are never closed or modified. Continue?");
            return sb.ToString();
        }

        // ---------------- navigation ----------------
        private void BuildNav()
        {
            AddNav("🏠", "Home & Booster", "dash"); AddNav("📈", "Live Monitor", "live"); AddNav("📱", "MSI App Player", "msi"); AddNav("🎨", "Profile & Themes", "style"); AddNav("⚙", "Settings", "settings"); AddNav("ℹ", "About", "about");
            var exit = new Button { Style = (Style)FindResource("NavButton"), Background = Brushes.Transparent, Content = "⏻  Exit", Margin = new Thickness(0, 14, 0, 0) };
            exit.Click += (s, e) => ExitApp();
            NavPanel.Children.Add(exit);
        }

        private void AddNav(string icon, string label, string page)
        {
            var b = new Button { Style = (Style)FindResource("NavButton"), Tag = page, Background = Brushes.Transparent, Content = icon + "  " + label };
            b.Click += (s, e) => ShowPage(page);
            _navButtons.Add(b);
            NavPanel.Children.Add(b);
        }

        private void ShowPage(string name)
        {
            foreach (var kv in _pages) kv.Value.Visibility = kv.Key == name ? Visibility.Visible : Visibility.Collapsed;
            var c = (Color)FindResource("Accent1Color");
            foreach (var b in _navButtons)
                b.Background = (string)b.Tag == name ? new SolidColorBrush(Color.FromArgb(70, c.R, c.G, c.B)) : Brushes.Transparent;
            if (name == "msi") FillMsi();
        }

        private void ApplyCompact()
        {
            bool compact = _s.CompactSidebar;
            SideCol.Width = new GridLength(compact ? 84 : 230);
            SideName.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
            SideAdmin.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
            foreach (var b in NavPanel.Children.OfType<Button>())
            {
                if (b.ToolTip == null) b.ToolTip = Convert.ToString(b.Content).Trim();   // remember full label once
                string full = Convert.ToString(b.ToolTip);
                int i = full.IndexOf(' ');
                b.Content = compact && i > 0 ? full.Substring(0, i) : full;
            }
        }

        private void Compact_Click(object sender, RoutedEventArgs e)
        {
            _s.CompactSidebar = ChkCompact.IsChecked == true;
            Store.Save("settings.json", _s);
            ApplyCompact();
        }

        // ---------------- window chrome / tray ----------------
        private void TitleBar_MouseDown(object sender, MouseButtonEventArgs e) { if (e.ChangedButton == MouseButton.Left) DragMove(); }
        private void Min_Click(object sender, RoutedEventArgs e) { WindowState = WindowState.Minimized; }
        private void Close_Click(object sender, RoutedEventArgs e) { Close(); }

        protected override void OnClosing(CancelEventArgs e)
        {
            if (!_exiting)
            {
                e.Cancel = true;     // never quit on the X button: go to the tray
                Hide();
                _tray.ShowBalloonTip(2500, "FPS GLITCHE", _gaming ? "Gaming mode is still running in the background." : "Running in the system tray.", WF.ToolTipIcon.Info);
                return;
            }
            base.OnClosing(e);
        }

        private void InitTray()
        {
            var icon = new System.Drawing.Icon(Application.GetResourceStream(new Uri("pack://application:,,,/Assets/app.ico")).Stream);
            var menu = new WF.ContextMenuStrip();
            menu.Items.Add("Open FPS GLITCHE", null, (s, e) => ShowFromTray());
            menu.Items.Add("Start gaming mode", null, (s, e) => Dispatcher.Invoke(() => StartGaming_Click(null, null)));
            menu.Items.Add("Stop gaming mode", null, (s, e) => Dispatcher.Invoke(() => StopGaming_Click(null, null)));
            menu.Items.Add("-");
            menu.Items.Add("Exit", null, (s, e) => Dispatcher.Invoke(ExitApp));
            _tray = new WF.NotifyIcon { Icon = icon, Text = "FPS GLITCHE", Visible = true, ContextMenuStrip = menu };
            _tray.DoubleClick += (s, e) => ShowFromTray();
        }

        private void ShowFromTray() { Show(); WindowState = WindowState.Normal; Activate(); }

        private void ExitApp()
        {
            if (_gaming && !Ask("Gaming mode is active. Exit and restore your previous settings?")) return;
            StopGamingInternal();
            _exiting = true;
            _timer.Stop(); _fps.Stop(); _mon.Dispose();
            _tray.Visible = false; _tray.Dispose();
            Application.Current.Shutdown();
        }

        // ---------------- boost & gaming mode ----------------
        private async void Boost_Click(object sender, RoutedEventArgs e)
        {
            if (_busy) return;
            SyncOptions();
            if (!Ask(Describe())) return;
            await RunBoost(false);
        }

        private async Task RunBoost(bool fromGaming)
        {
            _busy = true; BtnBoost.IsEnabled = false; Spinner.Visibility = Visibility.Visible;
            var before = _mon.Read();
            var lines = await Task.Run(() => Booster.Apply(_s, _rs));
            var after = _mon.Read();
            var sb = new StringBuilder();
            sb.AppendLine((fromGaming ? "[Gaming mode] " : "") + "Applied at " + DateTime.Now.ToString("HH:mm:ss"));
            foreach (var l in lines) sb.AppendLine("✔ " + l);
            sb.AppendLine(string.Format("RAM used: {0:0.0} GB → {1:0.0} GB", before.RamUsedGb, after.RamUsedGb));
            sb.AppendLine("Note: results depend on your hardware; no FPS value is promised.");
            TxtReport.Text = sb.ToString();
            Spinner.Visibility = Visibility.Collapsed; BtnBoost.IsEnabled = true; _busy = false;
        }

        private void StartGaming_Click(object sender, RoutedEventArgs e)
        {
            if (_gaming) return;
            SyncOptions();
            if (!Ask(Describe() + "\n\nGaming mode keeps running in the tray until you press STOP or EXIT.")) return;
            _gaming = true; _applied = false;
            BtnStart.IsEnabled = false; BtnStop.IsEnabled = true;
            TxtGameState.Text = "ACTIVE — waiting for MSI App Player…";
            _tray.Text = "FPS GLITCHE — gaming mode ON";
        }

        private void StopGaming_Click(object sender, RoutedEventArgs e) { StopGamingInternal(); }

        private void StopGamingInternal()
        {
            if (!_gaming && _rs.PowerPlanGuid == null && _rs.Priorities.Count == 0) return;
            _gaming = false; _applied = false;
            var lines = Booster.Restore(_rs);
            BtnStart.IsEnabled = true; BtnStop.IsEnabled = false;
            TxtGameState.Text = "Stopped";
            _tray.Text = "FPS GLITCHE";
            if (lines.Count > 0) TxtReport.Text = "Gaming mode stopped.\n" + string.Join("\n", lines.Select(l => "↺ " + l));
        }

        // ---------------- 2-second heartbeat (cheap; UI work only when the window is visible) ----------------
        private async void Tick(object sender, EventArgs e)
        {
            _tick++;
            var emu = Emulator.Find();
            bool running = emu.Count > 0;
            if (running && _sess == null) _sess = DateTime.Now;
            if (!running) _sess = null;

            if (_gaming)
            {
                if (running && !_applied && !_busy) { _applied = true; _ = RunBoost(true); }
                if (!running && _applied) { _applied = false; TxtGameState.Text = "ACTIVE — waiting for MSI App Player…"; }
                if (running) TxtGameState.Text = "ACTIVE — optimizing your session";
                if (running && _s.SwitchPowerPlan && _tick % 5 == 0)
                    await Task.Run(() => { try { if (!string.Equals(Power.Active(), Power.HighPerformance, StringComparison.OrdinalIgnoreCase) && Power.HighAvailable()) Power.Set(Power.HighPerformance); } catch { } });
            }

            bool need = IsVisible && WindowState != WindowState.Minimized;
            if (running && (need || _gaming)) _fps.Start(); else _fps.Stop();
            if (!need) return;

            var m = _mon.Read();
            TxtCpu.Text = m.Cpu.ToString("0") + "%"; BarCpu.Value = m.Cpu;
            TxtRam.Text = string.Format("{0:0.0}/{1:0.0} GB", m.RamUsedGb, m.RamTotalGb); BarRam.Value = m.RamPercent;
            TxtGpu.Text = m.Gpu.HasValue ? m.Gpu.Value.ToString("0") + "%" : "N/A"; BarGpu.Value = m.Gpu ?? 0;
            TxtCpuT.Text = m.CpuTemp.HasValue ? m.CpuTemp.Value.ToString("0") + " °C" : "N/A";
            TxtMsi.Text = running ? "Running" : "Not running";
            TxtSession.Text = _sess.HasValue ? (DateTime.Now - _sess.Value).ToString(@"hh\:mm\:ss") : "00:00:00";

            double? fps = _fps.Sample(emu.Select(p => p.Id));
            TxtFps.Text = fps.HasValue ? fps.Value.ToString("0") : "N/A";
            PushHistory(m.Cpu, m.RamPercent, fps ?? 0);
            TxtFpsNote.Text = !running ? "Starts when MSI App Player runs"
                : !IsAdmin() ? "Run as administrator to measure FPS"
                : _fps.Error != null ? "ETW error: " + _fps.Error
                : fps.HasValue ? "Real presented frames/s" : "No frames detected yet (emulator may not use DXGI)";
        }

        // ---------------- settings & live graph ----------------
        private void Settings_Click(object sender, RoutedEventArgs e)
        {
            _s.StartWithWindows = ChkAutostart.IsChecked == true;
            _s.StartMinimized = ChkMinStart.IsChecked == true;
            _s.AutoGamingMode = ChkAutoGame.IsChecked == true;
            Store.Save("settings.json", _s);
            try
            {
                using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", true))
                {
                    if (_s.StartWithWindows) k.SetValue("FPSGLITCHE", "\"" + Process.GetCurrentProcess().MainModule.FileName + "\"");
                    else k.DeleteValue("FPSGLITCHE", false);
                }
            }
            catch { }
        }

        private readonly List<double> _hCpu = new List<double>(), _hRam = new List<double>(), _hFps = new List<double>();
        private void PushHistory(double cpu, double ram, double fps)
        {
            Action<List<double>, double, System.Windows.Shapes.Polyline, double> add = (list, v, line, max) =>
            {
                list.Add(v); if (list.Count > 60) list.RemoveAt(0);
                var pc = new PointCollection();
                for (int i = 0; i < list.Count; i++) pc.Add(new Point(i * 600.0 / 59, 200 - Math.Min(1, list[i] / max) * 195));
                line.Points = pc;
            };
            add(_hCpu, cpu, LineCpu, 100); add(_hRam, ram, LineRam, 100); add(_hFps, fps, LineFps, 120);
        }

        // ---------------- MSI page ----------------
        private void FillMsi()
        {
            var emu = Emulator.Find();
            MsiDetect.Text = emu.Count > 0 ? "● Detected and running (" + emu.Count + " processes)" : "○ Not running — start MSI App Player to detect it";
            int threads = Environment.ProcessorCount;
            var mem = Native.Memory();
            double gb = mem.ullTotalPhys / 1073741824.0;
            string gpu = Hw.Gpu(), cpu = Hw.Cpu();
            bool igpu = gpu.IndexOf("Intel", StringComparison.OrdinalIgnoreCase) >= 0 || gpu.IndexOf("Radeon(TM) Graphics", StringComparison.OrdinalIgnoreCase) >= 0 || gpu.IndexOf("Vega", StringComparison.OrdinalIgnoreCase) >= 0;
            int cores = threads >= 12 ? 6 : threads >= 8 ? 4 : Math.Max(2, threads / 2);
            int ram = (int)Math.Min(4096, Math.Max(2048, Math.Floor(gb * 1024 * 0.35 / 512) * 512));
            var rows = new List<Tuple<string, string>>
            {
                Tuple.Create("Detected hardware", cpu.Trim() + "  |  " + gpu + "  |  " + gb.ToString("0.0") + " GB RAM"),
                Tuple.Create("CPU cores for emulator", cores + " cores (leave the rest for Windows)"),
                Tuple.Create("RAM for emulator", ram + " MB"),
                Tuple.Create("Resolution", igpu ? "1280 x 720" : "1920 x 1080"),
                Tuple.Create("DPI", igpu ? "240" : "320"),
                Tuple.Create("Graphics renderer", igpu ? "DirectX first; if you see glitches test OpenGL and keep the more stable one" : "DirectX 11 (or Vulkan if offered); fall back to OpenGL if unstable"),
                Tuple.Create("FPS setting", igpu ? "Cap at 60 (expect roughly 30–50 in Free Fire on this hardware)" : "60, or match your monitor refresh rate"),
                Tuple.Create("High FPS mode", igpu ? "Not recommended: CPU/GPU cannot sustain it, it only adds heat and stutter" : "Enable only if your display is 90/120 Hz and the game stays stable"),
            };
            MsiGrid.Children.Clear(); MsiGrid.RowDefinitions.Clear();
            var sb = new StringBuilder("MSI App Player recommendations (FPS GLITCHE)\n");
            for (int i = 0; i < rows.Count; i++)
            {
                MsiGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                var a = new TextBlock { Text = rows[i].Item1, Foreground = (Brush)FindResource("TextDim"), Margin = new Thickness(0, 0, 0, 8), FontWeight = FontWeights.SemiBold };
                var b = new TextBlock { Text = rows[i].Item2, Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) };
                Grid.SetRow(a, i); Grid.SetRow(b, i); Grid.SetColumn(b, 1);
                MsiGrid.Children.Add(a); MsiGrid.Children.Add(b);
                sb.AppendLine(rows[i].Item1 + ": " + rows[i].Item2);
            }
            _msiText = sb.ToString();
            MsiReality.Text = igpu
                ? "Reality check: this PC uses integrated graphics (" + gpu + "). Software can free resources but cannot make it reach 120–450 FPS. Aim for a stable 30–60."
                : "Reality check: results depend on your CPU, GPU and the emulator; no tool can guarantee a specific FPS.";
        }

        private void MsiRefresh_Click(object sender, RoutedEventArgs e) { FillMsi(); }
        private void MsiCopy_Click(object sender, RoutedEventArgs e) { Clipboard.SetText(_msiText); }

        // ---------------- apps list ----------------
        private void BuildAppList()
        {
            foreach (var n in _candidates)
            {
                var cb = new CheckBox { Content = n, Tag = n, IsChecked = _s.ApprovedApps.Contains(n, StringComparer.OrdinalIgnoreCase) };
                AppList.Children.Add(cb);
            }
            ChkPower.IsChecked = _s.SwitchPowerPlan; ChkPrio.IsChecked = _s.RaiseEmulatorPriority; ChkTrim.IsChecked = _s.TrimMemory;
        }

        // ---------------- themes / wallpapers / avatar ----------------
        private void BuildThemePresets()
        {
            var presets = new[]
            {
                Tuple.Create("Neon Purple", "#A855F7", "#3B82F6", "#EF4444"),
                Tuple.Create("Cyber Blue", "#06B6D4", "#3B82F6", "#8B5CF6"),
                Tuple.Create("Blood Red", "#EF4444", "#F97316", "#A855F7"),
                Tuple.Create("Toxic Green", "#22C55E", "#06B6D4", "#EAB308"),
            };
            foreach (var p in presets)
            {
                var b = new Button { Style = (Style)FindResource("NeonButton"), Content = p.Item1, Margin = new Thickness(0, 0, 8, 8), Padding = new Thickness(14, 6, 14, 6), Tag = p };
                b.Click += (s, e) => { _s.Accent1 = p.Item2; _s.Accent2 = p.Item3; _s.Accent3 = p.Item4; TbA1.Text = p.Item2; TbA2.Text = p.Item3; TbA3.Text = p.Item4; Store.Save("settings.json", _s); ApplyTheme(); };
                ThemePresets.Children.Add(b);
            }
        }

        private void ApplyColors_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                ColorConverter.ConvertFromString(TbA1.Text); ColorConverter.ConvertFromString(TbA2.Text); ColorConverter.ConvertFromString(TbA3.Text);
                _s.Accent1 = TbA1.Text; _s.Accent2 = TbA2.Text; _s.Accent3 = TbA3.Text;
                Store.Save("settings.json", _s); ApplyTheme();
            }
            catch { MessageBox.Show(this, "Use hex colors like #A855F7", "FPS GLITCHE"); }
        }

        private void ApplyTheme()
        {
            SetAccent("Accent1", _s.Accent1); SetAccent("Accent2", _s.Accent2); SetAccent("Accent3", _s.Accent3);
            var page = _pages.FirstOrDefault(kv => kv.Value.Visibility == Visibility.Visible).Key ?? "dash";
            ShowPage(page);
            ApplyWallpaper();
        }

        private static void SetAccent(string key, string hex)
        {
            var c = (Color)ColorConverter.ConvertFromString(hex);
            Application.Current.Resources[key + "Color"] = c;
            Application.Current.Resources[key + "Brush"] = new SolidColorBrush(c);
        }

        private void Wall_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (CmbWall.SelectedItem == null) return;
            _s.Wallpaper = (string)CmbWall.SelectedItem;
            Store.Save("settings.json", _s);
            ApplyWallpaper();
        }

        private void ApplyWallpaper()
        {
            if (_s.Wallpaper == "Custom image" && File.Exists(_s.CustomBackground))
            {
                Wall.Background = new ImageBrush(LoadImage(_s.CustomBackground)) { Stretch = Stretch.UniformToFill };
                Wall.Opacity = 0.35;
                return;
            }
            Wall.Opacity = 1;
            Color a = (Color)FindResource("Accent1Color"), b = (Color)FindResource("Accent2Color"), c = (Color)FindResource("Accent3Color");
            Brush glow(Color col, double cx, double cy, double r) =>
                new RadialGradientBrush(Color.FromArgb(90, col.R, col.G, col.B), Color.FromArgb(0, col.R, col.G, col.B))
                { Center = new Point(cx, cy), GradientOrigin = new Point(cx, cy), RadiusX = r, RadiusY = r };
            var g = new Grid();
            Color c1 = a, c2 = b;
            if (_s.Wallpaper == "Crimson Grid") { c1 = c; c2 = a; }
            if (_s.Wallpaper == "Deep Ocean") { c1 = b; c2 = c; }
            g.Children.Add(new Border { Background = glow(c1, 0.9, 0.1, 0.7), CornerRadius = new CornerRadius(18) });
            g.Children.Add(new Border { Background = glow(c2, 0.05, 0.95, 0.65), CornerRadius = new CornerRadius(18) });
            Wall.Background = new VisualBrush(g) { Stretch = Stretch.Fill };
        }

        private static BitmapImage LoadImage(string path)
        {
            var bi = new BitmapImage();
            bi.BeginInit(); bi.CacheOption = BitmapCacheOption.OnLoad; bi.UriSource = new Uri(path); bi.EndInit(); bi.Freeze();
            return bi;
        }

        private void LoadAvatar()
        {
            ImageSource src;
            try
            {
                src = File.Exists(_s.ProfileImage) ? (ImageSource)LoadImage(_s.ProfileImage)
                    : new BitmapImage(new Uri("pack://application:,,,/Assets/avatar.png"));
            }
            catch { src = new BitmapImage(new Uri("pack://application:,,,/Assets/avatar.png")); }
            SidebarAvatar.Fill = new ImageBrush(src) { Stretch = Stretch.UniformToFill };
            ProfileAvatar.Fill = new ImageBrush(src) { Stretch = Stretch.UniformToFill };
        }

        private string PickImage()
        {
            var d = new Microsoft.Win32.OpenFileDialog { Filter = "Images|*.png;*.jpg;*.jpeg;*.bmp" };
            return d.ShowDialog(this) == true ? d.FileName : null;
        }

        private void ChangeAvatar_Click(object sender, RoutedEventArgs e)
        {
            var f = PickImage(); if (f == null) return;
            Directory.CreateDirectory(Store.Dir);
            var dest = Path.Combine(Store.Dir, "avatar" + Path.GetExtension(f));
            File.Copy(f, dest, true);
            _s.ProfileImage = dest; Store.Save("settings.json", _s); LoadAvatar();
        }

        private void ChooseBg_Click(object sender, RoutedEventArgs e)
        {
            var f = PickImage(); if (f == null) return;
            Directory.CreateDirectory(Store.Dir);
            var dest = Path.Combine(Store.Dir, "background" + Path.GetExtension(f));
            File.Copy(f, dest, true);
            _s.CustomBackground = dest; _s.Wallpaper = "Custom image";
            CmbWall.SelectedItem = "Custom image";
            Store.Save("settings.json", _s); ApplyWallpaper();
        }
    }
}
