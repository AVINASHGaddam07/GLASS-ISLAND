using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Input;

namespace GlassIsland
{
    internal static class SystemWindowHelper
    {
        public const int HOTKEY_ID_TOGGLE = 9001;
        public const int HOTKEY_ID_DND = 9002;

        public const uint MOD_ALT = 0x0001;
        public const uint MOD_CONTROL = 0x0002;
        public const uint MOD_SHIFT = 0x0004;
        public const uint MOD_WIN = 0x0008;
        public const uint MOD_NOREPEAT = 0x4000;

        [StructLayout(LayoutKind.Sequential)]
        public struct RECT
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
            public int Width => Right - Left;
            public int Height => Bottom - Top;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
        public struct MONITORINFO
        {
            public int cbSize;
            public RECT rcMonitor;
            public RECT rcWork;
            public uint dwFlags;
        }

        public delegate bool MonitorEnumDelegate(IntPtr hMonitor, IntPtr hdcMonitor, ref RECT lprcMonitor, IntPtr dwData);

        [DllImport("user32.dll")]
        public static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr lprcClip, MonitorEnumDelegate lpfnEnum, IntPtr dwData);

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        public static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

        [DllImport("user32.dll")]
        public static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        public static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

        [DllImport("shell32.dll")]
        public static extern int SHQueryUserNotificationState(out int pquns);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool UnregisterHotKey(IntPtr hWnd, int id);

        public static List<MONITORINFO> GetMonitors()
        {
            var list = new List<MONITORINFO>();
            EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr hMon, IntPtr hdc, ref RECT r, IntPtr d) =>
            {
                var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
                if (GetMonitorInfo(hMon, ref mi))
                {
                    list.Add(mi);
                }
                return true;
            }, IntPtr.Zero);
            return list.OrderByDescending(monitor => (monitor.dwFlags & 1) != 0).ToList();
        }

        [DllImport("user32.dll", EntryPoint = "GetWindowLong")]
        public static extern int GetWindowLong(IntPtr hWnd, int nIndex);
        public const int GWL_STYLE = -16;
        public const uint WS_MAXIMIZE = 0x01000000;
        public const uint WS_CAPTION = 0x00C00000;

        public static bool IsExclusiveFullscreenRunning()
        {
            try
            {
                if (SHQueryUserNotificationState(out int quns) == 0)
                {
                    // 3 = QUNS_RUNNING_D3D_FULL_SCREEN, 4 = QUNS_PRESENTATION_MODE
                    if (quns == 3 || quns == 4)
                        return true;
                }

                IntPtr fg = GetForegroundWindow();
                if (fg == IntPtr.Zero)
                    return false;

                var className = new StringBuilder(64);
                GetClassName(fg, className, 64);
                string cls = className.ToString();
                
                // Never treat desktop, taskbars, or browser/electron windows (Chrome, Edge, Firefox, YouTube, etc.)
                // as exclusive full-screen games that hide the island or suppress notification alerts
                if (cls == "Progman" || cls == "WorkerW" || cls == "Shell_TrayWnd" || cls == "Shell_SecondaryTrayWnd" ||
                    cls == "Chrome_WidgetWin_1" || cls == "MozillaWindowClass" || cls == "ApplicationFrameWindow" ||
                    cls == "CabinetWClass")
                    return false;

                // Ordinary maximized windows or windows with standard titlebars are not exclusive games
                int style = GetWindowLong(fg, GWL_STYLE);
                if ((style & (int)WS_MAXIMIZE) != 0 || (style & (int)WS_CAPTION) == (int)WS_CAPTION)
                    return false;

                if (GetWindowRect(fg, out RECT rect))
                {
                    var monitors = GetMonitors();
                    foreach (var m in monitors)
                    {
                        if (rect.Left <= m.rcMonitor.Left &&
                            rect.Top <= m.rcMonitor.Top &&
                            rect.Right >= m.rcMonitor.Right &&
                            rect.Bottom >= m.rcMonitor.Bottom)
                        {
                            return true;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Error checking fullscreen state: {ex.Message}");
            }

            return false;
        }

        public static bool RegisterDefaultHotkeys(IntPtr hwnd)
        {
            bool toggleRegistered = TryRegisterHotkey(hwnd, HOTKEY_ID_TOGGLE, "Win+Alt+I");
            bool dndRegistered = TryRegisterHotkey(hwnd, HOTKEY_ID_DND, "Win+Alt+D");
            return toggleRegistered && dndRegistered;
        }

        public static bool TryParseHotkey(string gesture, out uint modifiers, out uint virtualKey)
        {
            modifiers = 0;
            virtualKey = 0;
            if (string.IsNullOrWhiteSpace(gesture))
                return false;

            string[] parts = gesture.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2)
                return false;

            for (int index = 0; index < parts.Length - 1; index++)
            {
                switch (parts[index].ToLowerInvariant())
                {
                    case "win":
                    case "windows":
                        modifiers |= MOD_WIN;
                        break;
                    case "alt":
                        modifiers |= MOD_ALT;
                        break;
                    case "ctrl":
                    case "control":
                        modifiers |= MOD_CONTROL;
                        break;
                    case "shift":
                        modifiers |= MOD_SHIFT;
                        break;
                    default:
                        return false;
                }
            }

            if (!Enum.TryParse(parts[parts.Length - 1], true, out Key key) ||
                key == Key.None || key == Key.System || modifiers == 0)
                return false;

            int keyCode = KeyInterop.VirtualKeyFromKey(key);
            if (keyCode <= 0)
                return false;

            virtualKey = (uint)keyCode;
            return true;
        }

        public static bool TryRegisterHotkey(IntPtr hwnd, int id, string gesture)
        {
            if (hwnd == IntPtr.Zero ||
                !TryParseHotkey(gesture, out uint modifiers, out uint virtualKey))
                return false;

            return RegisterHotKey(hwnd, id, modifiers | MOD_NOREPEAT, virtualKey);
        }

        public static void UnregisterDefaultHotkeys(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero) return;
            try
            {
                UnregisterHotKey(hwnd, HOTKEY_ID_TOGGLE);
                UnregisterHotKey(hwnd, HOTKEY_ID_DND);
            }
            catch { }
        }
    }
}
