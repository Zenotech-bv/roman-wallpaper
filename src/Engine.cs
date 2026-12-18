// Roman Wallpaper - engine: finds, curates, renders and applies NASA Roman Space Telescope images per monitor.
// Builds with the .NET Framework 4 compiler (C# 5).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;

[assembly: AssemblyTitle("Roman Wallpaper")]
[assembly: AssemblyDescription("Per-monitor wallpapers from NASA's Nancy Grace Roman Space Telescope")]
[assembly: AssemblyProduct("Roman Wallpaper")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]

namespace RomanWallpaper
{
    // ------------------------------------------------------------------ data
    public class Entry
    {
        public string Url { get; set; }
        public string Title { get; set; }
        public string File { get; set; }
        public string Thumb { get; set; }
        public int Width { get; set; }
        public int Height { get; set; }
        public double Luma { get; set; }
        public double[] Colours { get; set; }   // share per Palette.Keys
        public string Colour { get; set; }       // dominant palette key
        public double Saturation { get; set; }   // brightness-weighted colour strength of visible pixels, 0..1
        public double Value { get; set; }        // brightness-weighted lightness of visible pixels, 0..1
        public string Tone { get; set; }         // TonePalette.Keys
        public int Analysis { get; set; }         // version of the analysis that produced Colours/Thumb
        public bool Approved { get; set; }
        public string Reason { get; set; }
        public string Page { get; set; }          // NASA page the picture was found on
        public string Description { get; set; }   // caption from that page, fetched on demand
    }

    public class Shown
    {
        public int Monitor { get; set; }
        public string MonitorId { get; set; }
        public string Url { get; set; }
        public string Title { get; set; }
        public string Rendered { get; set; }
        public string Size { get; set; }
    }

    public class Settings
    {
        public int IntervalHours { get; set; }          // -1 = never, 0 = at sign-in only, else hours
        public List<string> Colours { get; set; }       // allowed dominant colours
        public List<string> Tones { get; set; }         // allowed tones
        public bool Span { get; set; }                  // one picture across all monitors
        public string Language { get; set; }            // UI language code; null/empty = follow Windows
        public List<string> Excluded { get; set; }      // URLs the user never wants
        public List<string> Recent { get; set; }
        public List<Shown> Current { get; set; }
        public DateTime LastCrawl { get; set; }

        public Settings()
        {
            IntervalHours = 6;
            Colours = new List<string>(Palette.Keys);
            Tones = new List<string>(TonePalette.Keys);
            Excluded = new List<string>();
            Recent = new List<string>();
            Current = new List<Shown>();
            LastCrawl = DateTime.MinValue;
        }
    }

    public static class Palette
    {
        public static readonly string[] Keys = { "Blue", "Purple", "Red", "Orange", "Green", "Neutral" };
        public static readonly string[] Labels = { "Blue & cyan", "Purple & pink", "Red", "Orange, gold & brown", "Green", "White & grey (galaxies)" };
        public static readonly Color[] Swatches = {
            Color.FromArgb(70, 130, 230), Color.FromArgb(160, 90, 210), Color.FromArgb(210, 55, 55),
            Color.FromArgb(225, 140, 40), Color.FromArgb(70, 170, 90), Color.FromArgb(185, 185, 190) };

        public static string Label(string key)
        {
            int i = Array.IndexOf(Keys, key);
            return i < 0 ? key : Labels[i];
        }

        // Share of visible (non-black) brightness per colour family; index 5 = unsaturated (white/grey).
        public static double[] Measure(Bitmap thumb)
        {
            var hue = new double[5]; double chroma = 0, neutral = 0;
            for (int y = 0; y < thumb.Height; y++)
                for (int x = 0; x < thumb.Width; x++)
                {
                    Color c = thumb.GetPixel(x, y);
                    double max = Math.Max(c.R, Math.Max(c.G, c.B)) / 255.0, min = Math.Min(c.R, Math.Min(c.G, c.B)) / 255.0;
                    if (max < 0.15) continue;                     // the black of space doesn't count
                    double s = (max - min) / max;
                    if (s < 0.15) { neutral += max; continue; }
                    double h = c.GetHue();
                    int k = (h < 15 || h >= 335) ? 2 : h < 55 ? 3 : h < 160 ? 4 : h < 250 ? 0 : 1;
                    hue[k] += max; chroma += max;
                }
            var shares = new double[6];
            double total = chroma + neutral;
            if (total <= 0) { shares[5] = 1; return shares; }
            for (int i = 0; i < 5; i++) shares[i] = hue[i] / total;
            shares[5] = neutral / total;
            return shares;
        }

        // Mostly unsaturated light (stars, galaxies) reads as white/grey; otherwise the strongest hue wins.
        public static string Dominant(double[] shares)
        {
            if (shares[5] > 0.5) return Keys[5];
            int best = 0;
            for (int i = 1; i < 5; i++) if (shares[i] > shares[best]) best = i;
            return Keys[best];
        }
    }

    // How a picture's colours feel: soft and light, strong and vivid, or dark/greyish.
    public static class TonePalette
    {
        public static readonly string[] Keys = { "Pastel", "Bright", "Deep" };
        public static readonly string[] Labels = { "Pastel shades", "Bright colours", "Deep & muted" };
        public static readonly Color[] Swatches = { Color.FromArgb(196, 182, 236), Color.FromArgb(255, 122, 30), Color.FromArgb(70, 58, 104) };

        public static string Label(string key)
        {
            int i = Array.IndexOf(Keys, key);
            return i < 0 ? key : Labels[i];
        }

        // Brightness-weighted saturation and lightness of the visible (non-black) pixels.
        public static void Measure(Bitmap thumb, out double saturation, out double value)
        {
            double w = 0, s = 0, v = 0;
            for (int y = 0; y < thumb.Height; y++)
                for (int x = 0; x < thumb.Width; x++)
                {
                    Color c = thumb.GetPixel(x, y);
                    double max = Math.Max(c.R, Math.Max(c.G, c.B)) / 255.0, min = Math.Min(c.R, Math.Min(c.G, c.B)) / 255.0;
                    if (max < 0.15) continue;
                    w += max; s += (max - min); v += max * max;   // (max-min) = saturation * max
                }
            saturation = w > 0 ? s / w : 0;
            value = w > 0 ? v / w : 0;
        }

        public static string Classify(double saturation, double value)
        {
            if (saturation >= 0.40 && value >= 0.38) return "Bright";
            if (saturation >= 0.20 && value >= 0.50) return "Pastel";
            return "Deep";
        }
    }

    // ------------------------------------------------------------------ paths, storage, log
    public static class Store
    {
        public static readonly string AppDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RomanWallpaper");
        public static readonly string ImageDir = Path.Combine(AppDir, "images");
        public static readonly string ThumbDir = Path.Combine(AppDir, "thumbs");
        public static readonly string OutDir = Path.Combine(AppDir, "rendered");
        public static readonly string CatalogFile = Path.Combine(AppDir, "catalog.json");
        public static readonly string SettingsFile = Path.Combine(AppDir, "settings.json");
        public static readonly string LogFile = Path.Combine(AppDir, "log.txt");
        static readonly object LogLock = new object();

        public static void Ensure()
        {
            foreach (var d in new[] { AppDir, ImageDir, ThumbDir, OutDir }) Directory.CreateDirectory(d);
        }

        static JavaScriptSerializer Json() { var j = new JavaScriptSerializer(); j.MaxJsonLength = int.MaxValue; return j; }

        public static List<Entry> LoadCatalog()
        {
            try { if (System.IO.File.Exists(CatalogFile)) return Json().Deserialize<List<Entry>>(System.IO.File.ReadAllText(CatalogFile)) ?? new List<Entry>(); }
            catch (Exception ex) { Log("catalog unreadable: " + ex.Message); }
            return new List<Entry>();
        }

        public static void SaveCatalog(List<Entry> c) { WriteAtomic(CatalogFile, Json().Serialize(c)); }

        public static Settings LoadSettings()
        {
            try { if (System.IO.File.Exists(SettingsFile)) { var s = Json().Deserialize<Settings>(System.IO.File.ReadAllText(SettingsFile)); if (s != null) return s; } }
            catch (Exception ex) { Log("settings unreadable: " + ex.Message); }
            return new Settings();
        }

        public static void SaveSettings(Settings s) { WriteAtomic(SettingsFile, Json().Serialize(s)); }

        static void WriteAtomic(string path, string text)
        {
            string tmp = path + ".tmp";
            System.IO.File.WriteAllText(tmp, text, Encoding.UTF8);
            if (System.IO.File.Exists(path)) System.IO.File.Replace(tmp, path, null); else System.IO.File.Move(tmp, path);
        }

        public static void Log(string msg)
        {
            string line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + msg;
            lock (LogLock)
            {
                try
                {
                    Directory.CreateDirectory(AppDir);
                    var fi = new FileInfo(LogFile);
                    if (fi.Exists && fi.Length > 512 * 1024) System.IO.File.Delete(LogFile);
                    System.IO.File.AppendAllText(LogFile, line + Environment.NewLine, Encoding.UTF8);
                }
                catch { }
            }
        }
    }

    // ------------------------------------------------------------------ Windows wallpaper API
    [StructLayout(LayoutKind.Sequential)]
    public struct RECT { public int Left, Top, Right, Bottom; }

    [ComImport, Guid("B92B56A9-8B55-4E14-9A89-0199BBB6F93B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IDesktopWallpaper
    {
        void SetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string monitorID, [MarshalAs(UnmanagedType.LPWStr)] string wallpaper);
        [return: MarshalAs(UnmanagedType.LPWStr)] string GetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string monitorID);
        [return: MarshalAs(UnmanagedType.LPWStr)] string GetMonitorDevicePathAt(uint monitorIndex);
        uint GetMonitorDevicePathCount();
        RECT GetMonitorRECT([MarshalAs(UnmanagedType.LPWStr)] string monitorID);
        void SetBackgroundColor(uint color);
        uint GetBackgroundColor();
        void SetPosition(int position);
        int GetPosition();
        void SetSlideshow(IntPtr items);
        IntPtr GetSlideshow();
        void SetSlideshowOptions(int options, uint slideshowTick);
        void GetSlideshowOptions(out int options, out uint slideshowTick);
        void AdvanceSlideshow([MarshalAs(UnmanagedType.LPWStr)] string monitorID, int direction);
        int GetStatus();
        void Enable([MarshalAs(UnmanagedType.Bool)] bool enable);
    }

    [ComImport, Guid("C2CF3110-460E-4fc1-B9D0-8A1C0C9CC4BD")]
    public class DesktopWallpaperClass { }

    public class MonitorInfo { public string Id; public int Width, Height; public RECT Bounds; }
    public class Candidate { public string Url, Title, Page; }

    public static class Desktop
    {
        [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(IntPtr value);
        [DllImport("user32.dll")] static extern bool SetProcessDPIAware();

        public static void MakeDpiAware()
        {
            try { if (SetProcessDpiAwarenessContext(new IntPtr(-4))) return; } catch { }
            try { SetProcessDPIAware(); } catch { }
        }

        public static List<MonitorInfo> Monitors()
        {
            var dw = (IDesktopWallpaper)new DesktopWallpaperClass();
            var list = new List<MonitorInfo>();
            uint n = dw.GetMonitorDevicePathCount();
            for (uint i = 0; i < n; i++)
            {
                string id = dw.GetMonitorDevicePathAt(i);
                try
                {
                    RECT r = dw.GetMonitorRECT(id);
                    int w = r.Right - r.Left, h = r.Bottom - r.Top;
                    if (w > 0 && h > 0) list.Add(new MonitorInfo { Id = id, Width = w, Height = h, Bounds = r });
                }
                catch { /* attached but inactive */ }
            }
            return list;
        }

        [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
        [DllImport("user32.dll")] static extern bool GetCursorPos(out POINT p);

        // The monitor under the mouse pointer (where the desktop was right-clicked).
        public static string MonitorUnderCursor()
        {
            POINT p;
            if (!GetCursorPos(out p)) return null;
            foreach (var m in Monitors())
                if (p.X >= m.Bounds.Left && p.X < m.Bounds.Right && p.Y >= m.Bounds.Top && p.Y < m.Bounds.Bottom) return m.Id;
            return null;
        }

        [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(POINT pt, uint flags);
        [DllImport("shcore.dll")] static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint dpiX, out uint dpiY);

        // Windows' scale factor for a monitor (1.5 = 150%), which tracks its pixel density.
        public static double Scale(MonitorInfo m)
        {
            try
            {
                var p = new POINT { X = (m.Bounds.Left + m.Bounds.Right) / 2, Y = (m.Bounds.Top + m.Bounds.Bottom) / 2 };
                uint dx, dy;
                if (GetDpiForMonitor(MonitorFromPoint(p, 2), 0, out dx, out dy) == 0 && dx > 0) return dx / 96.0;
            }
            catch { }
            return 1.0;
        }

        // Where each monitor sits on one shared "sky", in units that are about the same physical size on every
        // monitor (pixels divided by the monitor's scale factor), keeping the arrangement from Display settings.
        public static List<RectangleF> SpanLayout(List<MonitorInfo> mons)
        {
            var scale = mons.Select(Scale).ToList();
            var place = new RectangleF?[mons.Count];
            place[0] = new RectangleF(0, 0, (float)(mons[0].Width / scale[0]), (float)(mons[0].Height / scale[0]));
            var queue = new Queue<int>(); queue.Enqueue(0);
            while (queue.Count > 0)
            {
                int p = queue.Dequeue(); var P = mons[p].Bounds; var pp = place[p].Value; double sp = scale[p];
                for (int m = 0; m < mons.Count; m++)
                {
                    if (place[m] != null) continue;
                    var M = mons[m].Bounds; float w = (float)(mons[m].Width / scale[m]), h = (float)(mons[m].Height / scale[m]);
                    bool vOverlap = M.Top < P.Bottom && M.Bottom > P.Top, hOverlap = M.Left < P.Right && M.Right > P.Left;
                    float ox = (float)((M.Left - P.Left) / sp), oy = (float)((M.Top - P.Top) / sp);
                    if (M.Left == P.Right && vOverlap) place[m] = new RectangleF(pp.Right, pp.Top + oy, w, h);
                    else if (M.Right == P.Left && vOverlap) place[m] = new RectangleF(pp.Left - w, pp.Top + oy, w, h);
                    else if (M.Top == P.Bottom && hOverlap) place[m] = new RectangleF(pp.Left + ox, pp.Bottom, w, h);
                    else if (M.Bottom == P.Top && hOverlap) place[m] = new RectangleF(pp.Left + ox, pp.Top - h, w, h);
                    if (place[m] != null) queue.Enqueue(m);
                }
            }
            for (int m = 0; m < mons.Count; m++)   // monitors that touch none of the others
                if (place[m] == null)
                    place[m] = new RectangleF((float)(mons[m].Bounds.Left / scale[0]), (float)(mons[m].Bounds.Top / scale[0]),
                                              (float)(mons[m].Width / scale[m]), (float)(mons[m].Height / scale[m]));
            return place.Select(r => r.Value).ToList();
        }

        public static void Set(string monitorId, string path)
        {
            var dw = (IDesktopWallpaper)new DesktopWallpaperClass();
            dw.SetPosition(4); // fill; the image already matches the monitor, so this is 1:1
            dw.SetWallpaper(monitorId, path);
        }
    }

    // ------------------------------------------------------------------ image analysis + rendering
    public static class Img
    {
        static Bitmap Scaled(Image img, int w, int h, InterpolationMode mode)
        {
            var b = new Bitmap(w, h, PixelFormat.Format24bppRgb);
            using (var g = Graphics.FromImage(b))
            {
                g.InterpolationMode = mode;
                if (mode == InterpolationMode.NearestNeighbor) g.PixelOffsetMode = PixelOffsetMode.Half;
                g.DrawImage(img, new Rectangle(0, 0, w, h), 0, 0, img.Width, img.Height, GraphicsUnit.Pixel);
            }
            return b;
        }

        // Fills size, brightness, colour mix and a list thumbnail for an entry.
        public static void Analyze(Entry e)
        {
            using (var fs = System.IO.File.OpenRead(e.File))
            using (var img = Image.FromStream(fs, false, false))
            {
                e.Width = img.Width; e.Height = img.Height;
                int tw = 160, th = Math.Max(1, (int)Math.Round(160.0 * img.Height / img.Width));
                using (var t = Scaled(img, tw, th, InterpolationMode.HighQualityBilinear))
                {
                    double sum = 0;
                    for (int y = 0; y < th; y++) for (int x = 0; x < tw; x++) { Color c = t.GetPixel(x, y); sum += 0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B; }
                    e.Luma = Math.Round(sum / (tw * th), 1);
                    e.Colours = Palette.Measure(t).Select(v => Math.Round(v, 3)).ToArray();
                    e.Colour = Palette.Dominant(e.Colours);
                }
                // 16:9 list thumbnail, using the same border-free crop logic as the wallpaper
                string thumb = Path.Combine(Store.ThumbDir, Path.GetFileNameWithoutExtension(e.File) + ".jpg");
                RenderTo(img, thumb, 320, 180, 0.5, 90, false);
                e.Thumb = thumb;
                // Tone is judged on that screen-shaped crop: it's what ends up on the desktop.
                using (var tb = new Bitmap(thumb))
                {
                    double sat, val;
                    TonePalette.Measure(tb, out sat, out val);
                    e.Saturation = Math.Round(sat, 3); e.Value = Math.Round(val, 3);
                    e.Tone = TonePalette.Classify(sat, val);
                }
            }
        }

        public static double KeepFraction(double sw, double sh, double tw, double th)
        {
            double sa = sw / sh, ta = tw / th;
            return sa > ta ? ta / sa : sa / ta;
        }

        // Most interesting crop (brightness + structure, gently centred) that avoids pure-black mosaic padding;
        // zooms in when needed, never below minScale.
        static Rectangle BestCrop(Image img, int cw, int ch, double minScale, out bool clean)
        {
            int tw = 480, th = Math.Max(1, (int)Math.Round(480.0 * img.Height / img.Width));
            double sx = (double)tw / img.Width, sy = (double)th / img.Height;
            var I = new double[th + 1, tw + 1];
            var P = new double[th + 1, tw + 1];
            var rawPad = new bool[th, tw];
            using (var nb = Scaled(img, tw, th, InterpolationMode.NearestNeighbor))
                for (int y = 0; y < th; y++) for (int x = 0; x < tw; x++)
                    { Color c = nb.GetPixel(x, y); rawPad[y, x] = c.R <= 2 && c.G <= 2 && c.B <= 2; }
            // Mosaic padding is a solid black area joined to the picture's border; black sky between stars is
            // scattered specks. Keep only 4-connected black regions that touch the border and are not tiny,
            // or that are large anywhere.
            var keepPad = new bool[th, tw];
            var seen = new bool[th, tw];
            var stack = new Stack<int>();
            var region = new List<int>();
            for (int y0 = 0; y0 < th; y0++) for (int x0 = 0; x0 < tw; x0++)
            {
                if (!rawPad[y0, x0] || seen[y0, x0]) continue;
                region.Clear(); bool border = false;
                seen[y0, x0] = true; stack.Push(y0 * tw + x0);
                while (stack.Count > 0)
                {
                    int p = stack.Pop(), py = p / tw, px = p % tw;
                    region.Add(p);
                    if (px == 0 || py == 0 || px == tw - 1 || py == th - 1) border = true;
                    if (px > 0 && rawPad[py, px - 1] && !seen[py, px - 1]) { seen[py, px - 1] = true; stack.Push(p - 1); }
                    if (px < tw - 1 && rawPad[py, px + 1] && !seen[py, px + 1]) { seen[py, px + 1] = true; stack.Push(p + 1); }
                    if (py > 0 && rawPad[py - 1, px] && !seen[py - 1, px]) { seen[py - 1, px] = true; stack.Push(p - tw); }
                    if (py < th - 1 && rawPad[py + 1, px] && !seen[py + 1, px]) { seen[py + 1, px] = true; stack.Push(p + tw); }
                }
                if ((border && region.Count >= 30) || region.Count >= 400)
                    foreach (int p in region) keepPad[p / tw, p % tw] = true;
            }
            var pad = new bool[th, tw];
            for (int y = 0; y < th; y++) for (int x = 0; x < tw; x++)
            {
                if (!keepPad[y, x]) continue;
                for (int dy = -3; dy <= 3; dy++) for (int dx = -3; dx <= 3; dx++)
                {
                    int yy = y + dy, xx = x + dx;
                    if (yy >= 0 && yy < th && xx >= 0 && xx < tw) pad[yy, xx] = true;
                }
            }
            using (var t = Scaled(img, tw, th, InterpolationMode.HighQualityBilinear))
            {
                var lum = new double[th, tw];
                for (int y = 0; y < th; y++) for (int x = 0; x < tw; x++) { Color c = t.GetPixel(x, y); lum[y, x] = 0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B; }
                for (int y = 0; y < th; y++) for (int x = 0; x < tw; x++)
                {
                    double gx = x > 0 ? Math.Abs(lum[y, x] - lum[y, x - 1]) : 0, gy = y > 0 ? Math.Abs(lum[y, x] - lum[y - 1, x]) : 0;
                    I[y + 1, x + 1] = lum[y, x] + 2.0 * (gx + gy) + I[y, x + 1] + I[y + 1, x] - I[y, x];
                    P[y + 1, x + 1] = (pad[y, x] ? 1 : 0) + P[y, x + 1] + P[y + 1, x] - P[y, x];
                }
            }
            clean = true;
            Rectangle fallback = new Rectangle(0, 0, cw, ch); double fallbackPad = double.MaxValue;
            minScale = Math.Min(1.0, Math.Max(0.2, minScale));
            for (double scale = 1.0; scale >= minScale - 1e-9; scale -= 0.04)
            {
                int ww = Math.Max(1, Math.Min(tw, (int)Math.Round(cw * scale * sx))), wh = Math.Max(1, Math.Min(th, (int)Math.Round(ch * scale * sy)));
                double best = double.MinValue, bestPad = 1; int bx = 0, by = 0;
                double cxMax = Math.Max(1, tw - ww), cyMax = Math.Max(1, th - wh);
                for (int y = 0; y + wh <= th; y++) for (int x = 0; x + ww <= tw; x++)
                {
                    double padFrac = (P[y + wh, x + ww] - P[y, x + ww] - P[y + wh, x] + P[y, x]) / (ww * wh);
                    if (padFrac > 0) { if (padFrac < bestPad && best == double.MinValue) { bestPad = padFrac; bx = x; by = y; } continue; }
                    double s = I[y + wh, x + ww] - I[y, x + ww] - I[y + wh, x] + I[y, x];
                    double dx = (x - (tw - ww) / 2.0) / cxMax, dy = (y - (th - wh) / 2.0) / cyMax;
                    s *= 1.0 - 0.35 * Math.Sqrt(dx * dx + dy * dy);
                    if (s > best) { best = s; bestPad = 0; bx = x; by = y; }
                }
                int rw = Math.Min(img.Width, (int)Math.Round(cw * scale)), rh = Math.Min(img.Height, (int)Math.Round(ch * scale));
                int px = Math.Max(0, Math.Min(img.Width - rw, (int)Math.Round(bx / sx)));
                int py = Math.Max(0, Math.Min(img.Height - rh, (int)Math.Round(by / sy)));
                var r = new Rectangle(px, py, rw, rh);
                if (best != double.MinValue) return r;
                if (bestPad < fallbackPad) { fallbackPad = bestPad; fallback = r; }
            }
            clean = false;
            return fallback;
        }

        // Returns "fill" or "fit", or null when the picture cannot be shown on this monitor without mosaic padding.
        public static string Render(string src, string dst, int W, int H)
        {
            using (var img = Image.FromFile(src)) return RenderTo(img, dst, W, H, 0.5, 97, true);
        }

        // Draws img at exactly W x H without distortion: crop/zoom to fill, or (small images only) whole over a blurred backdrop.
        static string RenderTo(Image img, string dst, int W, int H, double minKeep, long quality, bool strict)
        {
            using (var bmp = new Bitmap(W, H, PixelFormat.Format24bppRgb))
            using (var g = Graphics.FromImage(bmp))
            using (var ia = new ImageAttributes())
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.CompositingQuality = CompositingQuality.HighQuality;
                g.SmoothingMode = SmoothingMode.HighQuality;
                ia.SetWrapMode(WrapMode.TileFlipXY);

                double sa = (double)img.Width / img.Height, ta = (double)W / H;
                int cw, ch;
                if (sa > ta) { ch = img.Height; cw = (int)Math.Round(ch * ta); } else { cw = img.Width; ch = (int)Math.Round(cw / ta); }
                cw = Math.Min(cw, img.Width); ch = Math.Min(ch, img.Height);
                double keep = KeepFraction(img.Width, img.Height, W, H);
                string mode;
                if (keep >= minKeep || (cw >= 1.2 * W && ch >= 1.2 * H))
                {
                    // zoom in as far as needed to lose the black mosaic edges, but never past the monitor's own pixels
                    double minScale = Math.Max((double)W / cw, (double)H / ch);
                    if (minScale > 1.0 && strict) return null;
                    bool clean;
                    Rectangle r = BestCrop(img, cw, ch, minScale, out clean);
                    if (!clean && strict) return null;
                    g.DrawImage(img, new Rectangle(0, 0, W, H), r.X, r.Y, r.Width, r.Height, GraphicsUnit.Pixel, ia);
                    mode = "fill";
                }
                else
                {
                    if (strict && Math.Min((double)W / img.Width, (double)H / img.Height) > 1.0) return null;   // would be enlarged
                    int bw = Math.Max(2, W / 32), bh = Math.Max(2, H / 32);
                    using (var small = new Bitmap(bw, bh, PixelFormat.Format24bppRgb))
                    {
                        using (var gs = Graphics.FromImage(small))
                        {
                            gs.InterpolationMode = InterpolationMode.HighQualityBilinear;
                            gs.DrawImage(img, new Rectangle(0, 0, bw, bh), (img.Width - cw) / 2, (img.Height - ch) / 2, cw, ch, GraphicsUnit.Pixel, ia);
                        }
                        g.DrawImage(small, new Rectangle(0, 0, W, H), 0, 0, bw, bh, GraphicsUnit.Pixel, ia);
                    }
                    using (var shade = new SolidBrush(Color.FromArgb(170, 0, 0, 0))) g.FillRectangle(shade, 0, 0, W, H);
                    double s = Math.Min((double)W / img.Width, (double)H / img.Height);
                    int dw = (int)Math.Round(img.Width * s), dh = (int)Math.Round(img.Height * s);
                    g.DrawImage(img, new Rectangle((W - dw) / 2, (H - dh) / 2, dw, dh), 0, 0, img.Width, img.Height, GraphicsUnit.Pixel, ia);
                    mode = "fit";
                }
                SaveJpeg(bmp, dst, quality);
                return mode;
            }
        }

        static void SaveJpeg(Bitmap bmp, string dst, long quality)
        {
            var enc = ImageCodecInfo.GetImageEncoders().First(e => e.MimeType == "image/jpeg");
            using (var ep = new EncoderParameters(1))
            {
                ep.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, quality);
                bmp.Save(dst, enc, ep);
            }
        }

        // One picture across several monitors, cropped (never stretched) so each monitor is a window onto the same sky.
        // places: each monitor's spot in SpanLayout units; sizes: its pixels. Returns false if the picture can't
        // cover the whole span clear of black mosaic edges.
        public static bool RenderSpan(string src, List<RectangleF> places, List<Size> sizes, List<string> dsts)
        {
            float ux = places.Min(r => r.Left), uy = places.Min(r => r.Top);
            float uw = places.Max(r => r.Right) - ux, uh = places.Max(r => r.Bottom) - uy;
            double k = 0;   // output pixels per layout unit, at the sharpest monitor
            for (int i = 0; i < places.Count; i++) k = Math.Max(k, sizes[i].Width / places[i].Width);
            double W = uw * k, H = uh * k;
            using (var img = Image.FromFile(src))
            {
                double sa = (double)img.Width / img.Height, ta = W / H;
                int cw, ch;
                if (sa > ta) { ch = img.Height; cw = (int)Math.Round(ch * ta); } else { cw = img.Width; ch = (int)Math.Round(cw / ta); }
                cw = Math.Min(cw, img.Width); ch = Math.Min(ch, img.Height);
                double minScale = Math.Max(W / cw, H / ch);   // every monitor gets at least its own pixels
                if (minScale > 1.0) return false;
                bool clean;
                Rectangle r = BestCrop(img, cw, ch, minScale, out clean);
                if (!clean) return false;
                using (var ia = new ImageAttributes())
                {
                    ia.SetWrapMode(WrapMode.TileFlipXY);
                    for (int i = 0; i < places.Count; i++)
                    {
                        var p = places[i];
                        float sx = r.X + (p.Left - ux) / uw * r.Width, sy = r.Y + (p.Top - uy) / uh * r.Height;
                        float sw = p.Width / uw * r.Width, sh = p.Height / uh * r.Height;
                        using (var bmp = new Bitmap(sizes[i].Width, sizes[i].Height, PixelFormat.Format24bppRgb))
                        using (var g = Graphics.FromImage(bmp))
                        {
                            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                            g.CompositingQuality = CompositingQuality.HighQuality;
                            g.DrawImage(img, new Rectangle(0, 0, bmp.Width, bmp.Height), sx, sy, sw, sh, GraphicsUnit.Pixel, ia);
                            SaveJpeg(bmp, dsts[i], 97);
                        }
                    }
                }
            }
            return true;
        }
    }

    // ------------------------------------------------------------------ the engine
    public static class Engine
    {
        const string UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) RomanWallpaper/1.0";
        const long MaxDownload = 80L * 1024 * 1024;
        const int MinShortSide = 1000;
        const double MinLuma = 8;
        const int CatalogMaxAgeDays = 3;
        public const int AnalysisVersion = 4;

        static readonly string[] SeedPages = {
            "https://science.nasa.gov/mission/roman-space-telescope/first-images/",
            "https://science.nasa.gov/mission/roman-space-telescope/images/" };

        static readonly Regex Exclude = new Regex(@"thumb|spectrum|spectra|first%207|first 7|illustration|label|compass|diagram|infographic|scale|chart|graph|logo|avatar|avator|hero|podcast|coloring|_th\.", RegexOptions.IgnoreCase);

        // Reviewed by eye against the Dec 2026 first-images release: technically fine, but not wallpaper-worthy.
        static readonly string[] Blocklist = {
            "Grism", "STScI-01M8F7GJQXQ4YCNFSK2GVEV8CK", "STScI-01M912A0QA0JKBN3A99GAVHWZQ", "variable-star",
            "Fornax A Core Crop", "Fornax A Dwarf Galaxy", "Fornax A Lensed Galaxy",
            "Orion Protostar", "Carina Planetary Nebula", "Carina Background Galaxy" };

        static readonly Mutex EngineLock = new Mutex(false, "RomanWallpaper.Engine");

        public static T Locked<T>(Func<T> work)
        {
            bool got = false;
            try { got = EngineLock.WaitOne(TimeSpan.FromMinutes(15)); }
            catch (AbandonedMutexException) { got = true; }
            try { return work(); }
            finally { if (got) EngineLock.ReleaseMutex(); }
        }

        static WebClient Client()
        {
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
            var wc = new WebClient();
            wc.Headers[HttpRequestHeader.UserAgent] = UserAgent;
            wc.Encoding = Encoding.UTF8;
            return wc;
        }

        static string Fetch(string url)
        {
            try { using (var wc = Client()) return wc.DownloadString(url); }
            catch (Exception ex) { Store.Log("  could not read " + url + " (" + ex.Message + ")"); return null; }
        }

        static string TitleFromUrl(string url)
        {
            string name = Uri.UnescapeDataString(url.Split('/').Last());
            name = Regex.Replace(name, @"\.(jpe?g|png)$", "", RegexOptions.IgnoreCase);
            name = Regex.Replace(name, @"^Roman\s*", "");
            name = Regex.Replace(name.Replace('_', ' '), @"\s+", " ");
            return name.Trim();
        }

        static List<Candidate> Crawl(Action<string> progress)
        {
            var queue = new Queue<string>(SeedPages);
            var seen = new HashSet<string>();
            var found = new List<Candidate>();
            var index = new Dictionary<string, int>();
            int pages = 0;
            var imgRx = new Regex(@"assets\.science\.nasa\.gov/(?:dynamicimage/assets|content/dam)/science/missions/rst/((?:releases/\d{4}/\d{2}/STScI-[A-Z0-9]+|science/[^""'?\s<>]+?)\.(?:jpe?g|png))", RegexOptions.IgnoreCase);
            var linkRx = new Regex(@"href=""((?:https://science\.nasa\.gov)?/(?:asset/roman/[a-z0-9-]+/|missions/roman-space-telescope/[a-z0-9-]+/?))""");
            while (queue.Count > 0 && pages < 60)
            {
                string page = queue.Dequeue();
                if (!seen.Add(page)) continue;
                if (progress != null) progress(L.F("Reading NASA pages ({0})...", pages + 1));
                string html = Fetch(page);
                if (html == null) continue;
                pages++;
                var tm = Regex.Match(html, "<title>([^<|]+)");
                string pageTitle = tm.Success ? Regex.Replace(WebUtility.HtmlDecode(tm.Groups[1].Value), @"\s*-\s*NASA Science\s*$", "").Trim() : "";
                foreach (Match m in imgRx.Matches(html))
                {
                    string path = m.Groups[1].Value;
                    if (path.Contains("/jcr:content/")) continue;
                    string url = "https://assets.science.nasa.gov/content/dam/science/missions/rst/" + path;
                    if (Exclude.IsMatch(url)) continue;
                    bool main = path.Contains("STScI-");
                    int at;
                    if (!index.TryGetValue(url, out at))
                    {
                        index[url] = found.Count;
                        found.Add(new Candidate { Url = url, Title = main ? pageTitle : TitleFromUrl(url), Page = page });
                    }
                    else if (main && page.Contains("/asset/roman/"))
                        found[at] = new Candidate { Url = url, Title = pageTitle, Page = page };
                }
                foreach (Match m in linkRx.Matches(html))
                {
                    string link = m.Groups[1].Value;
                    if (link.StartsWith("/")) link = "https://science.nasa.gov" + link;
                    if (!Regex.IsMatch(link, "narrated-tour|podcast|video") && !seen.Contains(link)) queue.Enqueue(link);
                }
            }
            Store.Log("Crawled " + pages + " pages, found " + found.Count + " candidate images.");
            return found;
        }

        static long RemoteSize(string url)
        {
            try
            {
                var req = (HttpWebRequest)WebRequest.Create(url);
                req.Method = "HEAD"; req.UserAgent = UserAgent; req.Timeout = 60000;
                using (var resp = (HttpWebResponse)req.GetResponse()) return resp.ContentLength;
            }
            catch { return -1; }
        }

        static string Download(string url)
        {
            string name = Regex.Replace(Uri.UnescapeDataString(url.Split('/').Last()), @"[^\w\.-]", "_");
            string file = Path.Combine(Store.ImageDir, name);
            if (System.IO.File.Exists(file)) return file;
            long size = RemoteSize(url);
            if (size > MaxDownload) { Store.Log("  skip (too large: " + (size >> 20) + " MB) " + url); return null; }
            string tmp = file + ".part";
            try
            {
                using (var wc = Client()) wc.DownloadFile(url, tmp);
                System.IO.File.Move(tmp, file);
                return file;
            }
            catch (Exception ex)
            {
                try { System.IO.File.Delete(tmp); } catch { }
                Store.Log("  download failed: " + url + " (" + ex.Message + ")");
                return null;
            }
        }

        static string Key(string url) { return Path.GetFileNameWithoutExtension(Uri.UnescapeDataString(url)).ToLowerInvariant(); }

        // Re-crawls NASA and rebuilds the catalog (cached downloads are reused).
        public static List<Entry> UpdateCatalog(Action<string> progress)
        {
            Store.Ensure();
            var old = Store.LoadCatalog().Where(e => e.Url != null).GroupBy(e => e.Url).ToDictionary(g => g.Key, g => g.First());
            var candidates = Crawl(progress);
            if (candidates.Count == 0 && old.Count > 0) { Store.Log("Crawl returned nothing; keeping existing catalog."); return old.Values.ToList(); }
            var catalog = new List<Entry>();
            var keys = new HashSet<string>();
            int n = 0;
            foreach (var kv in candidates)
            {
                n++;
                string url = kv.Url, plain = Uri.UnescapeDataString(url);
                if (Blocklist.Any(b => plain.Contains(b))) continue;
                if (!keys.Add(Key(url))) continue; // same picture published as .jpg + .png / in several folders
                Entry e;
                if (old.TryGetValue(url, out e) && e.File != null && System.IO.File.Exists(e.File) && e.Colours != null && e.Analysis == AnalysisVersion && e.Thumb != null && System.IO.File.Exists(e.Thumb))
                {
                    if (e.Page != kv.Page) e.Description = null;
                    e.Title = kv.Title; e.Page = kv.Page; catalog.Add(e); continue;
                }
                if (progress != null) progress(L.F("Fetching image {0} of {1}...", n, candidates.Count));
                string file = Download(url);
                if (file == null) continue;
                e = new Entry { Url = url, Title = kv.Title, Page = kv.Page, File = file, Analysis = AnalysisVersion };
                try { Img.Analyze(e); }
                catch (Exception ex) { Store.Log("  unreadable: " + url + " (" + ex.Message + ")"); try { System.IO.File.Delete(file); } catch { } continue; }
                catalog.Add(e);
            }
            foreach (var e in catalog)
            {
                var reasons = new List<string>();
                if (Math.Min(e.Width, e.Height) < MinShortSide) reasons.Add("low resolution");
                if (e.Luma < MinLuma) reasons.Add("too dark");
                if (e.Url.Contains("STScI-") && e.Width == 1920 && e.Height == 1080) reasons.Add("web-card duplicate");
                e.Approved = reasons.Count == 0;
                e.Reason = string.Join(", ", reasons);
            }
            Store.SaveCatalog(catalog);
            var s = Store.LoadSettings(); s.LastCrawl = DateTime.Now; Store.SaveSettings(s);
            Store.Log("Catalog: " + catalog.Count(e => e.Approved) + " approved of " + catalog.Count + ".");
            return catalog;
        }

        static string Plain(string html)
        {
            string t = WebUtility.HtmlDecode(Regex.Replace(html, "<[^>]+>", ""));
            return Regex.Replace(t, @"\s+", " ").Replace((char)0x2019, '\'').Replace((char)0x2018, '\'').Trim();
        }

        // NASA's caption for a picture: the longest paragraph on its page that opens like the page's description.
        public static string Describe(Entry e)
        {
            if (!string.IsNullOrEmpty(e.Description) || string.IsNullOrEmpty(e.Page)) return e.Description;
            string html = Fetch(e.Page);
            if (html == null) return null;
            var meta = Regex.Match(html, "<meta name=\"description\" content=\"([^\"]*)\"");
            string best = meta.Success ? Plain(meta.Groups[1].Value) : "";
            string lead = best.Length > 40 ? best.Substring(0, 40) : best;
            foreach (Match m in Regex.Matches(html, "<p[^>]*>(.*?)</p>", RegexOptions.Singleline))
            {
                string text = Plain(m.Groups[1].Value);
                if (lead.Length > 0 && text.StartsWith(lead) && text.Length > best.Length) best = text;
            }
            if (best.Length == 0) return null;
            e.Description = best;
            var cat = Store.LoadCatalog();
            foreach (var x in cat) if (x.Url == e.Url) { x.Description = best; x.Page = e.Page; }
            Store.SaveCatalog(cat);
            return best;
        }

        public static List<Entry> EnsureCatalog(Action<string> progress)
        {
            var cat = Store.LoadCatalog();
            var s = Store.LoadSettings();
            bool stale = cat.Count == 0 || (DateTime.Now - s.LastCrawl).TotalDays > CatalogMaxAgeDays || cat.Any(e => e.Colours == null || e.Analysis != AnalysisVersion || e.Page == null);
            return stale ? UpdateCatalog(progress) : cat;
        }

        public static bool Allowed(Entry e, Settings s)
        {
            return e.Approved && !s.Excluded.Contains(e.Url) && s.Colours.Contains(e.Colour ?? "Neutral")
                && (s.Tones == null || s.Tones.Contains(e.Tone ?? "Deep"));
        }

        // URLs of pictures with at least the native pixels of the screen area they would cover: any one monitor,
        // or in span mode the monitors together. Others are never shown.
        public static HashSet<string> SharpEnough(IEnumerable<Entry> entries, bool span)
        {
            var result = new HashSet<string>();
            List<MonitorInfo> monitors;
            try { monitors = NumberedMonitors(); } catch { return new HashSet<string>(entries.Select(e => e.Url)); }
            if (monitors.Count == 0) return new HashSet<string>(entries.Select(e => e.Url));
            double W = 0, H = 0;
            if (span && monitors.Count > 1)
            {
                var places = Desktop.SpanLayout(monitors);
                float uw = places.Max(r => r.Right) - places.Min(r => r.Left), uh = places.Max(r => r.Bottom) - places.Min(r => r.Top);
                double k = 0; for (int i = 0; i < places.Count; i++) k = Math.Max(k, monitors[i].Width / places[i].Width);
                W = uw * k; H = uh * k;
            }
            foreach (var e in entries)
            {
                if (e.Width <= 0 || e.Height <= 0) continue;
                bool ok;
                if (W > 0) { double ta = W / H, sa = (double)e.Width / e.Height; ok = (sa > ta ? e.Height * ta : e.Width) >= W; }
                else ok = monitors.Any(m => Fit(e, m) > 0);
                if (ok) result.Add(e.Url);
            }
            return result;
        }

        static double Fit(Entry e, MonitorInfo m)
        {
            double keep = Img.KeepFraction(e.Width, e.Height, m.Width, m.Height);
            double ta = (double)m.Width / m.Height, sa = (double)e.Width / e.Height;
            double cropW = sa > ta ? e.Height * ta : e.Width, cropH = cropW / ta;
            if (keep >= 0.5)
            {
                double res = cropW / m.Width;
                return res < 1 ? 0 : keep * Math.Min(1.5, res);   // never enlarged: at least the monitor's own pixels
            }
            if (cropW >= 1.2 * m.Width && cropH >= 1.2 * m.Height) return 0.5;
            double fitRes = Math.Min((double)e.Width / m.Width, (double)e.Height / m.Height);
            return fitRes < 1 ? 0 : 0.35;
        }

        // Monitors in the order used for "Monitor 1, 2, ..." everywhere: biggest first.
        public static List<MonitorInfo> NumberedMonitors()
        {
            return Desktop.Monitors().OrderByDescending(m => (long)m.Width * m.Height).ToList();
        }

        // Number of the Windows main (primary) display: the one whose top-left corner is the desktop origin.
        public static int PrimaryMonitorNumber()
        {
            var mons = NumberedMonitors();
            int i = mons.FindIndex(m => m.Bounds.Left == 0 && m.Bounds.Top == 0);
            return i < 0 ? 1 : i + 1;
        }

        // Puts one chosen picture on one monitor, leaving the others as they are.
        public static List<Shown> ShowOn(string url, int monitorNumber)
        {
            Store.Ensure();
            var e = Store.LoadCatalog().FirstOrDefault(x => x.Url == url);
            if (e == null || !System.IO.File.Exists(e.File)) throw new InvalidOperationException(L.T("That picture isn't downloaded. Press Check NASA for new pictures."));
            var monitors = NumberedMonitors();
            if (Store.LoadSettings().Span && monitors.Count > 1) return ApplySpan(new List<Entry> { e }, monitors, null);
            if (monitorNumber < 1 || monitorNumber > monitors.Count) throw new InvalidOperationException(L.F("Monitor {0} isn't connected.", monitorNumber));
            var mon = monitors[monitorNumber - 1];
            string dst = Path.Combine(Store.OutDir, "monitor" + monitorNumber + "-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".jpg");
            if (Fit(e, mon) <= 0) throw new InvalidOperationException(L.F("{0} has fewer pixels than monitor {1} ({2}) and would look soft.", e.Title, monitorNumber, mon.Width + "×" + mon.Height));
            string mode = Img.Render(e.File, dst, mon.Width, mon.Height);
            if (mode == null) throw new InvalidOperationException(L.F("{0} can't be cropped clear of its black edges for monitor {1} ({2}).", e.Title, monitorNumber, mon.Width + "×" + mon.Height));
            Desktop.Set(mon.Id, dst);
            Store.Log("Monitor " + monitorNumber + " (" + mon.Width + "x" + mon.Height + "): " + e.Title + "  [chosen by hand, " + mode + "]");
            var s = Store.LoadSettings();
            var current = (s.Current ?? new List<Shown>())
                .Where(c => c.MonitorId != null ? !string.Equals(c.MonitorId, mon.Id, StringComparison.OrdinalIgnoreCase) : c.Monitor != monitorNumber).ToList();
            current.Add(new Shown { Monitor = monitorNumber, MonitorId = mon.Id, Url = e.Url, Title = e.Title, Rendered = dst, Size = mon.Width + "x" + mon.Height });
            s.Current = current.OrderBy(c => c.Monitor).ToList();
            s.Recent.Add(e.Url);
            Store.SaveSettings(s);
            return s.Current;
        }

        // Span mode: one picture across all monitors. Tries candidates (best first) until one covers the span cleanly.
        static List<Shown> ApplySpan(List<Entry> candidates, List<MonitorInfo> monitors, HashSet<string> recent, Action<string> progress = null)
        {
            var places = Desktop.SpanLayout(monitors);
            var sizes = monitors.Select(m => new Size(m.Width, m.Height)).ToList();
            float uw = places.Max(r => r.Right) - places.Min(r => r.Left), uh = places.Max(r => r.Bottom) - places.Min(r => r.Top);
            double k = 0; for (int i = 0; i < places.Count; i++) k = Math.Max(k, sizes[i].Width / places[i].Width);
            double W = uw * k, H = uh * k, ta = W / H;
            var rand = new Random();
            var ranked = candidates.Select(e =>
            {
                double sa = (double)e.Width / e.Height, cropW = sa > ta ? e.Height * ta : e.Width;
                double res = cropW / W;   // below 1 = enlarged on the sharpest monitor: not allowed
                double f = res < 1 ? 0 : Math.Min(1.5, res) * (0.6 + 0.8 * rand.NextDouble());
                if (recent != null && recent.Contains(e.Url)) f *= 0.05;
                return new KeyValuePair<double, Entry>(f, e);
            }).Where(kv => kv.Key > 0).OrderByDescending(kv => kv.Key).Select(kv => kv.Value).ToList();
            if (ranked.Count == 0)
            {
                if (candidates.Count == 1) throw new InvalidOperationException(L.F("{0} has fewer pixels than your monitors together ({1}) and would look soft.", candidates[0].Title, Math.Round(W) + "×" + Math.Round(H)));
                throw new InvalidOperationException(L.F("No picture has enough pixels to span your monitors sharply ({0}).", Math.Round(W) + "×" + Math.Round(H)));
            }
            if (progress != null) progress(L.F("Fitting one picture across {0} monitors...", monitors.Count));
            string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
            var dsts = monitors.Select((m, i) => Path.Combine(Store.OutDir, "span" + (i + 1) + "-" + stamp + ".jpg")).ToList();
            Entry pick = null;
            foreach (var e in ranked)
            {
                if (Img.RenderSpan(e.File, places, sizes, dsts)) { pick = e; break; }
                Store.Log("  " + e.Title + " can't span " + monitors.Count + " monitors clear of its black mosaic edges; trying another.");
            }
            if (pick == null)
            {
                if (candidates.Count == 1) throw new InvalidOperationException(L.F("{0} can't be spread across your monitors without black edges.", candidates[0].Title));
                throw new InvalidOperationException(L.T("None of the pictures can be spread across your monitors without black edges."));
            }
            var shown = new List<Shown>();
            for (int i = 0; i < monitors.Count; i++)
            {
                Desktop.Set(monitors[i].Id, dsts[i]);
                shown.Add(new Shown { Monitor = i + 1, MonitorId = monitors[i].Id, Url = pick.Url, Title = pick.Title, Rendered = dsts[i], Size = monitors[i].Width + "x" + monitors[i].Height });
            }
            Store.Log("Span across " + monitors.Count + " monitors (" + string.Join(", ", places.Select(p => Math.Round(p.Width) + "x" + Math.Round(p.Height) + "@" + Math.Round(p.Left) + "," + Math.Round(p.Top))) + "): " + pick.Title);
            var s = Store.LoadSettings();
            s.Recent.Add(pick.Url);
            if (s.Recent.Count > 60) s.Recent = s.Recent.Skip(s.Recent.Count - 60).ToList();
            s.Current = shown;
            Store.SaveSettings(s);
            CleanRendered(shown);
            return shown;
        }

        static void CleanRendered(List<Shown> shown)
        {
            var keepFiles = new HashSet<string>(shown.Select(x => x.Rendered), StringComparer.OrdinalIgnoreCase);
            foreach (var f in Directory.GetFiles(Store.OutDir, "*.jpg"))
                if (!keepFiles.Contains(f) && System.IO.File.GetLastWriteTime(f) < DateTime.Now.AddMinutes(-10))
                    try { System.IO.File.Delete(f); } catch { }
        }

        // Picks a different suitable image for every monitor and applies it. Returns what is now shown.
        public static List<Shown> Apply(Action<string> progress) { return Apply(progress, false); }

        // With onlyMisfits, monitors whose current picture still passes the filters keep it;
        // only the others get a new one. Returns null when nothing needed changing.
        public static List<Shown> Apply(Action<string> progress, bool onlyMisfits)
        {
            Store.Ensure();
            var catalog = onlyMisfits ? Store.LoadCatalog() : EnsureCatalog(progress);
            var s = Store.LoadSettings();
            var pool = catalog.Where(e => Allowed(e, s) && System.IO.File.Exists(e.File)).ToList();
            if (pool.Count == 0) throw new InvalidOperationException(L.T("No pictures match your colour and tone choices. Tick more of them in the control panel."));
            var monitors = NumberedMonitors();
            if (s.Span && monitors.Count > 1)
            {
                if (onlyMisfits)
                {
                    var allowed = new HashSet<string>(pool.Select(e => e.Url));
                    var cur = s.Current ?? new List<Shown>();
                    bool intact = cur.Count == monitors.Count && cur.Select(c => c.Url).Distinct().Count() == 1 && allowed.Contains(cur[0].Url)
                        && SharpEnough(pool.Where(e => e.Url == cur[0].Url), true).Count == 1
                        && monitors.All(m => cur.Any(c => string.Equals(c.MonitorId, m.Id, StringComparison.OrdinalIgnoreCase)));
                    if (intact) return null;
                }
                var spanRecent = new HashSet<string>(s.Recent.Skip(Math.Max(0, s.Recent.Count - Math.Max(0, pool.Count - 2))));
                return ApplySpan(pool, monitors, spanRecent, progress);
            }
            var keep = new Dictionary<string, Shown>(StringComparer.OrdinalIgnoreCase);
            if (onlyMisfits)
            {
                var allowed = new HashSet<string>(pool.Select(e => e.Url));
                foreach (var c in s.Current ?? new List<Shown>())
                {
                    var mon = monitors.FirstOrDefault(m => string.Equals(m.Id, c.MonitorId, StringComparison.OrdinalIgnoreCase));
                    var ce = pool.FirstOrDefault(e => e.Url == c.Url);
                    if (mon != null && ce != null && Fit(ce, mon) > 0 && System.IO.File.Exists(c.Rendered)) keep[c.MonitorId] = c;
                }
                if (monitors.All(m => keep.ContainsKey(m.Id))) return null;
            }
            int avoid = Math.Max(0, Math.Min(s.Recent.Count, pool.Count - monitors.Count * 2));
            var recent = new HashSet<string>(s.Recent.Skip(s.Recent.Count - avoid));
            var used = new HashSet<string>(keep.Values.Select(k => k.Url));
            var rand = new Random();
            string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
            var shown = new List<Shown>();
            int i = 0;
            foreach (var mon in monitors)
            {
                i++;
                Shown kept;
                if (keep.TryGetValue(mon.Id, out kept)) { kept.Monitor = i; shown.Add(kept); continue; }
                if (progress != null) progress(L.F("Preparing monitor {0} of {1}...", i, monitors.Count));
                var ranked = new List<KeyValuePair<double, Entry>>();
                foreach (var e in pool)
                {
                    if (used.Contains(e.Url)) continue;
                    double f = Fit(e, mon);
                    if (f <= 0) continue;
                    if (recent.Contains(e.Url)) f *= 0.05;
                    f *= 0.6 + 0.8 * rand.NextDouble();
                    ranked.Add(new KeyValuePair<double, Entry>(f, e));
                }
                Entry pick = null; string mode = null;
                string dst = Path.Combine(Store.OutDir, "monitor" + i + "-" + stamp + ".jpg");
                foreach (var kv in ranked.OrderByDescending(k => k.Key))
                {
                    mode = Img.Render(kv.Value.File, dst, mon.Width, mon.Height);
                    if (mode != null) { pick = kv.Value; break; }
                    Store.Log("  " + kv.Value.Title + " can't be cropped clear of its black mosaic edges for " + mon.Width + "x" + mon.Height + "; trying another.");
                }
                if (pick == null) { Store.Log("No suitable picture for monitor " + i + " (" + mon.Width + "x" + mon.Height + ")."); continue; }
                used.Add(pick.Url);
                Desktop.Set(mon.Id, dst);
                s.Recent.Add(pick.Url);
                shown.Add(new Shown { Monitor = i, MonitorId = mon.Id, Url = pick.Url, Title = pick.Title, Rendered = dst, Size = mon.Width + "x" + mon.Height });
                Store.Log("Monitor " + i + " (" + mon.Width + "x" + mon.Height + "): " + pick.Title + "  [" + mode + ", from " + pick.Width + "x" + pick.Height + ", " + pick.Colour + ", " + pick.Tone + "]");
            }
            if (s.Recent.Count > 60) s.Recent = s.Recent.Skip(s.Recent.Count - 60).ToList();
            s.Current = shown;
            // keep settings changes made meanwhile by the control panel (colours, exclusions)
            var latest = Store.LoadSettings();
            latest.Recent = s.Recent; latest.Current = s.Current;
            Store.SaveSettings(latest);
            var keepFiles = new HashSet<string>(shown.Select(x => x.Rendered), StringComparer.OrdinalIgnoreCase);
            foreach (var f in Directory.GetFiles(Store.OutDir, "*.jpg"))
                if (!keepFiles.Contains(f) && System.IO.File.GetLastWriteTime(f) < DateTime.Now.AddMinutes(-10))
                    try { System.IO.File.Delete(f); } catch { }
            return shown;
        }
    }

    // ------------------------------------------------------------------ scheduled task
    public static class Schedule
    {
        public const string TaskName = "Roman Wallpaper";

        static int Schtasks(string args)
        {
            var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "schtasks.exe"), args)
            { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
            using (var p = Process.Start(psi))
            {
                string err = p.StandardError.ReadToEnd(); p.StandardOutput.ReadToEnd();
                p.WaitForExit();
                if (p.ExitCode != 0 && err.Length > 0) Store.Log("schtasks: " + err.Trim());
                return p.ExitCode;
            }
        }

        public static void Remove() { Schtasks("/Delete /TN \"" + TaskName + "\" /F"); }

        // -1 = never (task removed), 0 = at sign-in only, n = at sign-in and every n hours.
        public static void Apply(int intervalHours)
        {
            if (intervalHours < 0) { Remove(); Store.Log("Automatic changes turned off."); return; }
            string exe = Assembly.GetExecutingAssembly().Location;
            string user = SecurityElement.Escape(Environment.UserDomainName + "\\" + Environment.UserName);
            var sb = new StringBuilder();
            sb.Append("<?xml version=\"1.0\" encoding=\"UTF-16\"?>\n<Task version=\"1.2\" xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\">\n");
            sb.Append("<RegistrationInfo><Description>Sets NASA Roman Space Telescope pictures as per-monitor wallpapers.</Description></RegistrationInfo>\n<Triggers>\n");
            sb.Append("<LogonTrigger><Enabled>true</Enabled><UserId>" + user + "</UserId><Delay>PT20S</Delay></LogonTrigger>\n");
            if (intervalHours > 0)
                sb.Append("<TimeTrigger><Repetition><Interval>PT" + intervalHours + "H</Interval><StopAtDurationEnd>false</StopAtDurationEnd></Repetition><StartBoundary>"
                    + DateTime.Now.AddHours(intervalHours).ToString("yyyy-MM-ddTHH:mm:ss") + "</StartBoundary><Enabled>true</Enabled></TimeTrigger>\n");
            sb.Append("</Triggers>\n<Principals><Principal id=\"Author\"><UserId>" + user + "</UserId><LogonType>InteractiveToken</LogonType><RunLevel>LeastPrivilege</RunLevel></Principal></Principals>\n");
            sb.Append("<Settings><MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy><DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries><StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>");
            sb.Append("<StartWhenAvailable>true</StartWhenAvailable><ExecutionTimeLimit>PT1H</ExecutionTimeLimit><Enabled>true</Enabled></Settings>\n");
            sb.Append("<Actions Context=\"Author\"><Exec><Command>" + SecurityElement.Escape(exe) + "</Command><Arguments>/next</Arguments></Exec></Actions>\n</Task>\n");
            string xml = Path.Combine(Path.GetTempPath(), "RomanWallpaperTask.xml");
            System.IO.File.WriteAllText(xml, sb.ToString(), Encoding.Unicode);
            int rc = Schtasks("/Create /TN \"" + TaskName + "\" /XML \"" + xml + "\" /F");
            try { System.IO.File.Delete(xml); } catch { }
            Store.Log(rc == 0 ? ("Schedule set: at sign-in" + (intervalHours > 0 ? " and every " + intervalHours + " h" : "") + ".") : "Could not create the scheduled task.");
        }
    }
}
