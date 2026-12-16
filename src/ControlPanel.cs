// Roman Wallpaper - control panel window and command-line entry point.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace RomanWallpaper
{
    static class Program
    {
        [DllImport("user32.dll")] static extern IntPtr FindWindow(string cls, string title);
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int cmd);

        [STAThread]
        static int Main(string[] args)
        {
            Desktop.MakeDpiAware();
            Store.Ensure();
            string cmd = args.Length > 0 ? args[0].ToLowerInvariant().TrimStart('/', '-') : "";
            try
            {
                switch (cmd)
                {
                    case "next":
                        Engine.Locked(() => Engine.Apply(null));
                        return 0;
                    case "refresh":
                        Engine.Locked(() => { Engine.UpdateCatalog(null); return Engine.Apply(null); });
                        return 0;
                    case "install-task": // run by the installer
                        Schedule.Apply(Store.LoadSettings().IntervalHours);
                        Process.Start(Application.ExecutablePath, "/next");
                        ShellMenu.Register();
                        return 0;
                    case "about":        // desktop menu: "About this picture"
                        Application.EnableVisualStyles();
                        Application.SetCompatibleTextRenderingDefault(false);
                        Application.Run(new AboutForm(Desktop.MonitorUnderCursor()));
                        return 0;
                    case "check-renders": // developer check: render every picture for every monitor into rendered\check
                    {
                        string dir = Path.Combine(Store.OutDir, "check");
                        Directory.CreateDirectory(dir);
                        foreach (var e in Store.LoadCatalog().Where(x => x.Approved && File.Exists(x.File)))
                            foreach (var m in Desktop.Monitors())
                            {
                                string dst = Path.Combine(dir, Path.GetFileNameWithoutExtension(e.File) + "-" + m.Width + "x" + m.Height + ".jpg");
                                string mode = Img.Render(e.File, dst, m.Width, m.Height);
                                Store.Log("check " + m.Width + "x" + m.Height + "  " + (mode ?? "REJECTED (mosaic edges)") + "  " + e.Title);
                            }
                        return 0;
                    }
                    case "register-menu":
                        return ShellMenu.Register() ? 0 : 1;
                    case "uninstall":    // run by the uninstaller
                        Schedule.Remove();
                        ShellMenu.Unregister();
                        return 0;
                }
            }
            catch (Exception ex)
            {
                Store.Log("Error (" + cmd + "): " + ex.Message);
                return 1;
            }

            bool created;
            using (var single = new Mutex(true, "RomanWallpaper.ControlPanel", out created))
            {
                if (!created)
                {
                    IntPtr h = FindWindow(null, MainForm.WindowTitle);
                    if (h != IntPtr.Zero) { ShowWindow(h, 9); SetForegroundWindow(h); }
                    return 0;
                }
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
                Application.ThreadException += (s, e) => Store.Log("UI error: " + e.Exception);
                AppDomain.CurrentDomain.UnhandledException += (s, e) => Store.Log("Fatal: " + e.ExceptionObject);
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new MainForm());
            }
            return 0;
        }
    }

    public class MainForm : Form
    {
        public const string WindowTitle = "Roman Wallpaper";
        static readonly Color Bg = Color.FromArgb(14, 16, 24), Side = Color.FromArgb(22, 25, 36), Fg = Color.FromArgb(230, 232, 240),
            Dim = Color.FromArgb(128, 134, 155), Accent = Color.FromArgb(98, 128, 255), Line = Color.FromArgb(48, 53, 72);
        static readonly int[] IntervalValues = { -1, 0, 1, 3, 6, 12, 24 };
        static readonly string[] IntervalNames = { "Never (manual only)", "At sign-in only", "Every hour", "Every 3 hours", "Every 6 hours", "Every 12 hours", "Every 24 hours" };
        static Size ThumbSize = new Size(192, 108);
        readonly float dpiScale = 1f;
        int S(int v) { return (int)Math.Round(v * dpiScale); }
        Padding P(int l, int t, int r, int b) { return new Padding(S(l), S(t), S(r), S(b)); }

        Settings settings;
        List<Entry> catalog = new List<Entry>();
        readonly ListView list;
        readonly ImageList thumbs;
        readonly FlowLayoutPanel nowPanel;
        readonly CheckBox[] colourBoxes = new CheckBox[Palette.Keys.Length];
        readonly CheckBox[] toneBoxes = new CheckBox[TonePalette.Keys.Length];
        readonly ComboBox interval;
        readonly Button nextBtn, refreshBtn;
        readonly Label status, listHint;
        readonly System.Windows.Forms.Timer watch, refit;
        DateTime settingsStamp;
        bool loading, busy;

        public MainForm()
        {
            // Sizes below are in 96-dpi units and scaled by hand; fonts are in points so they scale by themselves.
            AutoScaleMode = AutoScaleMode.None;
            using (var g = CreateGraphics()) dpiScale = g.DpiX / 96f;
            ThumbSize = new Size(Math.Min(256, S(192)), Math.Min(144, S(108)));
            Text = WindowTitle;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            Font = new Font("Segoe UI", 9.75F);
            BackColor = Bg; ForeColor = Fg;
            ClientSize = new Size(S(1160), Math.Min(S(830), Screen.PrimaryScreen.WorkingArea.Height - S(40)));
            MinimumSize = new Size(S(860), S(600));
            StartPosition = FormStartPosition.CenterScreen;

            // ---- main area: picture list
            var main = new Panel { Dock = DockStyle.Fill, Padding = P(18, 12, 12, 8), BackColor = Bg };
            listHint = new Label { Dock = DockStyle.Top, Height = S(50), ForeColor = Dim, AutoEllipsis = true,
                Text = "Click a picture to put it on your main monitor, or right-click to choose the monitor.\n" +
                       "Untick a picture to leave it out of the automatic changes. Dimmed pictures are hidden by your colour or tone choices." };
            thumbs = new ImageList { ImageSize = ThumbSize, ColorDepth = ColorDepth.Depth24Bit };
            list = new ListView { Dock = DockStyle.Fill, View = View.LargeIcon, CheckBoxes = true, BackColor = Bg, ForeColor = Fg,
                BorderStyle = BorderStyle.None, LargeImageList = thumbs, ShowItemToolTips = true, MultiSelect = false };
            list.ItemChecked += OnItemChecked;
            list.MouseClick += OnListClick;
            main.Controls.Add(list);
            main.Controls.Add(listHint);

            // ---- sidebar
            int colW = S(272);
            var side = new Panel { Dock = DockStyle.Left, Width = colW + S(66), BackColor = Side, Padding = P(20, 6, 8, 8) };
            var flow = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true };
            side.Controls.Add(flow);

            flow.Controls.Add(Section("NOW SHOWING"));
            nowPanel = new FlowLayoutPanel { FlowDirection = FlowDirection.LeftToRight, WrapContents = true, AutoSize = true, MaximumSize = new Size(colW + S(12), 0), Margin = new Padding(0) };
            flow.Controls.Add(nowPanel);

            nextBtn = new Button { Text = "Next pictures", Width = colW, Height = S(40), FlatStyle = FlatStyle.Flat, BackColor = Accent, ForeColor = Color.White,
                Font = new Font("Segoe UI Semibold", 10F), Cursor = Cursors.Hand, Margin = P(0, 8, 0, 6) };
            nextBtn.FlatAppearance.BorderSize = 0;
            nextBtn.Click += delegate { Next(); };
            flow.Controls.Add(nextBtn);

            refreshBtn = new Button { Text = "Check NASA for new pictures", Width = colW, Height = S(36), FlatStyle = FlatStyle.Flat, BackColor = Side, ForeColor = Fg,
                Cursor = Cursors.Hand, Margin = P(0, 0, 0, 4) };
            refreshBtn.FlatAppearance.BorderColor = Line;
            refreshBtn.Click += delegate { RefreshCatalog(); };
            flow.Controls.Add(refreshBtn);

            flow.Controls.Add(Section("CHANGE PICTURES"));
            interval = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = colW, FlatStyle = FlatStyle.Flat, BackColor = Bg, ForeColor = Fg, Margin = P(0, 0, 0, 4) };
            interval.Items.AddRange(IntervalNames);
            interval.SelectedIndexChanged += OnIntervalChanged;
            flow.Controls.Add(interval);

            flow.Controls.Add(Section("COLOURS TO SHOW"));
            for (int i = 0; i < Palette.Keys.Length; i++)
            {
                var cb = new CheckBox { Text = Palette.Labels[i], Tag = Palette.Keys[i], AutoSize = true, UseMnemonic = false, ForeColor = Fg, Margin = P(0, 2, 0, 2),
                    Image = Swatch(Palette.Swatches[i]), TextImageRelation = TextImageRelation.ImageBeforeText, ImageAlign = ContentAlignment.MiddleLeft };
                cb.CheckedChanged += OnColourChanged;
                colourBoxes[i] = cb;
                flow.Controls.Add(cb);
            }
            flow.Controls.Add(new Label { Text = "Each picture counts as its main colour.", ForeColor = Dim, AutoSize = true, MaximumSize = new Size(colW, 0), Margin = P(0, 6, 0, 0) });

            flow.Controls.Add(Section("TONES TO SHOW"));
            for (int i = 0; i < TonePalette.Keys.Length; i++)
            {
                var cb = new CheckBox { Text = TonePalette.Labels[i], Tag = TonePalette.Keys[i], AutoSize = true, UseMnemonic = false, ForeColor = Fg, Margin = P(0, 2, 0, 2),
                    Image = Swatch(TonePalette.Swatches[i]), TextImageRelation = TextImageRelation.ImageBeforeText, ImageAlign = ContentAlignment.MiddleLeft };
                cb.CheckedChanged += OnColourChanged;
                toneBoxes[i] = cb;
                flow.Controls.Add(cb);
            }
            flow.Controls.Add(new Label { Text = "A picture is shown only if both its colour and its tone are ticked.", ForeColor = Dim, AutoSize = true, MaximumSize = new Size(colW, 0), Margin = P(0, 6, 0, 0) });

            // ---- header + status
            var header = new Panel { Dock = DockStyle.Top, Height = S(68), BackColor = Color.FromArgb(9, 10, 16) };
            var title = new Label { Text = "Roman Wallpaper", Font = new Font("Segoe UI Semibold", 15F), ForeColor = Fg, AutoSize = true, Location = new Point(S(18), S(6)) };
            var sub = new Label { Text = "Pictures from NASA's Nancy Grace Roman Space Telescope, fitted to each of your monitors",
                ForeColor = Dim, AutoSize = true, Location = new Point(S(20), S(42)) };
            header.Controls.Add(title);
            header.Controls.Add(sub);
            status = new Label { Dock = DockStyle.Bottom, Height = S(30), ForeColor = Dim, Padding = P(20, 7, 0, 0), BackColor = Color.FromArgb(9, 10, 16), AutoEllipsis = true };

            Controls.Add(main);
            Controls.Add(side);
            Controls.Add(status);
            Controls.Add(header);

            // Pick up wallpaper changes made elsewhere (schedule, desktop menu) while the panel is open.
            watch = new System.Windows.Forms.Timer { Interval = 3000 };
            watch.Tick += delegate
            {
                if (busy) return;
                DateTime stamp = File.Exists(Store.SettingsFile) ? File.GetLastWriteTime(Store.SettingsFile) : DateTime.MinValue;
                if (stamp == settingsStamp) return;
                settingsStamp = stamp;
                try
                {
                    var latest = Store.LoadSettings();
                    settings.Current = latest.Current; settings.Recent = latest.Recent;
                    ShowNow();
                }
                catch (Exception ex) { Store.Log("Refresh of now-showing failed: " + ex.Message); }
            };
            // After the filters change, swap any wallpaper that no longer fits them (once the clicking stops).
            refit = new System.Windows.Forms.Timer { Interval = 1200 };
            refit.Tick += delegate
            {
                refit.Stop();
                if (busy) { refit.Start(); return; }
                RefitWallpapers();
            };
            Load += OnLoad;
        }

        void RefitWallpapers()
        {
            var current = settings.Current ?? new List<Shown>();
            var byUrl = catalog.ToDictionary(x => x.Url, x => x);
            bool misfit = current.Count == 0 || current.Any(c => { Entry e; return !byUrl.TryGetValue(c.Url, out e) || !Engine.Allowed(e, settings); });
            if (!misfit || !catalog.Any(x => Engine.Allowed(x, settings))) return;
            List<Shown> result = null;
            Work("Replacing pictures that no longer match your choices...", p => { result = Engine.Locked(() => Engine.Apply(p, true)); }, () =>
            {
                settings = Store.LoadSettings();
                ShowNow();
                SetStatus((result == null ? "" : "Replaced pictures that no longer matched. ") + Summary());
            });
        }

        Label Section(string text)
        {
            return new Label { Text = text, ForeColor = Dim, AutoSize = true, Font = new Font("Segoe UI Semibold", 8.5F), Margin = P(0, 14, 0, 6) };
        }

        Bitmap Swatch(Color c)
        {
            var b = new Bitmap(S(16), S(16));
            using (var g = Graphics.FromImage(b))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (var br = new SolidBrush(c)) g.FillEllipse(br, S(1), S(1), S(13), S(13));
            }
            return b;
        }

        void OnLoad(object sender, EventArgs e)
        {
            settings = Store.LoadSettings();
            loading = true;
            int idx = Array.IndexOf(IntervalValues, settings.IntervalHours);
            interval.SelectedIndex = idx < 0 ? 4 : idx;
            foreach (var cb in colourBoxes) cb.Checked = settings.Colours.Contains((string)cb.Tag);
            foreach (var cb in toneBoxes) cb.Checked = settings.Tones == null || settings.Tones.Contains((string)cb.Tag);
            loading = false;
            catalog = Store.LoadCatalog();
            Populate();
            ShowNow();
            settingsStamp = File.Exists(Store.SettingsFile) ? File.GetLastWriteTime(Store.SettingsFile) : DateTime.MinValue;
            watch.Start();
            if (catalog.Count == 0 || catalog.Any(x => x.Colours == null || x.Analysis != Engine.AnalysisVersion)) RefreshCatalog();
            else SetStatus("Ready. " + Summary());
        }

        // ---------------------------------------------------------------- list
        static Bitmap Letterbox(string path, bool dimmed)
        {
            var b = new Bitmap(ThumbSize.Width, ThumbSize.Height, PixelFormat.Format24bppRgb);
            using (var g = Graphics.FromImage(b))
            {
                g.Clear(Color.Black);
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                try
                {
                    using (var fs = File.OpenRead(path))
                    using (var img = Image.FromStream(fs))
                    {
                        double s = Math.Min((double)b.Width / img.Width, (double)b.Height / img.Height);
                        int w = (int)(img.Width * s), h = (int)(img.Height * s);
                        g.DrawImage(img, (b.Width - w) / 2, (b.Height - h) / 2, w, h);
                    }
                }
                catch { }
                if (dimmed) using (var shade = new SolidBrush(Color.FromArgb(185, 14, 16, 24))) g.FillRectangle(shade, 0, 0, b.Width, b.Height);
            }
            return b;
        }

        void Populate()
        {
            loading = true;
            list.BeginUpdate();
            list.Items.Clear();
            thumbs.Images.Clear();
            var shown = catalog.Where(x => x.Approved).OrderBy(x => Array.IndexOf(Palette.Keys, x.Colour ?? "Neutral")).ThenBy(x => x.Title).ToList();
            foreach (var e in shown)
            {
                thumbs.Images.Add(Letterbox(e.Thumb ?? e.File, false));
                thumbs.Images.Add(Letterbox(e.Thumb ?? e.File, true));
                var it = new ListViewItem(e.Title) { Tag = e, Checked = !settings.Excluded.Contains(e.Url),
                    ToolTipText = e.Title + "\n" + e.Width + " x " + e.Height + " px\nMain colour: " + Palette.Label(e.Colour) + "\nTone: " + TonePalette.Label(e.Tone ?? "Deep") };
                list.Items.Add(it);
            }
            Restyle();
            list.EndUpdate();
            loading = false;
            for (int i = 0; i < colourBoxes.Length; i++)
            {
                string key = Palette.Keys[i];
                int n = shown.Count(x => x.Colour == key);
                colourBoxes[i].Text = Palette.Labels[i] + "  (" + n + ")";
            }
            for (int i = 0; i < toneBoxes.Length; i++)
            {
                string key = TonePalette.Keys[i];
                int n = shown.Count(x => (x.Tone ?? "Deep") == key);
                toneBoxes[i].Text = TonePalette.Labels[i] + "  (" + n + ")";
            }
        }

        void Restyle()
        {
            for (int i = 0; i < list.Items.Count; i++)
            {
                var it = list.Items[i];
                var e = (Entry)it.Tag;
                bool colourOk = settings.Colours.Contains(e.Colour ?? "Neutral") && (settings.Tones == null || settings.Tones.Contains(e.Tone ?? "Deep"));
                bool on = colourOk && it.Checked;
                it.ImageIndex = i * 2 + (on ? 0 : 1);
                it.ForeColor = on ? Fg : Dim;
            }
        }

        string Summary()
        {
            int n = catalog.Count(e => Engine.Allowed(e, settings));
            return n + " of " + catalog.Count(e => e.Approved) + " pictures in rotation.";
        }

        void OnItemChecked(object sender, ItemCheckedEventArgs e)
        {
            if (loading) return;
            var entry = (Entry)e.Item.Tag;
            settings.Excluded.Remove(entry.Url);
            if (!e.Item.Checked) settings.Excluded.Add(entry.Url);
            SaveSettings();
            Restyle();
            SetStatus(Summary());
            refit.Stop(); refit.Start();
        }

        void OnListClick(object sender, MouseEventArgs m)
        {
            var hit = list.HitTest(m.Location);
            if (hit.Item == null || hit.Location == ListViewHitTestLocations.StateImage) return;   // the tick box itself
            var item = hit.Item;
            var entry = (Entry)item.Tag;
            if (m.Button == MouseButtons.Left) { ShowOn(entry, Engine.PrimaryMonitorNumber()); return; }
            if (m.Button != MouseButtons.Right) return;

            var menu = new ContextMenuStrip();
            List<MonitorInfo> mons;
            try { mons = Engine.NumberedMonitors(); } catch { mons = new List<MonitorInfo>(); }
            int primary = Engine.PrimaryMonitorNumber();
            for (int i = 0; i < mons.Count; i++)
            {
                int n = i + 1;
                string text = "Show on monitor " + n + " (" + mons[i].Width + "×" + mons[i].Height + (n == primary ? ", main" : "") + ")";
                menu.Items.Add(text, null, delegate { ShowOn(entry, n); });
            }
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(item.Checked ? "Leave out of automatic changes" : "Include in automatic changes", null, delegate { item.Checked = !item.Checked; });
            menu.Closed += delegate { BeginInvoke((Action)(() => menu.Dispose())); };
            menu.Show(list, m.Location);
        }

        void ShowOn(Entry entry, int monitor)
        {
            Work("Putting " + entry.Title + " on monitor " + monitor + "...", p => Engine.Locked(() => Engine.ShowOn(entry.Url, monitor)), () =>
            {
                settings = Store.LoadSettings();
                ShowNow();
                SetStatus(entry.Title + " is on monitor " + monitor + ". " + Summary());
            });
        }

        void OnColourChanged(object sender, EventArgs e)
        {
            if (loading) return;
            settings.Colours = colourBoxes.Where(c => c.Checked).Select(c => (string)c.Tag).ToList();
            settings.Tones = toneBoxes.Where(c => c.Checked).Select(c => (string)c.Tag).ToList();
            SaveSettings();
            Restyle();
            int n = catalog.Count(x => Engine.Allowed(x, settings));
            SetStatus(n == 0 ? "No pictures match these colours and tones. Tick at least one more." : Summary());
            refit.Stop(); refit.Start();
        }

        void OnIntervalChanged(object sender, EventArgs e)
        {
            if (loading || interval.SelectedIndex < 0) return;
            int hours = IntervalValues[interval.SelectedIndex];
            settings.IntervalHours = hours;
            SaveSettings();
            ThreadPool.QueueUserWorkItem(delegate
            {
                try { Schedule.Apply(hours); BeginInvoke((Action)(() => SetStatus("Schedule saved: " + IntervalNames[Array.IndexOf(IntervalValues, hours)].ToLowerInvariant() + "."))); }
                catch (Exception ex) { BeginInvoke((Action)(() => SetStatus("Could not update the schedule: " + ex.Message))); }
            });
        }

        void SaveSettings()
        {
            // merge with what the background task may have written (recent/current)
            var latest = Store.LoadSettings();
            latest.Colours = settings.Colours; latest.Tones = settings.Tones; latest.Excluded = settings.Excluded; latest.IntervalHours = settings.IntervalHours;
            Store.SaveSettings(latest);
            settings = latest;
        }

        // ---------------------------------------------------------------- now showing
        void ShowNow()
        {
            // Build the new previews first, then swap them in and only then free the old images
            // (disposing an Image still attached to a PictureBox throws when the box is removed).
            var old = nowPanel.Controls.Cast<Control>().ToList();
            var fresh = new List<Control>();
            int w = (S(272) - S(10)) / 2, h = (int)Math.Round(w * 9.0 / 16);
            if (settings.Current == null || settings.Current.Count == 0)
                fresh.Add(new Label { Text = "Nothing yet. Press Next pictures.", ForeColor = Dim, AutoSize = true });
            else
                foreach (var s in settings.Current.OrderBy(x => x.Monitor))
                {
                    var cell = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, Width = w,
                        Margin = new Padding(0, S(2), S(10), S(6)) };
                    var pb = new PictureBox { Width = w, Height = h, SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.Black, Margin = new Padding(0) };
                    if (File.Exists(s.Rendered))
                        try { using (var fs = File.OpenRead(s.Rendered)) using (var img = Image.FromStream(fs)) pb.Image = new Bitmap(img, w, h); } catch { }
                    var tip = new ToolTip();
                    tip.SetToolTip(pb, s.Title + " (" + s.Size + ")");
                    cell.Controls.Add(pb);
                    cell.Controls.Add(new Label { Text = "Monitor " + s.Monitor + "\n" + s.Title, ForeColor = Fg, AutoSize = true, AutoEllipsis = true,
                        MaximumSize = new Size(w, S(40)), Font = new Font("Segoe UI", 8.5F), Margin = new Padding(0, S(3), 0, 0) });
                    fresh.Add(cell);
                }
            nowPanel.SuspendLayout();
            nowPanel.Controls.Clear();
            nowPanel.Controls.AddRange(fresh.ToArray());
            nowPanel.ResumeLayout();
            foreach (var c in old) DisposeTree(c);
        }

        static void DisposeTree(Control c)
        {
            foreach (Control child in c.Controls.Cast<Control>().ToList()) DisposeTree(child);
            var pb = c as PictureBox;
            if (pb != null && pb.Image != null) { var img = pb.Image; pb.Image = null; img.Dispose(); }
            c.Dispose();
        }
        // ---------------------------------------------------------------- background work
        void Work(string start, Action<Action<string>> job, Action done)
        {
            if (busy) return;
            busy = true;
            nextBtn.Enabled = refreshBtn.Enabled = false;
            UseWaitCursor = true;
            SetStatus(start);
            Action<string> progress = msg => { try { BeginInvoke((Action)(() => SetStatus(msg))); } catch { } };
            var t = new Thread(() =>
            {
                Exception err = null;
                try { job(progress); } catch (Exception ex) { err = ex; Store.Log("Error: " + ex.Message); }
                try
                {
                    BeginInvoke((Action)(() =>
                    {
                        busy = false;
                        nextBtn.Enabled = refreshBtn.Enabled = true;
                        UseWaitCursor = false;
                        if (err != null) SetStatus(err.Message); else done();
                    }));
                }
                catch { }
            });
            t.IsBackground = true;
            t.SetApartmentState(ApartmentState.STA); // COM wallpaper API
            t.Start();
        }

        void Next()
        {
            Work("Choosing new pictures...", p => Engine.Locked(() => Engine.Apply(p)), () =>
            {
                settings = Store.LoadSettings();
                catalog = Store.LoadCatalog();
                ShowNow();
                SetStatus("New pictures set. " + Summary());
            });
        }

        void RefreshCatalog()
        {
            Work("Checking NASA for pictures (first run downloads about 400 MB)...", p => Engine.Locked(() => Engine.UpdateCatalog(p)), () =>
            {
                settings = Store.LoadSettings();
                catalog = Store.LoadCatalog();
                Populate();
                SetStatus("Pictures up to date. " + Summary());
                if (settings.Current == null || settings.Current.Count == 0) Next();
            });
        }

        void SetStatus(string s) { status.Text = s; }
    }
}