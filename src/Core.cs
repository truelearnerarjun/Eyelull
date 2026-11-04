using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

namespace Eyelull
{
    static class Native
    {
        [DllImport("gdi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern IntPtr CreateDC(string driver, string device, string output, IntPtr devMode);
        [DllImport("gdi32.dll")]
        public static extern bool DeleteDC(IntPtr hdc);
        [DllImport("gdi32.dll", SetLastError = true)]
        public static extern bool SetDeviceGammaRamp(IntPtr hdc, ushort[] ramp);
        [DllImport("gdi32.dll", SetLastError = true)]
        public static extern bool GetDeviceGammaRamp(IntPtr hdc, [Out] ushort[] ramp);

        [DllImport("user32.dll")]
        public static extern bool SetProcessDPIAware();
        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool RegisterHotKey(IntPtr hwnd, int id, uint modifiers, uint vk);
        [DllImport("user32.dll")]
        public static extern bool UnregisterHotKey(IntPtr hwnd, int id);
        [DllImport("user32.dll")]
        public static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")]
        public static extern IntPtr GetShellWindow();
        [DllImport("user32.dll")]
        public static extern IntPtr GetDesktopWindow();
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern int GetClassName(IntPtr hwnd, System.Text.StringBuilder name, int max);
        [DllImport("user32.dll")]
        public static extern bool GetWindowRect(IntPtr hwnd, out RECT rect);
        [DllImport("user32.dll")]
        public static extern bool GetLastInputInfo(ref LASTINPUTINFO info);
        [DllImport("user32.dll")]
        public static extern bool DestroyIcon(IntPtr icon);

        [StructLayout(LayoutKind.Sequential)]
        public struct RECT { public int Left, Top, Right, Bottom; }

        [StructLayout(LayoutKind.Sequential)]
        public struct LASTINPUTINFO { public uint cbSize; public uint dwTime; }

        public static int IdleSeconds()
        {
            LASTINPUTINFO info = new LASTINPUTINFO();
            info.cbSize = (uint)Marshal.SizeOf(typeof(LASTINPUTINFO));
            if (!GetLastInputInfo(ref info)) return 0;
            uint ticks = unchecked((uint)Environment.TickCount - info.dwTime);
            return (int)(ticks / 1000);
        }

        // True when the foreground window covers its whole monitor (game, video, slideshow).
        public static bool ForegroundIsFullscreen()
        {
            IntPtr hwnd = GetForegroundWindow();
            if (hwnd == IntPtr.Zero || hwnd == GetShellWindow() || hwnd == GetDesktopWindow()) return false;
            System.Text.StringBuilder cls = new System.Text.StringBuilder(64);
            GetClassName(hwnd, cls, cls.Capacity);
            string name = cls.ToString();
            if (name == "Progman" || name == "WorkerW") return false;
            RECT r;
            if (!GetWindowRect(hwnd, out r)) return false;
            System.Drawing.Rectangle b = Screen.FromHandle(hwnd).Bounds;
            return r.Left <= b.Left && r.Top <= b.Top && r.Right >= b.Right && r.Bottom >= b.Bottom;
        }
    }

    // Colour maths has no Windows dependency, so the self-test can check it directly.
    static class ColorMath
    {
        public const int NeutralKelvin = 6500;

        static void RawKelvin(int kelvin, out double r, out double g, out double b)
        {
            // Common curve fit of black-body colour, valid for roughly 1000K-40000K.
            double t = kelvin / 100.0;
            r = t <= 66 ? 255 : 329.698727446 * Math.Pow(t - 60, -0.1332047592);
            g = t <= 66 ? 99.4708025861 * Math.Log(t) - 161.1195681661
                        : 288.1221695283 * Math.Pow(t - 60, -0.0755148492);
            if (t >= 66) b = 255;
            else if (t <= 19) b = 0;
            else b = 138.5177312231 * Math.Log(t - 10) - 305.0447927307;
        }

        // Channel multipliers 0..1, normalised so that 6500K is exactly neutral.
        public static void KelvinToMultipliers(int kelvin, out double r, out double g, out double b)
        {
            double nr, ng, nb;
            RawKelvin(NeutralKelvin, out nr, out ng, out nb);
            RawKelvin(Math.Min(kelvin, NeutralKelvin), out r, out g, out b);
            r = Clamp01(r / nr);
            g = Clamp01(g / ng);
            b = Clamp01(b / nb);
        }

        static double Clamp01(double v) { return v < 0 ? 0 : (v > 1 ? 1 : v); }

        // 768 entries: 256 red, then 256 green, then 256 blue.
        public static ushort[] BuildRamp(int kelvin, double scale)
        {
            double r, g, b;
            KelvinToMultipliers(kelvin, out r, out g, out b);
            ushort[] ramp = new ushort[768];
            for (int i = 0; i < 256; i++)
            {
                double level = i * 257.0 * scale;
                ramp[i] = (ushort)Math.Min(65535, level * r);
                ramp[256 + i] = (ushort)Math.Min(65535, level * g);
                ramp[512 + i] = (ushort)Math.Min(65535, level * b);
            }
            return ramp;
        }
    }

    static class Gamma
    {
        static readonly Dictionary<string, ushort[]> saved = new Dictionary<string, ushort[]>();

        static IntPtr Open(string device) { return Native.CreateDC(null, device, null, IntPtr.Zero); }

        public static ushort[] Read(string device)
        {
            IntPtr dc = Open(device);
            if (dc == IntPtr.Zero) return null;
            try
            {
                ushort[] ramp = new ushort[768];
                return Native.GetDeviceGammaRamp(dc, ramp) ? ramp : null;
            }
            finally { Native.DeleteDC(dc); }
        }

        public static bool Write(string device, ushort[] ramp)
        {
            IntPtr dc = Open(device);
            if (dc == IntPtr.Zero) return false;
            try { return Native.SetDeviceGammaRamp(dc, ramp); }
            finally { Native.DeleteDC(dc); }
        }

        static void Remember(string device)
        {
            if (saved.ContainsKey(device)) return;
            ushort[] current = Read(device);
            if (current != null) saved[device] = current;
        }

        public static void SaveOriginals()
        {
            foreach (Screen s in Screen.AllScreens) Remember(s.DeviceName);
        }

        // Returns false if any display refused the ramp, so the caller can use the overlay.
        public static bool Apply(int kelvin, double scale)
        {
            ushort[] ramp = ColorMath.BuildRamp(kelvin, scale);
            bool ok = true;
            foreach (Screen s in Screen.AllScreens)
            {
                Remember(s.DeviceName); // a monitor plugged in after startup
                if (!Write(s.DeviceName, ramp)) ok = false;
            }
            return ok;
        }

        public static void RestoreOriginals()
        {
            foreach (KeyValuePair<string, ushort[]> pair in saved)
            {
                try { Write(pair.Key, pair.Value); } catch { }
            }
        }

        public static void ResetToNeutral()
        {
            ushort[] ramp = ColorMath.BuildRamp(ColorMath.NeutralKelvin, 1.0);
            foreach (Screen s in Screen.AllScreens) Write(s.DeviceName, ramp);
        }
    }

    static class Schedule
    {
        // 0 = full day settings, 1 = full night settings, with a ramp after each switch time.
        public static double NightFraction(int now, int dayStart, int nightStart, int transition)
        {
            int sinceNight = (now - nightStart + 1440) % 1440;
            int sinceDay = (now - dayStart + 1440) % 1440;
            int nightLength = (dayStart - nightStart + 1440) % 1440;
            double t = Math.Max(1, transition);
            if (sinceNight < nightLength) return Math.Min(1.0, sinceNight / t);
            return Math.Max(0.0, 1.0 - sinceDay / t);
        }
    }

    class Settings
    {
        public int Kelvin = 5000;
        public int Brightness = 100;

        public bool ScheduleOn = true;
        public int DayKelvin = 5500;
        public int DayBrightness = 100;
        public int NightKelvin = 3800;
        public int NightBrightness = 80;
        public int DayStart = 7 * 60;
        public int NightStart = 20 * 60;
        public int TransitionMinutes = 30;

        public bool BreaksOn = true;
        public int WorkMinutes = 20;
        public int BreakSeconds = 20;
        public int SnoozeMinutes = 5;
        public bool StrictBreaks = false;
        public bool DeferInFullscreen = true;
        public bool BreakSound = true;

        public int FocusDim = 65;
        public int LensZoom = 200;
        public int LensWidth = 460;
        public bool DarkTheme = true;

        public static string DefaultPath
        {
            get
            {
                return Path.Combine(Environment.GetFolderPath(
                    Environment.SpecialFolder.ApplicationData), "Eyelull", "settings.ini");
            }
        }

        public void Save(string path)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            List<string> lines = new List<string>();
            foreach (System.Reflection.FieldInfo f in GetType().GetFields())
            {
                lines.Add(f.Name + "=" + Convert.ToString(f.GetValue(this), CultureInfo.InvariantCulture));
            }
            File.WriteAllLines(path, lines);
        }

        public static Settings Load(string path)
        {
            Settings s = new Settings();
            if (!File.Exists(path)) return s;
            foreach (string line in File.ReadAllLines(path))
            {
                int eq = line.IndexOf('=');
                if (eq <= 0) continue;
                System.Reflection.FieldInfo f = typeof(Settings).GetField(line.Substring(0, eq).Trim());
                if (f == null) continue;
                try
                {
                    f.SetValue(s, Convert.ChangeType(line.Substring(eq + 1).Trim(),
                        f.FieldType, CultureInfo.InvariantCulture));
                }
                catch (FormatException) { } // keep the default for a hand-edited bad value
            }
            return s;
        }
    }

    static class Autostart
    {
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

        public static bool Enabled
        {
            get
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey))
                {
                    return k != null && k.GetValue("Eyelull") != null;
                }
            }
            set
            {
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(RunKey))
                {
                    if (value) k.SetValue("Eyelull", "\"" + Application.ExecutablePath + "\" --tray");
                    else k.DeleteValue("Eyelull", false);
                }
            }
        }
    }
}
