using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace GlassIsland
{
    internal sealed class TrayIconHelper : IDisposable
    {
        public const int WM_TRAYICON = 0x8065;
        const int NIM_ADD = 0x00000000;
        const int NIM_MODIFY = 0x00000001;
        const int NIM_DELETE = 0x00000002;
        const int NIF_MESSAGE = 0x00000001;
        const int NIF_ICON = 0x00000002;
        const int NIF_TIP = 0x00000004;

        const int WM_LBUTTONUP = 0x0202;
        const int WM_RBUTTONUP = 0x0205;
        const int WM_LBUTTONDBLCLK = 0x0203;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct NOTIFYICONDATA
        {
            public int cbSize;
            public IntPtr hWnd;
            public int uID;
            public int uFlags;
            public int uCallbackMessage;
            public IntPtr hIcon;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            public string szTip;
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        static extern bool Shell_NotifyIcon(int dwMessage, ref NOTIFYICONDATA lpData);

        [DllImport("user32.dll")]
        static extern IntPtr LoadIcon(IntPtr hInstance, IntPtr lpIconName);

        IntPtr _hwnd;
        bool _isCreated;

        public event Action LeftClicked;
        public event Action RightClicked;
        public event Action DoubleClicked;

        public void Initialize(Window window, string tooltip = "Glass Island")
        {
            var helper = new WindowInteropHelper(window);
            _hwnd = helper.Handle;
            if (_hwnd == IntPtr.Zero)
                return;

            IntPtr hIcon = IntPtr.Zero;
            try
            {
                // Load default app icon
                hIcon = LoadIcon(IntPtr.Zero, new IntPtr(32512)); // IDI_APPLICATION
            }
            catch { }

            var data = new NOTIFYICONDATA
            {
                cbSize = Marshal.SizeOf<NOTIFYICONDATA>(),
                hWnd = _hwnd,
                uID = 1001,
                uFlags = NIF_MESSAGE | NIF_ICON | NIF_TIP,
                uCallbackMessage = WM_TRAYICON,
                hIcon = hIcon,
                szTip = tooltip
            };

            _isCreated = Shell_NotifyIcon(NIM_ADD, ref data);
        }

        public void ProcessTrayMessage(int lParam)
        {
            if (lParam == WM_LBUTTONUP)
            {
                LeftClicked?.Invoke();
            }
            else if (lParam == WM_RBUTTONUP)
            {
                RightClicked?.Invoke();
            }
            else if (lParam == WM_LBUTTONDBLCLK)
            {
                DoubleClicked?.Invoke();
            }
        }

        public void Dispose()
        {
            if (_isCreated && _hwnd != IntPtr.Zero)
            {
                var data = new NOTIFYICONDATA
                {
                    cbSize = Marshal.SizeOf<NOTIFYICONDATA>(),
                    hWnd = _hwnd,
                    uID = 1001
                };
                Shell_NotifyIcon(NIM_DELETE, ref data);
                _isCreated = false;
            }
        }
    }
}
