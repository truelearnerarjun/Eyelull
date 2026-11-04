using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Windows.Forms;

namespace Eyelull
{
    static class Theme
    {
        public static Color Window, Sidebar, Card, Border, Text, Muted, Accent, OnAccent, Track, Hover;

        public static readonly Font Body = new Font("Segoe UI", 9.5f);
        public static readonly Font Small = new Font("Segoe UI", 8.5f);
        public static readonly Font Strong = new Font("Segoe UI Semibold", 10f);
        public static readonly Font Heading = new Font("Segoe UI Semibold", 15f);

        public static void Use(bool dark)
        {
            if (dark)
            {
                Window = Color.FromArgb(19, 22, 32);
                Sidebar = Color.FromArgb(14, 16, 24);
                Card = Color.FromArgb(29, 33, 46);
                Border = Color.FromArgb(46, 51, 68);
                Text = Color.FromArgb(236, 232, 224);
                Muted = Color.FromArgb(150, 154, 170);
                Accent = Color.FromArgb(255, 178, 102);
                OnAccent = Color.FromArgb(38, 26, 12);
                Track = Color.FromArgb(56, 61, 80);
                Hover = Color.FromArgb(44, 49, 66);
            }
            else
            {
                Window = Color.FromArgb(246, 243, 238);
                Sidebar = Color.FromArgb(236, 231, 223);
                Card = Color.White;
                Border = Color.FromArgb(222, 216, 206);
                Text = Color.FromArgb(38, 36, 44);
                Muted = Color.FromArgb(112, 108, 116);
                Accent = Color.FromArgb(206, 112, 28);
                OnAccent = Color.White;
                Track = Color.FromArgb(222, 216, 206);
                Hover = Color.FromArgb(228, 222, 212);
            }
        }

        public static GraphicsPath Round(RectangleF r, float radius)
        {
            float d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
            GraphicsPath p = new GraphicsPath();
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        public static void StyleWindow(IntPtr handle, bool roundCorners)
        {
            int dark = Window.GetBrightness() < 0.5f ? 1 : 0;
            Win.DwmSetWindowAttribute(handle, Win.DwmUseDarkTitle, ref dark, 4);
            if (roundCorners)
            {
                int round = 2;
                Win.DwmSetWindowAttribute(handle, Win.DwmCornerPreference, ref round, 4);
            }
        }

        // Re-colours a tree of ordinary controls. Custom controls read Theme when they paint.
        public static void Restyle(Control root)
        {
            foreach (Control c in root.Controls)
            {
                string tag = c.Tag as string;
                if (c is Card) c.BackColor = Card;
                else if (tag == "sidebar") c.BackColor = Sidebar;
                else if (c is Panel) c.BackColor = Window;
                if (c is Label) c.ForeColor = tag == "muted" ? Muted : Text;
                Restyle(c);
                c.Invalidate();
            }
        }
    }

    static class Art
    {
        // An almond eye whose pupil is a crescent moon, on a night-blue tile.
        public static Bitmap Draw(int size)
        {
            Bitmap bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
            float s = size / 256f;
            bool tiny = size <= 24;
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.ScaleTransform(s, s);

                RectangleF tile = new RectangleF(6, 6, 244, 244);
                using (GraphicsPath path = Theme.Round(tile, 58))
                using (LinearGradientBrush night = new LinearGradientBrush(tile,
                    Color.FromArgb(52, 54, 112), Color.FromArgb(18, 20, 46), 90f))
                {
                    g.FillPath(night, path);
                }

                float reach = tiny ? 12 : 30, lift = tiny ? 86 : 74;
                using (GraphicsPath eye = new GraphicsPath())
                using (LinearGradientBrush warm = new LinearGradientBrush(new RectangleF(0, 50, 256, 156),
                    Color.FromArgb(255, 216, 150), Color.FromArgb(255, 150, 84), 90f))
                {
                    eye.AddBezier(reach, 128, 86, 128 - lift, 170, 128 - lift, 256 - reach, 128);
                    eye.AddBezier(256 - reach, 128, 170, 128 + lift, 86, 128 + lift, reach, 128);
                    eye.CloseFigure();
                    g.FillPath(warm, eye);
                }

                using (SolidBrush dark = new SolidBrush(Color.FromArgb(24, 26, 58)))
                using (SolidBrush moon = new SolidBrush(Color.FromArgb(255, 214, 150)))
                {
                    float iris = tiny ? 58 : 50;
                    g.FillEllipse(dark, 128 - iris, 128 - iris, iris * 2, iris * 2);
                    if (!tiny)
                    {
                        g.FillEllipse(moon, 94, 94, 68, 68);
                        g.FillEllipse(dark, 112, 84, 66, 66);
                    }
                }
            }
            return bmp;
        }

        public static Icon MakeIcon(int size)
        {
            using (Bitmap bmp = Draw(size))
            {
                IntPtr handle = bmp.GetHicon();
                Icon copy = (Icon)Icon.FromHandle(handle).Clone();
                Native.DestroyIcon(handle);
                return copy;
            }
        }

        // Writes a multi-size .ico with PNG frames, used for the exe icon.
        public static void WriteIco(string path)
        {
            int[] sizes = { 16, 20, 24, 32, 40, 48, 64, 128, 256 };
            List<byte[]> frames = new List<byte[]>();
            foreach (int size in sizes)
            {
                using (Bitmap bmp = Draw(size))
                using (MemoryStream m = new MemoryStream())
                {
                    bmp.Save(m, ImageFormat.Png);
                    frames.Add(m.ToArray());
                }
            }
            using (BinaryWriter w = new BinaryWriter(File.Create(path)))
            {
                w.Write((short)0);
                w.Write((short)1);
                w.Write((short)sizes.Length);
                int offset = 6 + 16 * sizes.Length;
                for (int i = 0; i < sizes.Length; i++)
                {
                    byte dimension = (byte)(sizes[i] >= 256 ? 0 : sizes[i]);
                    w.Write(dimension);
                    w.Write(dimension);
                    w.Write((byte)0);
                    w.Write((byte)0);
                    w.Write((short)1);
                    w.Write((short)32);
                    w.Write(frames[i].Length);
                    w.Write(offset);
                    offset += frames[i].Length;
                }
                foreach (byte[] frame in frames) w.Write(frame);
            }
        }
    }

    class Card : Panel
    {
        public Card()
        {
            DoubleBuffered = true;
            ResizeRedraw = true;
            BackColor = Theme.Card;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Parent.BackColor);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (GraphicsPath p = Theme.Round(new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), 10))
            using (SolidBrush fill = new SolidBrush(Theme.Card))
            using (Pen line = new Pen(Theme.Border))
            {
                g.FillPath(fill, p);
                g.DrawPath(line, p);
            }
        }
    }

    abstract class Painted : Control
    {
        protected bool Hovering;

        protected Painted()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
                     ControlStyles.Selectable, true);
            Font = Theme.Body;
            TabStop = true;
            Cursor = Cursors.Hand;
        }

        protected override void OnMouseEnter(EventArgs e) { Hovering = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { Hovering = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }

        protected Graphics Begin(PaintEventArgs e)
        {
            e.Graphics.Clear(Parent != null ? Parent.BackColor : Theme.Card);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            return e.Graphics;
        }
    }

    class Slider : Painted
    {
        int value;
        public int Minimum, Maximum = 100, Step = 1;
        public bool WarmTrack;
        public event EventHandler ValueChanged;

        public int Value
        {
            get { return value; }
            set
            {
                int snapped = Minimum + (int)Math.Round((value - Minimum) / (double)Step) * Step;
                snapped = Math.Max(Minimum, Math.Min(Maximum, snapped));
                if (snapped == this.value) return;
                this.value = snapped;
                Invalidate();
                if (ValueChanged != null) ValueChanged(this, EventArgs.Empty);
            }
        }

        float Radius { get { return Height * 0.3f; } }

        void MoveTo(int x)
        {
            float t = (x - Radius) / (Width - 2 * Radius);
            Value = Minimum + (int)Math.Round(Math.Max(0, Math.Min(1, t)) * (Maximum - Minimum));
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            Focus();
            if (e.Button == MouseButtons.Left) MoveTo(e.X);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (e.Button == MouseButtons.Left) MoveTo(e.X);
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            Value += Math.Sign(e.Delta) * Step;
        }

        protected override bool IsInputKey(Keys key)
        {
            return key == Keys.Left || key == Keys.Right || base.IsInputKey(key);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Left) Value -= Step;
            if (e.KeyCode == Keys.Right) Value += Step;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = Begin(e);
            float r = Radius, h = Height * 0.2f, cy = Height / 2f;
            float t = (value - Minimum) / (float)Math.Max(1, Maximum - Minimum);
            float x = r + t * (Width - 2 * r);
            RectangleF track = new RectangleF(r, cy - h / 2, Width - 2 * r, h);

            using (GraphicsPath p = Theme.Round(track, h / 2))
            {
                if (WarmTrack)
                {
                    using (LinearGradientBrush b = new LinearGradientBrush(track,
                        Color.FromArgb(255, 132, 48), Color.FromArgb(226, 236, 255), 0f))
                    {
                        g.FillPath(b, p);
                    }
                }
                else
                {
                    using (SolidBrush b = new SolidBrush(Theme.Track)) g.FillPath(b, p);
                    Region old = g.Clip;
                    g.SetClip(new RectangleF(0, 0, x, Height));
                    using (SolidBrush a = new SolidBrush(Theme.Accent)) g.FillPath(a, p);
                    g.Clip = old;
                }
            }
            using (SolidBrush thumb = new SolidBrush(Theme.Text))
            using (Pen ring = new Pen(Focused ? Theme.Accent : Parent.BackColor, 2f))
            {
                g.FillEllipse(thumb, x - r, cy - r, r * 2, r * 2);
                g.DrawEllipse(ring, x - r, cy - r, r * 2, r * 2);
            }
        }
    }

    class Toggle : Painted
    {
        bool isOn;
        public event EventHandler CheckedChanged;

        public bool Checked
        {
            get { return isOn; }
            set
            {
                if (value == isOn) return;
                isOn = value;
                Invalidate();
                if (CheckedChanged != null) CheckedChanged(this, EventArgs.Empty);
            }
        }

        protected override void OnClick(EventArgs e) { base.OnClick(e); Checked = !Checked; }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Space) Checked = !Checked;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = Begin(e);
            float h = Height * 0.68f, w = h * 1.85f, y = (Height - h) / 2f, x = Width - w - 1;
            TextRenderer.DrawText(g, Text, Font, new Rectangle(0, 0, (int)x - 8, Height), Theme.Text,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
            using (GraphicsPath p = Theme.Round(new RectangleF(x, y, w, h), h / 2))
            using (SolidBrush b = new SolidBrush(isOn ? Theme.Accent : Theme.Track))
            {
                g.FillPath(b, p);
                if (Focused && ShowFocusCues)
                {
                    using (Pen ring = new Pen(Theme.Text)) g.DrawPath(ring, p);
                }
            }
            float pad = h * 0.16f, knob = h - pad * 2;
            using (SolidBrush b = new SolidBrush(isOn ? Theme.OnAccent : Theme.Text))
            {
                g.FillEllipse(b, isOn ? x + w - knob - pad : x + pad, y + pad, knob, knob);
            }
        }
    }

    class Stepper : Painted
    {
        readonly Timer repeat = new Timer();
        int value, direction;
        public int Minimum, Maximum = 100, Step = 1;
        public bool Wrap;
        public Func<int, string> Format = delegate(int v) { return v.ToString(); };
        public event EventHandler ValueChanged;

        public Stepper()
        {
            repeat.Tick += delegate { repeat.Interval = 90; Bump(direction); };
        }

        public int Value
        {
            get { return value; }
            set
            {
                int v = value;
                if (Wrap)
                {
                    int span = Maximum - Minimum + 1;
                    v = Minimum + (((v - Minimum) % span) + span) % span;
                }
                else v = Math.Max(Minimum, Math.Min(Maximum, v));
                if (v == this.value) return;
                this.value = v;
                Invalidate();
                if (ValueChanged != null) ValueChanged(this, EventArgs.Empty);
            }
        }

        void Bump(int sign) { Value += sign * Step; }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            Focus();
            direction = e.X < Width / 2 ? -1 : 1;
            Bump(direction);
            repeat.Interval = 380;
            repeat.Start();
        }

        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); repeat.Stop(); }
        protected override void OnMouseWheel(MouseEventArgs e) { base.OnMouseWheel(e); Bump(Math.Sign(e.Delta)); }

        protected override bool IsInputKey(Keys key)
        {
            return key == Keys.Up || key == Keys.Down || base.IsInputKey(key);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Up) Bump(1);
            if (e.KeyCode == Keys.Down) Bump(-1);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) repeat.Dispose();
            base.Dispose(disposing);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = Begin(e);
            using (GraphicsPath p = Theme.Round(new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), 7))
            using (SolidBrush b = new SolidBrush(Theme.Hover))
            using (Pen line = new Pen(Focused ? Theme.Accent : Theme.Border))
            {
                g.FillPath(b, p);
                g.DrawPath(line, p);
            }
            int side = Height;
            TextFormatFlags centre = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter;
            TextRenderer.DrawText(g, "−", Theme.Strong, new Rectangle(0, 0, side, Height), Theme.Accent, centre);
            TextRenderer.DrawText(g, "+", Theme.Strong, new Rectangle(Width - side, 0, side, Height), Theme.Accent, centre);
            TextRenderer.DrawText(g, Format(value), Font, new Rectangle(side, 0, Width - side * 2, Height), Theme.Text, centre);
        }
    }

    class FlatButton : Painted
    {
        public bool Primary, Selected, Outline, LeftAligned;
        public Color TextOverride = Color.Empty, LineOverride = Color.Empty;

        public bool IsSelected
        {
            get { return Selected; }
            set { if (Selected != value) { Selected = value; Invalidate(); } }
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter) OnClick(EventArgs.Empty);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = Begin(e);
            Color fill = Parent.BackColor, text = Theme.Text;
            if (Primary || (Selected && !LeftAligned)) { fill = Theme.Accent; text = Theme.OnAccent; }
            else if (Selected || Hovering) fill = Theme.Hover;
            if (!TextOverride.IsEmpty) text = TextOverride;
            if (Hovering && !LineOverride.IsEmpty) fill = Color.FromArgb(40, LineOverride);

            using (GraphicsPath p = Theme.Round(new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), 8))
            using (SolidBrush b = new SolidBrush(fill))
            {
                g.FillPath(b, p);
                bool cue = Focused && ShowFocusCues;
                if (Outline || cue)
                {
                    Color lineColor = cue ? Theme.Accent : (LineOverride.IsEmpty ? Theme.Border : LineOverride);
                    using (Pen line = new Pen(lineColor)) g.DrawPath(line, p);
                }
                if (Selected && LeftAligned)
                {
                    using (SolidBrush mark = new SolidBrush(Theme.Accent))
                    {
                        g.FillRectangle(mark, 0, Height * 0.25f, 3, Height * 0.5f);
                    }
                }
            }
            TextFormatFlags align = TextFormatFlags.VerticalCenter |
                (LeftAligned ? TextFormatFlags.Left : TextFormatFlags.HorizontalCenter);
            int inset = LeftAligned ? 14 : 2;
            TextRenderer.DrawText(g, Text, Font, new Rectangle(inset, 0, Width - inset - 2, Height), text, align);
        }
    }

    class MenuColors : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground { get { return Theme.Card; } }
        public override Color ImageMarginGradientBegin { get { return Theme.Card; } }
        public override Color ImageMarginGradientMiddle { get { return Theme.Card; } }
        public override Color ImageMarginGradientEnd { get { return Theme.Card; } }
        public override Color MenuBorder { get { return Theme.Border; } }
        public override Color MenuItemBorder { get { return Theme.Hover; } }
        public override Color MenuItemSelected { get { return Theme.Hover; } }
        public override Color MenuItemSelectedGradientBegin { get { return Theme.Hover; } }
        public override Color MenuItemSelectedGradientEnd { get { return Theme.Hover; } }
        public override Color MenuItemPressedGradientBegin { get { return Theme.Hover; } }
        public override Color MenuItemPressedGradientEnd { get { return Theme.Hover; } }
        public override Color CheckBackground { get { return Theme.Hover; } }
        public override Color CheckSelectedBackground { get { return Theme.Hover; } }
        public override Color CheckPressedBackground { get { return Theme.Hover; } }
        public override Color ButtonSelectedBorder { get { return Theme.Hover; } }
        public override Color SeparatorDark { get { return Theme.Border; } }
        public override Color SeparatorLight { get { return Theme.Border; } }
    }

    class MenuRenderer : ToolStripProfessionalRenderer
    {
        public MenuRenderer() : base(new MenuColors()) { RoundedEdges = false; }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = e.Item.Enabled ? Theme.Text : Theme.Muted;
            base.OnRenderItemText(e);
        }

        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
        {
            e.ArrowColor = Theme.Muted;
            base.OnRenderArrow(e);
        }

        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle r = e.ImageRectangle;
            using (Pen tick = new Pen(Theme.Accent, 2f))
            {
                g.DrawLines(tick, new[]
                {
                    new PointF(r.Left + r.Width * 0.2f, r.Top + r.Height * 0.55f),
                    new PointF(r.Left + r.Width * 0.42f, r.Top + r.Height * 0.75f),
                    new PointF(r.Left + r.Width * 0.8f, r.Top + r.Height * 0.28f)
                });
            }
        }
    }
}
