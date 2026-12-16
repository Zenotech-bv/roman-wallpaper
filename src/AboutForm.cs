// Roman Wallpaper - "About this picture": what is on the monitor that was right-clicked, with NASA's caption.
using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace RomanWallpaper
{
    public class AboutForm : Form
    {
        static readonly Color Bg = Color.FromArgb(14, 16, 24), Fg = Color.FromArgb(230, 232, 240),
            Dim = Color.FromArgb(128, 134, 155), Accent = Color.FromArgb(98, 128, 255), Line = Color.FromArgb(48, 53, 72);
        readonly float dpiScale = 1f;
        int S(int v) { return (int)Math.Round(v * dpiScale); }

        readonly Label caption;

        public AboutForm(string monitorId)
        {
            AutoScaleMode = AutoScaleMode.None;
            using (var g = CreateGraphics()) dpiScale = g.DpiX / 96f;
            Text = L.T("About this picture") + " - Roman Wallpaper";
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            Font = new Font("Segoe UI", 10F);
            BackColor = Bg; ForeColor = Fg;
            FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; MinimizeBox = false;
            StartPosition = FormStartPosition.Manual;
            KeyPreview = true;
            Shown += delegate { Activate(); };
            KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) Close(); };

            var settings = Store.LoadSettings();
            var current = settings.Current ?? new System.Collections.Generic.List<Shown>();
            Shown shown = current.FirstOrDefault(x => x.MonitorId != null && x.MonitorId == monitorId)
                ?? current.OrderBy(x => x.Monitor).FirstOrDefault();
            Entry entry = shown == null ? null : Store.LoadCatalog().FirstOrDefault(e => e.Url == shown.Url);

            int w = S(640), pad = S(20);
            var layout = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true,
                Padding = new Padding(pad, pad, pad, S(12)), Location = Point.Empty };
            Controls.Add(layout);

            if (shown == null)
            {
                layout.Controls.Add(new Label { Text = L.T("Roman Wallpaper hasn't set a picture yet. Choose \"Next pictures\" first."), AutoSize = true, MaximumSize = new Size(w, 0), Margin = new Padding(0, 0, 0, S(14)) });
                layout.Controls.Add(MakeButton(L.T("Open control panel"), true, () => { Process.Start(Application.ExecutablePath); Close(); }));
            }
            else
            {
                var pb = new PictureBox { Width = w, Height = (int)Math.Round(w * 9.0 / 16), SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.Black, Margin = new Padding(0) };
                try
                {
                    string file = File.Exists(shown.Rendered) ? shown.Rendered : entry != null ? entry.Thumb : null;
                    if (file != null) using (var fs = File.OpenRead(file)) using (var img = Image.FromStream(fs)) pb.Image = new Bitmap(img, pb.Width, pb.Height);
                }
                catch { }
                layout.Controls.Add(pb);

                layout.Controls.Add(new Label { Text = shown.Title, Font = new Font("Segoe UI Semibold", 15F), AutoSize = true, MaximumSize = new Size(w, 0), Margin = new Padding(0, S(12), 0, 0) });
                string facts = L.F("Monitor {0}", shown.Monitor) + " (" + (shown.Size ?? "").Replace("x", "\u00D7") + ")";
                if (settings.Span && current.Count > 1 && current.All(c => c.Url == shown.Url)) facts += "  \u00B7  " + L.T("spans all monitors");
                if (entry != null)
                {
                    facts += "  \u00B7  " + L.F("original {0} \u00D7 {1} px", entry.Width.ToString("N0", L.Culture), entry.Height.ToString("N0", L.Culture));
                    facts += "  \u00B7  " + L.T(Palette.Label(entry.Colour ?? "Neutral"));
                    if (entry.Tone != null) facts += "  \u00B7  " + L.T(TonePalette.Label(entry.Tone));
                }
                layout.Controls.Add(new Label { Text = facts, UseMnemonic = false, ForeColor = Dim, AutoSize = true, MaximumSize = new Size(w, 0), Margin = new Padding(0, S(2), 0, S(10)) });

                caption = new Label { Text = entry == null ? "" : (entry.Description ?? L.T("Getting NASA's description...")), AutoSize = true,
                    MaximumSize = new Size(w, 0), Margin = new Padding(0, 0, 0, S(14)), UseMnemonic = false };
                layout.Controls.Add(caption);

                var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.LeftToRight, AutoSize = true, Margin = new Padding(0) };
                if (entry != null && entry.Page != null) buttons.Controls.Add(MakeButton(L.T("Read more at NASA"), true, () => Open(entry.Page)));
                if (entry != null) buttons.Controls.Add(MakeButton(L.T("Open full image"), false, () => Open(File.Exists(entry.File) ? entry.File : entry.Url)));
                buttons.Controls.Add(MakeButton(L.T("Open control panel"), false, () => { Process.Start(Application.ExecutablePath); Close(); }));
                buttons.Controls.Add(MakeButton(L.T("Close"), false, Close));
                layout.Controls.Add(buttons);

                if (entry != null && entry.Description == null)
                {
                    var t = new Thread(() =>
                    {
                        string text = null;
                        try { text = Engine.Describe(entry); } catch (Exception ex) { Store.Log("Describe failed: " + ex.Message); }
                        try { BeginInvoke((Action)(() => caption.Text = text ?? L.T("NASA's description couldn't be loaded. Use \"Read more at NASA\" to see the page."))); } catch { }
                    }) { IsBackground = true };
                    Load += delegate { t.Start(); };
                }
            }

            layout.PerformLayout();
            ClientSize = layout.PreferredSize;
            layout.SizeChanged += delegate { ClientSize = layout.PreferredSize; };

            // open centred on the monitor that was right-clicked
            var screen = Screen.FromPoint(Cursor.Position);
            Location = new Point(screen.WorkingArea.Left + (screen.WorkingArea.Width - Width) / 2,
                                 screen.WorkingArea.Top + Math.Max(0, (screen.WorkingArea.Height - Height) / 3));
        }

        Button MakeButton(string text, bool primary, Action click)
        {
            var b = new Button { Text = text, UseMnemonic = false, AutoSize = true, Height = S(34), Padding = new Padding(S(10), 0, S(10), 0), FlatStyle = FlatStyle.Flat,
                BackColor = primary ? Accent : Bg, ForeColor = primary ? Color.White : Fg, Margin = new Padding(0, 0, S(8), 0), Cursor = Cursors.Hand };
            b.FlatAppearance.BorderSize = primary ? 0 : 1;
            b.FlatAppearance.BorderColor = Line;
            b.Click += delegate { click(); };
            return b;
        }

        static void Open(string target)
        {
            try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); }
            catch (Exception ex) { Store.Log("Could not open " + target + ": " + ex.Message); }
        }
    }
}
