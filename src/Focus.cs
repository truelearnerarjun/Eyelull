using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace Eyelull
{
    static class Win
    {
        public const int DwmUseDarkTitle = 20, DwmCornerPreference = 33, DwmExtendedFrameBounds = 9;

        [DllImport("dwmapi.dll")]
        public static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
        [DllImport("dwmapi.dll")]
        public static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out Native.RECT value, int size);
        [DllImport("user32.dll")]
        public static extern bool IsWindow(IntPtr hwnd);
        [DllImport("user32.dll")]
        public static extern bool IsIconic(IntPtr hwnd);
        [DllImport("user32.dll")]
        public static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("user32.dll")]
        public static extern bool SetLayeredWindowAttributes(IntPtr hwnd, uint key, byte alpha, uint flags);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern IntPtr CreateWindowEx(int exStyle, string cls, string name, uint style,
            int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);
        [DllImport("user32.dll")]
        public static extern bool InvalidateRect(IntPtr hwnd, IntPtr rect, bool erase);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        public static extern IntPtr GetModuleHandle(string name);
        [DllImport("user32.dll")]
        public static extern IntPtr GetDC(IntPtr hwnd);
        [DllImport("user32.dll")]
        public static extern int ReleaseDC(IntPtr hwnd, IntPtr dc);
        [DllImport("gdi32.dll")]
        public static extern bool BitBlt(IntPtr dest, int x, int y, int w, int h, IntPtr source, int sx, int sy, uint op);

        public delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll", SetLastError = true)]
        public static extern IntPtr SetWindowsHookEx(int id, HookProc proc, IntPtr module, uint thread);
        [DllImport("user32.dll")]
        public static extern bool UnhookWindowsHookEx(IntPtr hook);
        [DllImport("user32.dll")]
        public static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll")]
        public static extern short GetAsyncKeyState(int key);

        // CAPTUREBLT includes overlay windows in the capture.
        static Bitmap Capture(Rectangle r)
        {
            const uint SourceCopy = 0x00CC0020, CaptureBlt = 0x40000000;
            Bitmap bmp = new Bitmap(r.Width, r.Height);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                IntPtr dest = g.GetHdc();
                IntPtr screen = GetDC(IntPtr.Zero);
                BitBlt(dest, 0, 0, r.Width, r.Height, screen, r.X, r.Y, SourceCopy | CaptureBlt);
                ReleaseDC(IntPtr.Zero, screen);
                g.ReleaseHdc(dest);
            }
            return bmp;
        }

        // How many times a one-pixel-high strip of the screen flips between dark and light.
        public static int CountEdges(Rectangle strip)
        {
            using (Bitmap bmp = Capture(strip))
            {
                int edges = 0;
                bool light = bmp.GetPixel(0, 0).GetBrightness() > 0.5f;
                for (int x = 1; x < strip.Width; x++)
                {
                    bool now = bmp.GetPixel(x, 0).GetBrightness() > 0.5f;
                    if (now != light) edges++;
                    light = now;
                }
                return edges;
            }
        }

        // How many pixels in an area are the amber used for the zoom badge text.
        public static int CountAmber(Rectangle r)
        {
            using (Bitmap bmp = Capture(r))
            {
                int count = 0;
                for (int y = 0; y < r.Height; y++)
                {
                    for (int x = 0; x < r.Width; x++)
                    {
                        Color c = bmp.GetPixel(x, y);
                        if (c.R > 180 && c.G > 110 && c.G < 210 && c.B < 140) count++;
                    }
                }
                return count;
            }
        }

        // Average screen brightness, 0-255.
        public static double ScreenBrightness(Rectangle r)
        {
            using (Bitmap bmp = Capture(r))
            {
                double sum = 0;
                int count = 0;
                for (int y = 0; y < r.Height; y += 4)
                {
                    for (int x = 0; x < r.Width; x += 4)
                    {
                        Color c = bmp.GetPixel(x, y);
                        sum += c.R + c.G + c.B;
                        count++;
                    }
                }
                return sum / count / 3;
            }
        }

        [DllImport("magnification.dll")]
        public static extern bool MagInitialize();
        [DllImport("magnification.dll")]
        public static extern bool MagUninitialize();
        [DllImport("magnification.dll")]
        public static extern bool MagSetWindowSource(IntPtr hwnd, Native.RECT source);
        [DllImport("magnification.dll")]
        public static extern bool MagSetWindowTransform(IntPtr hwnd, float[] matrix);

        public static Rectangle FrameOf(IntPtr hwnd)
        {
            Native.RECT r;
            if (DwmGetWindowAttribute(hwnd, DwmExtendedFrameBounds, out r, Marshal.SizeOf(typeof(Native.RECT))) != 0)
            {
                if (!Native.GetWindowRect(hwnd, out r)) return Rectangle.Empty;
            }
            return Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom);
        }
    }

    // Click-through window that never takes focus. Used for dimming and for focus mode.
    class OverlayWindow : Form
    {
        public OverlayWindow(Rectangle bounds)
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            Bounds = bounds;
            TopMost = true;
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                const int Layered = 0x80000, Transparent = 0x20, ToolWindow = 0x80,
                          TopMostStyle = 0x8, NoActivate = 0x8000000;
                CreateParams p = base.CreateParams;
                p.ExStyle |= Layered | Transparent | ToolWindow | TopMostStyle | NoActivate;
                return p;
            }
        }
    }

    class OverlaySet
    {
        readonly List<OverlayWindow> windows = new List<OverlayWindow>();

        public void Clear()
        {
            foreach (OverlayWindow w in windows) w.Close();
            windows.Clear();
        }

        public void Show(Color color, double alpha)
        {
            if (alpha <= 0.001) { Clear(); return; }
            if (windows.Count == 0)
            {
                foreach (Screen s in Screen.AllScreens)
                {
                    OverlayWindow w = new OverlayWindow(s.Bounds);
                    w.Opacity = alpha;
                    w.BackColor = color;
                    w.Show();
                    windows.Add(w);
                }
                return;
            }
            foreach (OverlayWindow w in windows)
            {
                w.BackColor = color;
                w.Opacity = alpha;
            }
        }
    }

    // Darkens every monitor, leaving a hole over the active window.
    class FocusDimmer
    {
        static readonly HashSet<string> ShellClasses = new HashSet<string>
        {
            "Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd",
            "NotifyIconOverflowWindow", "TopLevelWindowForOverflowXamlIsland"
        };

        readonly List<OverlayWindow> panes = new List<OverlayWindow>();
        readonly Timer poll = new Timer();
        IntPtr target;
        Rectangle hole;
        double alpha;

        public bool Active { get { return panes.Count > 0; } }
        public Rectangle Hole { get { return hole; } }

        // Follows this window instead of the foreground one. Used by the self-test.
        public IntPtr Pinned = IntPtr.Zero;

        public FocusDimmer()
        {
            poll.Interval = 40;
            poll.Tick += delegate { Follow(); };
        }

        public void Start(double opacity)
        {
            Stop();
            alpha = opacity;
            target = IntPtr.Zero;
            hole = Rectangle.Empty;
            foreach (Screen s in Screen.AllScreens)
            {
                OverlayWindow w = new OverlayWindow(s.Bounds);
                w.BackColor = Color.Black;
                w.Opacity = alpha;
                panes.Add(w);
            }
            Follow(true);
            foreach (OverlayWindow w in panes) w.Show();
            poll.Start();
        }

        public void Stop()
        {
            poll.Stop();
            foreach (OverlayWindow w in panes) w.Close();
            panes.Clear();
        }

        public void SetOpacity(double opacity)
        {
            alpha = opacity;
            foreach (OverlayWindow w in panes) w.Opacity = alpha;
        }

        static bool CanFocus(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero || hwnd == Native.GetShellWindow() || hwnd == Native.GetDesktopWindow()) return false;
            if (Control.FromHandle(hwnd) is QuickPanel) return false;
            StringBuilder cls = new StringBuilder(64);
            Native.GetClassName(hwnd, cls, cls.Capacity);
            return !ShellClasses.Contains(cls.ToString());
        }

        void Follow() { Follow(false); }

        void Follow(bool force)
        {
            IntPtr front = Pinned != IntPtr.Zero ? Pinned : Native.GetForegroundWindow();
            if (CanFocus(front)) target = front;

            bool usable = target != IntPtr.Zero && Win.IsWindow(target) &&
                          Win.IsWindowVisible(target) && !Win.IsIconic(target);
            // With no window to focus on, leave the whole screen undimmed.
            Rectangle next = usable ? Win.FrameOf(target) : SystemInformation.VirtualScreen;
            if (!force && next == hole) return;
            hole = next;

            foreach (OverlayWindow w in panes)
            {
                Rectangle local = hole;
                local.Offset(-w.Left, -w.Top);
                Region region = new Region(new Rectangle(0, 0, w.Width, w.Height));
                region.Exclude(local);
                w.Region = region;
            }
        }
    }

    // A click-through lens centred on the cursor. Clicks pass straight through it.
    class Lens : Form
    {
        const int Inset = 3;
        const uint WsChild = 0x40000000, WsVisible = 0x10000000, ShowMagnifiedCursor = 1;

        const int MouseHook = 14, WheelMessage = 0x20A, ControlKey = 0x11, AltKey = 0x12;

        readonly Timer follow = new Timer();
        readonly Timer hideBadge = new Timer();
        readonly Label badge = new Label();
        // The magnifier paints over its siblings, so the badge needs its own window.
        readonly OverlayWindow badgeWindow = new OverlayWindow(new Rectangle(0, 0, 84, 38));
        readonly Win.HookProc hookProc;
        IntPtr view, hook;
        float zoom;

        // Ctrl+Alt+scroll while the lens is open. The value is positive for scrolling up.
        public event Action<int> Wheeled;

        // Holds the lens here instead of following the cursor. Used by the self-test.
        public Point? PinnedAt;

        public bool Ready { get { return view != IntPtr.Zero; } }
        public int CreateError { get; private set; }

        public Lens(int width, float zoom)
        {
            this.zoom = zoom;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            TopMost = true;
            BackColor = Theme.Accent;
            Size = new Size(width, width * 3 / 5);
            follow.Interval = 16;
            follow.Tick += delegate { Track(); };

            hookProc = OnMouse;
            badge.Dock = DockStyle.Fill;
            badge.Font = Theme.Strong;
            badge.TextAlign = ContentAlignment.MiddleCenter;
            badge.BackColor = Color.FromArgb(20, 22, 32);
            badge.ForeColor = Color.FromArgb(255, 178, 102);
            badgeWindow.Controls.Add(badge);
            badgeWindow.BackColor = badge.BackColor;
            badgeWindow.Opacity = 0.96;
            hideBadge.Interval = 1200;
            hideBadge.Tick += delegate { hideBadge.Stop(); badgeWindow.Hide(); };
        }

        IntPtr OnMouse(int code, IntPtr wParam, IntPtr lParam)
        {
            if (code >= 0 && wParam.ToInt64() == WheelMessage &&
                Win.GetAsyncKeyState(ControlKey) < 0 && Win.GetAsyncKeyState(AltKey) < 0)
            {
                int delta = (short)(Marshal.ReadInt32(lParam, 8) >> 16);
                // Hooks must return quickly, so do the work after this call.
                BeginInvoke(new Action(delegate { if (Wheeled != null) Wheeled(delta); }));
                return (IntPtr)1;
            }
            return Win.CallNextHookEx(hook, code, wParam, lParam);
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams p = base.CreateParams;
                p.ExStyle |= 0x80000 | 0x20 | 0x80 | 0x8 | 0x8000000;
                return p;
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Win.SetLayeredWindowAttributes(Handle, 0, 255, 2);
            view = Win.CreateWindowEx(0, "Magnifier", "", WsChild | WsVisible | ShowMagnifiedCursor,
                Inset, Inset, Width - Inset * 2, Height - Inset * 2,
                Handle, IntPtr.Zero, Win.GetModuleHandle(null), IntPtr.Zero);
            if (view == IntPtr.Zero) CreateError = Marshal.GetLastWin32Error();
            ApplyZoom();
            using (GraphicsPath outline = Theme.Round(new RectangleF(0, 0, Width, Height), 16))
            {
                Region = new Region(outline);
            }
        }

        void ApplyZoom()
        {
            if (Ready) Win.MagSetWindowTransform(view, new[] { zoom, 0f, 0f, 0f, zoom, 0f, 0f, 0f, 1f });
        }

        public void SetZoom(float value)
        {
            zoom = value;
            ApplyZoom();
            badge.Text = zoom.ToString("0.0") + "x";
            PlaceBadge();
            if (!badgeWindow.Visible) badgeWindow.Show();
            hideBadge.Stop();
            hideBadge.Start();
        }

        public Rectangle BadgeBounds { get { return badgeWindow.Bounds; } }

        void PlaceBadge()
        {
            badgeWindow.Location = new Point(Left + 14, Top + 12);
        }

        public void Begin()
        {
            Track();
            Show();
            follow.Start();
            hook = Win.SetWindowsHookEx(MouseHook, hookProc, Win.GetModuleHandle(null), 0);
        }

        void Track()
        {
            Point c = PinnedAt.HasValue ? PinnedAt.Value : Cursor.Position;
            Location = new Point(c.X - Width / 2, c.Y - Height / 2);
            if (badgeWindow.Visible) PlaceBadge();
            if (!Ready) return;

            int w = (int)((Width - Inset * 2) / zoom), h = (int)((Height - Inset * 2) / zoom);
            Rectangle all = SystemInformation.VirtualScreen;
            int x = Math.Max(all.Left, Math.Min(all.Right - w, c.X - w / 2));
            int y = Math.Max(all.Top, Math.Min(all.Bottom - h, c.Y - h / 2));
            Native.RECT source = new Native.RECT();
            source.Left = x;
            source.Top = y;
            source.Right = x + w;
            source.Bottom = y + h;
            Win.MagSetWindowSource(view, source);
            Win.InvalidateRect(view, IntPtr.Zero, true);
        }

        protected override void Dispose(bool disposing)
        {
            if (hook != IntPtr.Zero)
            {
                Win.UnhookWindowsHookEx(hook);
                hook = IntPtr.Zero;
            }
            if (disposing)
            {
                follow.Dispose();
                hideBadge.Dispose();
                badgeWindow.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
