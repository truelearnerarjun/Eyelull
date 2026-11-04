using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Media;
using System.Threading;
using System.Reflection;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("Eyelull")]
[assembly: AssemblyProduct("Eyelull")]
[assembly: AssemblyDescription("Screen warmth, dimming, breaks, focus and magnifier")]
[assembly: AssemblyVersion("1.1.0.0")]
[assembly: AssemblyFileVersion("1.1.0.0")]

namespace Eyelull
{
    class HotkeyWindow : NativeWindow, IDisposable
    {
        const int WmHotkey = 0x312;
        const uint Alt = 1, Ctrl = 2, NoRepeat = 0x4000;
        readonly List<Action> actions = new List<Action>();
        public readonly List<string> Failed = new List<string>();

        public HotkeyWindow() { CreateHandle(new CreateParams()); }

        public const uint Shift = 4;

        public void Add(Keys key, string label, Action action) { Add(key, label, action, 0); }

        public void Add(Keys key, string label, Action action, uint extraModifiers)
        {
            actions.Add(action);
            uint modifiers = Ctrl | Alt | NoRepeat | extraModifiers;
            if (!Native.RegisterHotKey(Handle, actions.Count, modifiers, (uint)key)) Failed.Add(label);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WmHotkey)
            {
                int id = m.WParam.ToInt32();
                if (id >= 1 && id <= actions.Count) actions[id - 1]();
            }
            base.WndProc(ref m);
        }

        public void Dispose()
        {
            for (int i = 1; i <= actions.Count; i++) Native.UnregisterHotKey(Handle, i);
            DestroyHandle();
        }
    }

    class App : ApplicationContext, IController
    {
        const int WarnSeconds = 30;
        const int NaturalBreakSeconds = 300; // this much idle time counts as a real break
        const int ActiveIdleLimit = 120;     // after this much idle, stop counting work time
        const int ReapplySeconds = 30;
        const int ZoomStep = 50;             // percent, so one press is 0.5x

        readonly Settings settings;
        readonly Icon appIcon = Art.MakeIcon(Math.Max(16, SystemInformation.SmallIconSize.Width));
        public Settings Settings { get { return settings; } }
        public Icon AppIcon { get { return appIcon; } }
        public event EventHandler StateChanged;

        readonly NotifyIcon tray = new NotifyIcon();
        readonly System.Windows.Forms.Timer clock = new System.Windows.Forms.Timer();
        readonly OverlaySet overlays = new OverlaySet();
        readonly HotkeyWindow hotkeys = new HotkeyWindow();
        readonly ToolStripMenuItem statusItem = new ToolStripMenuItem();
        readonly ToolStripMenuItem scheduleItem = new ToolStripMenuItem("Follow schedule");
        readonly ToolStripMenuItem pauseItem = new ToolStripMenuItem("Pause everything");
        readonly ToolStripMenuItem focusItem = new ToolStripMenuItem("Focus mode");
        readonly ToolStripMenuItem magnifierItem = new ToolStripMenuItem("Magnifier");
        readonly ContextMenuStrip menu = new ContextMenuStrip();
        readonly FocusDimmer focusDimmer = new FocusDimmer();
        Lens lens;
        QuickPanel panel;
        DateTime panelClosedAt = DateTime.MinValue;
        bool magnificationReady;
        readonly List<BreakWindow> breakWindows = new List<BreakWindow>();
        readonly EventWaitHandle quitSignal = Program.QuitSignal();
        readonly EventWaitHandle showSignal = Program.ShowSignal();
        SettingsWindow settingsWindow;

        bool paused, locked, warned;
        int workSeconds, nextBreakAt, breakRemaining, sinceReapply, tipIndex;
        int lastKelvin = -1, lastBrightness = -1;
        DateTime lockedAt;

        public App(bool startInTray)
        {
            settings = Settings.Load(Settings.DefaultPath);
            Theme.Use(settings.DarkTheme);
            Gamma.SaveOriginals();
            ScheduleNextBreak();

            BuildTray();
            hotkeys.Add(Keys.PageUp, "Ctrl+Alt+PageUp", delegate { Nudge(0, 5); });
            hotkeys.Add(Keys.PageDown, "Ctrl+Alt+PageDown", delegate { Nudge(0, -5); });
            hotkeys.Add(Keys.Home, "Ctrl+Alt+Home", delegate { Nudge(200, 0); });
            hotkeys.Add(Keys.End, "Ctrl+Alt+End", delegate { Nudge(-200, 0); });
            hotkeys.Add(Keys.P, "Ctrl+Alt+P", TogglePause);
            hotkeys.Add(Keys.B, "Ctrl+Alt+B", StartBreak);
            hotkeys.Add(Keys.Q, "Ctrl+Alt+Q", ToggleQuickPanel);
            hotkeys.Add(Keys.F, "Ctrl+Alt+F", ToggleFocus);
            hotkeys.Add(Keys.Z, "Ctrl+Alt+Z", ToggleMagnifier);
            Action zoomIn = delegate { NudgeZoom(ZoomStep); };
            Action zoomOut = delegate { NudgeZoom(-ZoomStep); };
            hotkeys.Add(Keys.Up, "Ctrl+Alt+Up", zoomIn);
            hotkeys.Add(Keys.Down, "Ctrl+Alt+Down", zoomOut);
            hotkeys.Add(Keys.Oemplus, "Ctrl+Alt+=", zoomIn);
            hotkeys.Add(Keys.Oemplus, "Ctrl+Alt+Plus", zoomIn, HotkeyWindow.Shift);
            hotkeys.Add(Keys.OemMinus, "Ctrl+Alt+Minus", zoomOut);
            hotkeys.Add(Keys.OemMinus, "Ctrl+Alt+Shift+Minus", zoomOut, HotkeyWindow.Shift);
            hotkeys.Add(Keys.Add, "Ctrl+Alt+Numpad Plus", zoomIn);
            hotkeys.Add(Keys.Subtract, "Ctrl+Alt+Numpad Minus", zoomOut);

            SystemEvents.DisplaySettingsChanged += OnDisplayChanged;
            SystemEvents.PowerModeChanged += OnPowerChanged;
            SystemEvents.SessionSwitch += OnSessionSwitch;
            SystemEvents.SessionEnding += OnSessionEnding;

            clock.Interval = 1000;
            clock.Tick += delegate { Tick(); };
            clock.Start();
            RefreshDisplay();

            if (hotkeys.Failed.Count > 0)
            {
                Notify("Some shortcuts are taken by another app: " + string.Join(", ", hotkeys.Failed));
            }
            WarnAboutOtherFilters();
            if (!startInTray) ShowSettings();
        }

        void WarnAboutOtherFilters()
        {
            foreach (string name in new[] { "CareUEyes", "flux" })
            {
                if (Process.GetProcessesByName(name).Length > 0)
                {
                    Notify(name + " is also running. Two screen filters will fight over the display colours, so quit one of them.");
                    return;
                }
            }
        }

        void BuildTray()
        {
            menu.Renderer = new MenuRenderer();
            statusItem.Enabled = false;
            menu.Items.Add(statusItem);
            menu.Items.Add(new ToolStripSeparator());

            ToolStripMenuItem presets = new ToolStripMenuItem("Presets");
            foreach (Preset p in Preset.All) AddPreset(presets, p);
            menu.Items.Add(presets);

            scheduleItem.Click += delegate
            {
                Settings.ScheduleOn = !Settings.ScheduleOn;
                SaveSettings();
                RefreshDisplay();
            };
            menu.Items.Add(scheduleItem);
            focusItem.Click += delegate { ToggleFocus(); };
            menu.Items.Add(focusItem);
            magnifierItem.Click += delegate { ToggleMagnifier(); };
            menu.Items.Add(magnifierItem);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Take a break now", null, delegate { StartBreak(); });
            pauseItem.Click += delegate { TogglePause(); };
            menu.Items.Add(pauseItem);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Settings...", null, delegate { ShowSettings(); });
            menu.Items.Add("Exit", null, delegate { ExitThread(); });
            menu.Opening += delegate { UpdateMenu(); };

            tray.Icon = AppIcon;
            tray.Text = "Eyelull";
            tray.ContextMenuStrip = menu;
            tray.MouseClick += delegate(object sender, MouseEventArgs e)
            {
                if (e.Button == MouseButtons.Left) ToggleQuickPanel();
            };
            tray.Visible = true;
        }

        void AddPreset(ToolStripMenuItem parent, Preset p)
        {
            parent.DropDownItems.Add(p.Name + " (" + p.Kelvin + "K, " + p.Brightness + "%)", null,
                delegate { SetManual(p.Kelvin, p.Brightness); SaveSettings(); });
        }

        public void ToggleQuickPanel()
        {
            if (panel != null) { panel.Close(); return; }
            // Clicking the icon closes an open panel by deactivating it, so do not reopen it.
            if ((DateTime.Now - panelClosedAt).TotalMilliseconds < 300) return;
            panel = new QuickPanel(this);
            panel.FormClosed += delegate
            {
                panel = null;
                panelClosedAt = DateTime.Now;
            };
            panel.PlaceNearTray();
            panel.Show();
            panel.Activate();
        }

        void Changed()
        {
            if (StateChanged != null) StateChanged(this, EventArgs.Empty);
        }

        public bool FocusOn { get { return focusDimmer.Active; } }
        public bool MagnifierOn { get { return lens != null; } }
        public bool Paused { get { return paused; } }

        public int CurrentKelvin
        {
            get { int k, b; TargetNow(out k, out b); return k; }
        }

        public int CurrentBrightness
        {
            get { int k, b; TargetNow(out k, out b); return b; }
        }

        public string Status
        {
            get
            {
                if (paused) return "Paused";
                string look = CurrentKelvin + "K, " + CurrentBrightness + "%";
                if (!Settings.BreaksOn) return look;
                int left = Math.Max(0, nextBreakAt - workSeconds);
                return look + "  |  next break " + (left / 60) + ":" + (left % 60).ToString("00");
            }
        }

        public void SetManual(int kelvin, int brightness)
        {
            Settings.ScheduleOn = false;
            Settings.Kelvin = kelvin;
            Settings.Brightness = brightness;
            RefreshDisplay();
            Changed();
        }

        public void SetSchedule(bool on)
        {
            Settings.ScheduleOn = on;
            RefreshDisplay();
            Changed();
        }

        public void Refresh() { RefreshDisplay(); }
        public void BreaksChanged() { ScheduleNextBreak(); }
        public void Save() { SaveSettings(); }
        public void TakeBreak() { StartBreak(); }
        public void OpenSettings() { ShowSettings(); }

        public void ToggleFocus()
        {
            if (focusDimmer.Active) focusDimmer.Stop();
            else focusDimmer.Start(Settings.FocusDim / 100.0);
            Changed();
        }

        public void FocusLevelChanged()
        {
            focusDimmer.SetOpacity(Settings.FocusDim / 100.0);
        }

        public void ToggleMagnifier()
        {
            if (lens != null) CloseLens();
            else OpenLens();
            Changed();
        }

        void OpenLens()
        {
            if (!magnificationReady) magnificationReady = Win.MagInitialize();
            if (magnificationReady)
            {
                lens = new Lens(Settings.LensWidth, Settings.LensZoom / 100f);
                lens.Wheeled += delegate(int delta) { NudgeZoom(delta > 0 ? ZoomStep : -ZoomStep); };
                lens.CreateControl();
                IntPtr created = lens.Handle;
                if (lens.Ready)
                {
                    lens.Begin();
                    return;
                }
                lens.Dispose();
                lens = null;
            }
            Notify("The Windows magnifier could not start on this PC.");
        }

        void CloseLens()
        {
            if (lens == null) return;
            lens.Close();
            lens = null;
        }

        public void LensChanged()
        {
            if (lens == null) return;
            if (lens.Width == Settings.LensWidth)
            {
                lens.SetZoom(Settings.LensZoom / 100f);
                return;
            }
            CloseLens();
            OpenLens();
        }

        void NudgeZoom(int delta)
        {
            if (lens == null) return;
            Settings.LensZoom = Math.Max(150, Math.Min(500, Settings.LensZoom + delta));
            LensChanged();
            SaveSettings();
            Changed();
        }

        public void ThemeChanged()
        {
            Theme.Use(Settings.DarkTheme);
            if (settingsWindow != null) settingsWindow.ApplyTheme();
            menu.Renderer = new MenuRenderer();
            SaveSettings();
        }

        void UpdateMenu()
        {
            scheduleItem.Checked = Settings.ScheduleOn;
            pauseItem.Checked = paused;
            focusItem.Checked = FocusOn;
            magnifierItem.Checked = MagnifierOn;
            if (paused) statusItem.Text = "Paused";
            else if (!Settings.BreaksOn) statusItem.Text = "Breaks are off";
            else
            {
                int left = Math.Max(0, nextBreakAt - workSeconds);
                statusItem.Text = "Next break in " + (left / 60) + ":" + (left % 60).ToString("00");
            }
        }

        void Notify(string text)
        {
            tray.ShowBalloonTip(6000, "Eyelull", text, ToolTipIcon.Info);
        }

        void ShowSettings()
        {
            if (settingsWindow != null)
            {
                settingsWindow.WindowState = FormWindowState.Normal;
                settingsWindow.Activate();
                return;
            }
            settingsWindow = new SettingsWindow(this);
            settingsWindow.FormClosed += delegate { settingsWindow = null; };
            settingsWindow.Show();
        }

        public void SaveSettings() { Settings.Save(Settings.DefaultPath); }

        void ScheduleNextBreak()
        {
            workSeconds = 0;
            warned = false;
            nextBreakAt = Settings.WorkMinutes * 60;
        }

        void TargetNow(out int kelvin, out int brightness)
        {
            if (!Settings.ScheduleOn)
            {
                kelvin = Settings.Kelvin;
                brightness = Settings.Brightness;
                return;
            }
            DateTime now = DateTime.Now;
            double f = Schedule.NightFraction(now.Hour * 60 + now.Minute,
                Settings.DayStart, Settings.NightStart, Settings.TransitionMinutes);
            kelvin = (int)(Settings.DayKelvin + (Settings.NightKelvin - Settings.DayKelvin) * f);
            brightness = (int)(Settings.DayBrightness + (Settings.NightBrightness - Settings.DayBrightness) * f);
        }

        public void RefreshDisplay()
        {
            lastKelvin = -1;
            UpdateDisplay();
        }

        void UpdateDisplay()
        {
            if (paused) return;
            int kelvin, brightness;
            TargetNow(out kelvin, out brightness);
            if (kelvin == lastKelvin && brightness == lastBrightness) return;
            lastKelvin = kelvin;
            lastBrightness = brightness;
            sinceReapply = 0;

            // Ramps do the first half of the dimming. The overlay does the rest, because
            // very dark ramps crush shadow detail and some drivers refuse them.
            double rampScale = Math.Max(brightness, 50) / 100.0;
            if (Gamma.Apply(kelvin, rampScale))
            {
                overlays.Show(Color.Black, brightness < 50 ? 1.0 - brightness / 50.0 : 0);
                return;
            }
            double tint = (ColorMath.NeutralKelvin - kelvin) / (double)ColorMath.NeutralKelvin * 0.4;
            double dim = 1.0 - brightness / 100.0;
            overlays.Show(tint > dim ? Color.FromArgb(120, 60, 0) : Color.Black, Math.Max(tint, dim));
        }

        void Nudge(int kelvinDelta, int brightnessDelta)
        {
            int kelvin, brightness;
            TargetNow(out kelvin, out brightness);
            Settings.ScheduleOn = false;
            Settings.Kelvin = Math.Max(1900, Math.Min(6500, kelvin + kelvinDelta));
            Settings.Brightness = Math.Max(10, Math.Min(100, brightness + brightnessDelta));
            SaveSettings();
            RefreshDisplay();
            Changed();
        }

        public void TogglePause()
        {
            if (breakWindows.Count > 0) { EndBreak(); return; }
            paused = !paused;
            if (paused)
            {
                Gamma.RestoreOriginals();
                overlays.Clear();
            }
            else
            {
                ScheduleNextBreak();
                RefreshDisplay();
            }
            Changed();
        }

        void Tick()
        {
            if (quitSignal.WaitOne(0))
            {
                ExitThread();
                return;
            }
            if (showSignal.WaitOne(0)) ShowSettings();
            if (breakWindows.Count > 0)
            {
                TickBreak();
                return;
            }
            if (paused) return;

            if (++sinceReapply >= ReapplySeconds)
            {
                // Drivers and UAC prompts can silently reset the ramp.
                lastKelvin = -1;
            }
            UpdateDisplay();
            if (locked || !Settings.BreaksOn) return;

            int idle = Native.IdleSeconds();
            if (idle >= NaturalBreakSeconds) { ScheduleNextBreak(); return; }
            if (idle < ActiveIdleLimit) workSeconds++;

            int left = nextBreakAt - workSeconds;
            if (left <= 0)
            {
                if (Settings.DeferInFullscreen && Native.ForegroundIsFullscreen())
                {
                    nextBreakAt = workSeconds + 60;
                    return;
                }
                StartBreak();
            }
            else if (left <= WarnSeconds && !warned)
            {
                warned = true;
                Notify("Break in " + left + " seconds.");
            }
        }

        void StartBreak()
        {
            if (breakWindows.Count > 0) return;
            breakRemaining = Settings.BreakSeconds;
            tipIndex++;
            foreach (Screen screen in Screen.AllScreens)
            {
                BreakWindow w = new BreakWindow(screen.Bounds, Settings.StrictBreaks, Settings.SnoozeMinutes, tipIndex);
                w.SkipClicked += delegate { EndBreak(); };
                w.SnoozeClicked += delegate { Snooze(); };
                w.SetRemaining(breakRemaining, Settings.BreakSeconds);
                w.Show();
                breakWindows.Add(w);
            }
            breakWindows[0].Activate();
        }

        void TickBreak()
        {
            breakRemaining--;
            if (breakRemaining <= 0)
            {
                EndBreak();
                if (Settings.BreakSound) SystemSounds.Asterisk.Play();
                return;
            }
            foreach (BreakWindow w in breakWindows) w.SetRemaining(breakRemaining, Settings.BreakSeconds);
        }

        void CloseBreakWindows()
        {
            foreach (BreakWindow w in breakWindows.ToArray()) w.Dismiss();
            breakWindows.Clear();
        }

        void EndBreak()
        {
            CloseBreakWindows();
            ScheduleNextBreak();
        }

        void Snooze()
        {
            CloseBreakWindows();
            warned = false;
            nextBreakAt = workSeconds + Settings.SnoozeMinutes * 60;
        }

        void OnDisplayChanged(object sender, EventArgs e)
        {
            overlays.Clear();
            if (focusDimmer.Active) focusDimmer.Start(Settings.FocusDim / 100.0);
            RefreshDisplay();
        }

        void OnPowerChanged(object sender, PowerModeChangedEventArgs e)
        {
            if (e.Mode == PowerModes.Resume) RefreshDisplay();
        }

        void OnSessionSwitch(object sender, SessionSwitchEventArgs e)
        {
            if (e.Reason == SessionSwitchReason.SessionLock)
            {
                locked = true;
                lockedAt = DateTime.Now;
            }
            else if (e.Reason == SessionSwitchReason.SessionUnlock)
            {
                locked = false;
                if ((DateTime.Now - lockedAt).TotalSeconds >= NaturalBreakSeconds) ScheduleNextBreak();
                RefreshDisplay();
            }
        }

        void OnSessionEnding(object sender, SessionEndingEventArgs e)
        {
            Gamma.RestoreOriginals();
        }

        protected override void ExitThreadCore()
        {
            clock.Stop();
            SaveSettings();
            SystemEvents.DisplaySettingsChanged -= OnDisplayChanged;
            SystemEvents.PowerModeChanged -= OnPowerChanged;
            SystemEvents.SessionSwitch -= OnSessionSwitch;
            SystemEvents.SessionEnding -= OnSessionEnding;
            CloseBreakWindows();
            overlays.Clear();
            focusDimmer.Stop();
            CloseLens();
            if (magnificationReady) Win.MagUninitialize();
            Gamma.RestoreOriginals();
            hotkeys.Dispose();
            tray.Visible = false;
            tray.Dispose();
            base.ExitThreadCore();
        }
    }

    static class SelfTest
    {
        static int failures;
        static StreamWriter log;

        static void Check(string name, bool passed, string detail)
        {
            if (!passed) failures++;
            log.WriteLine((passed ? "PASS " : "FAIL ") + name + (detail == "" ? "" : "  [" + detail + "]"));
        }

        static int MaxDifference(ushort[] a, ushort[] b)
        {
            int worst = 0;
            for (int i = 0; i < a.Length; i++) worst = Math.Max(worst, Math.Abs(a[i] - b[i]));
            return worst;
        }

        static void Pump(int milliseconds)
        {
            DateTime end = DateTime.Now.AddMilliseconds(milliseconds);
            while (DateTime.Now < end)
            {
                Application.DoEvents();
                Thread.Sleep(10);
            }
        }

        // Puts the lens over black and white stripes. More zoom means wider stripes,
        // so fewer of them fit across the lens.
        static void TestLensZoom()
        {
            Rectangle work = Screen.PrimaryScreen.Bounds;
            Rectangle box = new Rectangle(work.Left + 100, work.Top + 100, 900, 500);
            using (Form probe = new Form())
            {
                probe.FormBorderStyle = FormBorderStyle.None;
                probe.ShowInTaskbar = false;
                probe.StartPosition = FormStartPosition.Manual;
                probe.Bounds = box;
                probe.BackColor = Color.White;
                probe.TopMost = true;
                probe.Paint += delegate(object sender, PaintEventArgs e)
                {
                    for (int x = 0; x < box.Width; x += 40) e.Graphics.FillRectangle(Brushes.Black, x, 0, 20, box.Height);
                };
                probe.Show();
                Pump(300);

                bool started = Win.MagInitialize();
                Check("lens starts for zoom test", started, "");
                if (!started) return;
                Lens lens = new Lens(400, 2f);
                lens.PinnedAt = new Point(box.Left + box.Width / 2, box.Top + box.Height / 2);
                IntPtr created = lens.Handle;
                lens.Begin();
                Pump(400);
                Rectangle strip = new Rectangle(lens.Left + 20, lens.Top + lens.Height * 3 / 4, lens.Width - 40, 1);
                int at2 = Win.CountEdges(strip);
                lens.SetZoom(4f);
                Pump(400);
                int at4 = Win.CountEdges(strip);
                int badgeShown = Win.CountAmber(lens.BadgeBounds);
                Rectangle badgeArea = lens.BadgeBounds;
                Pump(1400);
                int badgeHidden = Win.CountAmber(badgeArea);
                lens.SetZoom(1.5f);
                Pump(400);
                int at15 = Win.CountEdges(strip);
                lens.Close();
                Win.MagUninitialize();
                Check("lens zoom in widens the picture", at2 > 0 && at4 > 0 && at4 < at2, "edges at 2x " + at2 + ", at 4x " + at4);
                Check("lens zoom out narrows the picture", at15 > at2, "edges at 2x " + at2 + ", at 1.5x " + at15);
                Check("zoom badge appears then fades", badgeShown > 10 && badgeHidden == 0,
                    "amber pixels " + badgeShown + " then " + badgeHidden);
            }
        }

        // Uses its own white window, so other open apps cannot change the result.
        static void TestFocusMode()
        {
            Rectangle work = Screen.PrimaryScreen.Bounds;
            Rectangle box = new Rectangle(work.Left + work.Width / 2 - 200, work.Top + work.Height / 2 - 150, 400, 300);
            Rectangle inside = new Rectangle(box.Left + 100, box.Top + 75, 200, 150);
            Rectangle beside = new Rectangle(box.Right + 100, box.Top, 200, 300);

            using (Form probe = new Form())
            {
                probe.FormBorderStyle = FormBorderStyle.None;
                probe.ShowInTaskbar = false;
                probe.StartPosition = FormStartPosition.Manual;
                probe.Bounds = box;
                probe.BackColor = Color.White;
                probe.TopMost = true;
                probe.Show();
                Pump(300);

                double insideBefore = Win.ScreenBrightness(inside);
                double besideBefore = Win.ScreenBrightness(beside);

                FocusDimmer dimmer = new FocusDimmer();
                dimmer.Pinned = probe.Handle;
                dimmer.Start(0.65);
                Pump(400);
                double insideDuring = Win.ScreenBrightness(inside);
                double besideDuring = Win.ScreenBrightness(beside);
                Rectangle hole = dimmer.Hole;

                probe.Left += 60;
                Pump(300);
                Rectangle moved = dimmer.Hole;
                dimmer.Stop();
                Pump(200);
                double besideAfter = Win.ScreenBrightness(beside);

                Check("focus hole matches the window", hole == box, hole.ToString());
                Check("focus hole follows a moved window", moved.Left == box.Left + 60, moved.ToString());
                Check("focus leaves the window bright", insideDuring >= insideBefore * 0.95,
                    insideBefore.ToString("0") + " -> " + insideDuring.ToString("0"));
                Check("focus dims around the window", besideBefore < 10 || besideDuring <= besideBefore * 0.5,
                    besideBefore.ToString("0") + " -> " + besideDuring.ToString("0"));
                Check("focus off restores the screen", Math.Abs(besideAfter - besideBefore) <= Math.Max(8, besideBefore * 0.15),
                    besideBefore.ToString("0") + " -> " + besideAfter.ToString("0"));
            }
        }

        public static int Run(string path)
        {
            using (log = new StreamWriter(path))
            {
                double r, g, b;
                ColorMath.KelvinToMultipliers(6500, out r, out g, out b);
                Check("6500K is neutral", r == 1 && g == 1 && b == 1, r + "," + g + "," + b);
                ColorMath.KelvinToMultipliers(3400, out r, out g, out b);
                Check("3400K is warm", r == 1 && g < 1 && b < g, r.ToString("0.000") + "," + g.ToString("0.000") + "," + b.ToString("0.000"));

                ushort[] ramp = ColorMath.BuildRamp(3400, 0.8);
                bool rising = true;
                for (int c = 0; c < 3; c++)
                    for (int i = 1; i < 256; i++)
                        if (ramp[c * 256 + i] < ramp[c * 256 + i - 1]) rising = false;
                Check("ramp never decreases", rising, "");
                Check("brightness scales ramp", ramp[255] == (ushort)(255 * 257.0 * 0.8), ramp[255].ToString());

                Check("midday is day", Schedule.NightFraction(720, 420, 1200, 30) == 0, "");
                Check("midnight is night", Schedule.NightFraction(0, 420, 1200, 30) == 1, "");
                Check("fade into night", Schedule.NightFraction(1215, 420, 1200, 30) == 0.5, "");
                Check("fade into day", Schedule.NightFraction(435, 420, 1200, 30) == 0.5, "");

                string ini = Path.Combine(Path.GetTempPath(), "eyelull-selftest.ini");
                Settings written = new Settings();
                written.Kelvin = 3210;
                written.StrictBreaks = true;
                written.Save(ini);
                Settings read = Settings.Load(ini);
                File.Delete(ini);
                Check("settings round trip", read.Kelvin == 3210 && read.StrictBreaks, "");

                foreach (Screen s in Screen.AllScreens)
                {
                    ushort[] original = Gamma.Read(s.DeviceName);
                    Check(s.DeviceName + " ramp readable", original != null, "");
                    if (original == null) continue;
                    try
                    {
                        ushort[] wanted = ColorMath.BuildRamp(3400, 1.0);
                        Check(s.DeviceName + " accepts ramp", Gamma.Write(s.DeviceName, wanted), "");
                        ushort[] back = Gamma.Read(s.DeviceName);
                        int diff = back == null ? int.MaxValue : MaxDifference(wanted, back);
                        Check(s.DeviceName + " ramp read back", diff <= 512, "max difference " + diff);
                    }
                    finally
                    {
                        Gamma.Write(s.DeviceName, original);
                    }
                    ushort[] restored = Gamma.Read(s.DeviceName);
                    int left = restored == null ? int.MaxValue : MaxDifference(original, restored);
                    Check(s.DeviceName + " original restored", left <= 512, "max difference " + left);
                }

                bool magnifier = Win.MagInitialize();
                Check("magnifier API starts", magnifier, Environment.Is64BitProcess ? "64-bit" : "32-bit");
                if (magnifier)
                {
                    using (Lens test = new Lens(400, 2f))
                    {
                        IntPtr created = test.Handle;
                        Check("magnifier lens window opens", test.Ready, "win32 error " + test.CreateError);
                    }
                    Win.MagUninitialize();
                }

                using (HotkeyWindow keys = new HotkeyWindow())
                {
                    Action nothing = delegate { };
                    keys.Add(Keys.Q, "Ctrl+Alt+Q", nothing);
                    keys.Add(Keys.F, "Ctrl+Alt+F", nothing);
                    keys.Add(Keys.Z, "Ctrl+Alt+Z", nothing);
                    keys.Add(Keys.Up, "Ctrl+Alt+Up", nothing);
                    keys.Add(Keys.Down, "Ctrl+Alt+Down", nothing);
                    keys.Add(Keys.Oemplus, "Ctrl+Alt+=", nothing);
                    keys.Add(Keys.Oemplus, "Ctrl+Alt+Plus", nothing, HotkeyWindow.Shift);
                    keys.Add(Keys.OemMinus, "Ctrl+Alt+Minus", nothing);
                    keys.Add(Keys.OemMinus, "Ctrl+Alt+Shift+Minus", nothing, HotkeyWindow.Shift);
                    keys.Add(Keys.Add, "Ctrl+Alt+Numpad Plus", nothing);
                    keys.Add(Keys.Subtract, "Ctrl+Alt+Numpad Minus", nothing);
                    Check("shortcuts are free", keys.Failed.Count == 0, string.Join(", ", keys.Failed));
                }
                TestFocusMode();
                TestLensZoom();
                log.WriteLine(failures == 0 ? "ALL PASSED" : failures + " FAILED");
            }
            return failures == 0 ? 0 : 1;
        }
    }

    class PreviewController : IController
    {
        readonly Settings settings = new Settings();
        readonly Icon icon = Art.MakeIcon(32);
        public Settings Settings { get { return settings; } }
        public Icon AppIcon { get { return icon; } }
        public bool FocusOn { get { return true; } }
        public bool MagnifierOn { get { return false; } }
        public bool Paused { get { return false; } }
        public int CurrentKelvin { get { return 5500; } }
        public int CurrentBrightness { get { return 100; } }
        public string Status { get { return "5500K, 100%  |  next break 17:42"; } }
        public event EventHandler StateChanged { add { } remove { } }
        public void SetManual(int kelvin, int brightness) { }
        public void SetSchedule(bool on) { }
        public void ToggleFocus() { }
        public void ToggleMagnifier() { }
        public void TogglePause() { }
        public void TakeBreak() { }
        public void OpenSettings() { }
        public void Refresh() { }
        public void BreaksChanged() { }
        public void FocusLevelChanged() { }
        public void LensChanged() { }
        public void ThemeChanged() { }
        public void Save() { }
    }

    static class Preview
    {
        static void Save(Form form, string path)
        {
            using (Bitmap bmp = new Bitmap(form.Width, form.Height))
            {
                form.DrawToBitmap(bmp, new Rectangle(0, 0, form.Width, form.Height));
                bmp.Save(path, System.Drawing.Imaging.ImageFormat.Png);
            }
        }

        static void Offscreen(Form form)
        {
            form.StartPosition = FormStartPosition.Manual;
            form.Location = new Point(-4000, -4000);
            form.ShowInTaskbar = false;
            form.Show();
            Application.DoEvents();
        }

        // Renders the windows to PNG files without showing them on screen.
        public static int Run(string folder)
        {
            Application.EnableVisualStyles();
            foreach (bool dark in new[] { true, false })
            {
                Theme.Use(dark);
                string suffix = dark ? "-dark" : "-light";
                PreviewController c = new PreviewController();
                using (SettingsWindow w = new SettingsWindow(c))
                {
                    Offscreen(w);
                    for (int i = 0; i < w.PageCount; i++)
                    {
                        w.ShowPage(i);
                        Application.DoEvents();
                        Save(w, Path.Combine(folder, "settings-" + i + suffix + ".png"));
                    }
                }
                using (QuickPanel q = new QuickPanel(c))
                {
                    q.Size = q.Size;
                    Offscreen(q);
                    Save(q, Path.Combine(folder, "panel" + suffix + ".png"));
                }
            }
            Theme.Use(true);
            using (BreakWindow b = new BreakWindow(new Rectangle(-4000, -4000, 1280, 720), false, 5, 0))
            {
                b.SetRemaining(14, 20);
                Offscreen(b);
                Save(b, Path.Combine(folder, "break.png"));
            }
            foreach (int size in new[] { 16, 24, 32, 64, 256 })
            {
                using (Bitmap icon = Art.Draw(size))
                {
                    icon.Save(Path.Combine(folder, "icon-" + size + ".png"), System.Drawing.Imaging.ImageFormat.Png);
                }
            }
            return 0;
        }
    }

    static class Program
    {
        public static EventWaitHandle QuitSignal()
        {
            return new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\Eyelull.Quit");
        }

        public static EventWaitHandle ShowSignal()
        {
            return new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\Eyelull.Show");
        }

        [STAThread]
        static int Main(string[] args)
        {
            Native.SetProcessDPIAware();

            if (args.Length == 2 && args[0] == "--selftest") return SelfTest.Run(args[1]);
            if (args.Length == 2 && args[0] == "--render") return Preview.Run(args[1]);
            if (args.Length == 2 && args[0] == "--write-icon")
            {
                Art.WriteIco(args[1]);
                return 0;
            }
            if (args.Length == 1 && args[0] == "--quit")
            {
                QuitSignal().Set();
                return 0;
            }
            if (args.Length == 1 && args[0] == "--reset")
            {
                Gamma.ResetToNeutral();
                return 0;
            }

            bool first;
            using (Mutex mutex = new Mutex(true, @"Local\Eyelull.SingleInstance", out first))
            {
                if (!first)
                {
                    // Opening the app again brings up the copy that is already running.
                    ShowSignal().Set();
                    return 0;
                }

                // A crash must never leave the screen tinted.
                AppDomain.CurrentDomain.UnhandledException += delegate { Gamma.RestoreOriginals(); };
                Application.ThreadException += delegate(object s, ThreadExceptionEventArgs e)
                {
                    Gamma.RestoreOriginals();
                    MessageBox.Show(e.Exception.Message, "Eyelull error");
                    Application.Exit();
                };
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new App(args.Length == 1 && args[0] == "--tray"));
            }
            return 0;
        }
    }
}
