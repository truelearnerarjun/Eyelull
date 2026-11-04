using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace Eyelull
{
    struct Preset
    {
        public string Name, Short;
        public int Kelvin, Brightness;

        public Preset(string name, string shortName, int kelvin, int brightness)
        {
            Name = name;
            Short = shortName;
            Kelvin = kelvin;
            Brightness = brightness;
        }

        public static readonly Preset[] All =
        {
            new Preset("Daylight", "Day", 6500, 100),
            new Preset("Office", "Office", 5200, 95),
            new Preset("Reading", "Read", 4400, 85),
            new Preset("Evening", "Evening", 3600, 75),
            new Preset("Late night", "Night", 2700, 55)
        };
    }

    // What the windows need from the app, so they can also be rendered on their own.
    interface IController
    {
        Settings Settings { get; }
        Icon AppIcon { get; }
        bool FocusOn { get; }
        bool MagnifierOn { get; }
        bool Paused { get; }
        int CurrentKelvin { get; }
        int CurrentBrightness { get; }
        string Status { get; }
        event EventHandler StateChanged;
        void SetManual(int kelvin, int brightness);
        void SetSchedule(bool on);
        void ToggleFocus();
        void ToggleMagnifier();
        void TogglePause();
        void TakeBreak();
        void OpenSettings();
        void Refresh();
        void BreaksChanged();
        void FocusLevelChanged();
        void LensChanged();
        void ThemeChanged();
        void Save();
    }

    class BreakWindow : Form
    {
        static readonly string[] Tips =
        {
            "Look at something far away.",
            "Let your eyes wander out of the window.",
            "Blink slowly a few times.",
            "Roll your shoulders and sit back.",
            "Stand up and stretch if you can."
        };

        static readonly Color Back = Color.FromArgb(14, 17, 27);
        static readonly Color Ink = Color.FromArgb(236, 230, 216);
        static readonly Color Amber = Color.FromArgb(255, 178, 102);

        readonly bool strict;
        readonly string tip;
        readonly Font tipFont = new Font("Segoe UI Light", 26f);
        readonly Font timeFont = new Font("Segoe UI Light", 44f);
        int remaining, total = 1;
        bool allowClose;

        public event EventHandler SkipClicked;
        public event EventHandler SnoozeClicked;

        public BreakWindow(Rectangle bounds, bool strict, int snoozeMinutes, int tipIndex)
        {
            this.strict = strict;
            tip = Tips[tipIndex % Tips.Length];
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            Bounds = bounds;
            TopMost = true;
            BackColor = Back;
            KeyPreview = true;
            DoubleBuffered = true;

            if (!strict)
            {
                int y = bounds.Height / 2 + 190, centre = bounds.Width / 2;
                FlatButton snooze = MakeButton("Snooze " + snoozeMinutes + " min", centre - 190, y);
                FlatButton skip = MakeButton("Skip  (Esc)", centre + 10, y);
                snooze.Click += delegate { Raise(SnoozeClicked); };
                skip.Click += delegate { Raise(SkipClicked); };
                Controls.Add(snooze);
                Controls.Add(skip);
            }
        }

        FlatButton MakeButton(string text, int x, int y)
        {
            FlatButton b = new FlatButton();
            b.Text = text;
            b.Outline = true;
            b.TabStop = false;
            b.TextOverride = Ink;
            b.LineOverride = Color.FromArgb(90, 98, 122);
            b.SetBounds(x, y, 180, 44);
            return b;
        }

        void Raise(EventHandler handler) { if (handler != null) handler(this, EventArgs.Empty); }

        public void SetRemaining(int seconds, int totalSeconds)
        {
            remaining = seconds;
            total = Math.Max(1, totalSeconds);
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            int cx = Width / 2, cy = Height / 2 + 20;
            float r = 120;
            RectangleF ring = new RectangleF(cx - r, cy - r, r * 2, r * 2);

            using (Pen track = new Pen(Color.FromArgb(38, 43, 60), 8f))
            using (Pen arc = new Pen(Amber, 8f))
            {
                arc.StartCap = LineCap.Round;
                arc.EndCap = LineCap.Round;
                g.DrawEllipse(track, ring);
                float sweep = 360f * remaining / total;
                if (sweep > 0) g.DrawArc(arc, ring, -90, sweep);
            }

            string time = (remaining / 60) + ":" + (remaining % 60).ToString("00");
            TextFormatFlags centre = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter;
            TextRenderer.DrawText(g, time, timeFont, Rectangle.Round(ring), Amber, centre);
            TextRenderer.DrawText(g, tip, tipFont, new Rectangle(0, cy - (int)r - 110, Width, 70), Ink, centre);
        }

        public void Dismiss()
        {
            allowClose = true;
            Close();
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Escape && !strict) Raise(SkipClicked);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!allowClose && strict && e.CloseReason == CloseReason.UserClosing) e.Cancel = true;
            base.OnFormClosing(e);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                tipFont.Dispose();
                timeFont.Dispose();
            }
            base.Dispose(disposing);
        }
    }

    // Shared building blocks for the settings window and quick panel.
    static class Build
    {
        public static Label Text(Control parent, int x, int y, int w, string text, Font font, bool muted)
        {
            Label l = new Label();
            l.Text = text;
            l.Font = font;
            l.BackColor = Color.Transparent;
            l.ForeColor = muted ? Theme.Muted : Theme.Text;
            if (muted) l.Tag = "muted";
            l.SetBounds(x, y, w, (int)(font.Size * 2.2f));
            parent.Controls.Add(l);
            return l;
        }

        public static Slider Slider(Control parent, int x, int y, int w, string caption, int min, int max,
                                    int step, int value, bool warm, Func<int, string> format)
        {
            Text(parent, x, y, w - 80, caption, Theme.Body, false);
            Label shown = Text(parent, x + w - 80, y, 80, "", Theme.Body, true);
            shown.TextAlign = ContentAlignment.TopRight;

            Slider s = new Slider();
            s.Minimum = min;
            s.Maximum = max;
            s.Step = step;
            s.WarmTrack = warm;
            s.SetBounds(x - 4, y + 22, w + 8, 26);
            s.ValueChanged += delegate { shown.Text = format(s.Value); };
            s.Value = value;
            shown.Text = format(s.Value);
            parent.Controls.Add(s);
            return s;
        }

        public static Toggle Toggle(Control parent, int x, int y, int w, string text, bool value)
        {
            Toggle t = new Toggle();
            t.Text = text;
            t.Checked = value;
            t.SetBounds(x, y, w, 28);
            parent.Controls.Add(t);
            return t;
        }

        public static Stepper Stepper(Control parent, int x, int y, int w, string caption, int min, int max,
                                      int step, int value, Func<int, string> format)
        {
            Text(parent, x, y, w, caption, Theme.Small, true);
            Stepper s = new Stepper();
            s.Minimum = min;
            s.Maximum = max;
            s.Step = step;
            if (format != null) s.Format = format;
            s.Value = value;
            s.SetBounds(x, y + 22, w, 32);
            parent.Controls.Add(s);
            return s;
        }

        public static string Kelvin(int v) { return v + "K"; }
        public static string Percent(int v) { return v + "%"; }
        public static string Clock(int m) { return (m / 60).ToString("00") + ":" + (m % 60).ToString("00"); }
    }

    class SettingsWindow : Form
    {
        const int SidebarWidth = 168, PageWidth = 512, Gutter = 20, CardWidth = PageWidth - Gutter * 2;

        readonly IController c;
        readonly Settings s;
        readonly List<Panel> pages = new List<Panel>();
        readonly List<FlatButton> nav = new List<FlatButton>();
        readonly List<FlatButton> presetButtons = new List<FlatButton>();
        readonly Panel sidebar = new Panel();
        Slider kelvin, brightness, lensZoom;
        Toggle schedule, focus, magnifier;
        bool syncing;

        public int PageCount { get { return pages.Count; } }

        public SettingsWindow(IController controller)
        {
            c = controller;
            s = c.Settings;

            SuspendLayout();
            AutoScaleDimensions = new SizeF(96f, 96f);
            AutoScaleMode = AutoScaleMode.Dpi;
            Text = "Eyelull";
            Icon = c.AppIcon;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(SidebarWidth + PageWidth, 520);
            Font = Theme.Body;
            BackColor = Theme.Window;

            sidebar.Tag = "sidebar";
            sidebar.BackColor = Theme.Sidebar;
            sidebar.SetBounds(0, 0, SidebarWidth, 520);
            Controls.Add(sidebar);

            PictureBox logo = new PictureBox();
            logo.Image = Art.Draw(64);
            logo.SizeMode = PictureBoxSizeMode.Zoom;
            logo.BackColor = Color.Transparent;
            logo.SetBounds(16, 18, 30, 30);
            sidebar.Controls.Add(logo);
            Build.Text(sidebar, 52, 22, 110, "Eyelull", Theme.Strong, false);

            AddPage("Display", BuildDisplay);
            AddPage("Schedule", BuildSchedule);
            AddPage("Breaks", BuildBreaks);
            AddPage("Focus", BuildFocus);
            AddPage("General", BuildGeneral);
            ShowPage(0);
            ResumeLayout(false);

            c.StateChanged += OnStateChanged;
            Sync();
        }

        void AddPage(string title, Action<Panel> build)
        {
            int index = pages.Count;
            FlatButton b = new FlatButton();
            b.Text = title;
            b.LeftAligned = true;
            b.SetBounds(10, 66 + index * 40, SidebarWidth - 20, 36);
            b.Click += delegate { ShowPage(index); };
            sidebar.Controls.Add(b);
            nav.Add(b);

            Panel page = new Panel();
            page.BackColor = Theme.Window;
            page.SetBounds(SidebarWidth, 0, PageWidth, 520);
            page.Visible = false;
            Build.Text(page, Gutter, 16, CardWidth, title, Theme.Heading, false);
            build(page);
            Controls.Add(page);
            pages.Add(page);
        }

        public void ShowPage(int index)
        {
            for (int i = 0; i < pages.Count; i++)
            {
                pages[i].Visible = i == index;
                nav[i].IsSelected = i == index;
            }
        }

        static Card AddCard(Panel page, int y, int height)
        {
            Card card = new Card();
            card.SetBounds(Gutter, y, CardWidth, height);
            page.Controls.Add(card);
            return card;
        }

        void BuildDisplay(Panel page)
        {
            Card card = AddCard(page, 62, 164);
            kelvin = Build.Slider(card, 18, 16, CardWidth - 36, "Colour temperature", 1900, 6500, 100,
                s.Kelvin, true, Build.Kelvin);
            brightness = Build.Slider(card, 18, 78, CardWidth - 36, "Brightness", 10, 100, 1,
                s.Brightness, false, Build.Percent);
            Build.Text(card, 18, 134, CardWidth - 36, "Moving these turns the schedule off.", Theme.Small, true);
            kelvin.ValueChanged += delegate { if (!syncing) c.SetManual(kelvin.Value, brightness.Value); };
            brightness.ValueChanged += delegate { if (!syncing) c.SetManual(kelvin.Value, brightness.Value); };

            Card presets = AddCard(page, 240, 104);
            Build.Text(presets, 18, 14, 200, "Presets", Theme.Strong, false);
            int gap = 8, width = (CardWidth - 36 - gap * (Preset.All.Length - 1)) / Preset.All.Length;
            for (int i = 0; i < Preset.All.Length; i++)
            {
                Preset p = Preset.All[i];
                FlatButton b = new FlatButton();
                b.Text = p.Short;
                b.Outline = true;
                b.SetBounds(18 + i * (width + gap), 48, width, 36);
                b.Click += delegate { c.SetManual(p.Kelvin, p.Brightness); };
                presets.Controls.Add(b);
                presetButtons.Add(b);
            }
        }

        void BuildSchedule(Panel page)
        {
            Card times = AddCard(page, 62, 134);
            schedule = Build.Toggle(times, 18, 12, CardWidth - 36, "Follow a day and night schedule", s.ScheduleOn);
            schedule.CheckedChanged += delegate { if (!syncing) c.SetSchedule(schedule.Checked); };

            int w = (CardWidth - 36 - 24) / 3;
            Stepper day = Build.Stepper(times, 18, 52, w, "Day starts", 0, 1439, 5, s.DayStart, Build.Clock);
            Stepper night = Build.Stepper(times, 18 + w + 12, 52, w, "Night starts", 0, 1439, 5, s.NightStart, Build.Clock);
            Stepper fade = Build.Stepper(times, 18 + (w + 12) * 2, 52, w, "Fade (minutes)", 1, 180, 5, s.TransitionMinutes, null);
            day.Wrap = true;
            night.Wrap = true;
            day.ValueChanged += delegate { s.DayStart = day.Value; c.Refresh(); };
            night.ValueChanged += delegate { s.NightStart = night.Value; c.Refresh(); };
            fade.ValueChanged += delegate { s.TransitionMinutes = fade.Value; c.Refresh(); };

            Card looks = AddCard(page, 210, 170);
            int col = (CardWidth - 36 - 24) / 2, right = 18 + col + 24;
            Build.Text(looks, 18, 12, col, "Day", Theme.Strong, false);
            Build.Text(looks, right, 12, col, "Night", Theme.Strong, false);
            Slider dayK = Build.Slider(looks, 18, 42, col, "Temperature", 1900, 6500, 100, s.DayKelvin, true, Build.Kelvin);
            Slider dayB = Build.Slider(looks, 18, 102, col, "Brightness", 10, 100, 1, s.DayBrightness, false, Build.Percent);
            Slider nightK = Build.Slider(looks, right, 42, col, "Temperature", 1900, 6500, 100, s.NightKelvin, true, Build.Kelvin);
            Slider nightB = Build.Slider(looks, right, 102, col, "Brightness", 10, 100, 1, s.NightBrightness, false, Build.Percent);
            dayK.ValueChanged += delegate { s.DayKelvin = dayK.Value; c.Refresh(); };
            dayB.ValueChanged += delegate { s.DayBrightness = dayB.Value; c.Refresh(); };
            nightK.ValueChanged += delegate { s.NightKelvin = nightK.Value; c.Refresh(); };
            nightB.ValueChanged += delegate { s.NightBrightness = nightB.Value; c.Refresh(); };
        }

        void BuildBreaks(Panel page)
        {
            Card timing = AddCard(page, 62, 134);
            Toggle on = Build.Toggle(timing, 18, 12, CardWidth - 36, "Remind me to take breaks", s.BreaksOn);
            on.CheckedChanged += delegate { s.BreaksOn = on.Checked; c.BreaksChanged(); };

            int w = (CardWidth - 36 - 24) / 3;
            Stepper work = Build.Stepper(timing, 18, 52, w, "Work (minutes)", 1, 180, 1, s.WorkMinutes, null);
            Stepper rest = Build.Stepper(timing, 18 + w + 12, 52, w, "Break (seconds)", 5, 900, 5, s.BreakSeconds, null);
            Stepper snooze = Build.Stepper(timing, 18 + (w + 12) * 2, 52, w, "Snooze (minutes)", 1, 60, 1, s.SnoozeMinutes, null);
            work.ValueChanged += delegate { s.WorkMinutes = work.Value; c.BreaksChanged(); };
            rest.ValueChanged += delegate { s.BreakSeconds = rest.Value; };
            snooze.ValueChanged += delegate { s.SnoozeMinutes = snooze.Value; };

            Card options = AddCard(page, 210, 150);
            Toggle strict = Build.Toggle(options, 18, 12, CardWidth - 36, "Strict: hide Skip and Snooze", s.StrictBreaks);
            Toggle defer = Build.Toggle(options, 18, 46, CardWidth - 36, "Wait while a fullscreen app is in front", s.DeferInFullscreen);
            Toggle sound = Build.Toggle(options, 18, 80, CardWidth - 36, "Play a sound when a break ends", s.BreakSound);
            strict.CheckedChanged += delegate { s.StrictBreaks = strict.Checked; };
            defer.CheckedChanged += delegate { s.DeferInFullscreen = defer.Checked; };
            sound.CheckedChanged += delegate { s.BreakSound = sound.Checked; };
            Build.Text(options, 18, 118, CardWidth - 36, "Ctrl+Alt+P ends a strict break early.", Theme.Small, true);
        }

        void BuildFocus(Panel page)
        {
            Card dim = AddCard(page, 62, 136);
            focus = Build.Toggle(dim, 18, 12, CardWidth - 36, "Focus mode: dim everything but the active window", c.FocusOn);
            focus.CheckedChanged += delegate { if (!syncing) c.ToggleFocus(); };
            Slider level = Build.Slider(dim, 18, 50, CardWidth - 36, "Dim level", 30, 90, 1, s.FocusDim, false, Build.Percent);
            level.ValueChanged += delegate { s.FocusDim = level.Value; c.FocusLevelChanged(); };
            Build.Text(dim, 18, 106, CardWidth - 36, "Shortcut: Ctrl+Alt+F", Theme.Small, true);

            Card lens = AddCard(page, 212, 196);
            magnifier = Build.Toggle(lens, 18, 12, CardWidth - 36, "Magnifier: a lens that follows your cursor", c.MagnifierOn);
            magnifier.CheckedChanged += delegate { if (!syncing) c.ToggleMagnifier(); };
            Slider zoom = Build.Slider(lens, 18, 50, CardWidth - 36, "Zoom", 150, 500, 10, s.LensZoom, false,
                delegate(int v) { return (v / 100.0).ToString("0.0") + "x"; });
            Slider size = Build.Slider(lens, 18, 108, CardWidth - 36, "Lens width", 300, 800, 20, s.LensWidth, false,
                delegate(int v) { return v + " px"; });
            lensZoom = zoom;
            zoom.ValueChanged += delegate { if (!syncing) { s.LensZoom = zoom.Value; c.LensChanged(); } };
            size.ValueChanged += delegate { s.LensWidth = size.Value; c.LensChanged(); };
            Build.Text(lens, 18, 166, CardWidth - 36, "Ctrl+Alt+Z turns it on.  Zoom: Ctrl+Alt+Up / Down, or hold Ctrl+Alt and scroll.", Theme.Small, true);
        }

        void BuildGeneral(Panel page)
        {
            Card options = AddCard(page, 62, 90);
            Toggle dark = Build.Toggle(options, 18, 12, CardWidth - 36, "Dark theme", s.DarkTheme);
            Toggle startup = Build.Toggle(options, 18, 48, CardWidth - 36, "Start with Windows", Autostart.Enabled);
            dark.CheckedChanged += delegate
            {
                s.DarkTheme = dark.Checked;
                c.ThemeChanged();
            };
            startup.CheckedChanged += delegate { Autostart.Enabled = startup.Checked; };

            Card keys = AddCard(page, 166, 250);
            Build.Text(keys, 18, 12, 200, "Shortcuts", Theme.Strong, false);
            string[,] rows =
            {
                { "Ctrl+Alt+PageUp / PageDown", "Brighter / dimmer" },
                { "Ctrl+Alt+Home / End", "Cooler / warmer" },
                { "Ctrl+Alt+Q", "Quick panel" },
                { "Ctrl+Alt+F", "Focus mode" },
                { "Ctrl+Alt+Z", "Magnifier" },
                { "Ctrl+Alt+Up / Down, or scroll", "Zoom the magnifier" },
                { "Ctrl+Alt+B", "Take a break now" },
                { "Ctrl+Alt+P", "Pause everything" }
            };
            for (int i = 0; i < rows.GetLength(0); i++)
            {
                Build.Text(keys, 18, 42 + i * 25, 240, rows[i, 0], Theme.Body, false);
                Build.Text(keys, 262, 42 + i * 25, 190, rows[i, 1], Theme.Body, true);
            }
        }

        void OnStateChanged(object sender, EventArgs e)
        {
            if (!IsDisposed) Sync();
        }

        void Sync()
        {
            syncing = true;
            kelvin.Value = s.Kelvin;
            brightness.Value = s.Brightness;
            lensZoom.Value = s.LensZoom;
            schedule.Checked = s.ScheduleOn;
            focus.Checked = c.FocusOn;
            magnifier.Checked = c.MagnifierOn;
            for (int i = 0; i < presetButtons.Count; i++)
            {
                presetButtons[i].IsSelected = !s.ScheduleOn &&
                    s.Kelvin == Preset.All[i].Kelvin && s.Brightness == Preset.All[i].Brightness;
            }
            syncing = false;
        }

        public void ApplyTheme()
        {
            BackColor = Theme.Window;
            Theme.Restyle(this);
            Theme.StyleWindow(Handle, false);
            // The title bar only repaints its colour when the frame changes.
            Hide();
            Show();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Theme.StyleWindow(Handle, false);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            c.StateChanged -= OnStateChanged;
            c.Save();
            base.OnFormClosed(e);
        }
    }

    // The small popup from a left click on the tray icon.
    class QuickPanel : Form
    {
        const int PanelWidth = 340, Pad = 16, Inner = PanelWidth - Pad * 2;

        readonly IController c;
        readonly Timer ticker = new Timer();
        readonly Label status;
        readonly Slider kelvin, brightness;
        readonly Toggle schedule, focus, magnifier;
        readonly List<FlatButton> presets = new List<FlatButton>();
        bool syncing;

        public QuickPanel(IController controller)
        {
            c = controller;

            SuspendLayout();
            AutoScaleDimensions = new SizeF(96f, 96f);
            AutoScaleMode = AutoScaleMode.Dpi;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            TopMost = true;
            BackColor = Theme.Card;
            Font = Theme.Body;
            KeyPreview = true;
            ClientSize = new Size(PanelWidth, 408);

            PictureBox logo = new PictureBox();
            logo.Image = Art.Draw(64);
            logo.SizeMode = PictureBoxSizeMode.Zoom;
            logo.BackColor = Color.Transparent;
            logo.SetBounds(Pad, 15, 28, 28);
            Controls.Add(logo);
            Build.Text(this, Pad + 36, 12, 200, "Eyelull", Theme.Strong, false);
            status = Build.Text(this, Pad + 36, 31, Inner - 36, c.Status, Theme.Small, true);

            kelvin = Build.Slider(this, Pad, 60, Inner, "Colour temperature", 1900, 6500, 100,
                c.CurrentKelvin, true, Build.Kelvin);
            brightness = Build.Slider(this, Pad, 116, Inner, "Brightness", 10, 100, 1,
                c.CurrentBrightness, false, Build.Percent);
            kelvin.ValueChanged += delegate { if (!syncing) c.SetManual(kelvin.Value, brightness.Value); };
            brightness.ValueChanged += delegate { if (!syncing) c.SetManual(kelvin.Value, brightness.Value); };

            int gap = 6, width = (Inner - gap * (Preset.All.Length - 1)) / Preset.All.Length;
            for (int i = 0; i < Preset.All.Length; i++)
            {
                Preset p = Preset.All[i];
                FlatButton b = new FlatButton();
                b.Text = p.Short;
                b.Font = Theme.Small;
                b.Outline = true;
                b.SetBounds(Pad + i * (width + gap), 176, width, 30);
                b.Click += delegate { c.SetManual(p.Kelvin, p.Brightness); };
                Controls.Add(b);
                presets.Add(b);
            }

            schedule = Build.Toggle(this, Pad, 218, Inner, "Follow schedule", c.Settings.ScheduleOn);
            focus = Build.Toggle(this, Pad, 250, Inner, "Focus mode", c.FocusOn);
            magnifier = Build.Toggle(this, Pad, 282, Inner, "Magnifier", c.MagnifierOn);
            schedule.CheckedChanged += delegate { if (!syncing) c.SetSchedule(schedule.Checked); };
            focus.CheckedChanged += delegate { if (!syncing) { c.ToggleFocus(); BringToFront(); } };
            magnifier.CheckedChanged += delegate { if (!syncing) c.ToggleMagnifier(); };

            int half = (Inner - 8) / 2;
            FlatButton rest = new FlatButton();
            rest.Text = "Take a break";
            rest.Primary = true;
            rest.SetBounds(Pad, 324, half, 34);
            rest.Click += delegate { Close(); c.TakeBreak(); };
            Controls.Add(rest);

            FlatButton pause = new FlatButton();
            pause.Text = c.Paused ? "Resume" : "Pause";
            pause.Outline = true;
            pause.SetBounds(Pad + half + 8, 324, half, 34);
            pause.Click += delegate { c.TogglePause(); pause.Text = c.Paused ? "Resume" : "Pause"; pause.Invalidate(); };
            Controls.Add(pause);

            FlatButton more = new FlatButton();
            more.Text = "All settings";
            more.SetBounds(Pad, 364, Inner, 30);
            more.Click += delegate { Close(); c.OpenSettings(); };
            Controls.Add(more);
            ResumeLayout(false);

            ticker.Interval = 1000;
            ticker.Tick += delegate { status.Text = c.Status; };
            c.StateChanged += OnStateChanged;
            Sync();
        }

        void OnStateChanged(object sender, EventArgs e) { Sync(); }

        void Sync()
        {
            syncing = true;
            kelvin.Value = c.CurrentKelvin;
            brightness.Value = c.CurrentBrightness;
            schedule.Checked = c.Settings.ScheduleOn;
            focus.Checked = c.FocusOn;
            magnifier.Checked = c.MagnifierOn;
            status.Text = c.Status;
            for (int i = 0; i < presets.Count; i++)
            {
                presets[i].IsSelected = !c.Settings.ScheduleOn &&
                    c.Settings.Kelvin == Preset.All[i].Kelvin && c.Settings.Brightness == Preset.All[i].Brightness;
            }
            syncing = false;
        }

        public void PlaceNearTray()
        {
            Rectangle area = Screen.FromPoint(Cursor.Position).WorkingArea;
            Location = new Point(area.Right - Width - 12, area.Bottom - Height - 12);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Theme.StyleWindow(Handle, true);
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            ticker.Start();
        }

        protected override void OnDeactivate(EventArgs e)
        {
            base.OnDeactivate(e);
            Close();
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Escape) Close();
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            ticker.Stop();
            c.StateChanged -= OnStateChanged;
            c.Save();
            base.OnFormClosed(e);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) ticker.Dispose();
            base.Dispose(disposing);
        }
    }
}
