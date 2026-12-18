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
            try { L.Init(Store.LoadSettings().Language); } catch { L.Init(null); }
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
                        L.Publish(Store.LoadSettings().Language);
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
            if (MainForm.RestartRequested) Process.Start(Application.ExecutablePath);   // after the single-instance lock is gone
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
        public static bool RestartRequested;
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
        readonly ComboBox interval, language;
        readonly CheckBox spanBox;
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
                Text = L.T("Click a picture to add it to or take it out of rotation; a blue border means it's in.") + "\n" +
                       L.T("Right-click a picture to show it now. Dimmed pictures are hidden by your colour or tone choices, or have too few pixels for your screens.") };
            listHint.AutoEllipsis = false;
            // grow the hint to as many lines as its (translated) text needs at the current width
            listHint.SizeChanged += delegate
            {
                int h = TextRenderer.MeasureText(listHint.Text, listHint.Font, new Size(Math.Max(1, listHint.Width), int.MaxValue),
                                                 TextFormatFlags.WordBreak).Height + S(10);
                if (Math.Abs(listHint.Height - h) > 1) listHint.Height = h;
            };
            thumbs = new ImageList { ImageSize = ThumbSize, ColorDepth = ColorDepth.Depth24Bit };
            list = new ListView { Dock = DockStyle.Fill, View = View.LargeIcon, BackColor = Bg, ForeColor = Fg,
                BorderStyle = BorderStyle.None, LargeImageList = thumbs, ShowItemToolTips = true, MultiSelect = false };
            list.MouseDown += OnListClick;   // MouseClick is skipped on a repeat click of the same item
            // the border is the only state shown: never paint the system selection highlight
            list.ItemSelectionChanged += (s, e) => { if (e.IsSelected) e.Item.Selected = false; };
            main.Controls.Add(list);
            main.Controls.Add(listHint);

            // ---- sidebar
            int colW = S(272);
            var side = new Panel { Dock = DockStyle.Left, Width = colW + S(66), BackColor = Side, Padding = P(20, 6, 8, 8) };
            var flow = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true };
            side.Controls.Add(flow);

            flow.Controls.Add(Section("Now showing"));
            nowPanel = new FlowLayoutPanel { FlowDirection = FlowDirection.LeftToRight, WrapContents = true, AutoSize = true, MaximumSize = new Size(colW + S(12), 0), Margin = new Padding(0) };
            flow.Controls.Add(nowPanel);

            nextBtn = new Button { Text = L.T("Next pictures"), Width = colW, Height = S(40), FlatStyle = FlatStyle.Flat, BackColor = Accent, ForeColor = Color.White,
                Font = new Font("Segoe UI Semibold", 10F), Cursor = Cursors.Hand, Margin = P(0, 8, 0, 6) };
            nextBtn.FlatAppearance.BorderSize = 0;
            nextBtn.Click += delegate { Next(); };
            flow.Controls.Add(nextBtn);

            refreshBtn = new Button { Text = L.T("Check NASA for new pictures"), Width = colW, Height = S(40), FlatStyle = FlatStyle.Flat, BackColor = Side, ForeColor = Fg,
                Cursor = Cursors.Hand, Margin = P(0, 0, 0, 4) };
            refreshBtn.FlatAppearance.BorderColor = Line;
            refreshBtn.Click += delegate { RefreshCatalog(); };
            flow.Controls.Add(refreshBtn);

            flow.Controls.Add(Section("Change pictures"));
            interval = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = colW, FlatStyle = FlatStyle.Flat, BackColor = Bg, ForeColor = Fg, Margin = P(0, 0, 0, 4) };
            interval.Items.AddRange(IntervalNames.Select(L.T).ToArray());
            interval.SelectedIndexChanged += OnIntervalChanged;
            flow.Controls.Add(interval);
            spanBox = new CheckBox { Text = L.T("Span one picture across all monitors"), AutoSize = true, MaximumSize = new Size(colW, 0), UseMnemonic = false, ForeColor = Fg, Margin = P(0, 6, 0, 2) };
            spanBox.CheckedChanged += OnSpanChanged;
            flow.Controls.Add(spanBox);

            flow.Controls.Add(Section("Colours to show"));
            for (int i = 0; i < Palette.Keys.Length; i++)
            {
                var cb = new CheckBox { Text = L.T(Palette.Labels[i]), Tag = Palette.Keys[i], AutoSize = true, UseMnemonic = false, ForeColor = Fg, Margin = P(0, 2, 0, 2),
                    Image = Swatch(Palette.Swatches[i]), TextImageRelation = TextImageRelation.ImageBeforeText, ImageAlign = ContentAlignment.MiddleLeft };
                cb.CheckedChanged += OnColourChanged;
                colourBoxes[i] = cb;
                flow.Controls.Add(cb);
            }
            flow.Controls.Add(new Label { Text = L.T("Each picture counts as its main colour."), ForeColor = Dim, AutoSize = true, MaximumSize = new Size(colW, 0), Margin = P(0, 6, 0, 0) });

            flow.Controls.Add(Section("Tones to show"));
            for (int i = 0; i < TonePalette.Keys.Length; i++)
            {
                var cb = new CheckBox { Text = L.T(TonePalette.Labels[i]), Tag = TonePalette.Keys[i], AutoSize = true, UseMnemonic = false, ForeColor = Fg, Margin = P(0, 2, 0, 2),
                    Image = Swatch(TonePalette.Swatches[i]), TextImageRelation = TextImageRelation.ImageBeforeText, ImageAlign = ContentAlignment.MiddleLeft };
                cb.CheckedChanged += OnColourChanged;
                toneBoxes[i] = cb;
                flow.Controls.Add(cb);
            }
            flow.Controls.Add(new Label { Text = L.T("A picture is shown only if both its colour and its tone are ticked."), ForeColor = Dim, AutoSize = true, MaximumSize = new Size(colW, 0), Margin = P(0, 6, 0, 0) });

            flow.Controls.Add(Section("Language"));
            language = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = colW, FlatStyle = FlatStyle.Flat, BackColor = Bg, ForeColor = Fg, Margin = P(0, 0, 0, 8) };
            language.Items.Add(L.F("Same as Windows ({0})", L.NameOf(L.SystemCode())));
            language.Items.AddRange(L.Names);
            language.SelectedIndexChanged += OnLanguageChanged;
            flow.Controls.Add(language);

            // ---- header + status
            var header = new Panel { Dock = DockStyle.Top, Height = S(68), BackColor = Color.FromArgb(9, 10, 16) };
            var title = new Label { Text = "Roman Wallpaper", Font = new Font("Segoe UI Semibold", 15F), ForeColor = Fg, AutoSize = true, Location = new Point(S(18), S(6)) };
            var sub = new Label { Text = L.T("Pictures from NASA's Nancy Grace Roman Space Telescope, fitted to each of your monitors"),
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
            bool misfit = current.Count == 0 || current.Any(c => { Entry e; return !byUrl.TryGetValue(c.Url, out e) || !Usable(e); });
            if (!misfit || !catalog.Any(Usable)) return;
            List<Shown> result = null;
            Work(L.T("Replacing pictures that no longer match your choices..."), p => { result = Engine.Locked(() => Engine.Apply(p, true)); }, () =>
            {
                settings = Store.LoadSettings();
                ShowNow();
                SetStatus((result == null ? "" : L.T("Replaced pictures that no longer matched.") + " ") + Summary());
            });
        }

        Label Section(string text)
        {
            return new Label { Text = L.T(text).ToUpper(L.Culture), UseMnemonic = false, ForeColor = Dim, AutoSize = true, Font = new Font("Segoe UI Semibold", 8.5F), Margin = P(0, 14, 0, 6) };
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
            spanBox.Checked = settings.Span;
            spanBox.Enabled = Desktop.Monitors().Count > 1;
            int li = Array.IndexOf(L.Codes, settings.Language ?? "");
            language.SelectedIndex = li < 0 ? 0 : li + 1;
            loading = false;
            catalog = Store.LoadCatalog();
            Populate();
            ShowNow();
            settingsStamp = File.Exists(Store.SettingsFile) ? File.GetLastWriteTime(Store.SettingsFile) : DateTime.MinValue;
            watch.Start();
            if (catalog.Count == 0 || catalog.Any(x => x.Colours == null || x.Analysis != Engine.AnalysisVersion)) RefreshCatalog();
            else SetStatus(L.T("Ready.") + " " + Summary());
        }

        // ---------------------------------------------------------------- list
        // A list thumbnail: blue border = in rotation, none = taken out; dimmed = hidden by the colour/tone filters.
        Bitmap Letterbox(Image img, bool dimmed, bool included)
        {
            var b = new Bitmap(ThumbSize.Width, ThumbSize.Height, PixelFormat.Format24bppRgb);
            using (var g = Graphics.FromImage(b))
            {
                g.Clear(Bg);
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                int pad = S(5);
                var area = new Rectangle(pad, pad, b.Width - 2 * pad, b.Height - 2 * pad);
                if (img != null)
                {
                    double s = Math.Min((double)area.Width / img.Width, (double)area.Height / img.Height);
                    int w = (int)(img.Width * s), h = (int)(img.Height * s);
                    area = new Rectangle(area.X + (area.Width - w) / 2, area.Y + (area.Height - h) / 2, w, h);
                    g.DrawImage(img, area);
                }
                if (dimmed) using (var shade = new SolidBrush(Color.FromArgb(185, 14, 16, 24))) g.FillRectangle(shade, area);
                if (included)
                {
                    int bw = S(3);
                    using (var pen = new Pen(dimmed ? Color.FromArgb(60, 74, 140) : Accent, bw) { Alignment = PenAlignment.Inset })
                        g.DrawRectangle(pen, area.X - bw, area.Y - bw, area.Width + 2 * bw - 1, area.Height + 2 * bw - 1);
                }
            }
            return b;
        }

        static Image LoadThumb(string path)
        {
            try { using (var fs = File.OpenRead(path)) using (var img = Image.FromStream(fs)) return new Bitmap(img); }
            catch { return null; }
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
                using (var img = LoadThumb(e.Thumb ?? e.File))
                    // per picture: [in, in+dimmed, out, out+dimmed]
                    foreach (var v in new[] { new[] { true, false }, new[] { true, true }, new[] { false, false }, new[] { false, true } })
                        thumbs.Images.Add(Letterbox(img, v[1], v[0]));
                list.Items.Add(new ListViewItem(e.Title) { Tag = e });
            }
            Restyle();
            list.EndUpdate();
            loading = false;
            for (int i = 0; i < colourBoxes.Length; i++)
            {
                string key = Palette.Keys[i];
                int n = shown.Count(x => x.Colour == key);
                colourBoxes[i].Text = L.T(Palette.Labels[i]) + "  (" + n + ")";
            }
            for (int i = 0; i < toneBoxes.Length; i++)
            {
                string key = TonePalette.Keys[i];
                int n = shown.Count(x => (x.Tone ?? "Deep") == key);
                toneBoxes[i].Text = L.T(TonePalette.Labels[i]) + "  (" + n + ")";
            }
        }

        HashSet<string> sharp = new HashSet<string>();   // pictures with enough pixels for the screens they'd cover

        // In rotation, matching the colour and tone choices, and sharp on these screens.
        bool Usable(Entry e) { return Engine.Allowed(e, settings) && sharp.Contains(e.Url); }

        void Restyle()
        {
            sharp = Engine.SharpEnough(catalog, settings.Span);
            for (int i = 0; i < list.Items.Count; i++)
            {
                var it = list.Items[i];
                var e = (Entry)it.Tag;
                bool isSharp = sharp.Contains(e.Url);
                bool colourOk = isSharp && settings.Colours.Contains(e.Colour ?? "Neutral") && (settings.Tones == null || settings.Tones.Contains(e.Tone ?? "Deep"));
                bool included = !settings.Excluded.Contains(e.Url);
                it.ImageIndex = i * 4 + (included ? 0 : 2) + (colourOk ? 0 : 1);
                it.ForeColor = colourOk && included ? Fg : Dim;
                it.ToolTipText = e.Title + "\n" + e.Width + " × " + e.Height + " px\n" + L.F("Main colour: {0}", Palette.Label(e.Colour))
                    + "\n" + L.F("Tone: {0}", TonePalette.Label(e.Tone ?? "Deep")) + "\n" + L.T(included ? "In rotation" : "Out of rotation")
                    + (isSharp ? "" : "\n" + L.T("Too few pixels for your screens"));
            }
        }

        string Summary()
        {
            int n = catalog.Count(Usable);
            return L.F("{0} of {1} pictures in rotation.", n, catalog.Count(e => e.Approved));
        }

        void ToggleRotation(Entry entry)
        {
            if (!settings.Excluded.Remove(entry.Url)) settings.Excluded.Add(entry.Url);
            SaveSettings();
            Restyle();
            SetStatus(Summary());
            refit.Stop(); refit.Start();
        }

        void OnListClick(object sender, MouseEventArgs m)
        {
            var hit = list.HitTest(m.Location);
            if (hit.Item == null) return;
            var item = hit.Item;
            var entry = (Entry)item.Tag;
            if (m.Button == MouseButtons.Left) { ToggleRotation(entry); return; }
            if (m.Button != MouseButtons.Right) return;

            var menu = new ContextMenuStrip();
            List<MonitorInfo> mons;
            try { mons = Engine.NumberedMonitors(); } catch { mons = new List<MonitorInfo>(); }
            int primary = Engine.PrimaryMonitorNumber();
            if (settings.Span && mons.Count > 1)
                menu.Items.Add(L.T("Show across all monitors"), null, delegate { ShowOn(entry, primary); });
            else
                for (int i = 0; i < mons.Count; i++)
                {
                    int n = i + 1;
                    string text = L.F(n == primary ? "Show on monitor {0} ({1}×{2}, main)" : "Show on monitor {0} ({1}×{2})", n, mons[i].Width, mons[i].Height);
                    menu.Items.Add(text, null, delegate { ShowOn(entry, n); });
                }
            menu.Closed += delegate { BeginInvoke((Action)(() => menu.Dispose())); };
            menu.Show(list, m.Location);
        }

        void ShowOn(Entry entry, int monitor)
        {
            bool span = settings.Span && spanBox.Enabled;
            Work(span ? L.F("Spreading {0} across your monitors...", entry.Title) : L.F("Putting {0} on monitor {1}...", entry.Title, monitor),
                p => Engine.Locked(() => Engine.ShowOn(entry.Url, monitor)), () =>
            {
                settings = Store.LoadSettings();
                ShowNow();
                SetStatus((span ? L.F("{0} spans your monitors.", entry.Title) : L.F("{0} is on monitor {1}.", entry.Title, monitor)) + " " + Summary());
            });
        }

        void OnSpanChanged(object sender, EventArgs e)
        {
            if (loading) return;
            settings.Span = spanBox.Checked;
            SaveSettings();
            Restyle();
            Next();
        }

        void OnLanguageChanged(object sender, EventArgs e)
        {
            if (loading || language.SelectedIndex < 0) return;
            settings.Language = language.SelectedIndex == 0 ? "" : L.Codes[language.SelectedIndex - 1];
            SaveSettings();
            L.Publish(settings.Language);
            RestartRequested = true;   // rebuild the window in the new language
            Close();
        }

        void OnColourChanged(object sender, EventArgs e)
        {
            if (loading) return;
            settings.Colours = colourBoxes.Where(c => c.Checked).Select(c => (string)c.Tag).ToList();
            settings.Tones = toneBoxes.Where(c => c.Checked).Select(c => (string)c.Tag).ToList();
            SaveSettings();
            Restyle();
            int n = catalog.Count(Usable);
            SetStatus(n == 0 ? L.T("No pictures match these colours and tones. Tick at least one more.") : Summary());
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
                try { Schedule.Apply(hours); BeginInvoke((Action)(() => SetStatus(L.F("Schedule saved: {0}.", L.T(IntervalNames[Array.IndexOf(IntervalValues, hours)]))))); }
                catch (Exception ex) { BeginInvoke((Action)(() => SetStatus(L.F("Could not update the schedule: {0}", ex.Message)))); }
            });
        }

        void SaveSettings()
        {
            // merge with what the background task may have written (recent/current)
            var latest = Store.LoadSettings();
            latest.Colours = settings.Colours; latest.Tones = settings.Tones; latest.Excluded = settings.Excluded; latest.IntervalHours = settings.IntervalHours;
            latest.Span = settings.Span; latest.Language = settings.Language;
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
                fresh.Add(new Label { Text = L.T("Nothing yet. Press Next pictures."), ForeColor = Dim, AutoSize = true });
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
                    cell.Controls.Add(new Label { Text = L.F("Monitor {0}", s.Monitor) + "\n" + s.Title, UseMnemonic = false, ForeColor = Fg, AutoSize = true, AutoEllipsis = true,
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
            Work(L.T("Choosing new pictures..."), p => Engine.Locked(() => Engine.Apply(p)), () =>
            {
                settings = Store.LoadSettings();
                catalog = Store.LoadCatalog();
                ShowNow();
                SetStatus(L.T("New pictures set.") + " " + Summary());
            });
        }

        void RefreshCatalog()
        {
            Work(L.T("Checking NASA for pictures (first run downloads about 400 MB)..."), p => Engine.Locked(() => Engine.UpdateCatalog(p)), () =>
            {
                settings = Store.LoadSettings();
                catalog = Store.LoadCatalog();
                Populate();
                SetStatus(L.T("Pictures up to date.") + " " + Summary());
                if (settings.Current == null || settings.Current.Count == 0) Next();
            });
        }

        void SetStatus(string s) { status.Text = s; }
    }
}