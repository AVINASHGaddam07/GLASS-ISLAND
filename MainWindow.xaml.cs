using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Media3D;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Windows.Automation;
using Windows.Media.Control;
using Windows.Storage.Streams;
using Windows.UI.Notifications.Management;
using NAudio.CoreAudioApi;

namespace GlassIsland
{
    public partial class MainWindow : Window
    {
        enum IslandState { Compact, Expanded, Alert }
        // Dynamic Island geometry
        const double CompactW = 130, CompactSplitW = 280, CompactChargingW = 196;
        const double CompactH = 30, CompactChargingH = 36;
        const double TopMargin = 12;

        // Windows SMTC Media
        GlobalSystemMediaTransportControlsSessionManager _mgr;
        GlobalSystemMediaTransportControlsSession _session;

        // Timers
        readonly DispatcherTimer _collapseTimer = new DispatcherTimer();
        readonly DispatcherTimer _progressTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        readonly DispatcherTimer _beatVisualTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
        readonly DispatcherTimer _welcomeIntroTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.4) };
        readonly DispatcherTimer _welcomeNoteTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3.2) };
        readonly DispatcherTimer _playbackFeedbackTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
        readonly DispatcherTimer _volumeAlertTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(260) };
        readonly PowerNotificationService _powerService = new PowerNotificationService();
        readonly TrayIconHelper _trayIcon = new TrayIconHelper();
        readonly Queue<IslandNotification> _notificationQueue = new Queue<IslandNotification>();
        PowerEventInfo _lastPowerEventInfo;
        IslandState _prePowerBannerState = IslandState.Compact;
        readonly DispatcherTimer _statsLogTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(15) };
        readonly DispatcherTimer _clockTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(15) };
        readonly DispatcherTimer _clockDisplayTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        readonly DispatcherTimer _foregroundTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(60) };
        readonly DispatcherTimer _notificationExpiryTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(15) };
        readonly DispatcherTimer _notificationPopupTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(6) };
        readonly DispatcherTimer _edgeRevealTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
        readonly DispatcherTimer _realVideoFrameExpiryTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        readonly DispatcherTimer _idleCheckTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        readonly DispatcherTimer _autoHideAppTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        DateTime _lastActiveTimeUtc = DateTime.UtcNow;
        bool _hasTrimmedMemory;
        readonly SemaphoreSlim _clockAutomationGate = new SemaphoreSlim(1, 1);
        readonly MonitorEnumProc _monitorEnumProc;
        readonly LowLevelMouseProc _lowLevelMouseProc;
        readonly AppNotificationListener _appNotificationListener = new AppNotificationListener();
        readonly Dictionary<UIElement, Effect> _originalVisualEffects = new Dictionary<UIElement, Effect>();
        AppSettings _settings;
        MediaFrameServer _mediaFrameServer;
        IntPtr _mouseHook;

        IslandState _currentState = IslandState.Compact;
        string _lastTrackKey;
        bool _hasMediaTrack;
        readonly ClockActivityState _clockState = new ClockActivityState();
        ClockActivity _clockActivity => _clockState.Activity;
        ClockAlarm _nextClockAlarm => _clockState.NextAlarm;
        IslandNotification _activeNotification;
        bool _edgeRevealSession;
        DateTime _appAutoHideDeadlineUtc = DateTime.MinValue;
        bool _clockPollInProgress;
        int _mediaRefreshVersion;
        int _stateTransitionVersion;
        bool _clockTimerAlerted;
        bool _compactIsSplit;
        string _expandedPage = "media";
        Point _expandedSwipeStart;
        bool _hasExpandedSwipeStart;
        double _playbackProgress;
        bool _isPlaying;
        bool _isPillMotionActive;
        bool _isPillAmbientEffectActive;
        bool _isClockValuePulseActive;
        bool _hasBattery;
        bool _isCharging;
        byte _batteryPercent = 255;
        bool _compactIsCharging;
        bool _compactIsPluggedIn;
        bool _isChargingLineAnimationActive;
        byte _displayedChargingPercent = 255;
        int _pillClickAnimationVersion;
        Color _albumAccent = Color.FromRgb(117, 143, 180);
        float _beatScaleImpulse = 0f;
        bool _isAutoHidden;
        Image _activeThumbnailCanvasImage;
        Image _animatedThumbnailCanvasImage;
        DateTime _lastRealVideoFrameUtc;
        bool _isNotificationPopupActive;
        bool _hasShownWelcomeNote;
        IntPtr _revealedAppWindow;
        string _mediaSourceAppUserModelId;
        NativePoint _cursorForMonitorCheck;
        bool _cursorInRevealZone;
        bool _isWaveformAnimationActive;
        AudioBeatDetector _beatDetector;
        volatile float _latestAudioLevel;
        double _smoothedAudioLevel;
        double _backgroundBeatPulse;
        DateTime _lastBeatVisualUpdateUtc;
        readonly float[] _targetSpectrum = new float[7];
        readonly float[] _currentSpectrum = new float[7];
        readonly float[] _targetSpectrum20 = new float[20];
        readonly float[] _currentSpectrum20 = new float[20];
        volatile bool _hasRealSpectrum;
        MMDevice _defaultPlaybackDevice;
        int _pendingVolumePercent;
        bool _pendingVolumeMuted;
        bool _isFaceIdActive;
        bool _dualIslandActive;
        DispatcherTimer _screenRecordDemoTimer;
        DispatcherTimer _voiceMemoDemoTimer;
        int _screenRecordSeconds;
        int _voiceMemoSeconds;
        readonly Random _rng = new Random();
        bool? _lastReportedMuteState;

        public MainWindow()
        {
            InitializeComponent();
            CaptureOriginalVisualEffects(Root);
            try
            {
                _settings = SettingsStore.Load();
            }
            catch (Exception ex)
            {
                _settings = new AppSettings();
                MessageBox.Show(this, $"Glass Island settings could not be loaded. Defaults will be used.\n\n{ex.Message}",
                    "Settings unavailable", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            if (SettingsStore.LoadFailure != null)
            {
                MessageBox.Show(this,
                    $"Glass Island could not read the existing preferences. The file has been preserved and defaults are active for this session. Saving preferences will replace that file.\n\n{SettingsStore.LoadFailure.Message}",
                    "Settings file preserved", MessageBoxButton.OK, MessageBoxImage.Warning);
            }

            _monitorEnumProc = CheckMonitorRevealZone;
            _lowLevelMouseProc = OnLowLevelMouseEvent;
            _settings.Normalize();
            ApplyVisualEffectsPreference();
            _mediaFrameServer = new MediaFrameServer(_settings.MediaCaptureToken);
            _mediaFrameServer.FrameReceived += OnMediaFrameReceived;
            Width = _settings.CompactWidth;
            Height = CompactH;
            Top = _settings.TopMargin;
            Left = CalculateLeft(_settings.CompactWidth);
            Glass.Opacity = 1.0;
            Topmost = true;
            _notificationPopupTimer.Interval = TimeSpan.FromSeconds(_settings.NotificationDurationSeconds);
            Microsoft.Win32.SystemEvents.SessionSwitch += OnSessionSwitch;
            SizeChanged += (s, e) =>
            {
                UpdateRootClip();
            };
            UpdateRootClip();

            SourceInitialized += OnSourceInitialized;
            Loaded += async (s, e) =>
            {
                try
                {
                    RepositionIslandOnMonitor();
                    CheckStartupStatus();
                    _powerService.Initialize(this, _settings);
                    _powerService.PowerEventOccurred += OnPowerEventOccurred;
                    _powerService.BatterySaverChanged += OnBatterySaverChanged;

                    var initialPower = _powerService.GetCurrentStatus();
                    _hasBattery = initialPower.HasBattery;
                    _isCharging = initialPower.IsCharging;
                    _batteryPercent = initialPower.Percent;
                    _lastPowerEventInfo = initialPower;
                    UpdateCompactActivity();

                    _trayIcon.Initialize(this, "Glass Island");
                    _trayIcon.RightClicked += () => Dispatcher.InvokeAsync(OpenContextMenuAtCursor);
                    _trayIcon.LeftClicked += () => Dispatcher.InvokeAsync(ToggleIslandVisibility);
                    _trayIcon.DoubleClicked += () => Dispatcher.InvokeAsync(ToggleIslandVisibility);

                    RegisterConfiguredHotkeys(false);

                    if (_settings.DebugStatsLog)
                    {
                        _statsLogTimer.Tick += (s, e) => LogDiagnostics();
                        _statsLogTimer.Start();
                    }

                    await InitMediaAsync();
                    try
                    {
                        _mediaFrameServer.Start();
                    }
                    catch (Exception ex)
                    {
                        Debug.WriteLine($"Starting the local media frame receiver failed: {ex}");
                        MessageBox.Show(this,
                            $"The live video background receiver could not start. The animated thumbnail will still work.\n\n{ex.Message}",
                            "Live video unavailable", MessageBoxButton.OK, MessageBoxImage.Warning);
                    }
                    InitializeAppNotifications();
                    InitAudioEndpoint();
                    InitNetworkMonitoring();
                    InitBluetoothMonitoring();
                    _clockTimer.Start();
                    _idleCheckTimer.Tick += (s, e) => CheckIdleMemoryOptimization();
                    _idleCheckTimer.Start();

                    _autoHideAppTimer.Tick += (s, e) => UpdateForegroundVisibility();
                    _appAutoHideDeadlineUtc = DateTime.UtcNow.AddSeconds(3);
                    _autoHideAppTimer.Start();
                    _edgeRevealTimer.Start();
                    UpdateForegroundVisibility();
                    _foregroundTimer.Start();
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"Glass Island initialization failed: {ex}");
                }
            };

            _collapseTimer.Tick += (s, e) =>
            {
                _collapseTimer.Stop();
                if (_currentState == IslandState.Expanded && IsCursorOverIsland())
                {
                    ScheduleCollapse(1500);
                    return;
                }

                _isNotificationPopupActive = false;
                ResetAlertDecorations();

                if (_prePowerBannerState == IslandState.Expanded)
                {
                    _prePowerBannerState = IslandState.Compact;
                    SwitchState(IslandState.Expanded);
                }
                else
                {
                    SwitchState(IslandState.Compact);
                }

                _appAutoHideDeadlineUtc = DateTime.UtcNow.AddSeconds(3);
                UpdateForegroundVisibility();
            };
            _progressTimer.Tick += (s, e) => { try { UpdateProgress(); } catch { } };
            _beatVisualTimer.Tick += (s, e) => UpdateBeatVisual();
            _welcomeIntroTimer.Tick += (s, e) =>
            {
                _welcomeIntroTimer.Stop();
                if (_currentState == IslandState.Compact &&
                    CompactEyes.IsVisible &&
                    _settings.ShowWelcomeNote &&
                    !_hasShownWelcomeNote)
                {
                    _hasShownWelcomeNote = true;
                    ShowWelcomeNote();
                }
            };
            _welcomeNoteTimer.Tick += (s, e) => HideWelcomeNote();
            _playbackFeedbackTimer.Tick += (s, e) => HidePlaybackFeedback();
            _volumeAlertTimer.Tick += (s, e) =>
            {
                _volumeAlertTimer.Stop();
                if (VolumeHudLayout?.Visibility == Visibility.Visible && _currentState == IslandState.Alert)
                {
                    UpdateVolumeHud(_pendingVolumePercent, _pendingVolumeMuted);
                    ScheduleCollapse(1800);
                }
                else
                {
                    ShowVolumeAlert(_pendingVolumePercent, _pendingVolumeMuted);
                }
            };
            _clockTimer.Tick += async (s, e) =>
            {
                if (_clockPollInProgress)
                    return;

                _clockPollInProgress = true;
                bool gateAcquired = false;
                try
                {
                    await _clockAutomationGate.WaitAsync();
                    gateAcquired = true;
                    ApplyClockState(await Task.Run(ReadClockState));
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"Clock activity poll failed: {ex}");
                }
                finally
                {
                    if (gateAcquired)
                        _clockAutomationGate.Release();
                    _clockPollInProgress = false;
                }
            };
            _clockDisplayTimer.Tick += (s, e) => UpdateClockPageDisplay();
            _foregroundTimer.Tick += (s, e) => UpdateForegroundVisibility();
            _edgeRevealTimer.Tick += (s, e) => CheckEdgeRevealTimeout();
            _realVideoFrameExpiryTimer.Tick += (s, e) => UpdateThumbnailCanvas();
            _notificationExpiryTimer.Tick += (s, e) =>
            {
                _notificationExpiryTimer.Stop();
                _activeNotification = null;
                _notificationPopupTimer.Stop();
                _isNotificationPopupActive = false;
                UpdateCompactActivity();
                UpdateExpandedActivity();
                UpdateForegroundVisibility();
            };
            _notificationPopupTimer.Tick += (s, e) =>
            {
                if (Root.IsMouseOver || Root.ContextMenu?.IsOpen == true)
                {
                    _notificationPopupTimer.Interval =
                        TimeSpan.FromSeconds(_settings.NotificationDurationSeconds);
                    _notificationPopupTimer.Start();
                    return;
                }

                _notificationPopupTimer.Stop();
                _isNotificationPopupActive = false;
                UpdateForegroundVisibility();

                if (_notificationQueue.Count > 0)
                {
                    var next = _notificationQueue.Dequeue();
                    var resumeTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
                    resumeTimer.Tick += (s2, e2) =>
                    {
                        resumeTimer.Stop();
                        ShowAppNotification(next);
                    };
                    resumeTimer.Start();
                }
            };

            Closed += (s, e) =>
            {
                try { File.WriteAllText("e:\\GlassIsland\\closed.log", "Closed event at " + DateTime.Now + "\n" + new StackTrace().ToString()); } catch { }
                _collapseTimer.Stop();
                _progressTimer.Stop();
                _beatVisualTimer.Stop();
                _welcomeIntroTimer.Stop();
                _welcomeNoteTimer.Stop();
                _playbackFeedbackTimer.Stop();
                _volumeAlertTimer.Stop();
                _statsLogTimer.Stop();
                _clockTimer.Stop();
                _clockDisplayTimer.Stop();
                _idleCheckTimer.Stop();
                _foregroundTimer.Stop();
                _edgeRevealTimer.Stop();
                _realVideoFrameExpiryTimer.Stop();
                _notificationExpiryTimer.Stop();
                _notificationPopupTimer.Stop();
                StopBeatCapture();
                _powerService.Dispose();
                _trayIcon.Dispose();
                SystemWindowHelper.UnregisterDefaultHotkeys(new WindowInteropHelper(this).Handle);
                _mediaFrameServer?.Dispose();
                if (_mouseHook != IntPtr.Zero)
                {
                    UnhookWindowsHookEx(_mouseHook);
                    _mouseHook = IntPtr.Zero;
                }
                _appNotificationListener.Dispose();
                if (_session != null)
                {
                    _session.MediaPropertiesChanged -= OnMediaChanged;
                    _session.PlaybackInfoChanged -= OnPlaybackChanged;
                }
            };
        }

        protected override void OnClosed(EventArgs e)
        {
            try { Microsoft.Win32.SystemEvents.SessionSwitch -= OnSessionSwitch; } catch { }
            try { File.WriteAllText("e:\\GlassIsland\\closed.log", "OnClosed at " + DateTime.Now + "\n" + new StackTrace().ToString()); } catch { }
            base.OnClosed(e);
        }

        // ================= Win32 Window Setup =================

        void OnSourceInitialized(object sender, EventArgs e)
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            HwndSource source = HwndSource.FromHwnd(hwnd);
            source.CompositionTarget.BackgroundColor = Colors.Transparent;
            int ex = GetWindowLong(hwnd, GWL_EXSTYLE);
            SetWindowLong(hwnd, GWL_EXSTYLE, ex | WS_EX_TOOLWINDOW);
            source.AddHook(MainWindow_WndProc);
            _mouseHook = SetWindowsHookEx(WH_MOUSE_LL, _lowLevelMouseProc, IntPtr.Zero, 0);
            if (_mouseHook == IntPtr.Zero)
            {
                int error = Marshal.GetLastWin32Error();
                MessageBox.Show(this,
                    $"Glass Island could not register the top-edge click gesture (Windows error {error}).",
                    "Glass Island", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        IntPtr MainWindow_WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == TrayIconHelper.WM_TRAYICON)
            {
                _trayIcon.ProcessTrayMessage(lParam.ToInt32());
                handled = true;
            }
            else if (msg == 0x0312) // WM_HOTKEY
            {
                int id = wParam.ToInt32();
                if (id == SystemWindowHelper.HOTKEY_ID_TOGGLE)
                {
                    ToggleIslandVisibility();
                    handled = true;
                }
                else if (id == SystemWindowHelper.HOTKEY_ID_DND)
                {
                    ToggleDoNotDisturb();
                    handled = true;
                }
            }
            else if (msg == 0x007E || msg == 0x02E0) // WM_DISPLAYCHANGE or WM_DPICHANGED
            {
                Dispatcher.InvokeAsync(RepositionIslandOnMonitor);
            }
            return IntPtr.Zero;
        }

        void OpenContextMenuAtCursor()
        {
            if (Root?.ContextMenu != null)
            {
                Root.ContextMenu.Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint;
                Root.ContextMenu.IsOpen = true;
            }
        }

        void ToggleIslandVisibility()
        {
            if (_isAutoHidden || !IsVisible)
                ShowIsland();
            else
                HideIsland();
        }

        void ToggleDoNotDisturb()
        {
            _settings.DoNotDisturb = !_settings.DoNotDisturb;
            try
            {
                SettingsStore.Save(_settings);
            }
            catch (Exception ex)
            {
                _settings.DoNotDisturb = !_settings.DoNotDisturb;
                if (MenuDnd != null)
                    MenuDnd.IsChecked = _settings.DoNotDisturb;
                MessageBox.Show(this, $"Do Not Disturb could not be saved.\n\n{ex.Message}",
                    "Settings save failed", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            if (MenuDnd != null) MenuDnd.IsChecked = _settings.DoNotDisturb;
            ShowStatusAlert("Do Not Disturb",
                _settings.DoNotDisturb ? "Banners and alerts silenced" : "Alerts enabled",
                "\uE708",
                _settings.DoNotDisturb ? "#208E8E93" : "#2030D158",
                _settings.DoNotDisturb ? "ON" : "OFF",
                _settings.DoNotDisturb ? "#8E8E93" : "#30D158", 2200);
        }

        public struct WorkAreaDip
        {
            public double Left;
            public double Top;
            public double Width;
            public double Height;
            public double Right => Left + Width;
            public double Bottom => Top + Height;
        }

        WorkAreaDip GetSelectedMonitorWorkArea()
        {
            int idx = _settings.TargetMonitorIndex;
            var monitors = SystemWindowHelper.GetMonitors();

            // When targeting primary monitor (idx == 0 or fallback), SystemParameters.WorkArea is natively in WPF DIPs
            if (idx == 0 || monitors == null || monitors.Count == 0 || idx >= monitors.Count)
            {
                var wa = SystemParameters.WorkArea;
                return new WorkAreaDip
                {
                    Left = wa.Left,
                    Top = wa.Top,
                    Width = wa.Width,
                    Height = wa.Height
                };
            }

            // For secondary monitors: convert Win32 physical coordinates to WPF DIPs using monitor scale
            double scaleX = 1.0;
            double scaleY = 1.0;
            try
            {
                var dpi = VisualTreeHelper.GetDpi(this);
                if (dpi.DpiScaleX > 0) scaleX = dpi.DpiScaleX;
                if (dpi.DpiScaleY > 0) scaleY = dpi.DpiScaleY;
            }
            catch { }

            var m = monitors[idx];
            return new WorkAreaDip
            {
                Left = m.rcWork.Left / scaleX,
                Top = m.rcWork.Top / scaleY,
                Width = (m.rcWork.Right - m.rcWork.Left) / scaleX,
                Height = (m.rcWork.Bottom - m.rcWork.Top) / scaleY
            };
        }

        void RepositionIslandOnMonitor()
        {
            var work = GetSelectedMonitorWorkArea();
            double curWidth = ActualWidth > 0 ? ActualWidth : _settings.CompactWidth;
            double left;
            if (_settings.Position == "Left")
                left = work.Left + 24;
            else if (_settings.Position == "Right")
                left = work.Right - curWidth - 24;
            else
                left = work.Left + (work.Width - curWidth) / 2.0;

            Left = left;
            if (_isAutoHidden)
            {
                Top = work.Top - (ActualHeight > 0 ? ActualHeight : CompactH) - 14;
            }
            else
            {
                Top = work.Top + _settings.TopMargin;
            }
        }

        bool IsBatterySaverActive()
        {
            if (_settings.BatterySaverMode == "On") return true;
            if (_settings.BatterySaverMode == "Off") return false;

            var status = _powerService.GetCurrentStatus();
            if (status.IsBatterySaver) return true;
            if (!status.IsCharging && status.Percent <= _settings.LowBatteryThreshold) return true;

            return false;
        }

        void LogDiagnostics()
        {
            try
            {
                using var proc = Process.GetCurrentProcess();
                long memMb = proc.WorkingSet64 / (1024 * 1024);
                string line = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] Memory: {memMb}MB | State: {_currentState} | BeatCapturing: {(_beatDetector != null)} | BatterySaver: {IsBatterySaverActive()} | Fullscreen: {SystemWindowHelper.IsExclusiveFullscreenRunning()}";
                File.AppendAllText(Path.Combine(AppContext.BaseDirectory, "app.log"), line + Environment.NewLine);
            }
            catch { }
        }

        void UpdateRootClip()
        {
            if (Root == null || ActualWidth <= 0 || ActualHeight <= 0)
                return;

            double radius = (_isFaceIdActive && _currentState == IslandState.Alert)
                ? 36
                : Math.Min(ActualHeight / 2, 48);
            Glass.CornerRadius = new CornerRadius(radius);
            GlassHighlight.CornerRadius = new CornerRadius(Math.Max(0, radius - 1));
            if (GlassSheen != null)
                GlassSheen.CornerRadius = new CornerRadius(Math.Max(0, radius - 2), Math.Max(0, radius - 2), Math.Max(0, radius / 2.5), Math.Max(0, radius / 2.5));

            double innerRadius = Math.Max(0, radius - 2);
            double pillW = _dualIslandActive ? Math.Max(0, ActualWidth - 46) : ActualWidth;
            double contentW = Math.Max(0, pillW - 4);
            double contentH = Math.Max(0, ActualHeight - 4);

            ThumbnailCanvas.CornerRadius = new CornerRadius(innerRadius);
            ThumbnailCanvas.Clip = new RectangleGeometry(new Rect(0, 0, contentW, contentH), innerRadius, innerRadius);

            AlbumGlow.CornerRadius = new CornerRadius(innerRadius);
            AlbumGlow.Clip = new RectangleGeometry(new Rect(0, 0, contentW, contentH), innerRadius, innerRadius);

            AlbumGlowSecondary.CornerRadius = new CornerRadius(innerRadius);
            AlbumGlowSecondary.Clip = new RectangleGeometry(new Rect(0, 0, contentW, contentH), innerRadius, innerRadius);

            if (BeatGlowHalo != null)
            {
                BeatGlowHalo.CornerRadius = new CornerRadius(radius);
                BeatGlowHalo.Clip = new RectangleGeometry(new Rect(0, 0, pillW, ActualHeight), radius, radius);
            }

            Root.Clip = _dualIslandActive
                ? null
                : new RectangleGeometry(new Rect(0, 0, ActualWidth, ActualHeight), radius, radius);
        }

        bool IsCursorOverIsland()
        {
            if (_isAutoHidden || !IsVisible)
                return false;

            try
            {
                var hwnd = new WindowInteropHelper(this).Handle;
                if (hwnd != IntPtr.Zero && GetWindowRect(hwnd, out NativeRect rect) && GetCursorPos(out NativePoint pt))
                {
                    // Allow a 4px buffer around island
                    if (pt.X >= rect.Left - 4 && pt.X <= rect.Right + 4 &&
                        pt.Y >= rect.Top - 4 && pt.Y <= rect.Bottom + 4)
                    {
                        return true;
                    }
                }
            }
            catch { }

            return false;
        }

        void UpdateForegroundVisibility()
        {
            IntPtr foreground = GetForegroundWindow();
            TrackMediaSourceWindow(foreground);

            // Check exclusive fullscreen game or presentation
            if (_settings.HideOnFullscreen && SystemWindowHelper.IsExclusiveFullscreenRunning())
            {
                // Always allow incoming notifications, popups, and critical battery warnings over fullscreen
                bool allowAlertOverride = _currentState == IslandState.Alert ||
                                          _isNotificationPopupActive ||
                                          (_lastPowerEventInfo?.EventType == PowerEventType.CriticalBattery && _settings.CriticalOverFullscreen);

                if (!allowAlertOverride)
                {
                    if (!_isAutoHidden)
                    {
                        HideIsland();
                    }
                    return;
                }
            }

            bool isHome = IsDesktopOrHomeScreen(foreground);

            if (isHome)
            {
                // On desktop: keep island visible at its resting position
                _edgeRevealSession = false;
                _appAutoHideDeadlineUtc = DateTime.UtcNow.AddSeconds(3);

                if (_isAutoHidden)
                {
                    ShowIsland();
                }
                else
                {
                    EnsureIslandTopmost();
                }
                return;
            }

            // In apps / browsers (Brave, VS Code, Chrome, etc.):
            if (!_settings.AutoHideWhenAppActive)
            {
                if (_isAutoHidden)
                    ShowIsland();
                else
                    EnsureIslandTopmost();
                return;
            }

            // An alert (notification banner, low battery warning) is active
            bool isAlert = _currentState == IslandState.Alert || _isNotificationPopupActive;
            if (isAlert)
            {
                _appAutoHideDeadlineUtc = DateTime.UtcNow.AddSeconds(3);
                if (_isAutoHidden)
                    ShowIsland();
                else
                    EnsureIslandTopmost();
                return;
            }

            // User is actively hovering or interacting with the island
            bool isHovered = IsCursorOverIsland() || (Root.ContextMenu?.IsOpen == true);
            if (isHovered)
            {
                _appAutoHideDeadlineUtc = DateTime.UtcNow.AddSeconds(3);
                if (_isAutoHidden)
                    ShowIsland();
                else
                    EnsureIslandTopmost();
                return;
            }

            // In an app, not hovering, not alert:
            DateTime now = DateTime.UtcNow;
            if (now < _appAutoHideDeadlineUtc)
            {
                // Still within the 3-second grace window
                if (_isAutoHidden)
                    ShowIsland();
                else
                    EnsureIslandTopmost();
                return;
            }

            // Inactivity elapsed: HIDE under the top screen edge!
            _edgeRevealSession = false;
            if (_currentState == IslandState.Expanded)
            {
                SwitchState(IslandState.Compact, animMs: 150);
            }

            if (!_isAutoHidden)
            {
                HideIsland();
            }
        }

        bool IsDesktopOrHomeScreen(IntPtr foreground)
        {
            if (foreground == IntPtr.Zero)
                return false;

            IntPtr thisHwnd = IntPtr.Zero;
            try { thisHwnd = new WindowInteropHelper(this).Handle; } catch { }
            if (thisHwnd != IntPtr.Zero && foreground == thisHwnd)
                return false;

            GetWindowThreadProcessId(foreground, out uint pid);
            if (pid == (uint)Environment.ProcessId)
                return false;

            if (foreground == GetShellWindow())
                return true;

            var className = new StringBuilder(64);
            if (GetClassName(foreground, className, className.Capacity) == 0)
                return false;

            string cls = className.ToString();

            // Explicit desktop shell window classes (Desktop background, wallpaper, taskbars)
            if (cls == "Progman" ||
                cls == "WorkerW" ||
                cls == "Shell_TrayWnd" ||
                cls == "Shell_SecondaryTrayWnd")
            {
                return true;
            }

            // Windows 10/11 Start menu or Task View
            if (cls == "Windows.UI.Core.CoreWindow" || cls == "ImmersiveLauncher")
            {
                var title = new StringBuilder(64);
                GetWindowText(foreground, title, title.Capacity);
                string t = title.ToString();
                if (string.IsNullOrEmpty(t) || t == "Start" || t == "Search" || t == "Task View" || t == "Action center")
                    return true;
            }

            return false;
        }

        void TrackMediaSourceWindow(IntPtr foreground)
        {
            string processName = GetMediaSourceProcessName(_mediaSourceAppUserModelId);
            if (string.IsNullOrEmpty(processName) || foreground == IntPtr.Zero)
                return;

            GetWindowThreadProcessId(foreground, out uint processId);
            try
            {
                using (Process process = Process.GetProcessById((int)processId))
                {
                    if (string.Equals(process.ProcessName, processName,
                            StringComparison.OrdinalIgnoreCase))
                        _revealedAppWindow = foreground;
                }
            }
            catch (ArgumentException)
            {
            }
        }

        static string GetMediaSourceProcessName(string appUserModelId)
        {
            if (string.IsNullOrWhiteSpace(appUserModelId))
                return null;

            if (appUserModelId.IndexOf("Brave", StringComparison.OrdinalIgnoreCase) >= 0 ||
                appUserModelId.IndexOf("BraveSoftware", StringComparison.OrdinalIgnoreCase) >= 0)
                return "brave";
            if (appUserModelId.IndexOf("Chrome", StringComparison.OrdinalIgnoreCase) >= 0)
                return "chrome";
            if (appUserModelId.IndexOf("Edge", StringComparison.OrdinalIgnoreCase) >= 0)
                return "msedge";
            if (appUserModelId.IndexOf("Firefox", StringComparison.OrdinalIgnoreCase) >= 0)
                return "firefox";
            return null;
        }

        IntPtr FindMediaSourceWindow()
        {
            string processName = GetMediaSourceProcessName(_mediaSourceAppUserModelId);
            if (string.IsNullOrEmpty(processName))
                return IntPtr.Zero;

            var processIds = new HashSet<uint>();
            IntPtr result = IntPtr.Zero;
            try
            {
                foreach (Process process in Process.GetProcessesByName(processName))
                {
                    using (process)
                    {
                        processIds.Add((uint)process.Id);
                    }
                }
            }
            catch (Exception ex) when (ex is InvalidOperationException || ex is System.ComponentModel.Win32Exception)
            {
                Debug.WriteLine($"Finding the media source window failed: {ex}");
            }

            EnumWindows((window, data) =>
            {
                if (!IsWindowVisible(window))
                    return true;

                GetWindowThreadProcessId(window, out uint processId);
                if (!processIds.Contains(processId))
                    return true;

                result = window;
                return false;
            }, IntPtr.Zero);
            if (result != IntPtr.Zero)
                return result;

            try
            {
                foreach (Process process in Process.GetProcessesByName(processName))
                {
                    using (process)
                    {
                        IntPtr window = process.MainWindowHandle;
                        if (window != IntPtr.Zero && IsWindow(window))
                            return window;
                    }
                }
            }
            catch (Exception ex) when (ex is InvalidOperationException || ex is System.ComponentModel.Win32Exception)
            {
                Debug.WriteLine($"Reading the media source window failed: {ex}");
            }

            return result;
        }

        bool ActivateMediaSourceApp()
        {
            TrackMediaSourceWindow(GetForegroundWindow());
            IntPtr targetWindow = _revealedAppWindow;
            if (targetWindow == IntPtr.Zero || !IsWindow(targetWindow))
                targetWindow = FindMediaSourceWindow();

            if (targetWindow != IntPtr.Zero && IsWindow(targetWindow))
            {
                uint targetThreadId = GetWindowThreadProcessId(targetWindow, out uint processId);
                uint currentThreadId = GetCurrentThreadId();
                AllowSetForegroundWindow(processId);
                _revealedAppWindow = targetWindow;
                bool threadsAttached = targetThreadId != 0 &&
                                       targetThreadId != currentThreadId &&
                                       AttachThreadInput(currentThreadId, targetThreadId, true);
                try
                {
                    ShowWindow(targetWindow, SW_RESTORE);
                    BringWindowToTop(targetWindow);
                    SetActiveWindow(targetWindow);
                    if (SetForegroundWindow(targetWindow))
                        return true;
                }
                finally
                {
                    if (threadsAttached)
                        AttachThreadInput(currentThreadId, targetThreadId, false);
                }
            }

            string processName = GetMediaSourceProcessName(_mediaSourceAppUserModelId);
            if (string.IsNullOrEmpty(processName))
                return false;

            foreach (Process process in Process.GetProcessesByName(processName))
            {
                using (process)
                {
                    try
                    {
                        string executablePath = process.MainModule?.FileName;
                        if (string.IsNullOrWhiteSpace(executablePath))
                            continue;

                        Process.Start(new ProcessStartInfo(executablePath)
                        {
                            UseShellExecute = true
                        });
                        return true;
                    }
                    catch (Exception ex) when (ex is InvalidOperationException ||
                                               ex is System.ComponentModel.Win32Exception)
                    {
                        Debug.WriteLine($"Launching media source process failed: {ex}");
                    }
                }
            }

            return false;
        }

        static void LaunchNotificationApp(IslandNotification notification)
        {
            if (notification == null) return;

            // 1. Bring existing running window instantly to the foreground!
            if (TryBringNotificationAppToForeground(notification))
                return;

            // 2. Try protocol activation for messaging and social apps
            if (TryLaunchProtocolForNotification(notification))
                return;

            // 3. Try AppUserModelId via shell:AppsFolder
            if (!string.IsNullOrWhiteSpace(notification.AppUserModelId))
            {
                try
                {
                    Process.Start(new ProcessStartInfo("explorer.exe",
                        $"shell:AppsFolder\\{notification.AppUserModelId}")
                    {
                        UseShellExecute = true
                    });
                    return;
                }
                catch (Exception ex) when (ex is InvalidOperationException ||
                                           ex is System.ComponentModel.Win32Exception)
                {
                    Debug.WriteLine($"Launching notification app by identity failed: {ex}");
                }
            }

            // 4. Try Start Menu App Catalog
            List<AppShortcut> apps = ShortcutCatalog.Load(Array.Empty<string>());
            AppShortcut app = apps.FirstOrDefault(item =>
                string.Equals(item.Name, notification.AppName, StringComparison.OrdinalIgnoreCase));
            if (app == null && !string.IsNullOrWhiteSpace(notification.AppName) &&
                notification.AppName != "Notification")
            {
                app = apps.FirstOrDefault(item =>
                    item.Name.IndexOf(notification.AppName, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    notification.AppName.IndexOf(item.Name, StringComparison.OrdinalIgnoreCase) >= 0);
            }
            if (app != null)
            {
                Process.Start(new ProcessStartInfo(app.Path.StartsWith("shell:", StringComparison.OrdinalIgnoreCase)
                        ? "explorer.exe"
                        : app.Path,
                    app.Path.StartsWith("shell:", StringComparison.OrdinalIgnoreCase) ? app.Path : "")
                {
                    UseShellExecute = true
                });
                return;
            }

            // 5. Final fallback
            try
            {
                Process.Start(new ProcessStartInfo(notification.AppName) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Fallback app launch failed: {ex}");
                throw new InvalidOperationException($"Could not open {notification.AppName}.");
            }
        }

        static bool TryLaunchProtocolForNotification(IslandNotification notification)
        {
            string name = (notification.AppName ?? "").Trim().ToLowerInvariant();
            string protocol = null;

            if (name.Contains("whatsapp")) protocol = "whatsapp:";
            else if (name.Contains("telegram")) protocol = "tg:";
            else if (name.Contains("discord")) protocol = "discord:";
            else if (name.Contains("team")) protocol = "msteams:";
            else if (name.Contains("slack")) protocol = "slack:";
            else if (name.Contains("phone") || name.Contains("message")) protocol = "ms-phone:";
            else if (name.Contains("skype")) protocol = "skype:";
            else if (name.Contains("spotify")) protocol = "spotify:";

            if (!string.IsNullOrEmpty(protocol))
            {
                try
                {
                    Process.Start(new ProcessStartInfo(protocol) { UseShellExecute = true });
                    return true;
                }
                catch { }
            }
            return false;
        }

        static bool TryBringNotificationAppToForeground(IslandNotification notification)
        {
            var candidates = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (!string.IsNullOrWhiteSpace(notification.AppName))
            {
                string name = notification.AppName.Trim();
                candidates.Add(name);
                candidates.Add(name.Replace(" ", ""));

                if (name.IndexOf("whatsapp", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    candidates.Add("WhatsApp");
                    candidates.Add("WhatsApp.Root");
                }
                else if (name.IndexOf("telegram", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    candidates.Add("Telegram");
                }
                else if (name.IndexOf("discord", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    candidates.Add("Discord");
                }
                else if (name.IndexOf("team", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    candidates.Add("ms-teams");
                    candidates.Add("Teams");
                }
                else if (name.IndexOf("slack", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    candidates.Add("slack");
                }
                else if (name.IndexOf("outlook", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    candidates.Add("OUTLOOK");
                    candidates.Add("olk");
                }
                else if (name.IndexOf("phone", StringComparison.OrdinalIgnoreCase) >= 0 ||
                         name.IndexOf("message", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    candidates.Add("PhoneExperienceHost");
                    candidates.Add("YourPhone");
                }
                else if (name.IndexOf("chrome", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    candidates.Add("chrome");
                }
                else if (name.IndexOf("edge", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    candidates.Add("msedge");
                }
            }

            if (!string.IsNullOrWhiteSpace(notification.AppUserModelId))
            {
                string aumid = notification.AppUserModelId;
                if (aumid.IndexOf("WhatsApp", StringComparison.OrdinalIgnoreCase) >= 0) candidates.Add("WhatsApp");
                if (aumid.IndexOf("Telegram", StringComparison.OrdinalIgnoreCase) >= 0) candidates.Add("Telegram");
                if (aumid.IndexOf("Discord", StringComparison.OrdinalIgnoreCase) >= 0) candidates.Add("Discord");
                if (aumid.IndexOf("Teams", StringComparison.OrdinalIgnoreCase) >= 0) { candidates.Add("ms-teams"); candidates.Add("Teams"); }
                if (aumid.IndexOf("YourPhone", StringComparison.OrdinalIgnoreCase) >= 0) candidates.Add("PhoneExperienceHost");
            }

            foreach (string procName in candidates)
            {
                try
                {
                    foreach (Process p in Process.GetProcessesByName(procName))
                    {
                        using (p)
                        {
                            IntPtr hwnd = p.MainWindowHandle;
                            if (hwnd != IntPtr.Zero && IsWindow(hwnd))
                            {
                                if (BringHwndToForeground(hwnd))
                                    return true;
                            }
                        }
                    }
                }
                catch { }
            }

            IntPtr foundHwnd = IntPtr.Zero;
            EnumWindows((hwnd, lParam) =>
            {
                if (!IsWindowVisible(hwnd)) return true;
                var sb = new StringBuilder(256);
                GetWindowText(hwnd, sb, sb.Capacity);
                string title = sb.ToString();
                if (!string.IsNullOrWhiteSpace(title))
                {
                    foreach (string procName in candidates)
                    {
                        if (title.IndexOf(procName, StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            foundHwnd = hwnd;
                            return false;
                        }
                    }
                }
                return true;
            }, IntPtr.Zero);

            if (foundHwnd != IntPtr.Zero && IsWindow(foundHwnd))
            {
                if (BringHwndToForeground(foundHwnd))
                    return true;
            }

            return false;
        }

        static bool BringHwndToForeground(IntPtr targetWindow)
        {
            uint targetThreadId = GetWindowThreadProcessId(targetWindow, out uint processId);
            uint currentThreadId = GetCurrentThreadId();
            AllowSetForegroundWindow(processId);
            bool threadsAttached = targetThreadId != 0 &&
                                   targetThreadId != currentThreadId &&
                                   AttachThreadInput(currentThreadId, targetThreadId, true);
            try
            {
                ShowWindow(targetWindow, SW_RESTORE);
                BringWindowToTop(targetWindow);
                SetActiveWindow(targetWindow);
                return SetForegroundWindow(targetWindow);
            }
            finally
            {
                if (threadsAttached)
                    AttachThreadInput(currentThreadId, targetThreadId, false);
            }
        }

        IntPtr OnLowLevelMouseEvent(int code, IntPtr message, IntPtr data)
        {
            try
            {
                if (code >= 0)
                {
                    int msg = message.ToInt32();
                    if ((msg == WM_LBUTTONDOWN || msg == WM_MOUSEMOVE) &&
                        GetCursorPos(out NativePoint cursor) && IsCursorInRevealZone(cursor))
                    {
                        Dispatcher.BeginInvoke(new Action(RevealIslandFromTopClick));
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Top-edge mouse handling failed: {ex}");
            }

            return CallNextHookEx(_mouseHook, code, message, data);
        }

        void RevealIslandFromTopClick()
        {
            WakeFromIdle();
            _edgeRevealSession = true;
            _appAutoHideDeadlineUtc = DateTime.UtcNow.AddSeconds(3);

            if (_isAutoHidden || !IsVisible)
                ShowIsland();
            else
                EnsureIslandTopmost();

            if (_activeNotification != null)
                PresentAppNotification(_activeNotification);
        }

        void CheckEdgeRevealTimeout()
        {
            UpdateForegroundVisibility();
        }

        void EnsureIslandTopmost()
        {
            if (!IsVisible)
                return;

            Topmost = true;
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            SetWindowPos(hwnd, HWND_TOPMOST, 0, 0, 0, 0,
                SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_NOOWNERZORDER);
        }

        bool IsCursorInRevealZone(NativePoint cursor)
        {
            _cursorForMonitorCheck = cursor;
            _cursorInRevealZone = false;
            EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, _monitorEnumProc, IntPtr.Zero);
            return _cursorInRevealZone;
        }

        bool CheckMonitorRevealZone(IntPtr monitor, IntPtr hdc, ref NativeRect monitorBounds, IntPtr data)
        {
            int centerX = monitorBounds.Left + (monitorBounds.Right - monitorBounds.Left) / 2;
            int zoneHalfWidth = Math.Max(120, (int)(ActualWidth > 0 ? ActualWidth / 2 + 25 : 120));
            // Only trigger edge reveal when cursor bumps the very top notch ceiling (top 4px)
            if (_cursorForMonitorCheck.Y >= monitorBounds.Top &&
                _cursorForMonitorCheck.Y <= monitorBounds.Top + 4 &&
                Math.Abs(_cursorForMonitorCheck.X - centerX) <= zoneHalfWidth)
            {
                _cursorInRevealZone = true;
                return false;
            }

            return true;
        }

        void SetClickThrough(bool clickThrough)
        {
            try
            {
                var hwnd = new WindowInteropHelper(this).Handle;
                if (hwnd != IntPtr.Zero)
                {
                    int ex = GetWindowLong(hwnd, GWL_EXSTYLE);
                    if (clickThrough)
                        SetWindowLong(hwnd, GWL_EXSTYLE, ex | 0x00000020);
                    else
                        SetWindowLong(hwnd, GWL_EXSTYLE, ex & ~0x00000020);
                }
            }
            catch { }
        }

        void HideIsland()
        {
            if (_isAutoHidden)
                return;

            _isAutoHidden = true;
            _edgeRevealSession = false;
            _edgeRevealTimer.Stop();
            _collapseTimer.Stop();
            _autoHideAppTimer.Stop();
            StopPillMotion();

            // Set WS_EX_TRANSPARENT (0x20) so hidden island is click-through
            SetClickThrough(true);

            var work = GetSelectedMonitorWorkArea();
            double targetTop = work.Top - (ActualHeight > 0 ? ActualHeight : CompactH) - 14;

            if (_settings.ReducedMotion)
            {
                BeginAnimation(TopProperty, null);
                BeginAnimation(OpacityProperty, null);
                Top = targetTop;
                Opacity = 0;
                SwitchState(IslandState.Compact, animMs: 0);
                UpdateChargingLineAnimation();
                UpdateIdleEyesAnimation();
            }
            else
            {
                var slideUp = new DoubleAnimation(targetTop, TimeSpan.FromMilliseconds(260))
                {
                    EasingFunction = new QuarticEase { EasingMode = EasingMode.EaseIn }
                };
                var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(200))
                {
                    EasingFunction = new QuarticEase { EasingMode = EasingMode.EaseIn }
                };
                slideUp.Completed += (s, e) =>
                {
                    if (_isAutoHidden)
                    {
                        BeginAnimation(TopProperty, null);
                        BeginAnimation(OpacityProperty, null);
                        Top = targetTop;
                        Opacity = 0;
                        SwitchState(IslandState.Compact, animMs: 0);
                        UpdateChargingLineAnimation();
                        UpdateIdleEyesAnimation();
                    }
                };
                BeginAnimation(TopProperty, slideUp);
                BeginAnimation(OpacityProperty, fade);
            }
        }

        void ShowIsland()
        {
            _isAutoHidden = false;

            // Remove WS_EX_TRANSPARENT so island receives clicks
            SetClickThrough(false);

            var work = GetSelectedMonitorWorkArea();
            double targetTop = work.Top + _settings.TopMargin;
            double hiddenTop = work.Top - (ActualHeight > 0 ? ActualHeight : CompactH) - 14;

            if (!IsVisible)
                Show();
            EnsureIslandTopmost();

            if (_settings.ReducedMotion)
            {
                BeginAnimation(TopProperty, null);
                BeginAnimation(OpacityProperty, null);
                Top = targetTop;
                Opacity = 1;
                AnimatePillReveal();
                UpdatePillMotion();
                UpdateChargingLineAnimation();
                UpdateIdleEyesAnimation();
            }
            else
            {
                if (Top < targetTop - 2)
                {
                    Top = hiddenTop;
                }
                var slideDown = new DoubleAnimation(targetTop, TimeSpan.FromMilliseconds(320))
                {
                    EasingFunction = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.25 }
                };
                var fade = new DoubleAnimation(1.0, TimeSpan.FromMilliseconds(220));
                slideDown.Completed += (s, e) =>
                {
                    BeginAnimation(TopProperty, null);
                    BeginAnimation(OpacityProperty, null);
                    Top = targetTop;
                    Opacity = 1.0;
                };
                BeginAnimation(TopProperty, slideDown);
                BeginAnimation(OpacityProperty, fade);
                AnimatePillReveal();
                UpdatePillMotion();
                UpdateChargingLineAnimation();
                UpdateIdleEyesAnimation();
            }

            // If we are in another app and not in alert state, schedule auto-hide in 3 seconds
            IntPtr fg = GetForegroundWindow();
            if (!IsDesktopOrHomeScreen(fg) && _settings.AutoHideWhenAppActive && _currentState != IslandState.Alert && !_isNotificationPopupActive)
            {
                _appAutoHideDeadlineUtc = DateTime.UtcNow.AddSeconds(3);
                _autoHideAppTimer.Stop();
                _autoHideAppTimer.Start();
            }
        }

        // ================= Fluid Spring Morphing Animation =================

        void SwitchState(IslandState state, double customW = 0, double customH = 0, int animMs = 360)
        {
            if (_settings.ReducedMotion && animMs > 0)
                animMs = 0;

            IslandState previousState = _currentState;
            _currentState = state;

            if (state == IslandState.Compact)
            {
                _isNotificationPopupActive = false;
                ResetAlertDecorations();
            }

            double targetW = customW > 0 ? customW :
                (state == IslandState.Expanded
                    ? _settings.ExpandedWidth
                    :
                (state == IslandState.Alert ? 320 :
                (_isPlaying && _clockActivity?.IsRunning == true && !_hasMediaTrack ? CompactSplitW :
                (ShouldShowIdleCharging() ? CompactChargingW : _settings.CompactWidth))));
            double targetH = customH > 0 ? customH :
                (state == IslandState.Expanded
                    ? (_activeNotification?.IsWhatsApp == true && _expandedPage == "notification"
                        ? 195
                        : _settings.ExpandedHeight)
                    :
                (state == IslandState.Alert ? 48 :
                (ShouldShowIdleCharging() ? CompactChargingH :
                CompactWelcomeText.Visibility == Visibility.Visible ? 42 : CompactH)));

            if (_dualIslandActive && state == IslandState.Compact)
            {
                if (SecondaryIslandBubble != null) SecondaryIslandBubble.Visibility = Visibility.Visible;
                if (Glass != null) Glass.Margin = new Thickness(0, 0, 46, 0);
                if (Compact != null) Compact.Margin = new Thickness(0, 0, 46, 0);
                targetW += 46;
            }
            else
            {
                if (SecondaryIslandBubble != null) SecondaryIslandBubble.Visibility = Visibility.Collapsed;
                if (Glass != null) Glass.Margin = new Thickness(0);
                if (Compact != null) Compact.Margin = new Thickness(0);
            }

            double targetLeft = CalculateLeft(targetW);

            if (animMs <= 0)
            {
                BeginAnimation(WidthProperty, null);
                BeginAnimation(HeightProperty, null);
                BeginAnimation(LeftProperty, null);
                Width = targetW;
                Height = targetH;
                Left = targetLeft;
            }
            else
            {
                IEasingFunction ease = _settings.ReducedMotion
                    ? (IEasingFunction)new CubicEase { EasingMode = EasingMode.EaseOut }
                    : new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.16 };
                var dur = TimeSpan.FromMilliseconds(animMs);

                BeginAnimation(WidthProperty, new DoubleAnimation(targetW, dur) { EasingFunction = ease });
                BeginAnimation(HeightProperty, new DoubleAnimation(targetH, dur) { EasingFunction = ease });
                BeginAnimation(LeftProperty, new DoubleAnimation(targetLeft, dur) { EasingFunction = ease });
            }
            UpdateRootClip();

            bool animateContent = animMs > 0 && previousState != state;
            UpdateStateContentVisibility(state, animateContent, animMs);

            Compact.IsHitTestVisible = state == IslandState.Compact;
            Expanded.IsHitTestVisible = state == IslandState.Expanded;
            AlertBanner.IsHitTestVisible = state == IslandState.Alert;

            if (state == IslandState.Expanded) UpdateProgress();
            UpdateExpandedActivity();
            UpdatePillMotion();
            UpdateChargingLineAnimation();
            UpdateIdleEyesAnimation();
            UpdateClockValueAnimation();
            UpdateBeatCapture();
        }

        void UpdateStateContentVisibility(IslandState state, bool animate, int durationMs)
        {
            int transitionVersion = ++_stateTransitionVersion;
            if (!animate)
            {
                Compact.BeginAnimation(UIElement.OpacityProperty, null);
                Expanded.BeginAnimation(UIElement.OpacityProperty, null);
                AlertBanner.BeginAnimation(UIElement.OpacityProperty, null);
                Compact.Visibility = state == IslandState.Compact
                    ? Visibility.Visible
                    : Visibility.Collapsed;
                Expanded.Visibility = state == IslandState.Expanded
                    ? Visibility.Visible
                    : Visibility.Collapsed;
                AlertBanner.Visibility = state == IslandState.Alert
                    ? Visibility.Visible
                    : Visibility.Collapsed;
                Compact.Opacity = state == IslandState.Compact ? 1 : 0;
                Expanded.Opacity = state == IslandState.Expanded ? 1 : 0;
                AlertBanner.Opacity = state == IslandState.Alert ? 1 : 0;
                return;
            }

            // Keep participating layers visible for smooth seamless cross-fading
            Compact.Visibility = Visibility.Visible;
            Expanded.Visibility = Visibility.Visible;
            AlertBanner.Visibility = Visibility.Visible;

            int fadeOutDur = Math.Min(120, durationMs / 2);
            int fadeInDur = Math.Max(160, durationMs - 40);

            AnimateStateLayer(Compact, state == IslandState.Compact ? 1 : 0,
                state == IslandState.Compact ? TimeSpan.FromMilliseconds(30) : TimeSpan.Zero,
                state == IslandState.Compact ? fadeInDur : fadeOutDur, transitionVersion);
            AnimateStateLayer(Expanded, state == IslandState.Expanded ? 1 : 0,
                state == IslandState.Expanded ? TimeSpan.FromMilliseconds(30) : TimeSpan.Zero,
                state == IslandState.Expanded ? fadeInDur : fadeOutDur, transitionVersion);
            AnimateStateLayer(AlertBanner, state == IslandState.Alert ? 1 : 0,
                state == IslandState.Alert ? TimeSpan.FromMilliseconds(30) : TimeSpan.Zero,
                state == IslandState.Alert ? fadeInDur : fadeOutDur, transitionVersion);

            if (state == IslandState.Expanded)
            {
                WakeFromIdle();
                if (_isPlaying && !_progressTimer.IsEnabled)
                    _progressTimer.Start();
                if (_expandedPage == "clock" && _clockActivity != null && !_clockDisplayTimer.IsEnabled)
                    _clockDisplayTimer.Start();
                if ((_settings.MediaBackgroundMode == "AnimatedThumbnail" || _settings.MediaBackgroundMode == "RealVideo") &&
                    _hasMediaTrack && !_realVideoFrameExpiryTimer.IsEnabled)
                    _realVideoFrameExpiryTimer.Start();
            }
            else if (state == IslandState.Alert)
            {
                WakeFromIdle();
            }
            else
            {
                if (!_isPlaying && _progressTimer.IsEnabled)
                    _progressTimer.Stop();
                if (_clockDisplayTimer.IsEnabled)
                    _clockDisplayTimer.Stop();
                if (_realVideoFrameExpiryTimer.IsEnabled)
                    _realVideoFrameExpiryTimer.Stop();
                _lastActiveTimeUtc = DateTime.UtcNow;
            }
        }

        void WakeFromIdle()
        {
            _lastActiveTimeUtc = DateTime.UtcNow;
            _hasTrimmedMemory = false;
            if (_foregroundTimer.Interval.TotalMilliseconds != 60)
                _foregroundTimer.Interval = TimeSpan.FromMilliseconds(60);
        }

        void CheckIdleMemoryOptimization()
        {
            bool isBusy = _isPlaying ||
                          _currentState != IslandState.Compact ||
                          _isNotificationPopupActive ||
                          _activeNotification != null ||
                          _clockActivity?.IsRunning == true ||
                          Root.IsMouseOver ||
                          Root.ContextMenu?.IsOpen == true;

            if (isBusy)
            {
                WakeFromIdle();
                return;
            }

            // When idle for >= 5 seconds in compact mode
            if ((DateTime.UtcNow - _lastActiveTimeUtc).TotalSeconds >= 5)
            {
                // Throttle foreground polling timer from 60ms to 500ms
                if (_foregroundTimer.Interval.TotalMilliseconds < 500)
                    _foregroundTimer.Interval = TimeSpan.FromMilliseconds(500);

                // Stop progress timer if media is not playing or collapsed
                if (_progressTimer.IsEnabled && (!_isPlaying || _currentState != IslandState.Expanded))
                    _progressTimer.Stop();

                // Stop real video frame expiry timer if collapsed
                if (_realVideoFrameExpiryTimer.IsEnabled && _currentState != IslandState.Expanded)
                    _realVideoFrameExpiryTimer.Stop();

                // Stop clock display timer if collapsed or not on clock page
                if (_clockDisplayTimer.IsEnabled && (_currentState != IslandState.Expanded || _expandedPage != "clock"))
                    _clockDisplayTimer.Stop();

                if (!_hasTrimmedMemory)
                {
                    _hasTrimmedMemory = true;
                    try
                    {
                        GC.Collect(2, GCCollectionMode.Aggressive, true, true);
                        GC.WaitForPendingFinalizers();
                        GC.Collect(2, GCCollectionMode.Aggressive, true, true);

                        using var proc = Process.GetCurrentProcess();
                        SetProcessWorkingSetSize(proc.Handle, (IntPtr)(-1), (IntPtr)(-1));
                    }
                    catch (Exception ex)
                    {
                        Debug.WriteLine($"Idle memory trim error: {ex.Message}");
                    }
                }
            }
        }

        void AnimateStateLayer(UIElement layer, double targetOpacity, TimeSpan delay, int durationMs,
            int transitionVersion)
        {
            var animation = new DoubleAnimation(targetOpacity,
                TimeSpan.FromMilliseconds(durationMs))
            {
                BeginTime = delay,
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            animation.Completed += (sender, args) =>
            {
                if (transitionVersion != _stateTransitionVersion)
                    return;

                layer.BeginAnimation(UIElement.OpacityProperty, null);
                layer.Opacity = targetOpacity;
                if (targetOpacity == 0)
                    layer.Visibility = Visibility.Collapsed;
            };
            layer.BeginAnimation(UIElement.OpacityProperty, animation);
        }

        void AnimatePillReveal()
        {
            if (_settings.ReducedMotion)
            {
                PillScale.ScaleX = 1;
                PillScale.ScaleY = 1;
                return;
            }

            var spring = new DoubleAnimation(0.92, 1, TimeSpan.FromMilliseconds(260))
            {
                EasingFunction = new BackEase
                {
                    EasingMode = EasingMode.EaseOut,
                    Amplitude = 0.22
                }
            };
            PillScale.BeginAnimation(ScaleTransform.ScaleXProperty, spring);
            PillScale.BeginAnimation(ScaleTransform.ScaleYProperty, spring);
        }

        double CalculateLeft(double width)
        {
            var work = GetSelectedMonitorWorkArea();
            if (_settings.Position == "Left")
                return work.Left + 24;
            if (_settings.Position == "Right")
                return work.Right - width - 24;
            return work.Left + (work.Width - width) / 2.0;
        }

        void UpdatePillMotion()
        {
            bool shouldAnimate = IsVisible && _currentState == IslandState.Compact &&
                                 !_settings.ReducedMotion &&
                                 (_isPlaying || _clockActivity?.IsRunning == true);
            if (shouldAnimate == _isPillMotionActive)
            {
                UpdatePillAmbientEffects(shouldAnimate && !_settings.ReduceEffects);
                return;
            }

            _isPillMotionActive = shouldAnimate;
            if (!shouldAnimate)
            {
                PillWobble.BeginAnimation(RotateTransform.AngleProperty, null);
                PillBob.BeginAnimation(TranslateTransform.YProperty, null);
                UpdatePillAmbientEffects(false);
                PillWobble.Angle = 0;
                PillBob.Y = 0;
                return;
            }

            var wobble = new DoubleAnimation(-1.1, 1.1, TimeSpan.FromMilliseconds(760 / _settings.AnimationSpeed))
            {
                AutoReverse = true,
                RepeatBehavior = RepeatBehavior.Forever,
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
            };
            var bob = new DoubleAnimation(0, -1.2, TimeSpan.FromMilliseconds(980 / _settings.AnimationSpeed))
            {
                AutoReverse = true,
                RepeatBehavior = RepeatBehavior.Forever,
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
            };
            PillWobble.BeginAnimation(RotateTransform.AngleProperty, wobble);
            PillBob.BeginAnimation(TranslateTransform.YProperty, bob);
            UpdatePillAmbientEffects(!_settings.ReduceEffects);
        }

        void UpdatePillAmbientEffects(bool shouldAnimate)
        {
            if (shouldAnimate == _isPillAmbientEffectActive)
                return;

            _isPillAmbientEffectActive = shouldAnimate;
            if (!shouldAnimate)
            {
                PillBreathScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
                PillBreathScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
                GlassSheen.BeginAnimation(UIElement.OpacityProperty, null);
                PillBreathScale.ScaleX = 1;
                PillBreathScale.ScaleY = 1;
                GlassSheen.Opacity = 1;
                return;
            }

            var breath = new DoubleAnimation(1, 1.022,
                TimeSpan.FromMilliseconds(1250 / _settings.AnimationSpeed))
            {
                AutoReverse = true,
                RepeatBehavior = RepeatBehavior.Forever,
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
            };
            PillBreathScale.BeginAnimation(ScaleTransform.ScaleXProperty, breath);
            PillBreathScale.BeginAnimation(ScaleTransform.ScaleYProperty, breath);

            GlassSheen.BeginAnimation(UIElement.OpacityProperty,
                new DoubleAnimation(0.55, 0.95,
                    TimeSpan.FromMilliseconds(1450 / _settings.AnimationSpeed))
                {
                    AutoReverse = true,
                    RepeatBehavior = RepeatBehavior.Forever,
                    EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
                });
        }

        bool ShouldShowIdleBattery() => false;

        bool ShouldShowIdleCharging() => false;

        void UpdateChargingLineAnimation(bool restart = false)
        {
            bool shouldAnimate = IsVisible &&
                                 _currentState == IslandState.Compact &&
                                 !_settings.ReducedMotion &&
                                 _isCharging &&
                                 ShouldShowIdleBattery();
            if (shouldAnimate == _isChargingLineAnimationActive && (!shouldAnimate || !restart))
                return;

            _isChargingLineAnimationActive = shouldAnimate;
            ChargingProgressShimmerTransform.BeginAnimation(TranslateTransform.XProperty, null);
            ChargingProgressShimmer.BeginAnimation(UIElement.OpacityProperty, null);
            if (!shouldAnimate)
            {
                ChargingProgressShimmerTransform.X = -22;
                ChargingProgressShimmer.Opacity = 0;
                return;
            }

            var sweep = new DoubleAnimation(
                -22,
                Math.Max(-22, ChargingProgressTrack.Width *
                    (_batteryPercent <= 100 ? _batteryPercent / 100d : 0)),
                TimeSpan.FromMilliseconds(1450))
            {
                RepeatBehavior = RepeatBehavior.Forever,
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut }
            };
            ChargingProgressShimmerTransform.BeginAnimation(TranslateTransform.XProperty, sweep);
            ChargingProgressShimmer.Opacity = 0.6;
        }

        void StopPillMotion()
        {
            _isPillMotionActive = false;
            PillWobble.BeginAnimation(RotateTransform.AngleProperty, null);
            PillBob.BeginAnimation(TranslateTransform.YProperty, null);
            PillScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            PillScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            PillWobble.Angle = 0;
            PillBob.Y = 0;
            PillScale.ScaleX = 1;
            PillScale.ScaleY = 1;
            UpdatePillAmbientEffects(false);
        }

        void ScheduleCollapse(int ms)
        {
            _collapseTimer.Stop();
            _collapseTimer.Interval = TimeSpan.FromMilliseconds(ms);
            _collapseTimer.Start();
        }

        public void ExpandNowPlaying()
        {
            List<string> pages = GetExpandedPages();
            if (pages.Count == 0)
                return;

            if (_currentState != IslandState.Expanded)
            {
                if (_currentState == IslandState.Alert && _activeNotification != null)
                    _expandedPage = "notification";
                else if (_isPlaying && _hasMediaTrack)
                    _expandedPage = "media";
                else if (_clockActivity != null || _nextClockAlarm != null)
                    _expandedPage = "clock";
                else
                    _expandedPage = pages[0];
            }
            _collapseTimer.Stop();
            SwitchState(IslandState.Expanded);
        }

        // ================= Hover & Wheel Events =================

        void Root_MouseEnter(object sender, MouseEventArgs e)
        {
            WakeFromIdle();
            _appAutoHideDeadlineUtc = DateTime.UtcNow.AddSeconds(3);

            if (!_settings.ExpandOnHover)
                return;

            if (_isAutoHidden || GetExpandedPages().Count == 0) return;
            if (_currentState == IslandState.Alert)
            {
                if (_activeNotification != null)
                    ExpandNowPlaying();
            }
            else
            {
                _collapseTimer.Stop();
                if (_currentState != IslandState.Expanded)
                    SwitchState(IslandState.Expanded);
            }
        }

        void Compact_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            WakeFromIdle();
            if (e.ChangedButton != MouseButton.Left)
                return;

            if (_settings.ReducedMotion)
                return;

            int animationVersion = ++_pillClickAnimationVersion;
            var shake = new DoubleAnimationUsingKeyFrames
            {
                Duration = TimeSpan.FromMilliseconds(360),
                FillBehavior = FillBehavior.Stop
            };
            shake.KeyFrames.Add(new SplineDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
            shake.KeyFrames.Add(new SplineDoubleKeyFrame(-2.8, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(70))));
            shake.KeyFrames.Add(new SplineDoubleKeyFrame(2.8, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(140))));
            shake.KeyFrames.Add(new SplineDoubleKeyFrame(-1.8, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(210))));
            shake.KeyFrames.Add(new SplineDoubleKeyFrame(1.1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(280))));
            shake.KeyFrames.Add(new SplineDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(360))));
            shake.Completed += (animationSender, animationArgs) =>
            {
                if (animationVersion == _pillClickAnimationVersion)
                {
                    PillClickShake.BeginAnimation(RotateTransform.AngleProperty, null);
                    PillClickShake.Angle = 0;
                }
            };
            PillClickShake.BeginAnimation(RotateTransform.AngleProperty, shake);

            var bounce = new DoubleAnimationUsingKeyFrames
            {
                Duration = TimeSpan.FromMilliseconds(360),
                FillBehavior = FillBehavior.Stop
            };
            bounce.KeyFrames.Add(new SplineDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.Zero)));
            bounce.KeyFrames.Add(new SplineDoubleKeyFrame(1.045, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(110))));
            bounce.KeyFrames.Add(new SplineDoubleKeyFrame(0.985, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(220))));
            bounce.KeyFrames.Add(new SplineDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(360))));
            bounce.Completed += (animationSender, animationArgs) =>
            {
                if (animationVersion == _pillClickAnimationVersion)
                {
                    PillClickBounce.BeginAnimation(ScaleTransform.ScaleXProperty, null);
                    PillClickBounce.BeginAnimation(ScaleTransform.ScaleYProperty, null);
                    PillClickBounce.ScaleX = 1;
                    PillClickBounce.ScaleY = 1;
                }
            };
            PillClickBounce.BeginAnimation(ScaleTransform.ScaleXProperty, bounce);
            PillClickBounce.BeginAnimation(ScaleTransform.ScaleYProperty, bounce);
        }

        void Root_MouseLeave(object sender, MouseEventArgs e)
        {
            _appAutoHideDeadlineUtc = DateTime.UtcNow.AddSeconds(3);
            if (_currentState == IslandState.Expanded)
                ScheduleCollapse(3000);
        }

        void Expanded_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (IsPlaybackControlInput(e.OriginalSource as DependencyObject))
            {
                _hasExpandedSwipeStart = false;
                return;
            }

            _expandedSwipeStart = e.GetPosition(Expanded);
            _hasExpandedSwipeStart = true;
        }

        void Expanded_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (IsPlaybackControlInput(e.OriginalSource as DependencyObject))
            {
                _hasExpandedSwipeStart = false;
                return;
            }

            if (!_hasExpandedSwipeStart)
                return;

            _hasExpandedSwipeStart = false;
            Point end = e.GetPosition(Expanded);
            double deltaX = end.X - _expandedSwipeStart.X;
            double deltaY = end.Y - _expandedSwipeStart.Y;
            if (Math.Abs(deltaX) < 55 || Math.Abs(deltaX) < Math.Abs(deltaY) * 1.3)
                return;

            List<string> pages = GetExpandedPages();
            if (pages.Count < 2)
                return;

            int currentIndex = pages.IndexOf(_expandedPage);
            if (currentIndex < 0)
                currentIndex = 0;
            int nextIndex = Math.Max(0, Math.Min(pages.Count - 1, currentIndex + (deltaX < 0 ? 1 : -1)));
            if (nextIndex == currentIndex)
                return;

            SetExpandedPage(pages[nextIndex]);
            e.Handled = true;
        }

        bool IsPlaybackControlInput(DependencyObject source)
        {
            for (DependencyObject current = source; current != null && current != Expanded;
                 current = VisualTreeHelper.GetParent(current))
            {
                if (current is Button ||
                    ReferenceEquals(current, TrackHit) ||
                    ReferenceEquals(current, ProgressTrack))
                    return true;
            }

            return false;
        }

        void ExpandedPageTab_MouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton != MouseButton.Left)
                return;

            e.Handled = true;
            SetExpandedPage(((FrameworkElement)sender).Tag as string);
        }

        List<string> GetExpandedPages()
        {
            var pages = new List<string>();
            if (_hasMediaTrack)
                pages.Add("media");
            if (_clockActivity != null || _nextClockAlarm != null)
                pages.Add("clock");
            if (_activeNotification != null)
                pages.Add("notification");
            return pages;
        }

        void SetExpandedPage(string page)
        {
            List<string> pages = GetExpandedPages();
            if (_currentState != IslandState.Expanded || !pages.Contains(page))
                return;

            int oldIndex = pages.IndexOf(_expandedPage);
            int newIndex = pages.IndexOf(page);
            _expandedPage = page;
            SwitchState(IslandState.Expanded, animMs: 280);
            UpdateExpandedActivity();
            AnimateExpandedPageIn(page, newIndex >= oldIndex ? 1 : -1);
            UpdateBeatCapture();
        }

        void AnimateExpandedPageIn(string page, int direction)
        {
            FrameworkElement pageView = page == "media"
                ? (FrameworkElement)PanelMedia
                : page == "clock"
                    ? ClockPanel
                    : NotificationPanel;
            TranslateTransform slide = page == "media"
                ? MediaPageSlide
                : page == "clock"
                    ? ClockPageSlide
                    : NotificationPageSlide;

            if (_settings.ReducedMotion)
            {
                pageView.Opacity = 1;
                slide.X = 0;
                return;
            }

            slide.BeginAnimation(TranslateTransform.XProperty, null);
            slide.X = direction * 28;
            pageView.BeginAnimation(UIElement.OpacityProperty, null);
            pageView.Opacity = 0;

            var duration = TimeSpan.FromMilliseconds(230);
            var slideIn = new DoubleAnimation(0, duration)
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            slideIn.Completed += (s, e) =>
            {
                slide.BeginAnimation(TranslateTransform.XProperty, null);
                slide.X = 0;
            };
            slide.BeginAnimation(TranslateTransform.XProperty, slideIn);
            pageView.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(1, duration)
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            });
        }

        // ================= Media (Windows SMTC) =================

        async Task InitMediaAsync()
        {
            try
            {
                _mgr = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
                _mgr.CurrentSessionChanged += (s, e) => Dispatcher.InvokeAsync(AttachSession);
                AttachSession();
                _progressTimer.Start();
            }
            catch
            {
                CompactTitle.Text = "";
                CompactTitle.Visibility = Visibility.Collapsed;
            }
        }

        void AttachSession()
        {
            _mediaRefreshVersion++;
            if (_session != null)
            {
                _session.MediaPropertiesChanged -= OnMediaChanged;
                _session.PlaybackInfoChanged -= OnPlaybackChanged;
            }
            _session = _mgr?.GetCurrentSession();
            if (_session != null)
            {
                _session.MediaPropertiesChanged += OnMediaChanged;
                _session.PlaybackInfoChanged += OnPlaybackChanged;
            }
            _lastTrackKey = null;
            _ = RefreshMediaAsync(false);
            RefreshPlayback();
        }

        void OnMediaChanged(GlobalSystemMediaTransportControlsSession s, MediaPropertiesChangedEventArgs e)
            => Dispatcher.InvokeAsync(() => RefreshMediaAsync(true));

        void OnPlaybackChanged(GlobalSystemMediaTransportControlsSession s, PlaybackInfoChangedEventArgs e)
            => Dispatcher.InvokeAsync(RefreshPlayback);

        void OnMediaFrameReceived(byte[] bytes)
        {
            try
            {
                BitmapImage frame;
                using (var stream = new MemoryStream(bytes, false))
                {
                    frame = new BitmapImage();
                    frame.BeginInit();
                    frame.CacheOption = BitmapCacheOption.OnLoad;
                    frame.DecodePixelWidth = 320;
                    frame.StreamSource = stream;
                    frame.EndInit();
                    frame.Freeze();
                }

                Dispatcher.BeginInvoke(new Action(() =>
                {
                    RealVideoCanvasFrame.Source = frame;
                    _lastRealVideoFrameUtc = DateTime.UtcNow;
                    UpdateThumbnailCanvas();
                }));
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Decoding a live media frame failed: {ex}");
            }
        }

        async Task RefreshMediaAsync(bool announce)
        {
            var s = _session;
            if (s == null) { SetTrack("Nothing playing", "", null, "Media"); return; }
            int requestVersion = ++_mediaRefreshVersion;

            try
            {
                var p = await s.TryGetMediaPropertiesAsync();
                if (requestVersion != _mediaRefreshVersion || !ReferenceEquals(s, _session))
                    return;

                string title = string.IsNullOrWhiteSpace(p.Title) ? "Unknown title" : p.Title;
                string artist = p.Artist ?? "";

                // Detect source app (e.g. Brave, Spotify, Chrome)
                string appId = s.SourceAppUserModelId ?? "";
                if (!string.Equals(_mediaSourceAppUserModelId, appId,
                        StringComparison.OrdinalIgnoreCase))
                    _revealedAppWindow = IntPtr.Zero;
                _mediaSourceAppUserModelId = appId;
                TrackMediaSourceWindow(GetForegroundWindow());
                string sourceName = "Media";
                if (appId.IndexOf("Brave", StringComparison.OrdinalIgnoreCase) >= 0) sourceName = "Brave";
                else if (appId.IndexOf("Spotify", StringComparison.OrdinalIgnoreCase) >= 0) sourceName = "Spotify";
                else if (appId.IndexOf("Chrome", StringComparison.OrdinalIgnoreCase) >= 0) sourceName = "Chrome";
                else if (appId.IndexOf("Edge", StringComparison.OrdinalIgnoreCase) >= 0) sourceName = "Edge";
                CompactMediaSection.ToolTip = sourceName == "Brave"
                    ? "Click to return to Brave"
                    : "Click to open media controls";

                BitmapImage art = null;
                if (p.Thumbnail != null)
                {
                    try { art = await LoadThumbnailAsync(p.Thumbnail); } catch { }
                }

                if (requestVersion != _mediaRefreshVersion || !ReferenceEquals(s, _session))
                    return;

                SetTrack(title, artist, art, sourceName);

                string key = title + "|" + artist;
                bool changed = _lastTrackKey != null && key != _lastTrackKey;
                _lastTrackKey = key;

                if (announce && _settings.ShowTrackNotifications && changed &&
                    _edgeRevealSession && _currentState != IslandState.Alert)
                {
                    ExpandNowPlaying();
                    if (!Root.IsMouseOver) ScheduleCollapse(3500);
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Refreshing media metadata failed: {ex}");
            }
        }

        void SetTrack(string title, string artist, BitmapImage art, string source)
        {
            ApplyAlbumTheme(art);
            _playbackProgress = 0;
            ProgressFill.BeginAnimation(FrameworkElement.WidthProperty, null);
            ProgressFill.Width = 0;
            ProgressPlayheadTransform.BeginAnimation(TranslateTransform.XProperty, null);
            ProgressPlayheadTransform.X = -ProgressPlayhead.Width / 2;
            ProgressPlayhead.Opacity = 0;
            bool hasTrack = !string.IsNullOrWhiteSpace(title) && title != "Nothing playing";
            _hasMediaTrack = hasTrack;
            MediaSeekControls.Visibility = hasTrack ? Visibility.Visible : Visibility.Collapsed;
            MediaTransportControls.Visibility = hasTrack ? Visibility.Visible : Visibility.Collapsed;
            if (!hasTrack)
            {
                _mediaSourceAppUserModelId = null;
                _revealedAppWindow = IntPtr.Zero;
                CompactMediaSection.ToolTip = "Click to open media controls";
                if (_currentState == IslandState.Expanded && GetExpandedPages().Count == 0)
                    SwitchState(IslandState.Compact, animMs: 0);
                CompactTitle.Text = "";
                CompactTitle.Visibility = Visibility.Collapsed;
                TitleBig.Text = "";
                ArtistBig.Text = "";
                SourceBadge.Visibility = Visibility.Collapsed;
                TimeCurrent.Text = "0:00";
                TimeTotal.Text = "0:00";
                _playbackProgress = 0;
                ProgressFill.BeginAnimation(FrameworkElement.WidthProperty, null);
                ProgressFill.Width = 0;
                ProgressPlayheadTransform.BeginAnimation(TranslateTransform.XProperty, null);
                ProgressPlayheadTransform.X = -ProgressPlayhead.Width / 2;
                ProgressPlayhead.Opacity = 0;
                SourceText.Text = "Ready";
            }
            else
            {
                SourceBadge.Visibility = Visibility.Visible;
                CompactTitle.Text = string.IsNullOrWhiteSpace(artist) ? title : $"{title} — {artist}";
                CompactTitle.Visibility = Visibility.Visible;
                TitleBig.Text = title;
                ArtistBig.Text = string.IsNullOrWhiteSpace(artist) ? "Unknown artist" : artist;
                SourceText.Text = source;
            }

            SmallArt.ImageSource = art;
            BigArt.ImageSource = art;
            SmallGlyph.Visibility = art == null ? Visibility.Visible : Visibility.Collapsed;
            BigGlyph.Visibility = art == null ? Visibility.Visible : Visibility.Collapsed;
            UpdateCompactActivity();
            UpdateExpandedActivity();
            UpdateBeatCapture();
        }

        void ApplyClockState(ClockPollResult poll, bool clearMissingActivity = false)
        {
            bool changed = _clockState.Apply(poll, clearMissingActivity, DateTimeOffset.UtcNow);
            if (poll?.Activity?.Kind == ClockActivityKind.Timer &&
                poll.Activity.ValueAtSample > TimeSpan.Zero)
                _clockTimerAlerted = false;

            UpdateClockPresentation();

            if (changed && _clockActivity != null && _edgeRevealSession &&
                _currentState != IslandState.Alert)
            {
                ExpandNowPlaying();
                if (!Root.IsMouseOver)
                    ScheduleCollapse(3500);
            }
        }

        void UpdateClockPresentation()
        {
            if (_clockActivity?.Kind == ClockActivityKind.Timer &&
                _clockActivity.IsRunning && _clockActivity.CurrentValue <= TimeSpan.Zero)
            {
                _clockState.ClearActivity();
                if (!_clockTimerAlerted)
                {
                    _clockTimerAlerted = true;
                    ShowNotificationAlert("Timer Finished", "Your Clock timer has ended", "⏱");
                }
            }

            bool hasControllableClockActivity = _clockActivity != null;
            ClockControls.Visibility = hasControllableClockActivity
                ? Visibility.Visible
                : Visibility.Collapsed;
            ClockStartButton.Content = hasControllableClockActivity && !_clockActivity.IsRunning
                ? "Resume"
                : "Start";
            ClockStartButton.IsEnabled = hasControllableClockActivity && !_clockActivity.IsRunning;
            ClockPauseButton.IsEnabled = hasControllableClockActivity && _clockActivity.IsRunning;
            ClockStopButton.IsEnabled = hasControllableClockActivity;

            UpdateCompactActivity();
            UpdateExpandedActivity();
            UpdateBeatCapture();
        }

        void UpdateClockPageDisplay()
        {
            if (_clockActivity == null ||
                _currentState != IslandState.Expanded ||
                _expandedPage != "clock")
                return;
            ClockValueText.Text = FormatTime(_clockActivity.CurrentValue);
        }

        void UpdateCompactActivity()
        {
            UpdatePillMotion();
            UpdateChargingLineAnimation();
            bool splitForConcurrentTasks = _isPlaying &&
                                           _clockActivity?.IsRunning == true &&
                                           !_hasMediaTrack;
            bool chargingLayout = false;
            UpdateIdleEyesAnimation(false);
            CompactMediaColumn.Width = splitForConcurrentTasks ? new GridLength(7, GridUnitType.Star) : new GridLength(1, GridUnitType.Star);
            CompactClockColumn.Width = splitForConcurrentTasks ? new GridLength(3, GridUnitType.Star) : new GridLength(0);
            CompactSplitDivider.Visibility = splitForConcurrentTasks
                ? Visibility.Visible
                : Visibility.Collapsed;
            CompactClockSection.Visibility = splitForConcurrentTasks
                ? Visibility.Visible
                : Visibility.Collapsed;
            CompactMediaSection.Visibility = Visibility.Visible;
            ChargingCompactPanel.Visibility = Visibility.Collapsed;

            bool layoutChanged = _compactIsSplit != splitForConcurrentTasks ||
                                 _compactIsCharging != chargingLayout ||
                                 _compactIsPluggedIn != _isCharging;
            _compactIsSplit = splitForConcurrentTasks;
            _compactIsCharging = chargingLayout;
            _compactIsPluggedIn = _isCharging;
            if (layoutChanged && _currentState == IslandState.Compact && !_isAutoHidden)
                SwitchState(IslandState.Compact, animMs: 0);

            if (chargingLayout)
            {
                ChargingPercentText.Text = _batteryPercent <= 100
                    ? $"{_batteryPercent}%"
                    : "--%";

                if (_isCharging)
                {
                    ChargingBadgeIcon.Text = "⚡";
                    ChargingBadge.Background = new SolidColorBrush(Color.FromArgb(0x22, 0x55, 0xD9, 0x8A));
                    ChargingBadge.BorderBrush = new SolidColorBrush(Color.FromArgb(0x55, 0x55, 0xD9, 0x8A));
                    ChargingBadgeIcon.Foreground = new SolidColorBrush(Color.FromRgb(0xA8, 0xF0, 0xBC));
                    ChargingStatusLabel.Text = _batteryPercent >= 100 ? "Fully Charged" : "Charging";
                    ChargingProgressFill.Background = new SolidColorBrush(Color.FromRgb(0x6A, 0xEB, 0x94));
                    ChargingPercentText.Foreground = new SolidColorBrush(Color.FromRgb(0xB7, 0xF2, 0xC5));
                    ChargingProgressShimmer.Visibility = Visibility.Visible;
                }
                else
                {
                    ChargingProgressShimmer.Visibility = Visibility.Collapsed;
                    if (_batteryPercent <= 10)
                    {
                        ChargingBadgeIcon.Text = "🪫";
                        ChargingBadge.Background = new SolidColorBrush(Color.FromArgb(0x25, 0xFF, 0x45, 0x3A));
                        ChargingBadge.BorderBrush = new SolidColorBrush(Color.FromArgb(0x55, 0xFF, 0x45, 0x3A));
                        ChargingBadgeIcon.Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0x45, 0x3A));
                        ChargingStatusLabel.Text = "Critical";
                        ChargingProgressFill.Background = new SolidColorBrush(Color.FromRgb(0xFF, 0x45, 0x3A));
                        ChargingPercentText.Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0x69, 0x61));
                    }
                    else if (_batteryPercent <= 20)
                    {
                        ChargingBadgeIcon.Text = "🪫";
                        ChargingBadge.Background = new SolidColorBrush(Color.FromArgb(0x25, 0xFF, 0x9F, 0x0A));
                        ChargingBadge.BorderBrush = new SolidColorBrush(Color.FromArgb(0x55, 0xFF, 0x9F, 0x0A));
                        ChargingBadgeIcon.Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0x9F, 0x0A));
                        ChargingStatusLabel.Text = "Low Battery";
                        ChargingProgressFill.Background = new SolidColorBrush(Color.FromRgb(0xFF, 0x9F, 0x0A));
                        ChargingPercentText.Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0xB3, 0x40));
                    }
                    else
                    {
                        ChargingBadgeIcon.Text = "🔋";
                        ChargingBadge.Background = new SolidColorBrush(Color.FromArgb(0x22, 0x75, 0x8F, 0xB4));
                        ChargingBadge.BorderBrush = new SolidColorBrush(Color.FromArgb(0x44, 0x75, 0x8F, 0xB4));
                        ChargingBadgeIcon.Foreground = new SolidColorBrush(Color.FromRgb(0xCF, 0xDF, 0xF2));
                        ChargingStatusLabel.Text = "Battery";
                        ChargingProgressFill.Background = new SolidColorBrush(Color.FromRgb(0x75, 0x8F, 0xB4));
                        ChargingPercentText.Foreground = Brushes.White;
                    }
                }

                if (_displayedChargingPercent != _batteryPercent || layoutChanged)
                {
                    double targetWidth = ChargingProgressTrack.Width *
                        (_batteryPercent <= 100 ? _batteryPercent / 100d : 0);
                    ChargingProgressFill.BeginAnimation(
                        FrameworkElement.WidthProperty,
                        new DoubleAnimation(targetWidth, TimeSpan.FromMilliseconds(650))
                        {
                            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                        });
                    _displayedChargingPercent = _batteryPercent;
                    UpdateChargingLineAnimation(true);
                }
                return;
            }

            if (_displayedChargingPercent != 255)
            {
                ChargingProgressFill.BeginAnimation(FrameworkElement.WidthProperty, null);
                ChargingProgressFill.Width = 0;
                _displayedChargingPercent = 255;
            }

            if (splitForConcurrentTasks)
            {
                SmallArt.ImageSource = BigArt.ImageSource;
                SmallGlyph.Text = "♪";
                SmallGlyph.Visibility = SmallArt.ImageSource == null ? Visibility.Visible : Visibility.Collapsed;
                CompactTitle.Text = string.IsNullOrWhiteSpace(ArtistBig.Text) ||
                                    ArtistBig.Text == "Unknown artist"
                    ? TitleBig.Text
                    : $"{TitleBig.Text} — {ArtistBig.Text}";
                CompactTitle.Visibility = Visibility.Visible;
                WaveformBars.Visibility = Visibility.Visible;
                CompactClockTitle.Text = FormatTime(_clockActivity.CurrentValue);
                return;
            }

            if (_hasMediaTrack && _clockActivity != null)
            {
                SmallArt.ImageSource = BigArt.ImageSource;
                SmallGlyph.Text = "♪";
                SmallGlyph.Visibility = SmallArt.ImageSource == null ? Visibility.Visible : Visibility.Collapsed;
                CompactTitle.Text = string.IsNullOrWhiteSpace(ArtistBig.Text) ||
                                    ArtistBig.Text == "Unknown artist"
                    ? TitleBig.Text
                    : $"{TitleBig.Text} — {ArtistBig.Text}";
                CompactTitle.Visibility = Visibility.Visible;
                WaveformBars.Visibility = _isPlaying ? Visibility.Visible : Visibility.Collapsed;
                return;
            }

            if (_clockActivity != null)
            {
                string mode = _clockActivity.Kind == ClockActivityKind.Timer ? "Timer" : "SW";
                CompactTitle.Text = $"{mode}  {FormatTime(_clockActivity.CurrentValue)}";
                CompactTitle.Visibility = Visibility.Visible;
                SmallArt.ImageSource = null;
                SmallGlyph.Text = "⏱";
                SmallGlyph.Visibility = Visibility.Visible;
                WaveformBars.Visibility = Visibility.Collapsed;
                return;
            }

            if (_nextClockAlarm != null)
            {
                CompactTitle.Text = $"Alarm  {FormatAlarmTime(_nextClockAlarm.NextOccurrence)}";
                CompactTitle.Visibility = Visibility.Visible;
                SmallArt.ImageSource = null;
                SmallGlyph.Text = "⏰";
                SmallGlyph.Visibility = Visibility.Visible;
                WaveformBars.Visibility = Visibility.Collapsed;
                return;
            }

            if (_activeNotification != null)
            {
                SmallArt.ImageSource = null;
                SmallGlyph.Text = "🔔";
                SmallGlyph.Foreground = Brushes.White;
                SmallGlyph.Visibility = Visibility.Visible;
                CompactTitle.Text = string.IsNullOrWhiteSpace(_activeNotification.Message)
                    ? _activeNotification.AppName
                    : $"{_activeNotification.AppName} · {_activeNotification.Title}";
                CompactTitle.Visibility = Visibility.Visible;
                WaveformBars.Visibility = Visibility.Collapsed;
                return;
            }

            SmallGlyph.Text = "♪";
            SmallGlyph.Foreground = Brushes.White;
            if (_hasMediaTrack)
            {
                SmallArt.ImageSource = BigArt.ImageSource;
                SmallGlyph.Visibility = SmallArt.ImageSource == null ? Visibility.Visible : Visibility.Collapsed;
                CompactTitle.Text = string.IsNullOrWhiteSpace(ArtistBig.Text) ||
                                    ArtistBig.Text == "Unknown artist"
                    ? TitleBig.Text
                    : $"{TitleBig.Text} — {ArtistBig.Text}";
                CompactTitle.Visibility = Visibility.Visible;
                WaveformBars.Visibility = _isPlaying ? Visibility.Visible : Visibility.Collapsed;
            }
            else
            {
                CompactTitle.Text = "";
                CompactTitle.Visibility = Visibility.Collapsed;
                SmallArt.ImageSource = null;
                SmallGlyph.Visibility = Visibility.Collapsed;
                WaveformBars.Visibility = Visibility.Collapsed;
            }
        }

        void UpdateIdleEyesAnimation(bool chargingLayout = false)
        {
            bool hasCompactActivity = chargingLayout ||
                                      _hasMediaTrack ||
                                      _isPlaying ||
                                      _clockActivity != null ||
                                      _nextClockAlarm != null ||
                                      _activeNotification != null;
            bool shouldShowEyes = IsVisible &&
                                  !_isAutoHidden &&
                                  _currentState == IslandState.Compact &&
                                  _settings.ShowIdleEyes &&
                                  !hasCompactActivity;
            CompactEyes.Visibility = shouldShowEyes ? Visibility.Visible : Visibility.Collapsed;
            CompactWelcomeText.Text = _settings.WelcomeMessage;
            if (shouldShowEyes && _settings.ShowWelcomeNote)
            {
                if (!_hasShownWelcomeNote)
                    _welcomeIntroTimer.Start();
            }
            else
            {
                _welcomeIntroTimer.Stop();
                HideWelcomeNote();
            }

            LeftEyeBlink.ScaleX = 1;
            LeftEyeBlink.ScaleY = 1;
            RightEyeBlink.ScaleX = 1;
            RightEyeBlink.ScaleY = 1;
            LeftEyePupil.X = 0;
            LeftEyePupil.Y = 0;
            RightEyePupil.X = 0;
            RightEyePupil.Y = 0;
        }

        void ShowWelcomeNote()
        {
            CompactWelcomeText.Visibility = Visibility.Visible;
            if (_currentState == IslandState.Compact)
            {
                Height = 42;
                UpdateRootClip();
            }
            CompactWelcomeText.Opacity = _settings.ReducedMotion ? 1 : 0;
            if (_settings.ReducedMotion)
            {
                CompactWelcomeText.BeginAnimation(UIElement.OpacityProperty, null);
            }
            else
            {
                var fadeIn = new DoubleAnimation(1,
                    TimeSpan.FromMilliseconds(240 / _settings.AnimationSpeed))
                {
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                };
                CompactWelcomeText.BeginAnimation(UIElement.OpacityProperty, fadeIn);
            }
            _welcomeNoteTimer.Stop();
            _welcomeNoteTimer.Interval = TimeSpan.FromSeconds(5);
            _welcomeNoteTimer.Start();
        }

        void HideWelcomeNote()
        {
            _welcomeIntroTimer.Stop();
            _welcomeNoteTimer.Stop();
            CompactWelcomeText.Visibility = Visibility.Collapsed;
            CompactWelcomeText.Opacity = 0;
            CompactWelcomeText.BeginAnimation(UIElement.OpacityProperty, null);
            if (_currentState == IslandState.Compact)
            {
                Height = ShouldShowIdleCharging() ? CompactChargingH : CompactH;
                UpdateRootClip();
            }
        }

        void UpdateExpandedActivity()
        {
            bool hasClockActivity = _clockActivity != null || _nextClockAlarm != null;
            List<string> pages = GetExpandedPages();
            ApplyExpandedDensity(pages.Count);
            if (!pages.Contains(_expandedPage) && pages.Count > 0)
                _expandedPage = _isPlaying && pages.Contains("media")
                    ? "media"
                    : pages[0];

            bool showMedia = _expandedPage == "media" && _hasMediaTrack;
            bool showClock = _expandedPage == "clock" && hasClockActivity;
            bool showNotification = _expandedPage == "notification" && _activeNotification != null;
            UpdateClockValueAnimation(showClock &&
                                      _currentState == IslandState.Expanded &&
                                      _clockActivity?.IsRunning == true);

            if (!showClock && !showMedia && !showNotification)
            {
                ClockPanel.Visibility = Visibility.Collapsed;
                PanelMedia.Visibility = Visibility.Collapsed;
                NotificationPanel.Visibility = Visibility.Collapsed;
                ExpandedPageIndicator.Visibility = Visibility.Collapsed;
                UpdateThumbnailCanvas();
                if (_currentState == IslandState.Expanded)
                    SwitchState(IslandState.Compact, animMs: 0);
                return;
            }

            ClockPanel.Visibility = showClock ? Visibility.Visible : Visibility.Collapsed;
            PanelMedia.Visibility = showMedia ? Visibility.Visible : Visibility.Collapsed;
            NotificationPanel.Visibility = showNotification ? Visibility.Visible : Visibility.Collapsed;
            UpdateThumbnailCanvas();

            ExpandedPageIndicator.Visibility = pages.Count > 1 &&
                                               _currentState == IslandState.Expanded &&
                                               !(showNotification && _activeNotification?.IsWhatsApp == true)
                ? Visibility.Visible
                : Visibility.Collapsed;
            MediaPageTab.Visibility = pages.Contains("media") ? Visibility.Visible : Visibility.Collapsed;
            ClockPageTab.Visibility = pages.Contains("clock")
                ? Visibility.Visible
                : Visibility.Collapsed;
            NotificationPageTab.Visibility = pages.Contains("notification") ? Visibility.Visible : Visibility.Collapsed;
            StylePageTab(MediaPageTab, _expandedPage == "media");
            StylePageTab(ClockPageTab, _expandedPage == "clock");
            StylePageTab(NotificationPageTab, _expandedPage == "notification");

            if (_clockActivity != null)
            {
                ClockModeText.Text = _clockActivity.Kind == ClockActivityKind.Timer ? "Timer" : "Stopwatch";
                ClockStatusText.Text = _clockActivity.IsRunning ? "Running" : "Paused";
                ClockValueText.Text = FormatTime(_clockActivity.CurrentValue);
            }
            else if (_nextClockAlarm != null)
            {
                ClockModeText.Text = "Next Alarm";
                ClockStatusText.Text = _nextClockAlarm.Name;
                ClockValueText.Text = FormatAlarmTime(_nextClockAlarm.NextOccurrence);
            }

            if (_activeNotification != null)
            {
                NotificationAppText.Text = _activeNotification.AppName;
                NotificationTimeText.Text = _activeNotification.Time;
                NotificationTitleText.Text = _activeNotification.Title;
                NotificationMessageText.Text = _activeNotification.Message;
                NotificationMessageText.Visibility = string.IsNullOrWhiteSpace(_activeNotification.Message)
                    ? Visibility.Collapsed
                    : Visibility.Visible;
                NotificationActions.Visibility = Visibility.Visible;
                OpenNotificationAppButton.Content = _activeNotification.IsWhatsApp
                    ? (_settings.ExpandedWidth < 420 && pages.Count > 1 ? "Open" : "Open WhatsApp")
                    : "Open app";
                ShareWhatsAppFileButton.Visibility = _activeNotification.IsWhatsApp
                    ? Visibility.Visible
                    : Visibility.Collapsed;
                ShareWhatsAppFileButton.Content = _settings.ExpandedWidth < 420 && pages.Count > 1
                    ? "Share"
                    : "Share file…";
                SetNotificationAppIcon(_activeNotification.AppIconBytes);
            }

        }

        void ApplyExpandedDensity(int pageCount)
        {
            bool multiplePages = pageCount > 1;
            bool compact = multiplePages && _settings.ExpandedWidth < 420;
            ClockStartButton.MinWidth = compact ? 48 : 62;
            ClockPauseButton.MinWidth = compact ? 42 : 62;
            ClockStopButton.MinWidth = compact ? 42 : 62;
            ClockStartButton.Padding = ClockPauseButton.Padding = ClockStopButton.Padding =
                compact ? new Thickness(5, 4, 5, 4) : new Thickness(11, 4, 11, 4);
            ClockStartButton.FontSize = ClockPauseButton.FontSize = ClockStopButton.FontSize =
                compact ? 9 : 11;
            ClockPauseButton.Margin = ClockStopButton.Margin =
                compact ? new Thickness(4, 0, 0, 0) : new Thickness(7, 0, 0, 0);
            ClockControls.Margin = compact
                ? new Thickness(12, 0, 12, 8)
                : new Thickness(12, 0, 12, 10);

            Thickness tabPadding = compact
                ? new Thickness(5, 3, 5, 3)
                : new Thickness(8, 4, 8, 4);
            MediaPageTab.Padding = ClockPageTab.Padding = NotificationPageTab.Padding = tabPadding;
            MediaPageTab.Margin = ClockPageTab.Margin = NotificationPageTab.Margin =
                compact ? new Thickness(2, 0, 0, 0) : new Thickness(3, 0, 0, 0);
            Visibility tabLabelVisibility = compact && pageCount > 2
                ? Visibility.Collapsed
                : Visibility.Visible;
            MediaPageTabLabel.Visibility = ClockPageTabLabel.Visibility =
                NotificationPageTabLabel.Visibility = tabLabelVisibility;
            MediaPageTab.ToolTip = "Music";
            ClockPageTab.ToolTip = "Clock";
            NotificationPageTab.ToolTip = "Notifications";
            MediaTransportStack.HorizontalAlignment = compact
                ? HorizontalAlignment.Left
                : HorizontalAlignment.Center;
            MediaTransportStack.Margin = compact
                ? new Thickness(4, 0, 0, 0)
                : new Thickness(0);
            MediaTransportControls.Margin = compact
                ? new Thickness(8, 4, 8, 8)
                : new Thickness(8, 4, 8, 8);
            TitleBig.FontSize = compact ? 13 : 14;
            ArtistBig.FontSize = compact ? 10 : 11;

            OpenNotificationAppButton.MinWidth = compact ? 48 : 62;
            ShareWhatsAppFileButton.MinWidth = compact ? 48 : 62;
            OpenNotificationAppButton.Padding = ShareWhatsAppFileButton.Padding =
                compact ? new Thickness(5, 4, 5, 4) : new Thickness(11, 4, 11, 4);
            OpenNotificationAppButton.FontSize = ShareWhatsAppFileButton.FontSize =
                compact ? 9 : 11;
            ShareWhatsAppFileButton.Margin = compact
                ? new Thickness(4, 0, 0, 0)
                : new Thickness(7, 0, 0, 0);
        }

        static void StylePageTab(Border tab, bool isActive)
        {
            tab.Background = new SolidColorBrush(isActive
                ? Color.FromArgb(54, 255, 255, 255)
                : Color.FromArgb(8, 255, 255, 255));
            tab.BorderBrush = new SolidColorBrush(isActive
                ? Color.FromArgb(112, 255, 255, 255)
                : Color.FromArgb(37, 255, 255, 255));
            tab.BorderThickness = new Thickness(isActive ? 1 : 0.5);
            tab.Opacity = isActive ? 1 : 0.64;
        }

        void UpdateClockValueAnimation(bool shouldPulse = false)
        {
            shouldPulse &= !_settings.ReducedMotion;
            if (shouldPulse == _isClockValuePulseActive)
                return;

            _isClockValuePulseActive = shouldPulse;
            ClockValuePulse.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            ClockValuePulse.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            ClockValuePulse.ScaleX = 1;
            ClockValuePulse.ScaleY = 1;

            if (!shouldPulse)
                return;

            var pulse = new DoubleAnimation(1, 1.035, TimeSpan.FromMilliseconds(850))
            {
                AutoReverse = true,
                RepeatBehavior = RepeatBehavior.Forever,
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
            };
            ClockValuePulse.BeginAnimation(ScaleTransform.ScaleXProperty, pulse);
            ClockValuePulse.BeginAnimation(ScaleTransform.ScaleYProperty, pulse);
        }

        static ClockPollResult ReadClockState()
        {
            ClockPollResult lastReadableResult = null;
            List<IntPtr> handles = FindClockWindowHandles();
            foreach (IntPtr clockHandle in handles)
            {
                ClockPollResult result = ReadClockState(clockHandle);
                if (result?.Activity != null)
                    return result;
                if (result?.ClockViewReadable == true)
                    lastReadableResult = result;
            }

            return lastReadableResult ??
                   new ClockPollResult { ClockWindowAvailable = handles.Count > 0 };
        }

        static ClockPollResult ReadClockState(IntPtr clockHandle)
        {
            try
            {
                AutomationElement root = AutomationElement.FromHandle(clockHandle);
                AutomationElementCollection timerViews = FindClockElements(root, "TimerViewGrid");
                var result = new ClockPollResult
                {
                    ClockWindowAvailable = true,
                    ClockViewReadable = timerViews.Count > 0
                };

                foreach (AutomationElement element in timerViews)
                {
                    AutomationElement.AutomationElementInformation info = element.Current;
                    if (TryGetClockRunningState(info.Name, out bool timerRunning) &&
                        (info.Name.IndexOf("Running", StringComparison.OrdinalIgnoreCase) >= 0 ||
                         info.Name.IndexOf("Paused", StringComparison.OrdinalIgnoreCase) >= 0))
                    {
                        TimeSpan? remaining = FindClockDuration(element, "TimerValueText");
                        if (remaining.HasValue)
                        {
                            result.Activity = new ClockActivity(
                                ClockActivityKind.Timer, remaining.Value, timerRunning);
                            break;
                        }
                    }
                }

                if (result.Activity == null)
                {
                    AutomationElement stopwatchValue = FindClockElement(root, "StopwatchTimerText");
                    TimeSpan? elapsed = stopwatchValue != null &&
                                        TryParseClockDuration(stopwatchValue.Current.Name, out TimeSpan value)
                        ? value
                        : (TimeSpan?)null;
                    if (elapsed.HasValue)
                    {
                        bool isRunning = IsAvailableClockButton(root, "StopwatchPauseButton");
                        bool isPaused = IsAvailableClockButton(
                            root, "StopwatchStartButton", "StopwatchResumeButton");
                        if (isRunning || isPaused)
                        {
                            result.ClockViewReadable = true;
                            result.Activity = new ClockActivity(
                                ClockActivityKind.Stopwatch, elapsed.Value, isRunning);
                        }
                    }
                }

                if (result.Activity == null)
                {
                    AutomationElement alarmScrollViewer = FindClockElement(root, "AlarmsScrollViewer");
                    if (alarmScrollViewer != null)
                    {
                        result.ClockViewReadable = true;
                        result.AlarmViewVisible = true;
                        result.NextAlarm = FindNextEnabledAlarm(
                            FindClockElements(alarmScrollViewer, "AlarmViewGrid"));
                    }
                }

                return result;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Unable to read Windows Clock activity: {ex}");
            }

            return new ClockPollResult { ClockWindowAvailable = true };
        }

        static bool TryGetClockRunningState(string name, out bool isRunning)
        {
            isRunning = false;
            if (name.IndexOf("Running", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                isRunning = true;
                return true;
            }

            return name.IndexOf("Paused", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        static List<IntPtr> FindClockWindowHandles()
        {
            var handles = new List<IntPtr>();
            foreach (Process process in Process.GetProcessesByName("Time"))
            {
                using (process)
                {
                    if (process.MainWindowHandle != IntPtr.Zero)
                        handles.Add(process.MainWindowHandle);
                }
            }

            foreach (Process process in Process.GetProcessesByName("ApplicationFrameHost"))
            {
                using (process)
                {
                    if (process.MainWindowHandle != IntPtr.Zero &&
                        process.MainWindowTitle.IndexOf("Clock", StringComparison.OrdinalIgnoreCase) >= 0)
                        handles.Add(process.MainWindowHandle);

                    uint processId = (uint)process.Id;
                    EnumWindows((window, data) =>
                    {
                        if (!IsWindowVisible(window))
                            return true;

                        GetWindowThreadProcessId(window, out uint ownerProcessId);
                        if (ownerProcessId != processId)
                            return true;

                        var title = new StringBuilder(256);
                        GetWindowText(window, title, title.Capacity);
                        if (title.ToString().IndexOf("Clock", StringComparison.OrdinalIgnoreCase) < 0)
                            return true;

                        handles.Add(window);
                        return true;
                    }, IntPtr.Zero);
                }
            }

            return handles.Distinct().ToList();
        }

        async void ClockControl_Click(object sender, RoutedEventArgs e)
        {
            if (_clockActivity == null ||
                !Enum.TryParse(((FrameworkElement)sender).Tag as string, out ClockControlAction action))
                return;

            await ControlClockAsync(action);
        }

        async Task ControlClockAsync(ClockControlAction action)
        {
            if (_clockActivity == null)
                return;

            ClockActivityKind kind = _clockActivity.Kind;
            bool isRunning = _clockActivity.IsRunning;
            ClockControls.IsEnabled = false;
            bool gateAcquired = false;
            try
            {
                await _clockAutomationGate.WaitAsync();
                gateAcquired = true;
                await Task.Run(() => InvokeClockControl(action, kind, isRunning));
                await Task.Delay(250);
                ClockPollResult poll = await Task.Run(ReadClockState);
                if (action == ClockControlAction.Stop && poll != null)
                    poll.Activity = null;
                ApplyClockState(poll, action == ClockControlAction.Stop);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this,
                    $"Windows Clock could not {action.ToString().ToLowerInvariant()} the {kind.ToString().ToLowerInvariant()}.\n\n{ex.Message}",
                    "Glass Island", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            finally
            {
                if (gateAcquired)
                    _clockAutomationGate.Release();
                ClockControls.IsEnabled = true;
                UpdateClockPresentation();
            }
        }

        static void InvokeClockControl(ClockControlAction action, ClockActivityKind kind, bool isRunning)
        {
            IntPtr clockHandle = FindClockWindowHandles().FirstOrDefault();
            if (clockHandle == IntPtr.Zero)
                throw new InvalidOperationException("Open the Windows Clock app and keep its timer or stopwatch available.");

            AutomationElement root = AutomationElement.FromHandle(clockHandle);
            AutomationElement panel = FindClockActivityPanel(root, kind) ?? root;
            if (!ReferenceEquals(panel, root))
            {
                TryScrollClockElementIntoView(panel);
                panel = FindClockActivityPanel(root, kind) ?? root;
            }

            switch (action)
            {
                case ClockControlAction.Start:
                    InvokeClockButton(root, panel, kind == ClockActivityKind.Timer
                        ? new[] { "TimerPlayPauseButton", "TimerStartButton", "TimerResumeButton" }
                        : new[] { "StopwatchStartButton", "StopwatchResumeButton" },
                        "Start", "Resume");
                    break;
                case ClockControlAction.Pause:
                    InvokeClockButton(root, panel, kind == ClockActivityKind.Timer
                        ? new[] { "TimerPlayPauseButton", "TimerPauseButton" }
                        : new[] { "StopwatchPauseButton" },
                        "Pause");
                    break;
                case ClockControlAction.Stop:
                    if (kind == ClockActivityKind.Stopwatch && isRunning)
                    {
                        InvokeClockButton(root, panel,
                            new[] { "StopwatchPauseButton", "StopwatchStopButton" },
                            "Pause", "Stop");
                        Thread.Sleep(150);
                        root = AutomationElement.FromHandle(clockHandle);
                        panel = FindClockActivityPanel(root, kind) ?? root;
                    }

                    InvokeClockButton(root, panel, kind == ClockActivityKind.Timer
                        ? new[] { "TimerResetButton", "TimerStopButton" }
                        : new[] { "StopwatchResetButton", "StopwatchStopButton" },
                        "Stop", "Reset");
                    break;
            }
        }

        static AutomationElement FindClockActivityPanel(AutomationElement root, ClockActivityKind kind)
        {
            if (kind != ClockActivityKind.Timer)
                return null;

            AutomationElementCollection timerPanels = FindClockElements(root, "TimerViewGrid");
            AutomationElement pausedTimer = null;
            foreach (AutomationElement timerPanel in timerPanels)
            {
                string name = timerPanel.Current.Name;
                if (name.IndexOf("Running", StringComparison.OrdinalIgnoreCase) >= 0)
                    return timerPanel;
                if (pausedTimer == null &&
                    name.IndexOf("Paused", StringComparison.OrdinalIgnoreCase) >= 0)
                    pausedTimer = timerPanel;
            }

            return pausedTimer;
        }

        static void InvokeClockButton(
            AutomationElement root,
            AutomationElement panel,
            string[] automationIds,
            params string[] nameParts)
        {
            try
            {
                InvokeClockButtonInScope(panel, automationIds, nameParts);
            }
            catch (InvalidOperationException) when (!ReferenceEquals(panel, root))
            {
                InvokeClockButtonInScope(root, automationIds, nameParts);
            }
        }

        static void InvokeClockButtonInScope(
            AutomationElement scope,
            string[] automationIds,
            string[] nameParts)
        {
            foreach (string automationId in automationIds)
            {
                AutomationElement element = FindClockElement(scope, automationId);
                if (element != null && element.Current.IsOffscreen)
                {
                    TryScrollClockElementIntoView(element);
                    element = FindClockElement(scope, automationId);
                }

                if (element != null &&
                    element.Current.IsEnabled &&
                    TryInvokeClockElement(element))
                    return;
            }

            foreach (string namePart in nameParts)
            {
                var condition = new AndCondition(
                    new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button),
                    new PropertyCondition(
                        AutomationElement.NameProperty, namePart, PropertyConditionFlags.IgnoreCase));
                AutomationElement element = scope.FindFirst(TreeScope.Descendants, condition);
                if (element != null && TryInvokeClockElement(element))
                    return;
            }

            throw new InvalidOperationException(
                $"The Windows Clock {string.Join("/", nameParts)} control is not available in the current view.");
        }

        static bool TryScrollClockElementIntoView(AutomationElement element)
        {
            try
            {
                ((ScrollItemPattern)element.GetCurrentPattern(ScrollItemPattern.Pattern)).ScrollIntoView();
                return true;
            }
            catch (InvalidOperationException)
            {
                return false;
            }
        }

        static bool TryInvokeClockElement(AutomationElement element)
        {
            try
            {
                ((InvokePattern)element.GetCurrentPattern(InvokePattern.Pattern)).Invoke();
                return true;
            }
            catch (InvalidOperationException)
            {
                return false;
            }
        }

        static ClockAlarm FindNextEnabledAlarm(AutomationElementCollection alarms)
        {
            ClockAlarm next = null;
            DateTimeOffset now = DateTimeOffset.Now;
            foreach (AutomationElement alarm in alarms)
            {
                AutomationElement toggle = FindClockElement(alarm, "AlarmToggleSwitch");
                if (toggle == null)
                    continue;

                TogglePattern togglePattern;
                try
                {
                    togglePattern = (TogglePattern)toggle.GetCurrentPattern(TogglePattern.Pattern);
                }
                catch (InvalidOperationException)
                {
                    continue;
                }

                if (togglePattern.Current.ToggleState != ToggleState.On)
                    continue;

                AutomationElement timeElement = FindClockElement(alarm, "AlarmTime");
                AutomationElement periodElement = FindClockElement(alarm, "AlarmPeriod");
                AutomationElement nameElement = FindClockElement(alarm, "AlarmName");
                if (timeElement == null)
                    continue;

                string timeText = timeElement.Current.Name;
                string periodText = periodElement?.Current.Name ?? "";
                if (!DateTime.TryParse($"{timeText} {periodText}", CultureInfo.CurrentCulture,
                        DateTimeStyles.AllowWhiteSpaces, out DateTime alarmTime) &&
                    !DateTime.TryParse($"{timeText} {periodText}", CultureInfo.InvariantCulture,
                        DateTimeStyles.AllowWhiteSpaces, out alarmTime))
                    continue;

                DateTimeOffset? occurrence = FindNextAlarmOccurrence(alarm.Current.Name, alarmTime.TimeOfDay, now);
                if (!occurrence.HasValue || (next != null && occurrence.Value >= next.NextOccurrence))
                    continue;

                string name = nameElement?.Current.Name;
                if (string.IsNullOrWhiteSpace(name))
                    name = "Alarm";
                next = new ClockAlarm(name, occurrence.Value);
            }

            return next;
        }

        static DateTimeOffset? FindNextAlarmOccurrence(string description, TimeSpan timeOfDay, DateTimeOffset now)
        {
            string schedule = description ?? "";
            DateTimeFormatInfo dateFormat = CultureInfo.CurrentCulture.DateTimeFormat;
            bool hasRecurrence = schedule.IndexOf("Every day", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                 schedule.IndexOf("Daily", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                 schedule.IndexOf("Weekdays", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                 schedule.IndexOf("Weekends", StringComparison.OrdinalIgnoreCase) >= 0;
            foreach (DayOfWeek day in Enum.GetValues(typeof(DayOfWeek)))
            {
                hasRecurrence |= schedule.IndexOf(dateFormat.GetDayName(day), StringComparison.OrdinalIgnoreCase) >= 0 ||
                                 schedule.IndexOf(dateFormat.GetAbbreviatedDayName(day), StringComparison.OrdinalIgnoreCase) >= 0;
            }

            int lastDayToCheck = hasRecurrence ? 7 : 0;
            for (int daysAhead = 0; daysAhead <= lastDayToCheck; daysAhead++)
            {
                DateTime date = now.Date.AddDays(daysAhead);
                bool scheduled = schedule.IndexOf("Every day", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                 schedule.IndexOf("Daily", StringComparison.OrdinalIgnoreCase) >= 0;
                if (!scheduled)
                {
                    if (schedule.IndexOf("Weekdays", StringComparison.OrdinalIgnoreCase) >= 0)
                        scheduled = date.DayOfWeek >= DayOfWeek.Monday && date.DayOfWeek <= DayOfWeek.Friday;
                    else if (schedule.IndexOf("Weekends", StringComparison.OrdinalIgnoreCase) >= 0)
                        scheduled = date.DayOfWeek == DayOfWeek.Saturday || date.DayOfWeek == DayOfWeek.Sunday;
                    else
                    {
                        string dayName = dateFormat.GetDayName(date.DayOfWeek);
                        string abbreviatedDayName = dateFormat.GetAbbreviatedDayName(date.DayOfWeek);
                        scheduled = schedule.IndexOf(dayName, StringComparison.OrdinalIgnoreCase) >= 0 ||
                                    schedule.IndexOf(abbreviatedDayName, StringComparison.OrdinalIgnoreCase) >= 0;
                    }
                }

                if (!scheduled && string.IsNullOrWhiteSpace(schedule))
                    scheduled = true;
                if (!scheduled)
                    continue;

                DateTimeOffset candidate = new DateTimeOffset(date.Add(timeOfDay), now.Offset);
                if (candidate > now)
                    return candidate;
            }

            return null;
        }

        static AutomationElement FindClockElement(AutomationElement parent, string automationId)
        {
            var condition = new PropertyCondition(
                AutomationElement.AutomationIdProperty, automationId);
            return parent.FindFirst(TreeScope.Descendants, condition);
        }

        static AutomationElementCollection FindClockElements(
            AutomationElement parent,
            string automationId)
        {
            var condition = new PropertyCondition(
                AutomationElement.AutomationIdProperty, automationId);
            return parent.FindAll(TreeScope.Descendants, condition);
        }

        static bool IsAvailableClockButton(AutomationElement root, params string[] automationIds)
        {
            foreach (string automationId in automationIds)
            {
                AutomationElement element = FindClockElement(root, automationId);
                if (element == null)
                    continue;

                AutomationElement.AutomationElementInformation info = element.Current;
                if (info.ControlType == ControlType.Button &&
                    info.IsEnabled &&
                    !info.IsOffscreen)
                    return true;
            }

            return false;
        }

        static string FormatAlarmTime(DateTimeOffset time)
            => time.ToString(CultureInfo.CurrentCulture.DateTimeFormat.ShortTimePattern, CultureInfo.CurrentCulture);

        static TimeSpan? FindClockDuration(AutomationElement parent, string automationId)
        {
            AutomationElement child = FindClockElement(parent, automationId);
            if (child != null &&
                TryParseClockDuration(child.Current.Name, out TimeSpan duration))
                return duration;

            return null;
        }

        static bool TryParseClockDuration(string text, out TimeSpan duration)
        {
            if (TimeSpan.TryParse(text, CultureInfo.CurrentCulture, out duration) ||
                TimeSpan.TryParse(text, CultureInfo.InvariantCulture, out duration))
                return true;

            Match clockText = Regex.Match(text ?? "",
                @"^(?:(?<hours>\d+):)?(?<minutes>\d{1,2}):(?<seconds>\d{2})(?:[.,](?<fraction>\d{1,2}))?$",
                RegexOptions.CultureInvariant);
            if (clockText.Success)
            {
                int hours = clockText.Groups["hours"].Success
                    ? int.Parse(clockText.Groups["hours"].Value, CultureInfo.InvariantCulture)
                    : 0;
                int minutes = int.Parse(clockText.Groups["minutes"].Value, CultureInfo.InvariantCulture);
                int secondsPart = int.Parse(clockText.Groups["seconds"].Value, CultureInfo.InvariantCulture);
                int centiseconds = clockText.Groups["fraction"].Success
                    ? int.Parse(clockText.Groups["fraction"].Value.PadRight(2, '0'), CultureInfo.InvariantCulture)
                    : 0;
                duration = TimeSpan.FromHours(hours) + TimeSpan.FromMinutes(minutes) +
                           TimeSpan.FromSeconds(secondsPart) + TimeSpan.FromMilliseconds(centiseconds * 10);
                return true;
            }

            double seconds = 0;
            bool found = false;
            foreach (Match match in Regex.Matches(
                         text, @"(?<value>\d+)\s*(?<unit>hours?|minutes?|seconds?|centiseconds?)",
                         RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
            {
                found = true;
                double value = double.Parse(match.Groups["value"].Value);
                string unit = match.Groups["unit"].Value;
                if (unit.StartsWith("hour", StringComparison.OrdinalIgnoreCase))
                    seconds += value * 3600;
                else if (unit.StartsWith("minute", StringComparison.OrdinalIgnoreCase))
                    seconds += value * 60;
                else if (unit.StartsWith("centisecond", StringComparison.OrdinalIgnoreCase))
                    seconds += value / 100;
                else
                    seconds += value;
            }

            duration = found ? TimeSpan.FromSeconds(seconds) : TimeSpan.Zero;
            return found;
        }

        void ApplyAlbumTheme(BitmapImage art)
        {
            _albumAccent = GetAccentColor(art);
            var accentBrush = new SolidColorBrush(_albumAccent);
            Wave1.Background = accentBrush;
            Wave2.Background = accentBrush;
            Wave3.Background = accentBrush;
            Wave4.Background = accentBrush;
            if (Wave5 != null) Wave5.Background = accentBrush;
            if (EB1 != null) EB1.Background = accentBrush;
            if (EB2 != null) EB2.Background = accentBrush;
            if (EB3 != null) EB3.Background = accentBrush;
            if (EB4 != null) EB4.Background = accentBrush;
            ProgressFill.Background = accentBrush;

            // Sleek iOS glass circular buttons (translucent white, not muddy purple)
            var buttonGlass = new SolidColorBrush(Color.FromArgb(40, 255, 255, 255));
            PrevBtn.Background = buttonGlass;
            PlayBtn.Background = buttonGlass;
            NextBtn.Background = buttonGlass;
            SourceBadge.Background = new SolidColorBrush(Color.FromArgb(50, 255, 255, 255));

            // Keep Dynamic Island pure obsidian pitch-black (#000000)
            GlassMidStop.Color = Color.FromRgb(3, 3, 5);
            GlassAccentStop.Color = Color.FromRgb(0, 0, 0);
            GlassHighlightAccentStop.Color = Color.FromArgb(16, 255, 255, 255);

            // Clean background (no blurry canvas mud covering the island)
            ThumbnailCanvas.Visibility = Visibility.Collapsed;
            AlbumGlow.Opacity = 0;
            AlbumGlowSecondary.Opacity = 0;
            BeatGlowHalo.Opacity = 0;
            if (ProgressBarBeatGlow != null) ProgressBarBeatGlow.Opacity = 0;
            if (ProgressFillStart != null) ProgressFillStart.Color = Color.FromArgb(240, _albumAccent.R, _albumAccent.G, _albumAccent.B);
        }

        void UpdateThumbnailCanvas()
        {
            bool backgroundEnabled = _settings.MediaBackgroundMode == "AnimatedThumbnail" ||
                                    _settings.MediaBackgroundMode == "RealVideo";
            bool hasTrack = _hasMediaTrack;
            bool hasThumbnail = BigArt.ImageSource is BitmapSource;
            if (!backgroundEnabled || !hasTrack)
            {
                SetThumbnailCanvasArtwork(null, false);
                RealVideoCanvasFrame.Source = null;
                RealVideoCanvasFrame.Opacity = 0;
                ThumbnailCanvas.Visibility = Visibility.Collapsed;
                StopThumbnailCanvasAnimation();
                _mediaFrameServer?.SetCaptureEnabled(false);
                return;
            }

            bool mediaCardVisible = _currentState == IslandState.Expanded &&
                                    IsVisible && !_isAutoHidden &&
                                    PanelMedia.Visibility == Visibility.Visible &&
                                    _expandedPage == "media" && _hasMediaTrack;
            bool shouldShow = mediaCardVisible &&
                              (_settings.MediaBackgroundMode == "RealVideo" || _isPlaying);
            if (hasThumbnail)
                SetThumbnailCanvasArtwork(BigArt.ImageSource as BitmapSource, true);
            else
                SetThumbnailCanvasArtwork(null, false);

            bool captureEnabled = _settings.MediaBackgroundMode == "RealVideo" &&
                                  shouldShow && _isPlaying;
            _mediaFrameServer?.SetCaptureEnabled(captureEnabled);
            bool hasRecentVideoFrame = captureEnabled &&
                                       RealVideoCanvasFrame.Source != null &&
                                       DateTime.UtcNow - _lastRealVideoFrameUtc <
                                       TimeSpan.FromSeconds(1.2);
            RealVideoCanvasFrame.Opacity = hasRecentVideoFrame ? 1 : 0;
            bool shouldShowBackground = shouldShow && (hasThumbnail || hasRecentVideoFrame);
            if (!shouldShowBackground)
            {
                ThumbnailCanvas.Visibility = Visibility.Collapsed;
                StopThumbnailCanvasAnimation();
                return;
            }

            ThumbnailCanvas.Visibility = Visibility.Visible;
            if (hasThumbnail && !hasRecentVideoFrame)
                UpdateThumbnailCanvasAnimation();
            else
                StopThumbnailCanvasAnimation();
        }

        void SetThumbnailCanvasArtwork(BitmapSource artwork, bool crossfade)
        {
            if (artwork == null)
            {
                ThumbnailCanvasImageOne.BeginAnimation(UIElement.OpacityProperty, null);
                ThumbnailCanvasImageTwo.BeginAnimation(UIElement.OpacityProperty, null);
                ThumbnailCanvasImageOne.Source = null;
                ThumbnailCanvasImageTwo.Source = null;
                ThumbnailCanvasImageOne.Opacity = 0;
                ThumbnailCanvasImageTwo.Opacity = 0;
                _activeThumbnailCanvasImage = null;
                StopThumbnailCanvasAnimation();
                return;
            }

            if (ReferenceEquals(_activeThumbnailCanvasImage?.Source, artwork))
                return;

            if (_activeThumbnailCanvasImage == null)
            {
                _activeThumbnailCanvasImage = ThumbnailCanvasImageOne;
                _activeThumbnailCanvasImage.Source = artwork;
                _activeThumbnailCanvasImage.Opacity = 1;
                ThumbnailCanvasImageTwo.Source = null;
                ThumbnailCanvasImageTwo.Opacity = 0;
                return;
            }

            Image outgoing = _activeThumbnailCanvasImage;
            Image incoming = outgoing == ThumbnailCanvasImageOne
                ? ThumbnailCanvasImageTwo
                : ThumbnailCanvasImageOne;
            outgoing.BeginAnimation(UIElement.OpacityProperty, null);
            incoming.BeginAnimation(UIElement.OpacityProperty, null);
            outgoing.Opacity = 1;
            incoming.Source = artwork;
            incoming.Opacity = 0;
            _activeThumbnailCanvasImage = incoming;

            if (!crossfade)
            {
                outgoing.Opacity = 0;
                incoming.Opacity = 1;
                return;
            }

            var fade = new DoubleAnimation(1, TimeSpan.FromMilliseconds(400))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            incoming.BeginAnimation(UIElement.OpacityProperty, fade);
            outgoing.BeginAnimation(UIElement.OpacityProperty,
                new DoubleAnimation(0, TimeSpan.FromMilliseconds(400)));
        }

        void UpdateThumbnailCanvasAnimation()
        {
            if (_settings.ReducedMotion || _activeThumbnailCanvasImage == null)
            {
                StopThumbnailCanvasAnimation();
                return;
            }

            if (_animatedThumbnailCanvasImage == _activeThumbnailCanvasImage)
                return;

            StopThumbnailCanvasAnimation();
            _animatedThumbnailCanvasImage = _activeThumbnailCanvasImage;
            bool first = _animatedThumbnailCanvasImage == ThumbnailCanvasImageOne;
            ScaleTransform scale = first ? ThumbnailCanvasScaleOne : ThumbnailCanvasScaleTwo;
            TranslateTransform translate = first
                ? ThumbnailCanvasTranslateOne
                : ThumbnailCanvasTranslateTwo;
            var ease = new SineEase { EasingMode = EasingMode.EaseInOut };
            var zoom = new DoubleAnimation(1.06, 1.12, TimeSpan.FromSeconds(8))
            {
                AutoReverse = true,
                RepeatBehavior = RepeatBehavior.Forever,
                EasingFunction = ease
            };
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, zoom);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, zoom);
            translate.BeginAnimation(TranslateTransform.XProperty,
                new DoubleAnimation(-8, 8, TimeSpan.FromSeconds(8))
                {
                    AutoReverse = true,
                    RepeatBehavior = RepeatBehavior.Forever,
                    EasingFunction = ease
                });
            translate.BeginAnimation(TranslateTransform.YProperty,
                new DoubleAnimation(5, -5, TimeSpan.FromSeconds(8))
                {
                    AutoReverse = true,
                    RepeatBehavior = RepeatBehavior.Forever,
                    EasingFunction = ease
                });
        }

        void StopThumbnailCanvasAnimation()
        {
            ThumbnailCanvasScaleOne.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            ThumbnailCanvasScaleOne.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            ThumbnailCanvasTranslateOne.BeginAnimation(TranslateTransform.XProperty, null);
            ThumbnailCanvasTranslateOne.BeginAnimation(TranslateTransform.YProperty, null);
            ThumbnailCanvasScaleTwo.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            ThumbnailCanvasScaleTwo.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            ThumbnailCanvasTranslateTwo.BeginAnimation(TranslateTransform.XProperty, null);
            ThumbnailCanvasTranslateTwo.BeginAnimation(TranslateTransform.YProperty, null);
            ThumbnailCanvasScaleOne.ScaleX = ThumbnailCanvasScaleOne.ScaleY = 1;
            ThumbnailCanvasScaleTwo.ScaleX = ThumbnailCanvasScaleTwo.ScaleY = 1;
            ThumbnailCanvasTranslateOne.X = ThumbnailCanvasTranslateOne.Y = 0;
            ThumbnailCanvasTranslateTwo.X = ThumbnailCanvasTranslateTwo.Y = 0;
            _animatedThumbnailCanvasImage = null;
        }

        Color GetAccentColor(BitmapImage art)
        {
            switch (_settings.AccentTheme)
            {
                case "Ocean": return Color.FromRgb(79, 170, 255);
                case "Violet": return Color.FromRgb(174, 132, 255);
                case "Rose": return Color.FromRgb(255, 112, 154);
                case "Emerald": return Color.FromRgb(76, 210, 154);
                default: return art == null ? Color.FromRgb(150, 150, 150) : ExtractAlbumAccent(art);
            }
        }

        static Color DarkenAlbumColor(Color color, double intensity, byte alpha)
            => Color.FromArgb(
                alpha,
                (byte)(color.R * intensity),
                (byte)(color.G * intensity),
                (byte)(color.B * intensity));

        static Color MixWithWhite(Color color, double amount)
            => Color.FromRgb(
                (byte)(color.R + (255 - color.R) * amount),
                (byte)(color.G + (255 - color.G) * amount),
                (byte)(color.B + (255 - color.B) * amount));

        void SetAlbumGlowAnimation(bool animate)
        {
            animate &= _isPlaying && _hasMediaTrack && !_settings.ReducedMotion;
            AlbumGlowBrush.BeginAnimation(RadialGradientBrush.CenterProperty, null);
            AlbumGlowBrush.BeginAnimation(RadialGradientBrush.GradientOriginProperty, null);
            AlbumGlowSecondaryBrush.BeginAnimation(RadialGradientBrush.CenterProperty, null);
            AlbumGlowSecondaryBrush.BeginAnimation(RadialGradientBrush.GradientOriginProperty, null);

            if (!animate)
            {
                AlbumGlow.Opacity = 0;
                AlbumGlowSecondary.Opacity = 0;
                _backgroundBeatPulse = 0;
                return;
            }

            AlbumGlow.Opacity = 0.2;
            AlbumGlowSecondary.Opacity = 0.12;
        }

        static Color ExtractAlbumAccent(BitmapSource art)
        {
            const int sampleSize = 32;
            var scaled = new TransformedBitmap(art, new ScaleTransform(
                (double)sampleSize / art.PixelWidth,
                (double)sampleSize / art.PixelHeight));
            var pixels = new FormatConvertedBitmap(scaled, PixelFormats.Bgra32, null, 0);
            var bytes = new byte[sampleSize * sampleSize * 4];
            pixels.CopyPixels(bytes, sampleSize * 4, 0);

            long red = 0, green = 0, blue = 0, totalWeight = 0;
            for (int i = 0; i < bytes.Length; i += 4)
            {
                int b = bytes[i];
                int g = bytes[i + 1];
                int r = bytes[i + 2];
                int chroma = Math.Max(r, Math.Max(g, b)) - Math.Min(r, Math.Min(g, b));
                int brightness = (r + g + b) / 3;
                if (bytes[i + 3] < 160 || chroma < 24 || brightness < 38 || brightness > 232)
                    continue;

                red += (long)r * chroma;
                green += (long)g * chroma;
                blue += (long)b * chroma;
                totalWeight += chroma;
            }

            if (totalWeight == 0)
                return Color.FromRgb(150, 150, 150);

            return Color.FromRgb((byte)(red / totalWeight), (byte)(green / totalWeight), (byte)(blue / totalWeight));
        }

        static async Task<BitmapImage> LoadThumbnailAsync(IRandomAccessStreamReference thumb)
        {
            using (var stream = await thumb.OpenReadAsync())
            {
                uint size = (uint)stream.Size;
                if (size == 0) return null;

                var reader = new DataReader(stream.GetInputStreamAt(0));
                await reader.LoadAsync(size);
                var bytes = new byte[size];
                reader.ReadBytes(bytes);

                var bmp = new BitmapImage();
                using (var ms = new MemoryStream(bytes))
                {
                    bmp.BeginInit();
                    bmp.CacheOption = BitmapCacheOption.OnLoad;
                    bmp.StreamSource = ms;
                    bmp.EndInit();
                }
                bmp.Freeze();
                return bmp;
            }
        }

        void RefreshPlayback()
        {
            bool playing = false;
            try
            {
                playing = _session?.GetPlaybackInfo()?.PlaybackStatus ==
                          GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
            }
            catch { }

            bool playbackStateChanged = _isPlaying != playing;
            _isPlaying = playing;
            PlayBtn.Content = playing ? "\uE769" : "\uE768";

            if (playing)
            {
                WakeFromIdle();
                if (_currentState == IslandState.Expanded && !_progressTimer.IsEnabled)
                    _progressTimer.Start();

                if (playbackStateChanged)
                    SetAlbumGlowAnimation(true);
                WaveformBars.Visibility = _clockActivity == null ? Visibility.Visible : Visibility.Collapsed;
                SetWaveformAnimation(true);
                var pulse = new DoubleAnimation(1, _settings.ReducedMotion ? 1 : 1.1,
                    TimeSpan.FromMilliseconds(650 / _settings.AnimationSpeed))
                {
                    AutoReverse = true,
                    RepeatBehavior = RepeatBehavior.Forever,
                    EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
                };
                if (!_settings.ReducedMotion && _beatDetector == null)
                {
                    SmallArtScale.BeginAnimation(ScaleTransform.ScaleXProperty, pulse);
                    SmallArtScale.BeginAnimation(ScaleTransform.ScaleYProperty, pulse);
                }
                else
                {
                    SmallArtScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
                    SmallArtScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
                    SmallArtScale.ScaleX = 1;
                    SmallArtScale.ScaleY = 1;
                }
            }
            else
            {
                if (_progressTimer.IsEnabled)
                    _progressTimer.Stop();

                SetAlbumGlowAnimation(false);
                WaveformBars.Visibility = Visibility.Collapsed;
                SetWaveformAnimation(false);
                ProgressPlayhead.Opacity = 0.7;
                ProgressPlayheadScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
                ProgressPlayheadScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
                ProgressPlayheadScale.ScaleX = 1;
                ProgressPlayheadScale.ScaleY = 1;
                SmallArtScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
                SmallArtScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
                SmallArtScale.ScaleX = 1;
                SmallArtScale.ScaleY = 1;
            }

            UpdateCompactActivity();
            UpdateExpandedActivity();
            UpdateBeatCapture();
        }

        void SetWaveformAnimation(bool animate)
        {
            animate &= !_settings.ReducedMotion;
            if (_isWaveformAnimationActive == animate)
                return;

            _isWaveformAnimationActive = animate;
            Border[] bars = { Wave1, Wave2, Wave3, Wave4, Wave5 };

            if (!animate || _beatDetector != null)
            {
                for (int index = 0; index < bars.Length; index++)
                {
                    bars[index].BeginAnimation(FrameworkElement.HeightProperty, null);
                    if (!animate)
                        bars[index].Height = 4;
                }
                return;
            }

            double[] peaks = { 9, 14, 12, 15, 8 };
            int[] durations = { 540, 460, 490, 520, 560 };

            for (int index = 0; index < bars.Length; index++)
            {
                bars[index].BeginAnimation(FrameworkElement.HeightProperty, null);
                var pulse = new DoubleAnimation(3, peaks[index],
                    TimeSpan.FromMilliseconds(durations[index]))
                {
                    AutoReverse = true,
                    BeginTime = TimeSpan.FromMilliseconds(index * 75),
                    RepeatBehavior = RepeatBehavior.Forever,
                    EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
                };
                bars[index].BeginAnimation(FrameworkElement.HeightProperty, pulse);
            }
        }

        void UpdateBeatCapture()
        {
            bool shouldCapture = IsVisible &&
                                 _isPlaying &&
                                 !_settings.ReducedMotion &&
                                 !_settings.ReduceEffects &&
                                 _hasMediaTrack;
            if (!shouldCapture)
            {
                StopBeatCapture();
                return;
            }

            if (_beatDetector != null)
                return;

            try
            {
                MMDevice captureDevice = null;
                try
                {
                    var enumerator = new MMDeviceEnumerator();
                    captureDevice = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
                }
                catch { }

                AudioBeatDetector detector = null;
                if (captureDevice != null)
                {
                    try { detector = new AudioBeatDetector(captureDevice); } catch { }
                }
                if (detector == null)
                {
                    detector = new AudioBeatDetector();
                }

                detector.BeatDetected += OnBeatDetected;
                detector.AudioLevelAvailable += OnAudioLevelAvailable;
                detector.SpectrumAvailable += OnSpectrumAvailable;
                detector.Spectrum20Available += OnSpectrum20Available;
                _beatDetector = detector;
                _latestAudioLevel = 0;
                _smoothedAudioLevel = 0;
                _backgroundBeatPulse = 0;
                _hasRealSpectrum = false;
                Array.Clear(_targetSpectrum, 0, 7);
                Array.Clear(_currentSpectrum, 0, 7);
                Array.Clear(_targetSpectrum20, 0, 20);
                Array.Clear(_currentSpectrum20, 0, 20);
                _lastBeatVisualUpdateUtc = DateTime.UtcNow;
                _beatVisualTimer.Start();
                detector.Start();

                Border[] bars = { Wave1, Wave2, Wave3, Wave4, Wave5 };
                foreach (var bar in bars)
                {
                    bar.BeginAnimation(FrameworkElement.HeightProperty, null);
                }

                if (LiveVisualizerBadge != null)
                    LiveVisualizerBadge.Visibility = Visibility.Visible;

                SmallArtScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
                SmallArtScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
                SmallArtScale.ScaleX = 1;
                SmallArtScale.ScaleY = 1;
            }
            catch (Exception ex)
            {
                StopBeatCapture();
                Debug.WriteLine($"Audio beat sync is unavailable: {ex}");
            }
        }

        void UpdateProgressPosition(double width, bool animate)
        {
            if (!animate || _settings.ReducedMotion)
            {
                ProgressFill.BeginAnimation(FrameworkElement.WidthProperty, null);
                ProgressPlayheadTransform.BeginAnimation(TranslateTransform.XProperty, null);
                ProgressFill.Width = width;
                ProgressPlayheadTransform.X = width - ProgressPlayhead.Width / 2;
            }
            else
            {
                var duration = TimeSpan.FromMilliseconds(400 / _settings.AnimationSpeed);
                var easing = new CubicEase { EasingMode = EasingMode.EaseOut };
                ProgressFill.BeginAnimation(FrameworkElement.WidthProperty,
                    new DoubleAnimation(width, duration) { EasingFunction = easing });
                ProgressPlayheadTransform.BeginAnimation(TranslateTransform.XProperty,
                    new DoubleAnimation(width - ProgressPlayhead.Width / 2, duration)
                    {
                        EasingFunction = easing
                    });
            }

            ProgressPlayhead.Opacity = _isPlaying ? 1 : 0.7;
        }

        void StopBeatCapture()
        {
            AudioBeatDetector detector = _beatDetector;
            _beatDetector = null;
            _backgroundBeatPulse = 0;
            _hasRealSpectrum = false;
            AlbumGlow.Opacity = 0;
            AlbumGlowSecondary.Opacity = 0;
            BeatGlowHalo.Opacity = 0;
            if (detector == null)
                return;

            detector.BeatDetected -= OnBeatDetected;
            detector.AudioLevelAvailable -= OnAudioLevelAvailable;
            detector.SpectrumAvailable -= OnSpectrumAvailable;
            detector.Spectrum20Available -= OnSpectrum20Available;
            detector.Dispose();
            _beatVisualTimer.Stop();
            _latestAudioLevel = 0;
            _smoothedAudioLevel = 0;
            Array.Clear(_targetSpectrum, 0, 7);
            Array.Clear(_currentSpectrum, 0, 7);
            Array.Clear(_targetSpectrum20, 0, 20);
            Array.Clear(_currentSpectrum20, 0, 20);
            ProgressFill.Opacity = 1;
            ProgressPlayheadScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            ProgressPlayheadScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            ProgressPlayheadScale.ScaleX = 1;
            ProgressPlayheadScale.ScaleY = 1;

            PillBeatPulse.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            PillBeatPulse.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            PillBeatPulse.ScaleX = 1;
            PillBeatPulse.ScaleY = 1;

            SmallArtScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            SmallArtScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            SmallArtScale.ScaleX = 1;
            SmallArtScale.ScaleY = 1;

            Border[] bars = { Wave1, Wave2, Wave3, Wave4 };
            foreach (var bar in bars)
            {
                bar.BeginAnimation(FrameworkElement.HeightProperty, null);
                bar.Height = 4;
            }

            if (LiveVisualizerBadge != null)
                LiveVisualizerBadge.Visibility = Visibility.Collapsed;

            if (EB1 != null)
            {
                Border[] ebBars = { EB1, EB2, EB3, EB4 };
                foreach (var b in ebBars) b.Height = 3;
            }

            if (ProgressTrackScale != null)
            {
                ProgressTrackScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
                ProgressTrackScale.ScaleY = 1.0;
            }
            if (ProgressPlayheadScale != null)
            {
                ProgressPlayheadScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
                ProgressPlayheadScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
                ProgressPlayheadScale.ScaleX = 1.0;
                ProgressPlayheadScale.ScaleY = 1.0;
            }
            if (ProgressBarBeatGlow != null)
            {
                ProgressBarBeatGlow.Opacity = 0;
                ProgressBarBeatGlow.Height = 10;
            }
            _beatScaleImpulse = 0f;
        }

        void OnAudioLevelAvailable(float level)
        {
            _latestAudioLevel = level;
        }

        void OnSpectrumAvailable(float[] spectrum)
        {
            if (spectrum == null || spectrum.Length < 7) return;
            for (int i = 0; i < 7; i++)
            {
                _targetSpectrum[i] = spectrum[i];
            }
            _hasRealSpectrum = true;
        }

        void OnSpectrum20Available(float[] spectrum)
        {
            if (spectrum == null || spectrum.Length < 20) return;
            for (int i = 0; i < 20; i++)
            {
                _targetSpectrum20[i] = spectrum[i];
            }
            _hasRealSpectrum = true;
        }

        void UpdateBeatVisual()
        {
            if (!_isPlaying || !_hasMediaTrack)
            {
                AlbumGlow.Opacity = 0;
                AlbumGlowSecondary.Opacity = 0;
                BeatGlowHalo.Opacity = 0;
                if (ProgressBarBeatGlow != null) ProgressBarBeatGlow.Opacity = 0;
                if (LiveVisualizerBadge != null) LiveVisualizerBadge.Visibility = Visibility.Collapsed;
                return;
            }

            DateTime now = DateTime.UtcNow;
            double elapsedSeconds = Math.Max(0, (now - _lastBeatVisualUpdateUtc).TotalSeconds);
            _lastBeatVisualUpdateUtc = now;

            // Exponential decay of transient beat pulse (~180ms decay window)
            _backgroundBeatPulse *= Math.Exp(-elapsedSeconds * 6.0);

            // Responsive tracking of actual audio level
            double targetLevel = _latestAudioLevel;
            double response = targetLevel > _smoothedAudioLevel ? 0.78 : 0.20;
            _smoothedAudioLevel += (targetLevel - _smoothedAudioLevel) * response;

            double effectiveLevel = _smoothedAudioLevel;
            double glowPulse = _backgroundBeatPulse;

            // ================= 1. Background Beat & Audio Synchronization =================
            // Halo inside the island squircle
            double haloBase = _currentState == IslandState.Compact ? 0.18 : 0.12;
            double haloTarget = haloBase + effectiveLevel * 0.30 + glowPulse * 0.58;
            BeatGlowHalo.Opacity = Math.Clamp(haloTarget, 0.0, 0.95);
            BeatGlowHaloBrush.RadiusX = 0.80 + glowPulse * 0.35;
            BeatGlowHaloBrush.RadiusY = 1.05 + glowPulse * 0.45;

            // Internal Liquid Glass Album Glow
            double albumBase = _currentState == IslandState.Compact ? 0.16 : 0.12;
            AlbumGlow.Opacity = Math.Clamp(albumBase + effectiveLevel * 0.25 + glowPulse * 0.60, 0.0, 0.95);
            AlbumGlowSecondary.Opacity = Math.Clamp(0.08 + effectiveLevel * 0.18 + glowPulse * 0.40, 0.0, 0.70);

            // Specular rim highlight dynamic illumination
            GlassHighlight.Opacity = Math.Clamp(0.68 + glowPulse * 0.32, 0.0, 1.0);

            // Dynamic breathing and pulsation of background thumbnail artwork
            if (ThumbnailCanvas.Visibility == Visibility.Visible)
            {
                ThumbnailCanvas.Opacity = Math.Clamp(0.88 + glowPulse * 0.12, 0.0, 1.0);
                double bgScale = 1.0 + glowPulse * 0.025 + effectiveLevel * 0.015;
                ThumbnailCanvasScaleOne.ScaleX = ThumbnailCanvasScaleOne.ScaleY = bgScale;
                ThumbnailCanvasScaleTwo.ScaleX = ThumbnailCanvasScaleTwo.ScaleY = bgScale;
            }

            // ================= 2. Compact Mode: 5-Bar Liquid Wave Visualizer =================
            if (_currentState == IslandState.Compact && WaveformBars.Visibility == Visibility.Visible)
            {
                Border[] bars = { Wave1, Wave2, Wave3, Wave4, Wave5 };
                double[] maxRange = { 9.0, 14.5, 12.0, 15.0, 8.5 };
                int[] bandIndices = { 0, 1, 3, 5, 6 };

                for (int i = 0; i < bars.Length; i++)
                {
                    int bIdx = bandIndices[i];
                    double targetVal = _hasRealSpectrum ? _targetSpectrum[bIdx] : (effectiveLevel * 0.40);
                    double attackDecay = targetVal > _currentSpectrum[bIdx] ? 0.82 : 0.20;
                    _currentSpectrum[bIdx] += (float)((targetVal - _currentSpectrum[bIdx]) * attackDecay);

                    // Bass/mid bars get extra bounce from kick drum beats
                    double beatBoost = (i <= 2) ? glowPulse * 3.6 : glowPulse * 1.5;
                    double h = 3.0 + _currentSpectrum[bIdx] * maxRange[i] + beatBoost;
                    bars[i].Height = Math.Max(3.0, Math.Min(16.0, h));
                }
            }

            // ================= 3. Expanded Mode: Centered Music Bar Beat Animation =================
            if (_currentState == IslandState.Expanded)
            {
                // Apple Music Live Visualizer Badge in header
                if (LiveVisualizerBadge != null)
                {
                    if (LiveVisualizerBadge.Visibility != Visibility.Visible)
                        LiveVisualizerBadge.Visibility = Visibility.Visible;

                    Border[] ebBars = { EB1, EB2, EB3, EB4 };
                    double[] ebMax = { 8.0, 12.0, 10.0, 7.0 };
                    int[] ebIndices = { 0, 1, 3, 5 };
                    for (int i = 0; i < 4; i++)
                    {
                        int bIdx = ebIndices[i];
                        double val = _currentSpectrum[bIdx];
                        double bh = 3.0 + val * ebMax[i] + (i <= 1 ? glowPulse * 2.5 : glowPulse * 1.0);
                        ebBars[i].Height = Math.Max(3.0, Math.Min(13.0, bh));
                    }
                }

                // Centered Music Bar: physically moves and grooves dynamically to beats & rhythm
                if (MediaSeekControls.Visibility == Visibility.Visible)
                {
                    _beatScaleImpulse *= 0.86f;
                    double combinedBeat = Math.Max(glowPulse, _beatScaleImpulse);

                    if (ProgressTrackScale != null)
                    {
                        double trackScaleY = 1.0 + (combinedBeat * 0.50) + (effectiveLevel * 0.25);
                        ProgressTrackScale.ScaleY = Math.Clamp(trackScaleY, 1.0, 1.95);
                    }

                    // Ambient neon glow blooming directly around the centered bar
                    if (ProgressBarBeatGlow != null)
                    {
                        ProgressBarBeatGlow.Opacity = Math.Clamp(combinedBeat * 0.92 + effectiveLevel * 0.40, 0.0, 1.0);
                        ProgressBarBeatGlow.Height = 10 + combinedBeat * 8.0 + effectiveLevel * 4.0;
                    }

                    // Playhead thumb knob dynamic beat bounce
                    if (ProgressPlayheadScale != null)
                    {
                        double thumbScale = 1.0 + combinedBeat * 0.35 + effectiveLevel * 0.20;
                        ProgressPlayheadScale.ScaleX = thumbScale;
                        ProgressPlayheadScale.ScaleY = thumbScale;
                    }
                }
            }
        }

        void OnBeatDetected(float strength)
        {
            if (!Dispatcher.HasShutdownStarted)
                Dispatcher.BeginInvoke(DispatcherPriority.Render,
                    new Action(() => AnimateBeat(strength)));
        }

        void AnimateBeat(float strength)
        {
            if (!_isPlaying || !_hasMediaTrack)
                return;

            _backgroundBeatPulse = Math.Max(_backgroundBeatPulse, 0.75 + strength * 0.25);
            _beatScaleImpulse = Math.Max(_beatScaleImpulse, 0.40f + strength * 0.60f);

            if (_settings.ReducedMotion)
                return;

            // Centered bar scale pulse (tactile physical speaker thump on the island)
            double scalePeak = _currentState == IslandState.Compact ? (1.025 + strength * 0.02) : (1.012 + strength * 0.015);
            var pillPulse = new DoubleAnimationUsingKeyFrames
            {
                Duration = TimeSpan.FromMilliseconds(180),
                FillBehavior = FillBehavior.Stop
            };
            pillPulse.KeyFrames.Add(new SplineDoubleKeyFrame(1.0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
            pillPulse.KeyFrames.Add(new SplineDoubleKeyFrame(scalePeak, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(50)), new KeySpline(0.1, 0.9, 0.2, 1.0)));
            pillPulse.KeyFrames.Add(new SplineDoubleKeyFrame(1.0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(180)), new KeySpline(0.2, 0.0, 0.4, 1.0)));
            PillBeatPulse.BeginAnimation(ScaleTransform.ScaleXProperty, pillPulse);
            PillBeatPulse.BeginAnimation(ScaleTransform.ScaleYProperty, pillPulse);

            // Album art thumbnail punch in compact centered bar
            if (_currentState == IslandState.Compact)
            {
                double artPeak = 1.0 + (0.09 + strength * 0.09);
                var artPulse = new DoubleAnimationUsingKeyFrames
                {
                    Duration = TimeSpan.FromMilliseconds(180),
                    FillBehavior = FillBehavior.Stop
                };
                artPulse.KeyFrames.Add(new SplineDoubleKeyFrame(1.0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
                artPulse.KeyFrames.Add(new SplineDoubleKeyFrame(artPeak, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(50)), new KeySpline(0.1, 0.9, 0.2, 1.0)));
                artPulse.KeyFrames.Add(new SplineDoubleKeyFrame(1.0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(180)), new KeySpline(0.2, 0.0, 0.4, 1.0)));
                SmallArtScale.BeginAnimation(ScaleTransform.ScaleXProperty, artPulse);
                SmallArtScale.BeginAnimation(ScaleTransform.ScaleYProperty, artPulse);
            }
        }

        void UpdateProgress()
        {
            if (_session == null) return;
            try
            {
                var info = _session.GetPlaybackInfo();
                bool sessionPlaying = info?.PlaybackStatus ==
                    GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
                if (sessionPlaying != _isPlaying)
                    RefreshPlayback();

                if (_currentState != IslandState.Expanded) return;
                var t = _session.GetTimelineProperties();
                var duration = t.EndTime - t.StartTime;
                double totalSec = duration.TotalSeconds;
                if (totalSec <= 1)
                {
                    _playbackProgress = 0;
                    UpdateProgressPosition(0, false);
                    TimeCurrent.Text = "0:00";
                    TimeTotal.Text = "0:00";
                    MediaSeekControls.Visibility = Visibility.Collapsed;
                    return;
                }
                MediaSeekControls.Visibility = Visibility.Visible;

                var pos = t.Position - t.StartTime;
                if (info?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing)
                    pos += DateTimeOffset.Now - t.LastUpdatedTime;

                if (pos < TimeSpan.Zero) pos = TimeSpan.Zero;
                if (pos > duration) pos = duration;

                TimeCurrent.Text = FormatTime(pos);
                TimeTotal.Text = FormatTime(duration);

                _playbackProgress = Math.Max(0, Math.Min(1, pos.TotalSeconds / totalSec));
                UpdateProgressPosition(
                    ProgressTrack.ActualWidth * _playbackProgress,
                    _isPlaying);
            }
            catch { }
        }

        static string FormatTime(TimeSpan ts)
        {
            if (ts.TotalHours >= 1)
                return $"{(int)ts.TotalHours}:{ts.Minutes:D2}:{ts.Seconds:D2}";
            return $"{(int)ts.TotalMinutes}:{ts.Seconds:D2}";
        }

        // ================= Event-Driven Windows Power & Battery Architecture =================

        void OnBatterySaverChanged(bool isBatterySaver)
        {
            Dispatcher.InvokeAsync(() =>
            {
                UpdateBeatCapture();
                if (isBatterySaver)
                {
                    ShowStatusAlert("Battery Saver", "Visual effects reduced to conserve power", "⚡", "#20FFD60A", "ON", "#FFD60A", 2500);
                }
            });
        }

        void OnPowerEventOccurred(PowerEventInfo info)
        {
            Dispatcher.InvokeAsync(() =>
            {
                _hasBattery = info.HasBattery;
                _isCharging = info.IsCharging;
                _batteryPercent = info.Percent;
                _lastPowerEventInfo = info;
                UpdateCompactActivity();
                WakeFromIdle();

                if (!_settings.PowerBannerEnabled)
                    return;

                if (_settings.DoNotDisturb && info.EventType != PowerEventType.CriticalBattery)
                    return;

                if (_settings.HideOnFullscreen && SystemWindowHelper.IsExclusiveFullscreenRunning())
                {
                    if (info.EventType != PowerEventType.CriticalBattery || !_settings.CriticalOverFullscreen)
                        return;
                }

                ShowPowerAlert(info);
            });
        }

        public void ShowPowerAlert(PowerEventInfo info)
        {
            WakeFromIdle();
            _lastPowerEventInfo = info;
            _prePowerBannerState = (_currentState == IslandState.Alert) ? IslandState.Compact : _currentState;

            if (info.EventType == PowerEventType.PluggedIn || info.EventType == PowerEventType.FullyCharged)
            {
                ShowBatteryAlert(isCharging: true, percent: info.Percent);
                return;
            }
            if (info.EventType == PowerEventType.LowBattery || info.EventType == PowerEventType.CriticalBattery)
            {
                ShowBatteryAlert(isCharging: false, percent: info.Percent);
                return;
            }
            if (info.EventType == PowerEventType.Unplugged)
            {
                ShowBatteryAlert(isCharging: false, percent: info.Percent);
                return;
            }

            ResetAlertDecorations();

            if (_settings.PlayPowerSounds)
            {
                try { System.Media.SystemSounds.Asterisk.Play(); } catch { }
            }

            SetAlertAppIcon(null);
            int durationMs = 3200;
            Color accentColor = Color.FromRgb(0x30, 0xD1, 0x58);

            switch (info.EventType)
            {
                case PowerEventType.PluggedIn:
                    AlertIcon.Text = "⚡";
                    AlertIconBg.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#2A30D158"));
                    accentColor = Color.FromRgb(0x30, 0xD1, 0x58);
                    AlertBatteryRing.BorderBrush = new SolidColorBrush(accentColor);
                    PowerSpark.Foreground = new SolidColorBrush(Color.FromRgb(0x8C, 0xFF, 0xD2));
                    AlertBatteryRing.Opacity = 1;
                    AlertTitle.Text = "Charging";
                    AlertSubtitle.Text = info.Subtitle;
                    durationMs = 3200;
                    AnimatePowerPlugSlide(true);
                    break;

                case PowerEventType.FullyCharged:
                    AlertIcon.Text = "⚡";
                    AlertIconBg.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#2A30D158"));
                    accentColor = Color.FromRgb(0x30, 0xD1, 0x58);
                    AlertBatteryRing.BorderBrush = new SolidColorBrush(accentColor);
                    PowerSpark.Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0xC0, 0x72));
                    AlertBatteryRing.Opacity = 1;
                    AlertTitle.Text = "Fully Charged";
                    AlertSubtitle.Text = "100% • Battery Full";
                    durationMs = 3200;
                    break;

                case PowerEventType.Unplugged:
                    AlertIcon.Text = "🔋";
                    AlertIconBg.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#2AFF9F0A"));
                    accentColor = Color.FromRgb(0xFF, 0x9F, 0x0A);
                    AlertBatteryRing.BorderBrush = new SolidColorBrush(accentColor);
                    AlertBatteryRing.Opacity = 0.7;
                    AlertTitle.Text = "Unplugged";
                    AlertSubtitle.Text = info.Subtitle;
                    durationMs = 3200;
                    AnimatePowerPlugSlide(false);
                    break;

                case PowerEventType.LowBattery:
                    AlertIcon.Text = "🪫";
                    AlertIconBg.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#2AFF9F0A"));
                    accentColor = Color.FromRgb(0xFF, 0x9F, 0x0A);
                    AlertBatteryRing.BorderBrush = new SolidColorBrush(accentColor);
                    AlertBatteryRing.Opacity = 0.9;
                    AlertTitle.Text = "Low Battery";
                    AlertSubtitle.Text = info.Subtitle;
                    durationMs = 5000;
                    break;

                case PowerEventType.CriticalBattery:
                    AlertIcon.Text = "🪫";
                    AlertIconBg.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#2AFF453A"));
                    accentColor = Color.FromRgb(0xFF, 0x45, 0x3A);
                    AlertBatteryRing.BorderBrush = new SolidColorBrush(accentColor);
                    AlertBatteryRing.Opacity = 1;
                    AlertTitle.Text = "Critical Battery";
                    AlertSubtitle.Text = info.Subtitle;
                    durationMs = 7000;
                    AnimateCriticalGentlePulse();
                    break;

                case PowerEventType.ChargeLimitReached:
                    AlertIcon.Text = "🔋";
                    AlertIconBg.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#2A0A84FF"));
                    accentColor = Color.FromRgb(0x0A, 0x84, 0xFF);
                    AlertBatteryRing.BorderBrush = new SolidColorBrush(accentColor);
                    AlertBatteryRing.Opacity = 1;
                    AlertTitle.Text = "Charge Limit Reached";
                    AlertSubtitle.Text = info.Subtitle;
                    durationMs = 3500;
                    break;

                default:
                    AlertIcon.Text = "⚡";
                    AlertIconBg.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#2A30D158"));
                    accentColor = Color.FromRgb(0x30, 0xD1, 0x58);
                    AlertBatteryRing.BorderBrush = new SolidColorBrush(accentColor);
                    AlertBatteryRing.Opacity = 1;
                    AlertTitle.Text = info.Title ?? "Power";
                    AlertSubtitle.Text = info.Subtitle ?? "";
                    durationMs = 3200;
                    break;
            }

            AlertSubtitle.Visibility = Visibility.Visible;
            AlertMetric.Text = info.Metric;
            AlertMetric.Foreground = new SolidColorBrush(accentColor);
            AlertDot.Fill = new SolidColorBrush(accentColor);
            AlertPillBadge.Background = new SolidColorBrush(Color.FromArgb(0x26, accentColor.R, accentColor.G, accentColor.B));
            AlertPillBadge.Visibility = Visibility.Visible;

            _isNotificationPopupActive = true;
            _notificationPopupTimer.Stop();
            _notificationPopupTimer.Interval = TimeSpan.FromMilliseconds(durationMs);
            _notificationPopupTimer.Start();

            SwitchState(IslandState.Alert, 340, 50, animMs: 360);
            AnimateAlertEntry(accentColor);
            ShowNotificationPopup();
            ScheduleCollapse(durationMs);
        }

        void AnimatePowerPlugSlide(bool isPlugIn)
        {
            if (_settings.ReducedMotion || _settings.ReduceEffects)
            {
                PowerSpark.Visibility = Visibility.Collapsed;
                return;
            }

            PowerSpark.Visibility = Visibility.Visible;
            PowerSpark.Opacity = 0.9;
            AlertBatteryRing.Opacity = 0.85;
            AlertBatteryRingScale.ScaleX = 0.72;
            AlertBatteryRingScale.ScaleY = 0.72;
            var ringScale = new DoubleAnimationUsingKeyFrames
            {
                Duration = TimeSpan.FromMilliseconds(620),
                RepeatBehavior = new RepeatBehavior(4)
            };
            ringScale.KeyFrames.Add(new SplineDoubleKeyFrame(0.72, KeyTime.FromTimeSpan(TimeSpan.Zero)));
            ringScale.KeyFrames.Add(new SplineDoubleKeyFrame(1.45, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(310))));
            ringScale.KeyFrames.Add(new SplineDoubleKeyFrame(0.72, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(620))));
            AlertBatteryRingScale.BeginAnimation(ScaleTransform.ScaleXProperty, ringScale);
            AlertBatteryRingScale.BeginAnimation(ScaleTransform.ScaleYProperty, ringScale);

            var ringOpacity = new DoubleAnimationUsingKeyFrames
            {
                Duration = TimeSpan.FromMilliseconds(620),
                RepeatBehavior = new RepeatBehavior(4)
            };
            ringOpacity.KeyFrames.Add(new LinearDoubleKeyFrame(0.9, KeyTime.FromTimeSpan(TimeSpan.Zero)));
            ringOpacity.KeyFrames.Add(new LinearDoubleKeyFrame(0.08, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(620))));
            AlertBatteryRing.BeginAnimation(UIElement.OpacityProperty, ringOpacity);

            AlertIconTranslate.X = isPlugIn ? -10 : 0;
            var iconSlide = new DoubleAnimation(isPlugIn ? 0 : -7,
                TimeSpan.FromMilliseconds(isPlugIn ? 380 : 420))
            {
                EasingFunction = new BackEase
                {
                    EasingMode = EasingMode.EaseOut,
                    Amplitude = isPlugIn ? 0.35 : 0.15
                }
            };
            AlertIconTranslate.BeginAnimation(TranslateTransform.XProperty, iconSlide);

            if (isPlugIn)
            {
                PowerSparkTranslate.X = -12;
                PowerSparkTranslate.Y = 12;
                PowerSpark.Opacity = 0;
                var sparkTravel = new DoubleAnimationUsingKeyFrames
                {
                    Duration = TimeSpan.FromMilliseconds(720),
                    RepeatBehavior = new RepeatBehavior(3)
                };
                sparkTravel.KeyFrames.Add(new SplineDoubleKeyFrame(-12, KeyTime.FromTimeSpan(TimeSpan.Zero)));
                sparkTravel.KeyFrames.Add(new SplineDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(240))));
                sparkTravel.KeyFrames.Add(new SplineDoubleKeyFrame(12, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(720))));
                var sparkFade = new DoubleAnimationUsingKeyFrames
                {
                    Duration = TimeSpan.FromMilliseconds(720),
                    RepeatBehavior = new RepeatBehavior(3)
                };
                sparkFade.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
                sparkFade.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(170))));
                sparkFade.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(720))));
                PowerSparkTranslate.BeginAnimation(TranslateTransform.YProperty, sparkTravel);
                PowerSpark.BeginAnimation(UIElement.OpacityProperty, sparkFade);
                AlertIconRotate.Angle = 0;
            }
            else
            {
                PowerSparkTranslate.X = 0;
                PowerSparkTranslate.Y = 0;
                var sparkExit = new DoubleAnimation(13, TimeSpan.FromMilliseconds(430))
                {
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn }
                };
                PowerSparkTranslate.BeginAnimation(TranslateTransform.XProperty, sparkExit);
                PowerSparkTranslate.BeginAnimation(TranslateTransform.YProperty,
                    new DoubleAnimation(-14, TimeSpan.FromMilliseconds(430))
                    {
                        EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn }
                    });
                PowerSpark.BeginAnimation(UIElement.OpacityProperty,
                    new DoubleAnimation(0, TimeSpan.FromMilliseconds(430)));
                var iconTilt = new DoubleAnimationUsingKeyFrames
                {
                    Duration = TimeSpan.FromMilliseconds(480)
                };
                iconTilt.KeyFrames.Add(new SplineDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
                iconTilt.KeyFrames.Add(new SplineDoubleKeyFrame(-15, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(180))));
                iconTilt.KeyFrames.Add(new SplineDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(480))));
                AlertIconRotate.BeginAnimation(RotateTransform.AngleProperty, iconTilt);
            }
        }

        void AnimateCriticalGentlePulse()
        {
            if (_settings.ReducedMotion) return;

            var pulse = new DoubleAnimation(1.0, 1.08, TimeSpan.FromMilliseconds(1000))
            {
                AutoReverse = true,
                RepeatBehavior = new RepeatBehavior(3),
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
            };
            AlertIconScale.BeginAnimation(ScaleTransform.ScaleXProperty, pulse);
            AlertIconScale.BeginAnimation(ScaleTransform.ScaleYProperty, pulse);
        }

        public void ShowChargingAlert(byte percent)
        {
            ShowPowerAlert(new PowerEventInfo
            {
                EventType = PowerEventType.PluggedIn,
                HasBattery = true,
                IsCharging = true,
                Percent = percent,
                EstimatedSecondsRemaining = -1,
                Title = "Charging",
                Subtitle = $"{percent}% • Connected to Power",
                Metric = $"{percent}%"
            });
        }

        public void ShowNotificationAlert(string title, string body, string icon = "💬")
        {
            var notif = new IslandNotification(
                appName: title,
                title: title,
                message: body,
                appIconBytes: null,
                appUserModelId: (title != null && title.IndexOf("whatsapp", StringComparison.OrdinalIgnoreCase) >= 0) ? "5319275A.WhatsAppDesktop_cv1g1gvanyjgm!App" : ""
            );
            ShowAppNotification(notif);
        }

        void ShowAppNotification(IslandNotification notification)
        {
            WakeFromIdle();
            if (!_settings.AppNotificationsEnabled ||
                _settings.MutedNotificationApps.Contains(notification.AppName,
                    StringComparer.OrdinalIgnoreCase))
                return;

            ResetAlertDecorations();
            _activeNotification = notification;
            _notificationExpiryTimer.Stop();
            _notificationExpiryTimer.Start();
            _isNotificationPopupActive = true;
            _notificationPopupTimer.Stop();
            _notificationPopupTimer.Interval = TimeSpan.FromSeconds(_settings.NotificationDurationSeconds);
            _notificationPopupTimer.Start();

            PresentAppNotification(notification);
            ShowNotificationPopup();
        }

        void ShowNotificationPopup()
        {
            double targetTop = _settings.TopMargin;
            double hiddenTop = targetTop - ActualHeight;

            BeginAnimation(TopProperty, null);
            BeginAnimation(OpacityProperty, null);
            Top = hiddenTop;
            Opacity = 0;
            _isAutoHidden = false;

            // Ensure window receives mouse clicks (remove WS_EX_TRANSPARENT)
            try
            {
                var hwnd = new WindowInteropHelper(this).Handle;
                if (hwnd != IntPtr.Zero)
                {
                    int ex = GetWindowLong(hwnd, GWL_EXSTYLE);
                    SetWindowLong(hwnd, GWL_EXSTYLE, ex & ~0x00000020);
                    SetWindowPos(hwnd, HWND_TOPMOST, 0, 0, 0, 0,
                        SWP_NOMOVE | SWP_NOSIZE | SWP_SHOWWINDOW);
                }
            }
            catch { }

            if (!IsVisible)
                Show();
            EnsureIslandTopmost();
            UpdateIdleEyesAnimation();

            if (_settings.ReducedMotion)
            {
                Top = targetTop;
                BeginAnimation(OpacityProperty,
                    new DoubleAnimation(1, TimeSpan.FromMilliseconds(180)));
                return;
            }

            var drop = new DoubleAnimation(hiddenTop, targetTop,
                TimeSpan.FromMilliseconds(360))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            drop.Completed += (sender, args) =>
            {
                BeginAnimation(TopProperty, null);
                Top = targetTop;
            };
            BeginAnimation(TopProperty, drop);
            var fade = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            BeginAnimation(OpacityProperty, fade);
        }

        void PresentAppNotification(IslandNotification notification)
        {
            if (notification == null)
                return;

            SetAlertAppIcon(notification.AppIconBytes);
            if (notification.IsWhatsApp)
            {
                AlertIconBg.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#2A25D366"));
                if (AlertAppIcon.Visibility != Visibility.Visible)
                {
                    AlertIcon.Visibility = Visibility.Visible;
                    AlertIcon.Text = "💬";
                }
            }
            else
            {
                AlertIconBg.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#2A007AFF"));
                if (AlertAppIcon.Visibility != Visibility.Visible)
                {
                    AlertIcon.Visibility = Visibility.Visible;
                    AlertIcon.Text = "🔔";
                }
            }
            AlertTitle.Text = notification.Title;
            AlertSubtitle.Text = notification.Message;
            AlertSubtitle.Visibility = string.IsNullOrWhiteSpace(notification.Message)
                ? Visibility.Collapsed
                : Visibility.Visible;
            AlertMetric.Visibility = Visibility.Collapsed;
            AlertPillBadge.Visibility = Visibility.Collapsed;

            UpdateCompactActivity();
            UpdateExpandedActivity();
            _expandedPage = "notification";
            SwitchState(IslandState.Alert, 340, 50, animMs: 360);
            AnimateAlertEntry(notification.IsWhatsApp ? Color.FromRgb(0x25, 0xD3, 0x66) : Color.FromArgb(0xFF, 0x00, 0x7A, 0xFF));
            ScheduleCollapse(_settings.NotificationDurationSeconds * 1000);
        }

        void NotificationPanel_MouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton != MouseButton.Left || _activeNotification == null)
                return;

            for (DependencyObject current = e.OriginalSource as DependencyObject;
                 current != null && !ReferenceEquals(current, NotificationPanel);
                 current = VisualTreeHelper.GetParent(current))
            {
                if (current is Button)
                    return;
            }

            e.Handled = true;
            OpenActiveNotificationApp();
        }

        void OpenNotificationApp_Click(object sender, RoutedEventArgs e)
        {
            e.Handled = true;
            OpenActiveNotificationApp();
        }

        void OpenActiveNotificationApp()
        {
            IslandNotification notification = _activeNotification;
            if (notification == null)
                return;

            try
            {
                LaunchNotificationApp(notification);
                _isNotificationPopupActive = false;
                _notificationPopupTimer.Stop();
                SwitchState(IslandState.Compact, animMs: 240);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this,
                    $"{notification.AppName} could not be opened.\n\n{ex.Message}",
                    "App unavailable", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        void ShareWhatsAppFile_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new Microsoft.Win32.OpenFileDialog
            {
                Title = "Choose files to stage for WhatsApp",
                Multiselect = true,
                CheckFileExists = true
            };
            if (dialog.ShowDialog(this) != true)
                return;

            if (!FileShareRequest.TryCreate(dialog.FileNames, out FileShareRequest request))
            {
                MessageBox.Show(this, "The selected files could not be prepared for sharing.",
                    "WhatsApp file sharing", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            try
            {
                var actions = new ContentActionWindow(request) { Owner = this };
                actions.Show();
                actions.Activate();
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, $"The file actions window could not be opened.\n\n{ex.Message}",
                    "WhatsApp file sharing", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        void SetNotificationAppIcon(byte[] iconBytes)
        {
            NotificationAppIcon.Source = null;
            NotificationAppIcon.Visibility = Visibility.Collapsed;
            NotificationFallbackIcon.Visibility = Visibility.Visible;
            if (_activeNotification != null && _activeNotification.IsWhatsApp)
            {
                NotificationFallbackIcon.Text = "💬";
                NotificationFallbackFrame.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#2A25D366"));
            }
            else
            {
                NotificationFallbackIcon.Text = "🔔";
                NotificationFallbackFrame.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#2A007AFF"));
            }

            if (iconBytes == null || iconBytes.Length == 0)
                return;

            try
            {
                using (var stream = new MemoryStream(iconBytes, writable: false))
                {
                    var icon = new BitmapImage();
                    icon.BeginInit();
                    icon.CacheOption = BitmapCacheOption.OnLoad;
                    icon.StreamSource = stream;
                    icon.EndInit();
                    icon.Freeze();
                    NotificationAppIcon.Source = icon;
                    NotificationAppIcon.Visibility = Visibility.Visible;
                    NotificationFallbackIcon.Visibility = Visibility.Collapsed;
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Displaying notification app icon failed: {ex}");
            }
        }

        void SetAlertAppIcon(byte[] iconBytes)
        {
            AlertAppIcon.Source = null;
            AlertAppIcon.Visibility = Visibility.Collapsed;
            AlertIcon.Visibility = Visibility.Visible;
            if (iconBytes == null || iconBytes.Length == 0)
                return;

            try
            {
                using (var stream = new MemoryStream(iconBytes, writable: false))
                {
                    var icon = new BitmapImage();
                    icon.BeginInit();
                    icon.CacheOption = BitmapCacheOption.OnLoad;
                    icon.StreamSource = stream;
                    icon.EndInit();
                    icon.Freeze();
                    AlertAppIcon.Source = icon;
                    AlertAppIcon.Visibility = Visibility.Visible;
                    AlertIcon.Visibility = Visibility.Collapsed;
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Displaying notification app icon failed: {ex}");
            }
        }

        // ================= Handlers =================

        void MenuNowPlaying_Click(object sender, RoutedEventArgs e) => ExpandNowPlaying();

        void OpenWindowsSetting_Click(object sender, RoutedEventArgs e)
        {
            string settingsUri = (sender as MenuItem)?.Tag as string;
            if (string.IsNullOrWhiteSpace(settingsUri) ||
                !settingsUri.StartsWith("ms-settings:", StringComparison.OrdinalIgnoreCase))
            {
                MessageBox.Show(this, "The selected Windows Settings shortcut is invalid.",
                    "Settings shortcut unavailable", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            try
            {
                Process.Start(new ProcessStartInfo("explorer.exe", settingsUri)
                {
                    UseShellExecute = true
                });
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, $"Windows Settings could not open {settingsUri}.\n\n{ex.Message}",
                    "Windows Settings unavailable", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        void IslandSettings_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var dialog = new IslandSettingsWindow(_settings) { Owner = this };
                if (dialog.ShowDialog() != true)
                    return;

                AppSettings updated = dialog.ResultSettings;
                bool previousStartupState = File.Exists(GetStartupShortcutPath());
                try
                {
                    if (updated.LaunchAtSignIn != previousStartupState)
                        SetStartupShortcut(updated.LaunchAtSignIn);
                    SettingsStore.Save(updated, allowRepair: true);
                }
                catch (Exception ex)
                {
                    try
                    {
                        if (updated.LaunchAtSignIn != previousStartupState)
                            SetStartupShortcut(previousStartupState);
                    }
                    catch (Exception rollbackException)
                    {
                        Debug.WriteLine($"Restoring the sign-in shortcut failed: {rollbackException}");
                    }

                    MessageBox.Show(this, $"Settings could not be saved.\n\n{ex.Message}",
                        "Settings save failed", MessageBoxButton.OK, MessageBoxImage.Error);
                    return;
                }

                _settings = updated;
                MenuStartup.IsChecked = _settings.LaunchAtSignIn;
                ApplySettings();
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, $"Island settings could not be opened.\n\n{ex.Message}",
                    "Settings unavailable", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        void ApplySettings()
        {
            _settings.Normalize();
            Top = _settings.TopMargin;
            Glass.Opacity = _settings.GlassOpacity / 220d;
            ApplyVisualEffectsPreference();
            _notificationPopupTimer.Interval = TimeSpan.FromSeconds(_settings.NotificationDurationSeconds);
            if (!_settings.AppNotificationsEnabled ||
                (_activeNotification != null &&
                 _settings.MutedNotificationApps.Contains(_activeNotification.AppName,
                     StringComparer.OrdinalIgnoreCase)))
            {
                _activeNotification = null;
                _notificationExpiryTimer.Stop();
                _notificationPopupTimer.Stop();
                _isNotificationPopupActive = false;
                if (_currentState == IslandState.Alert)
                    SwitchState(IslandState.Compact, animMs: 0);
            }
            if (!_settings.ShowPlaybackFeedback)
                HidePlaybackFeedback();
            if (_currentState == IslandState.Compact)
            {
                Width = ShouldShowIdleCharging() ? CompactChargingW : _settings.CompactWidth;
                Left = CalculateLeft(Width);
            }

            ApplyAlbumTheme(BigArt.ImageSource as BitmapImage);
            RefreshPlayback();
            _hasShownWelcomeNote = false;
            if (_currentState == IslandState.Expanded || _currentState == IslandState.Alert)
                SwitchState(_currentState, animMs: 0);
            else
                UpdateCompactActivity();
            RepositionIslandOnMonitor();
            RegisterConfiguredHotkeys(true);
            UpdateIdleEyesAnimation();
            UpdatePillMotion();
            UpdateChargingLineAnimation(true);
            UpdateClockValueAnimation(_clockActivity?.IsRunning == true);
        }

        void CaptureOriginalVisualEffects(DependencyObject parent)
        {
            if (!(parent is Visual) && !(parent is Visual3D))
                return;

            if (parent is UIElement element && element.Effect != null)
                _originalVisualEffects[element] = element.Effect;

            for (int index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
                CaptureOriginalVisualEffects(VisualTreeHelper.GetChild(parent, index));
        }

        void ApplyVisualEffectsPreference()
        {
            foreach (KeyValuePair<UIElement, Effect> item in _originalVisualEffects)
                item.Key.Effect = _settings.ReduceEffects ? null : item.Value;

            if (_settings.ReduceEffects)
                BeatGlowHalo.Opacity = 0;
            else
                UpdateBeatVisual();
        }

        void RegisterConfiguredHotkeys(bool reportFailures)
        {
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            SystemWindowHelper.UnregisterDefaultHotkeys(hwnd);
            bool islandRegistered = SystemWindowHelper.TryRegisterHotkey(
                hwnd, SystemWindowHelper.HOTKEY_ID_TOGGLE, _settings.HotkeyToggleIsland);
            bool dndRegistered = SystemWindowHelper.TryRegisterHotkey(
                hwnd, SystemWindowHelper.HOTKEY_ID_DND, _settings.HotkeyToggleDnd);

            if (islandRegistered && dndRegistered)
                return;

            string failedShortcuts = string.Join(Environment.NewLine, new[]
            {
                islandRegistered ? null : $"Toggle island ({_settings.HotkeyToggleIsland})",
                dndRegistered ? null : $"Toggle Do Not Disturb ({_settings.HotkeyToggleDnd})"
            }.Where(item => item != null));
            string message = $"Windows could not register these shortcuts. They may already be in use by another app:{Environment.NewLine}{failedShortcuts}";
            Debug.WriteLine(message);
            if (reportFailures)
            {
                MessageBox.Show(this, message, "Keyboard shortcut unavailable",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        void AlertBanner_MouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton != MouseButton.Left)
                return;

            if (_activeNotification != null)
            {
                e.Handled = true;
                OpenActiveNotificationApp();
                return;
            }

            if (_lastPowerEventInfo != null)
            {
                e.Handled = true;
                try
                {
                    var detail = new BatteryDetailWindow(_lastPowerEventInfo) { Owner = this };
                    detail.Show();
                    detail.Activate();
                }
                catch { }
                return;
            }
        }

        // ================= Dynamic Island Contextual Pop-Down Alerts =================

        bool? _lastNetworkConnectedState;

        public void ShowStatusAlert(string title, string subtitle, string icon, string badgeColorHex = "#20007AFF", string metric = "", string metricColorHex = "#30D158", int durationMs = 3200)
        {
            ResetAlertDecorations();
            SetAlertAppIcon(null);
            AlertIcon.Text = icon;
            Color badgeColor;
            try { badgeColor = (Color)ColorConverter.ConvertFromString(badgeColorHex); }
            catch { badgeColor = Color.FromArgb(0x20, 0x00, 0x7A, 0xFF); }
            AlertIconBg.Background = new SolidColorBrush(badgeColor);

            AlertTitle.Text = title;
            AlertSubtitle.Text = subtitle;
            AlertSubtitle.Visibility = string.IsNullOrWhiteSpace(subtitle) ? Visibility.Collapsed : Visibility.Visible;

            Color metricColor;
            try { metricColor = (Color)ColorConverter.ConvertFromString(metricColorHex); }
            catch { metricColor = Color.FromArgb(0xFF, 0x30, 0xD1, 0x58); }

            if (!string.IsNullOrWhiteSpace(metric))
            {
                AlertMetric.Text = metric;
                AlertMetric.Foreground = new SolidColorBrush(metricColor);
                AlertDot.Fill = new SolidColorBrush(metricColor);
                AlertPillBadge.Background = new SolidColorBrush(Color.FromArgb(0x26, metricColor.R, metricColor.G, metricColor.B));
                AlertPillBadge.Visibility = Visibility.Visible;
            }
            else
            {
                AlertPillBadge.Visibility = Visibility.Collapsed;
            }

            _isNotificationPopupActive = true;
            _notificationPopupTimer.Stop();
            _notificationPopupTimer.Interval = TimeSpan.FromMilliseconds(durationMs);
            _notificationPopupTimer.Start();

            SwitchState(IslandState.Alert, 340, 50, animMs: 360);
            AnimateAlertEntry(metricColor);
            ShowNotificationPopup();
            ScheduleCollapse(durationMs);
        }

        void ResetAlertDecorations()
        {
            if (GenericAlertLayout != null) GenericAlertLayout.Visibility = Visibility.Visible;
            if (SilentRingLayout != null) SilentRingLayout.Visibility = Visibility.Collapsed;
            if (BatteryStatusLayout != null) BatteryStatusLayout.Visibility = Visibility.Collapsed;
            if (AirPodsLayout != null) AirPodsLayout.Visibility = Visibility.Collapsed;
            if (ScreenRecordLayout != null) ScreenRecordLayout.Visibility = Visibility.Collapsed;
            if (VoiceMemoLayout != null) VoiceMemoLayout.Visibility = Visibility.Collapsed;
            if (FaceIdLayout != null) FaceIdLayout.Visibility = Visibility.Collapsed;
            if (TimerLayout != null) TimerLayout.Visibility = Visibility.Collapsed;
            if (VolumeHudLayout != null) VolumeHudLayout.Visibility = Visibility.Collapsed;
            _isFaceIdActive = false;
            if (_screenRecordDemoTimer?.IsEnabled == true) _screenRecordDemoTimer.Stop();
            if (_voiceMemoDemoTimer?.IsEnabled == true) _voiceMemoDemoTimer.Stop();

            _volumeAlertTimer.Stop();
            VolumeMeter.Visibility = Visibility.Collapsed;
            AlertVolumeSlider.Visibility = Visibility.Collapsed;
            AlertDot.Visibility = Visibility.Visible;
            PowerSpark.BeginAnimation(UIElement.OpacityProperty, null);
            PowerSparkTranslate.BeginAnimation(TranslateTransform.XProperty, null);
            PowerSparkTranslate.BeginAnimation(TranslateTransform.YProperty, null);
            PowerSpark.Visibility = Visibility.Collapsed;
            PowerSpark.Opacity = 0;
            PowerSparkTranslate.X = 0;
            PowerSparkTranslate.Y = 0;
            AlertIconRotate.BeginAnimation(RotateTransform.AngleProperty, null);
            AlertIconRotate.Angle = 0;
            AlertIconTranslate.BeginAnimation(TranslateTransform.XProperty, null);
            AlertIconTranslate.BeginAnimation(TranslateTransform.YProperty, null);
            AlertIconTranslate.X = 0;
            AlertIconTranslate.Y = 0;
            AlertBatteryRing.BeginAnimation(UIElement.OpacityProperty, null);
            AlertBatteryRingScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            AlertBatteryRingScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            AlertBatteryRing.Opacity = 0;
            AlertBatteryRingScale.ScaleX = 1;
            AlertBatteryRingScale.ScaleY = 1;
            AlertIconScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            AlertIconScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            AlertIconScale.ScaleX = 1;
            AlertIconScale.ScaleY = 1;
            AlertPillScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            AlertPillScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            AlertPillScale.ScaleX = 1;
            AlertPillScale.ScaleY = 1;
            AlertPulseRingScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            AlertPulseRingScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            AlertPulseRingScale.ScaleX = 1;
            AlertPulseRingScale.ScaleY = 1;
            AlertPulseRing.BeginAnimation(UIElement.OpacityProperty, null);
            AlertPulseRing.Opacity = 0;
        }

        void ShowVolumeAlert(int volume, bool muted)
        {
            int clampedVolume = Math.Clamp(volume, 0, 100);
            WakeFromIdle();
            ResetAlertDecorations();
            _isNotificationPopupActive = true;
            _notificationPopupTimer.Stop();

            if (GenericAlertLayout != null) GenericAlertLayout.Visibility = Visibility.Collapsed;
            if (VolumeHudLayout != null) VolumeHudLayout.Visibility = Visibility.Visible;

            UpdateVolumeHud(clampedVolume, muted);

            SwitchState(IslandState.Alert, customW: 245, customH: 38, animMs: 220);
            AnimateAlertEntry(muted ? Color.FromRgb(0xFF, 0x45, 0x3A) : Colors.White);
            ShowNotificationPopup();
            ScheduleCollapse(1800);
        }

        void UpdateVolumeHud(int volume, bool muted)
        {
            volume = Math.Clamp(volume, 0, 100);

            // 1. Dynamic speaker glyph & tint
            string speakerGlyph;
            Brush speakerBrush;
            if (muted || volume == 0)
            {
                speakerGlyph = "\uE74F"; // Mute speaker with slash
                speakerBrush = new SolidColorBrush(Color.FromRgb(0xFF, 0x45, 0x3A)); // Apple Red
            }
            else if (volume <= 33)
            {
                speakerGlyph = "\uE993"; // Low 1-wave
                speakerBrush = Brushes.White;
            }
            else if (volume <= 66)
            {
                speakerGlyph = "\uE994"; // Medium 2-waves
                speakerBrush = Brushes.White;
            }
            else
            {
                speakerGlyph = "\uE767"; // Loud 3-waves
                speakerBrush = Brushes.White;
            }

            if (VolumeSpeakerIcon != null)
            {
                VolumeSpeakerIcon.Text = speakerGlyph;
                VolumeSpeakerIcon.Foreground = speakerBrush;
            }

            // 2. Speaker Spring Pulse Animation
            if (!_settings.ReducedMotion && VolumeSpeakerScale != null)
            {
                var pop = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromMilliseconds(200) };
                pop.KeyFrames.Add(new SplineDoubleKeyFrame(1.22, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(45))));
                pop.KeyFrames.Add(new SplineDoubleKeyFrame(1.0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(200))));
                VolumeSpeakerScale.BeginAnimation(ScaleTransform.ScaleXProperty, pop);
                VolumeSpeakerScale.BeginAnimation(ScaleTransform.ScaleYProperty, pop);
            }

            // 3. Fluid Capsule Bar Width
            double trackWidth = VolumeCapsuleTrack != null && VolumeCapsuleTrack.ActualWidth > 30
                ? VolumeCapsuleTrack.ActualWidth
                : 130;
            double targetFillWidth = muted || volume == 0 ? 0 : Math.Max(7, (volume / 100.0) * trackWidth);

            if (VolumeCapsuleFill != null)
            {
                VolumeCapsuleFill.Background = muted
                    ? new SolidColorBrush(Color.FromRgb(0xFF, 0x45, 0x3A))
                    : Brushes.White;

                if (_settings.ReducedMotion)
                {
                    VolumeCapsuleFill.Width = targetFillWidth;
                }
                else
                {
                    var fillAnim = new DoubleAnimation(targetFillWidth, TimeSpan.FromMilliseconds(160))
                    {
                        EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                    };
                    VolumeCapsuleFill.BeginAnimation(FrameworkElement.WidthProperty, fillAnim);
                }
            }

            // 4. Percentage Badge
            if (VolumePercentText != null)
            {
                VolumePercentText.Text = muted ? "MUTE" : $"{volume}%";
                VolumePercentText.Foreground = muted
                    ? new SolidColorBrush(Color.FromRgb(0xFF, 0x45, 0x3A))
                    : Brushes.White;
            }
            if (VolumePercentBadge != null)
            {
                VolumePercentBadge.Background = muted
                    ? new SolidColorBrush(Color.FromArgb(0x28, 0xFF, 0x45, 0x3A))
                    : new SolidColorBrush(Color.FromArgb(0x24, 0xFF, 0xFF, 0xFF));
            }
        }

        void VolumeSpeaker_MouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton != MouseButton.Left || _defaultPlaybackDevice == null) return;
            try
            {
                _defaultPlaybackDevice.AudioEndpointVolume.Mute = !_defaultPlaybackDevice.AudioEndpointVolume.Mute;
            }
            catch { }
        }

        void VolumeCapsule_MouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton != MouseButton.Left) return;
            SetVolumeFromPoint(e.GetPosition(VolumeCapsuleTrack));
        }

        void VolumeCapsule_MouseMove(object sender, MouseEventArgs e)
        {
            if (e.LeftButton == MouseButtonState.Pressed)
            {
                SetVolumeFromPoint(e.GetPosition(VolumeCapsuleTrack));
            }
        }

        void SetVolumeFromPoint(Point pt)
        {
            if (VolumeCapsuleTrack == null || VolumeCapsuleTrack.ActualWidth <= 0 || _defaultPlaybackDevice == null) return;
            double pct = Math.Clamp(pt.X / VolumeCapsuleTrack.ActualWidth, 0.0, 1.0);
            try
            {
                _defaultPlaybackDevice.AudioEndpointVolume.MasterVolumeLevelScalar = (float)pct;
            }
            catch { }
        }

        void AlertVolumeSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (!AlertVolumeSlider.IsVisible || _defaultPlaybackDevice == null)
                return;

            try
            {
                int volume = (int)Math.Round(AlertVolumeSlider.Value);
                bool muted = _pendingVolumeMuted;
                _pendingVolumePercent = volume;
                _pendingVolumeMuted = muted;
                AlertMetric.Text = muted ? "MUTE" : $"{volume}%";
                AlertTitle.Text = muted ? "Volume Muted" : $"Output Volume  {volume}%";
                UpdateVolumeHud(volume, muted);
                _defaultPlaybackDevice.AudioEndpointVolume.MasterVolumeLevelScalar =
                    (float)(volume / 100d);
            }
            catch (Exception ex)
            {
                AlertSubtitle.Text = "Could not change output volume";
                Debug.WriteLine($"Changing output volume failed: {ex}");
            }
        }

        void AnimateAlertEntry(Color accentColor)
        {
            if (_settings.ReducedMotion) return;

            // 1. Icon spring bounce (0.4 -> 1.25 -> 0.94 -> 1.0)
            var iconSpring = new DoubleAnimationUsingKeyFrames
            {
                Duration = TimeSpan.FromMilliseconds(360),
                FillBehavior = FillBehavior.Stop
            };
            iconSpring.KeyFrames.Add(new SplineDoubleKeyFrame(0.4, KeyTime.FromTimeSpan(TimeSpan.Zero)));
            iconSpring.KeyFrames.Add(new SplineDoubleKeyFrame(1.25, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(130)), new KeySpline(0.1, 0.9, 0.2, 1.0)));
            iconSpring.KeyFrames.Add(new SplineDoubleKeyFrame(0.94, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(240)), new KeySpline(0.2, 0.0, 0.4, 1.0)));
            iconSpring.KeyFrames.Add(new SplineDoubleKeyFrame(1.0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(360)), new KeySpline(0.2, 0.0, 0.4, 1.0)));
            AlertIconScale.BeginAnimation(ScaleTransform.ScaleXProperty, iconSpring);
            AlertIconScale.BeginAnimation(ScaleTransform.ScaleYProperty, iconSpring);

            // 2. Ripple pulse ring
            AlertPulseRing.BorderBrush = new SolidColorBrush(accentColor);
            var ringScale = new DoubleAnimation(1.0, 1.8, TimeSpan.FromMilliseconds(450))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            var ringFade = new DoubleAnimation(0.75, 0.0, TimeSpan.FromMilliseconds(450))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            AlertPulseRingScale.BeginAnimation(ScaleTransform.ScaleXProperty, ringScale);
            AlertPulseRingScale.BeginAnimation(ScaleTransform.ScaleYProperty, ringScale);
            AlertPulseRing.BeginAnimation(UIElement.OpacityProperty, ringFade);

            // 3. Text slide-in (X: -14 -> 0)
            var textSlide = new DoubleAnimation(-14, 0, TimeSpan.FromMilliseconds(320))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            AlertTextTranslate.BeginAnimation(TranslateTransform.XProperty, textSlide);

            // 4. Pill badge spring bounce
            var pillSpring = new DoubleAnimationUsingKeyFrames
            {
                Duration = TimeSpan.FromMilliseconds(340),
                FillBehavior = FillBehavior.Stop
            };
            pillSpring.KeyFrames.Add(new SplineDoubleKeyFrame(0.5, KeyTime.FromTimeSpan(TimeSpan.Zero)));
            pillSpring.KeyFrames.Add(new SplineDoubleKeyFrame(1.15, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(140)), new KeySpline(0.1, 0.9, 0.2, 1.0)));
            pillSpring.KeyFrames.Add(new SplineDoubleKeyFrame(1.0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(340)), new KeySpline(0.2, 0.0, 0.4, 1.0)));
            AlertPillScale.BeginAnimation(ScaleTransform.ScaleXProperty, pillSpring);
            AlertPillScale.BeginAnimation(ScaleTransform.ScaleYProperty, pillSpring);
        }

        void InitNetworkMonitoring()
        {
            try
            {
                System.Net.NetworkInformation.NetworkChange.NetworkAddressChanged += (s, e) => Dispatcher.InvokeAsync(OnNetworkChanged);
                System.Net.NetworkInformation.NetworkChange.NetworkAvailabilityChanged += (s, e) => Dispatcher.InvokeAsync(OnNetworkChanged);

                var netPollTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.5) };
                netPollTimer.Tick += (s, e) => OnNetworkChanged();
                netPollTimer.Start();
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Network monitoring error: {ex.Message}");
            }
        }

        void OnNetworkChanged()
        {
            try
            {
                bool isConnected = false;
                string networkName = "";

                foreach (var ni in System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus == System.Net.NetworkInformation.OperationalStatus.Up &&
                        (ni.NetworkInterfaceType == System.Net.NetworkInformation.NetworkInterfaceType.Wireless80211 ||
                         ni.NetworkInterfaceType == System.Net.NetworkInformation.NetworkInterfaceType.Ethernet))
                    {
                        isConnected = true;
                        networkName = ni.Name;
                        break;
                    }
                }

                if (_lastNetworkConnectedState.HasValue && _lastNetworkConnectedState.Value != isConnected)
                {
                    _lastNetworkConnectedState = isConnected;
                    if (isConnected)
                    {
                        string info = !string.IsNullOrWhiteSpace(networkName) ? networkName : "Connected";
                        ShowStatusAlert("Wi-Fi", info, "\uE701", "#2030D158", "Connected", "#30D158", 3200);
                    }
                    else
                    {
                        ShowStatusAlert("Wi-Fi", "Disconnected", "\uEB55", "#20FF453A", "Offline", "#FF453A", 3200);
                    }
                }
                else if (!_lastNetworkConnectedState.HasValue)
                {
                    _lastNetworkConnectedState = isConnected;
                }
            }
            catch { }
        }

        void InitAudioEndpoint()
        {
            try
            {
                var enumerator = new MMDeviceEnumerator();
                _defaultPlaybackDevice = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
                if (_defaultPlaybackDevice != null)
                {
                    _defaultPlaybackDevice.AudioEndpointVolume.OnVolumeNotification += OnAudioEndpointVolumeNotification;
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Audio endpoint init failed: {ex.Message}");
            }
        }

        void OnAudioEndpointVolumeNotification(AudioVolumeNotificationData data)
        {
            Dispatcher.InvokeAsync(() =>
            {
                bool muteChanged = _lastReportedMuteState.HasValue && _lastReportedMuteState.Value != data.Muted;
                _lastReportedMuteState = data.Muted;

                if (muteChanged)
                {
                    ShowSilentRingAlert(data.Muted);
                    return;
                }

                int vol = (int)Math.Round(data.MasterVolume * 100);
                bool muted = data.Muted;
                _pendingVolumePercent = vol;
                _pendingVolumeMuted = muted;

                if (VolumeHudLayout?.Visibility == Visibility.Visible && _currentState == IslandState.Alert)
                {
                    UpdateVolumeHud(vol, muted);
                    ScheduleCollapse(1800);
                }
                else
                {
                    ShowVolumeAlert(vol, muted);
                }
            });
        }

        void InitBluetoothMonitoring()
        {
            try
            {
                string selector = "(System.Devices.Aep.ProtocolId:=\"{e0cbf06c-cdb3-4647-bb8a-263b439e2857}\" OR System.Devices.Aep.ProtocolId:=\"{bb7bb05e-5972-42b5-94c6-76435695f0c3}\") AND System.Devices.Aep.IsConnected:=System.StructuredQueryType.Boolean#True";
                var watcher = Windows.Devices.Enumeration.DeviceInformation.CreateWatcher(
                    selector,
                    new[] { "System.ItemNameDisplay", "System.Devices.Aep.IsConnected" },
                    Windows.Devices.Enumeration.DeviceInformationKind.AssociationEndpoint);

                watcher.Added += (w, dev) => Dispatcher.InvokeAsync(() =>
                {
                    if (!string.IsNullOrWhiteSpace(dev.Name) && _lastNetworkConnectedState.HasValue)
                    {
                        ShowBluetoothAlert(true, dev.Name);
                    }
                });
                watcher.Removed += (w, dev) => Dispatcher.InvokeAsync(() =>
                {
                    if (_lastNetworkConnectedState.HasValue)
                    {
                        ShowBluetoothAlert(false, "");
                    }
                });
                watcher.Start();
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Bluetooth watcher init: {ex.Message}");
            }
        }

        public void ShowBluetoothAlert(bool connected, string deviceName = "")
        {
            if (connected)
            {
                ShowAirPodsAlert(!string.IsNullOrWhiteSpace(deviceName) ? deviceName : "AirPods Pro", 100);
            }
            else
            {
                ShowStatusAlert("Bluetooth", "Disconnected", "\uE702", "#208E8E93", "Off", "#8E8E93", 3200);
            }
        }

        void TestWifiConnected_Click(object sender, RoutedEventArgs e)
            => ShowStatusAlert("Wi-Fi", "Connected to FastNet-5G", "\uE701", "#2030D158", "Connected", "#30D158", 3200);

        void TestWifiDisconnected_Click(object sender, RoutedEventArgs e)
            => ShowStatusAlert("Wi-Fi", "No Internet Connection", "\uEB55", "#20FF453A", "Offline", "#FF453A", 3200);

        void TestBluetoothConnected_Click(object sender, RoutedEventArgs e)
            => ShowBluetoothAlert(true, "AirPods Pro");

        void TestVolume_Click(object sender, RoutedEventArgs e)
            => ShowVolumeAlert(78, muted: false);

        void Compact_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton != MouseButton.Left)
                return;

            WakeFromIdle();
            if (_currentState == IslandState.Compact)
            {
                e.Handled = true;
                if (_hasMediaTrack || _clockActivity != null || _activeNotification != null)
                {
                    ExpandNowPlaying();
                }
                else if (_hasBattery)
                {
                    try
                    {
                        var info = _lastPowerEventInfo ?? _powerService.GetCurrentStatus();
                        var detail = new BatteryDetailWindow(info) { Owner = this };
                        detail.Show();
                        detail.Activate();
                    }
                    catch { }
                }
            }
        }

        void OpenAppLauncher_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var launcher = new AppLauncherWindow { Owner = this };
                launcher.Show();
                launcher.Activate();
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, $"The app launcher could not be opened.\n\n{ex.Message}",
                    "Glass Island", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        void InitializeAppNotifications()
        {
            try
            {
                _appNotificationListener.Initialize();
                _appNotificationListener.NotificationReceived -= OnAppNotificationReceived;
                _appNotificationListener.NotificationReceived += OnAppNotificationReceived;
                if (_appNotificationListener.AccessStatus == UserNotificationListenerAccessStatus.Unspecified)
                    _ = RequestAppNotificationAccessAsync(false);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Windows notification listener initialization failed: {ex}");
            }
        }

        async void EnableAppNotifications_Click(object sender, RoutedEventArgs e)
        {
            var onboarding = new NotificationOnboardingWindow { Owner = this };
            onboarding.ShowDialog();
            if (onboarding.UserChoseEnable)
            {
                await RequestAppNotificationAccessAsync(true);
            }
        }

        async Task RequestAppNotificationAccessAsync(bool showUnavailable)
        {
            try
            {
                _appNotificationListener.Initialize();
                UserNotificationListenerAccessStatus status =
                    await _appNotificationListener.RequestAccessAsync();
                if (status == UserNotificationListenerAccessStatus.Allowed)
                {
                    _appNotificationListener.NotificationReceived -= OnAppNotificationReceived;
                    _appNotificationListener.NotificationReceived += OnAppNotificationReceived;
                    ShowNotificationAlert("WhatsApp & App Notifications Active", "Windows notifications are connected to the island", "🔔");
                }
                else if (showUnavailable)
                {
                    var result = MessageBox.Show(this,
                        "Windows requires Notification access to be enabled for apps in Windows Settings.\n\nWould you like to open Windows Settings now to turn on Notification access for Glass Island?",
                        "Notification Access Needed",
                        MessageBoxButton.YesNo,
                        MessageBoxImage.Information);
                    if (result == MessageBoxResult.Yes)
                    {
                        try
                        {
                            Process.Start(new ProcessStartInfo("ms-settings:privacy-notifications") { UseShellExecute = true });
                        }
                        catch
                        {
                            try { Process.Start(new ProcessStartInfo("ms-settings:notifications") { UseShellExecute = true }); } catch { }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                if (showUnavailable)
                {
                    MessageBox.Show(this, $"Could not request notification access.\n\n{ex.Message}",
                        "Glass Island", MessageBoxButton.OK, MessageBoxImage.Error);
                }
                else
                {
                    Debug.WriteLine($"Could not request notification access: {ex}");
                }
            }
        }

        void OnAppNotificationReceived(object sender, IslandNotification notification)
        {
            Dispatcher.InvokeAsync(() =>
            {
                if (!_settings.AppNotificationsEnabled ||
                    _settings.MutedNotificationApps.Contains(notification.AppName,
                        StringComparer.OrdinalIgnoreCase))
                    return;

                if (_settings.DoNotDisturb)
                    return;

                if (_isNotificationPopupActive || _currentState == IslandState.Alert)
                {
                    _notificationQueue.Enqueue(notification);
                    if (_notificationQueue.Count >= 3)
                    {
                        AlertTitle.Text = $"{_notificationQueue.Count} New Notifications";
                        AlertSubtitle.Text = $"{notification.AppName}: {notification.Title}";
                    }
                    return;
                }

                ShowAppNotification(notification);
            });
        }

        static bool IsPackagedApplication()
        {
            try
            {
                return !string.IsNullOrWhiteSpace(Windows.ApplicationModel.Package.Current.Id.FamilyName);
            }
            catch (InvalidOperationException)
            {
                return false;
            }
            catch (System.Runtime.InteropServices.COMException)
            {
                return false;
            }
        }

        void MediaBanner_MouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton != MouseButton.Left)
                return;

            e.Handled = true;
            if (ReferenceEquals(sender, ClockPanel) ||
                (!_hasMediaTrack && (_clockActivity != null || _nextClockAlarm != null)))
                OpenClockApp();
            else
                ActivateRevealedApp();
        }

        void BatteryCompact_MouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton != MouseButton.Left)
                return;

            e.Handled = true;
            try
            {
                var info = _lastPowerEventInfo ?? _powerService.GetCurrentStatus();
                var detail = new BatteryDetailWindow(info) { Owner = this };
                detail.Show();
                detail.Activate();
            }
            catch { }
        }

        void CompactClock_MouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton != MouseButton.Left)
                return;

            e.Handled = true;
            OpenCompactControls("clock");
        }

        void CompactMedia_MouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton != MouseButton.Left)
                return;

            e.Handled = true;
            if (string.Equals(GetMediaSourceProcessName(_mediaSourceAppUserModelId), "brave",
                    StringComparison.OrdinalIgnoreCase))
            {
                ActivateRevealedApp();
                return;
            }

            OpenCompactControls("media");
        }

        void OpenCompactControls(string preferredPage)
        {
            List<string> pages = GetExpandedPages();
            if (pages.Count == 0)
            {
                if (preferredPage == "clock")
                    OpenClockApp();
                return;
            }

            _expandedPage = pages.Contains(preferredPage)
                ? preferredPage
                : pages[0];
            _collapseTimer.Stop();
            SwitchState(IslandState.Expanded);
        }

        void OpenClockApp()
        {
            try
            {
                Process.Start(new ProcessStartInfo(
                    "explorer.exe",
                    "shell:AppsFolder\\Microsoft.WindowsAlarms_8wekyb3d8bbwe!App")
                {
                    UseShellExecute = true
                });
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, $"Windows Clock could not be opened.\n\n{ex.Message}",
                    "Clock unavailable", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        void OpenMediaApp_MouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton != MouseButton.Left)
                return;

            e.Handled = true;
            if (_hasMediaTrack)
                ActivateRevealedApp();
            else if (_clockActivity != null || _nextClockAlarm != null)
                OpenClockApp();
            else if (_activeNotification != null)
                ExpandNowPlaying();
        }

        void ActivateRevealedApp()
        {
            try
            {
                if (!ActivateMediaSourceApp())
                    throw new InvalidOperationException(
                        "Windows could not identify an application window for the current media session.");
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, $"Could not return to the media app.\n\n{ex.Message}",
                    "Media app unavailable", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        void OpenWhatsApp_Click(object sender, RoutedEventArgs e)
        {
            var notif = new IslandNotification("WhatsApp", "WhatsApp", "", null, "5319275A.WhatsAppDesktop_cv1g1gvanyjgm!App");
            LaunchNotificationApp(notif);
        }

        void TestWhatsAppNotif_Click(object sender, RoutedEventArgs e)
        {
            var notif = new IslandNotification(
                appName: "WhatsApp",
                title: "WhatsApp • Priya Sharma",
                message: "Hey! The new Glass Dynamic Island is running super smooth 🟢",
                appIconBytes: null,
                appUserModelId: "5319275A.WhatsAppDesktop_cv1g1gvanyjgm!App"
            );
            ShowAppNotification(notif);
        }

        void MenuDnd_Click(object sender, RoutedEventArgs e) => ToggleDoNotDisturb();

        void ViewBatteryDetails_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var info = _powerService.GetCurrentStatus();
                var detail = new BatteryDetailWindow(info) { Owner = this };
                detail.Show();
                detail.Activate();
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, $"Could not open battery details:\n{ex.Message}", "Battery Details", MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }

        void TestPluggedIn_Click(object sender, RoutedEventArgs e)
        {
            ShowPowerAlert(new PowerEventInfo
            {
                EventType = PowerEventType.PluggedIn,
                HasBattery = true,
                IsCharging = true,
                Percent = 88,
                EstimatedSecondsRemaining = 2800,
                Title = "Charging",
                Subtitle = "88% • Connected to Power",
                Metric = "88%"
            });
        }

        void TestUnplugged_Click(object sender, RoutedEventArgs e)
        {
            ShowPowerAlert(new PowerEventInfo
            {
                EventType = PowerEventType.Unplugged,
                HasBattery = true,
                IsCharging = false,
                Percent = 87,
                EstimatedSecondsRemaining = 13500,
                Title = "Unplugged",
                Subtitle = "3h 45m remaining",
                Metric = "87%"
            });
        }

        void TestLowBattery_Click(object sender, RoutedEventArgs e)
        {
            ShowPowerAlert(new PowerEventInfo
            {
                EventType = PowerEventType.LowBattery,
                HasBattery = true,
                IsCharging = false,
                Percent = 18,
                EstimatedSecondsRemaining = 2400,
                Title = "Low Battery",
                Subtitle = "18% remaining — connect power soon",
                Metric = "18%"
            });
        }

        void TestCriticalBattery_Click(object sender, RoutedEventArgs e)
        {
            ShowPowerAlert(new PowerEventInfo
            {
                EventType = PowerEventType.CriticalBattery,
                HasBattery = true,
                IsCharging = false,
                Percent = 8,
                EstimatedSecondsRemaining = 900,
                Title = "Critical Battery",
                Subtitle = "8% remaining — plug in immediately",
                Metric = "8%"
            });
        }

        void TestCharging_Click(object sender, RoutedEventArgs e) => ShowChargingAlert(88);
        void TestNotif_Click(object sender, RoutedEventArgs e) => ShowNotificationAlert("Messages", "Sarah: Testing Dynamic Island!", "💬");
        void OpenClock_Click(object sender, RoutedEventArgs e) => OpenClockApp();

        // ================= Authentic iOS Dynamic Island Animations (from Video) =================

        public void ShowSilentRingAlert(bool isSilent)
        {
            WakeFromIdle();
            ResetAlertDecorations();
            _isNotificationPopupActive = true;
            _notificationPopupTimer.Stop();

            if (GenericAlertLayout != null) GenericAlertLayout.Visibility = Visibility.Collapsed;
            if (SilentRingLayout != null) SilentRingLayout.Visibility = Visibility.Visible;

            if (isSilent)
            {
                if (SilentBellCanvas != null) SilentBellCanvas.Visibility = Visibility.Visible;
                if (RingBellCanvas != null) RingBellCanvas.Visibility = Visibility.Collapsed;
                if (SilentBadge != null) SilentBadge.Visibility = Visibility.Visible;
                if (RingTextLabel != null) RingTextLabel.Visibility = Visibility.Collapsed;
                try { System.Media.SystemSounds.Beep.Play(); } catch { }

                if (!_settings.ReducedMotion && SilentBellRotate != null)
                {
                    var shake = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromMilliseconds(450) };
                    shake.KeyFrames.Add(new SplineDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
                    shake.KeyFrames.Add(new SplineDoubleKeyFrame(-16, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(80))));
                    shake.KeyFrames.Add(new SplineDoubleKeyFrame(14, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(170))));
                    shake.KeyFrames.Add(new SplineDoubleKeyFrame(-8, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(260))));
                    shake.KeyFrames.Add(new SplineDoubleKeyFrame(5, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(350))));
                    shake.KeyFrames.Add(new SplineDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(450))));
                    SilentBellRotate.BeginAnimation(RotateTransform.AngleProperty, shake);
                }
            }
            else
            {
                if (SilentBellCanvas != null) SilentBellCanvas.Visibility = Visibility.Collapsed;
                if (RingBellCanvas != null) RingBellCanvas.Visibility = Visibility.Visible;
                if (SilentBadge != null) SilentBadge.Visibility = Visibility.Collapsed;
                if (RingTextLabel != null) RingTextLabel.Visibility = Visibility.Visible;
                try { System.Media.SystemSounds.Asterisk.Play(); } catch { }

                if (!_settings.ReducedMotion && SilentBellRotate != null)
                {
                    var shake = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromMilliseconds(420) };
                    shake.KeyFrames.Add(new SplineDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
                    shake.KeyFrames.Add(new SplineDoubleKeyFrame(-10, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(80))));
                    shake.KeyFrames.Add(new SplineDoubleKeyFrame(10, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(170))));
                    shake.KeyFrames.Add(new SplineDoubleKeyFrame(-5, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(260))));
                    shake.KeyFrames.Add(new SplineDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(380))));
                    SilentBellRotate.BeginAnimation(RotateTransform.AngleProperty, shake);
                }
            }

            int durationMs = 2300;
            _notificationPopupTimer.Interval = TimeSpan.FromMilliseconds(durationMs);
            _notificationPopupTimer.Start();

            SwitchState(IslandState.Alert, customW: 270, customH: 38, animMs: 320);
            AnimateAlertEntry(isSilent ? Color.FromRgb(0xFF, 0x45, 0x3A) : Colors.White);
            ShowNotificationPopup();
            ScheduleCollapse(durationMs);
        }

        public void ShowBatteryAlert(bool isCharging, int percent)
        {
            WakeFromIdle();
            ResetAlertDecorations();
            _isNotificationPopupActive = true;
            _notificationPopupTimer.Stop();

            if (GenericAlertLayout != null) GenericAlertLayout.Visibility = Visibility.Collapsed;
            if (BatteryStatusLayout != null) BatteryStatusLayout.Visibility = Visibility.Visible;

            int p = Math.Clamp(percent, 1, 100);
            double fillWidth = Math.Max(3, (p / 100.0) * 23.0);

            Color accentColor = isCharging
                ? Color.FromRgb(0x30, 0xD1, 0x58)
                : (p <= 20 ? Color.FromRgb(0xFF, 0x45, 0x3A) : Color.FromRgb(0xFF, 0x9F, 0x0A));

            var brush = new SolidColorBrush(accentColor);
            if (BatteryStatusText != null) BatteryStatusText.Text = isCharging ? "Charging" : (p <= 20 ? "Low Battery" : "Battery Level");
            if (BatteryPercentText != null)
            {
                BatteryPercentText.Text = $"{p}%";
                BatteryPercentText.Foreground = brush;
            }
            if (BatteryShell != null) BatteryShell.BorderBrush = brush;
            if (BatteryFill != null)
            {
                BatteryFill.Background = brush;
                if (!_settings.ReducedMotion)
                {
                    var fillAnim = new DoubleAnimation(0, fillWidth, TimeSpan.FromMilliseconds(420))
                    {
                        EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                    };
                    BatteryFill.BeginAnimation(FrameworkElement.WidthProperty, fillAnim);
                }
                else
                {
                    BatteryFill.Width = fillWidth;
                }
            }
            if (BatteryNub != null) BatteryNub.Background = brush;
            if (BatteryBolt != null) BatteryBolt.Visibility = isCharging ? Visibility.Visible : Visibility.Collapsed;

            if (isCharging)
            {
                try { System.Media.SystemSounds.Asterisk.Play(); } catch { }
            }

            int durationMs = 2600;
            _notificationPopupTimer.Interval = TimeSpan.FromMilliseconds(durationMs);
            _notificationPopupTimer.Start();

            SwitchState(IslandState.Alert, customW: 275, customH: 38, animMs: 320);
            AnimateAlertEntry(accentColor);
            ShowNotificationPopup();
            ScheduleCollapse(durationMs);
        }

        public void ShowAirPodsAlert(string deviceName = "AirPods Pro", int percent = 100)
        {
            WakeFromIdle();
            ResetAlertDecorations();
            _isNotificationPopupActive = true;
            _notificationPopupTimer.Stop();

            if (GenericAlertLayout != null) GenericAlertLayout.Visibility = Visibility.Collapsed;
            if (AirPodsLayout != null) AirPodsLayout.Visibility = Visibility.Visible;

            if (AirPodsDeviceName != null) AirPodsDeviceName.Text = !string.IsNullOrWhiteSpace(deviceName) ? deviceName : "AirPods Pro";
            if (AirPodsBatteryText != null) AirPodsBatteryText.Text = $"{percent}%";

            Color accentColor = Color.FromRgb(0x30, 0xD1, 0x58);
            try { System.Media.SystemSounds.Asterisk.Play(); } catch { }

            int durationMs = 2800;
            _notificationPopupTimer.Interval = TimeSpan.FromMilliseconds(durationMs);
            _notificationPopupTimer.Start();

            SwitchState(IslandState.Alert, customW: 280, customH: 38, animMs: 320);
            AnimateAlertEntry(accentColor);
            ShowNotificationPopup();
            ScheduleCollapse(durationMs);
        }

        public void ShowScreenRecordingDemo()
        {
            WakeFromIdle();
            ResetAlertDecorations();
            _isNotificationPopupActive = true;
            _notificationPopupTimer.Stop();

            if (GenericAlertLayout != null) GenericAlertLayout.Visibility = Visibility.Collapsed;
            if (ScreenRecordLayout != null) ScreenRecordLayout.Visibility = Visibility.Visible;
            if (ScreenRecordCountdownGrid != null) ScreenRecordCountdownGrid.Visibility = Visibility.Visible;
            if (ScreenRecordLiveGrid != null) ScreenRecordLiveGrid.Visibility = Visibility.Collapsed;
            if (ScreenRecordSavedGrid != null) ScreenRecordSavedGrid.Visibility = Visibility.Collapsed;

            int countdown = 3;
            if (ScreenRecordCountdownNumber != null) ScreenRecordCountdownNumber.Text = "3";
            AnimateCountdownPop();

            SwitchState(IslandState.Alert, customW: 160, customH: 38, animMs: 280);

            _screenRecordSeconds = 0;
            _screenRecordDemoTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(800) };
            _screenRecordDemoTimer.Tick += (s, e) =>
            {
                countdown--;
                if (countdown > 0)
                {
                    if (ScreenRecordCountdownNumber != null) ScreenRecordCountdownNumber.Text = countdown.ToString();
                    AnimateCountdownPop();
                }
                else if (countdown == 0)
                {
                    if (ScreenRecordCountdownGrid != null) ScreenRecordCountdownGrid.Visibility = Visibility.Collapsed;
                    if (ScreenRecordLiveGrid != null) ScreenRecordLiveGrid.Visibility = Visibility.Visible;
                    if (ScreenRecordLiveTimer != null) ScreenRecordLiveTimer.Text = "0:01";
                    SwitchState(IslandState.Alert, customW: 200, customH: 38, animMs: 260);

                    if (!_settings.ReducedMotion && RecHaloScale != null)
                    {
                        var haloPulse = new DoubleAnimation(1.0, 1.45, TimeSpan.FromMilliseconds(800))
                        {
                            AutoReverse = true,
                            RepeatBehavior = RepeatBehavior.Forever,
                            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
                        };
                        RecHaloScale.BeginAnimation(ScaleTransform.ScaleXProperty, haloPulse);
                        RecHaloScale.BeginAnimation(ScaleTransform.ScaleYProperty, haloPulse);
                    }

                    _screenRecordDemoTimer.Interval = TimeSpan.FromSeconds(1);
                }
                else
                {
                    _screenRecordSeconds++;
                    if (ScreenRecordLiveTimer != null) ScreenRecordLiveTimer.Text = $"0:{_screenRecordSeconds:D2}";
                    if (_screenRecordSeconds >= 4)
                    {
                        _screenRecordDemoTimer.Stop();
                        if (RecHaloScale != null)
                        {
                            RecHaloScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
                            RecHaloScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
                        }
                        if (ScreenRecordLiveGrid != null) ScreenRecordLiveGrid.Visibility = Visibility.Collapsed;
                        if (ScreenRecordSavedGrid != null) ScreenRecordSavedGrid.Visibility = Visibility.Visible;
                        SwitchState(IslandState.Alert, customW: 295, customH: 38, animMs: 300);
                        ScheduleCollapse(2500);
                    }
                }
            };
            _screenRecordDemoTimer.Start();
        }

        void AnimateCountdownPop()
        {
            if (_settings.ReducedMotion || CountdownNumberScale == null) return;
            var pop = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromMilliseconds(400) };
            pop.KeyFrames.Add(new SplineDoubleKeyFrame(0.4, KeyTime.FromTimeSpan(TimeSpan.Zero)));
            pop.KeyFrames.Add(new SplineDoubleKeyFrame(1.25, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(180))));
            pop.KeyFrames.Add(new SplineDoubleKeyFrame(1.0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(360))));
            CountdownNumberScale.BeginAnimation(ScaleTransform.ScaleXProperty, pop);
            CountdownNumberScale.BeginAnimation(ScaleTransform.ScaleYProperty, pop);
        }

        public void ShowVoiceMemoDemo()
        {
            WakeFromIdle();
            ResetAlertDecorations();
            _isNotificationPopupActive = true;
            _notificationPopupTimer.Stop();

            if (GenericAlertLayout != null) GenericAlertLayout.Visibility = Visibility.Collapsed;
            if (VoiceMemoLayout != null) VoiceMemoLayout.Visibility = Visibility.Visible;
            if (VoiceMemoLiveGrid != null) VoiceMemoLiveGrid.Visibility = Visibility.Visible;
            if (VoiceMemoSavedGrid != null) VoiceMemoSavedGrid.Visibility = Visibility.Collapsed;

            SwitchState(IslandState.Alert, customW: 290, customH: 38, animMs: 320);

            Border[] vbars = { VBar1, VBar2, VBar3, VBar4, VBar5, VBar6, VBar7, VBar8, VBar9, VBar10, VBar11, VBar12 };
            _voiceMemoSeconds = 0;
            int tickCount = 0;

            _voiceMemoDemoTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(75) };
            _voiceMemoDemoTimer.Tick += (s, e) =>
            {
                tickCount++;
                if (tickCount % 13 == 0)
                {
                    _voiceMemoSeconds++;
                    if (VoiceMemoTimerText != null) VoiceMemoTimerText.Text = $"00:{_voiceMemoSeconds:D2}";
                }

                if (_voiceMemoSeconds >= 4)
                {
                    _voiceMemoDemoTimer.Stop();
                    if (VoiceMemoLiveGrid != null) VoiceMemoLiveGrid.Visibility = Visibility.Collapsed;
                    if (VoiceMemoSavedGrid != null) VoiceMemoSavedGrid.Visibility = Visibility.Visible;
                    ScheduleCollapse(2200);
                    return;
                }

                double time = tickCount * 0.35;
                for (int i = 0; i < vbars.Length; i++)
                {
                    if (vbars[i] == null) continue;
                    double h = 4 + 12 * Math.Abs(Math.Sin(time + i * 0.45)) * (0.6 + 0.4 * _rng.NextDouble());
                    vbars[i].Height = Math.Clamp(h, 4, 18);
                }
            };
            _voiceMemoDemoTimer.Start();
        }

        public void ShowFaceIdDemo()
        {
            WakeFromIdle();
            ResetAlertDecorations();
            _isNotificationPopupActive = true;
            _notificationPopupTimer.Stop();

            _isFaceIdActive = true;
            if (GenericAlertLayout != null) GenericAlertLayout.Visibility = Visibility.Collapsed;
            if (FaceIdLayout != null) FaceIdLayout.Visibility = Visibility.Visible;
            if (FaceIdFeatures != null) FaceIdFeatures.Opacity = 1;
            if (FaceIdSuccessCheck != null) FaceIdSuccessCheck.Opacity = 0;
            if (FaceIdCheckScale != null)
            {
                FaceIdCheckScale.ScaleX = 0.4;
                FaceIdCheckScale.ScaleY = 0.4;
            }

            // Morph to authentic iOS Face ID squircle box
            SwitchState(IslandState.Alert, customW: 125, customH: 125, animMs: 360);

            if (FaceIdScanLaser != null)
            {
                FaceIdScanLaser.Opacity = 0.85;
                var laserScan = new DoubleAnimationUsingKeyFrames
                {
                    Duration = TimeSpan.FromMilliseconds(700),
                    RepeatBehavior = new RepeatBehavior(1)
                };
                laserScan.KeyFrames.Add(new SplineDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
                laserScan.KeyFrames.Add(new SplineDoubleKeyFrame(42, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(350))));
                laserScan.KeyFrames.Add(new SplineDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(700))));
                FaceIdLaserTranslate.BeginAnimation(TranslateTransform.YProperty, laserScan);
            }

            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(750) };
            timer.Tick += (s, e) =>
            {
                timer.Stop();
                if (FaceIdScanLaser != null) FaceIdScanLaser.Opacity = 0;
                if (FaceIdFeatures != null)
                    FaceIdFeatures.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(150)));

                if (FaceIdSuccessCheck != null) FaceIdSuccessCheck.Opacity = 1;
                if (!_settings.ReducedMotion && FaceIdCheckScale != null)
                {
                    var checkPop = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromMilliseconds(420) };
                    checkPop.KeyFrames.Add(new SplineDoubleKeyFrame(0.4, KeyTime.FromTimeSpan(TimeSpan.Zero)));
                    checkPop.KeyFrames.Add(new SplineDoubleKeyFrame(1.22, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(180))));
                    checkPop.KeyFrames.Add(new SplineDoubleKeyFrame(1.0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(380))));
                    FaceIdCheckScale.BeginAnimation(ScaleTransform.ScaleXProperty, checkPop);
                    FaceIdCheckScale.BeginAnimation(ScaleTransform.ScaleYProperty, checkPop);
                }

                try { System.Media.SystemSounds.Asterisk.Play(); } catch { }

                var closeTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
                closeTimer.Tick += (s2, e2) =>
                {
                    closeTimer.Stop();
                    _isFaceIdActive = false;
                    _isNotificationPopupActive = false;
                    SwitchState(IslandState.Compact, animMs: 340);
                };
                closeTimer.Start();
            };
            timer.Start();
        }

        public void ShowLockUnlockDemo(bool lockFirst = false)
        {
            WakeFromIdle();
            SwitchState(IslandState.Compact, animMs: 250);

            if (LockScreenCompact != null)
            {
                LockScreenCompact.Visibility = Visibility.Visible;
                LockScreenCompact.Opacity = 1;
            }
            if (CompactMediaSection != null) CompactMediaSection.Visibility = Visibility.Collapsed;
            if (CompactEyes != null) CompactEyes.Visibility = Visibility.Collapsed;

            if (PadlockShackleTranslate != null) PadlockShackleTranslate.Y = 0;
            if (PadlockShackleRotate != null) PadlockShackleRotate.Angle = 0;
            if (LockPadlockScale != null)
            {
                LockPadlockScale.ScaleX = 1;
                LockPadlockScale.ScaleY = 1;
            }

            if (lockFirst)
            {
                return;
            }

            var unlockTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
            unlockTimer.Tick += (s, e) =>
            {
                unlockTimer.Stop();

                if (!_settings.ReducedMotion)
                {
                    if (PadlockShackleTranslate != null)
                    {
                        var liftAnim = new DoubleAnimation(-3.5, TimeSpan.FromMilliseconds(180))
                        {
                            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                        };
                        PadlockShackleTranslate.BeginAnimation(TranslateTransform.YProperty, liftAnim);
                    }
                    if (PadlockShackleRotate != null)
                    {
                        var rotateAnim = new DoubleAnimation(-18, TimeSpan.FromMilliseconds(200))
                        {
                            EasingFunction = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.3 }
                        };
                        PadlockShackleRotate.BeginAnimation(RotateTransform.AngleProperty, rotateAnim);
                    }
                    if (LockPadlockScale != null)
                    {
                        var bounce = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromMilliseconds(360) };
                        bounce.KeyFrames.Add(new SplineDoubleKeyFrame(1.0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
                        bounce.KeyFrames.Add(new SplineDoubleKeyFrame(1.24, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(150))));
                        bounce.KeyFrames.Add(new SplineDoubleKeyFrame(1.0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(340))));
                        LockPadlockScale.BeginAnimation(ScaleTransform.ScaleXProperty, bounce);
                        LockPadlockScale.BeginAnimation(ScaleTransform.ScaleYProperty, bounce);
                    }
                }

                try { System.Media.SystemSounds.Beep.Play(); } catch { }

                var fadeTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(550) };
                fadeTimer.Tick += (s2, e2) =>
                {
                    fadeTimer.Stop();
                    if (LockScreenCompact != null)
                    {
                        var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(200));
                        fade.Completed += (s3, e3) =>
                        {
                            LockScreenCompact.Visibility = Visibility.Collapsed;
                            if (CompactMediaSection != null)
                                CompactMediaSection.Visibility = _hasMediaTrack ? Visibility.Visible : Visibility.Collapsed;
                            UpdateIdleEyesAnimation();
                        };
                        LockScreenCompact.BeginAnimation(UIElement.OpacityProperty, fade);
                    }
                };
                fadeTimer.Start();
            };
            unlockTimer.Start();
        }

        public void ShowTimerAlertDemo()
        {
            WakeFromIdle();
            ResetAlertDecorations();
            _isNotificationPopupActive = true;
            _notificationPopupTimer.Stop();

            if (GenericAlertLayout != null) GenericAlertLayout.Visibility = Visibility.Collapsed;
            if (TimerLayout != null) TimerLayout.Visibility = Visibility.Visible;
            if (TimerCountdownText != null) TimerCountdownText.Text = "0:57";

            int durationMs = 2800;
            _notificationPopupTimer.Interval = TimeSpan.FromMilliseconds(durationMs);
            _notificationPopupTimer.Start();

            SwitchState(IslandState.Alert, customW: 240, customH: 38, animMs: 320);
            AnimateAlertEntry(Color.FromRgb(0xFF, 0x95, 0x00));
            ShowNotificationPopup();
            ScheduleCollapse(durationMs);
        }

        public void ShowDualIslandDemo()
        {
            WakeFromIdle();
            _dualIslandActive = !_dualIslandActive;
            SwitchState(IslandState.Compact, animMs: 320);
        }

        void SecondaryBubble_MouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton != MouseButton.Left) return;
            e.Handled = true;
            OpenClockApp();
        }

        void OnSessionSwitch(object sender, Microsoft.Win32.SessionSwitchEventArgs e)
        {
            Dispatcher.InvokeAsync(() =>
            {
                if (e.Reason == Microsoft.Win32.SessionSwitchReason.SessionLock)
                {
                    ShowLockUnlockDemo(lockFirst: true);
                }
                else if (e.Reason == Microsoft.Win32.SessionSwitchReason.SessionUnlock)
                {
                    ShowLockUnlockDemo(lockFirst: false);
                }
            });
        }

        void DemoLockUnlock_Click(object sender, RoutedEventArgs e) => ShowLockUnlockDemo(lockFirst: false);
        void DemoSilentMode_Click(object sender, RoutedEventArgs e) => ShowSilentRingAlert(isSilent: true);
        void DemoRingMode_Click(object sender, RoutedEventArgs e) => ShowSilentRingAlert(isSilent: false);
        void DemoLowBattery_Click(object sender, RoutedEventArgs e) => ShowBatteryAlert(isCharging: false, percent: 20);
        void DemoCharging_Click(object sender, RoutedEventArgs e) => ShowBatteryAlert(isCharging: true, percent: 88);
        void DemoScreenRecord_Click(object sender, RoutedEventArgs e) => ShowScreenRecordingDemo();
        void DemoVoiceMemo_Click(object sender, RoutedEventArgs e) => ShowVoiceMemoDemo();
        void DemoFaceId_Click(object sender, RoutedEventArgs e) => ShowFaceIdDemo();
        void DemoAirPods_Click(object sender, RoutedEventArgs e) => ShowAirPodsAlert("AirPods Pro", 100);
        void DemoTimer_Click(object sender, RoutedEventArgs e) => ShowTimerAlertDemo();
        void DemoDualIsland_Click(object sender, RoutedEventArgs e) => ShowDualIslandDemo();

        void Prev_Click(object sender, RoutedEventArgs e)
            => _ = ExecuteMediaCommandAsync(PrevBtn, "skip to the previous track",
                session => session.TrySkipPreviousAsync().AsTask());

        void Next_Click(object sender, RoutedEventArgs e)
            => _ = ExecuteMediaCommandAsync(NextBtn, "skip to the next track",
                session => session.TrySkipNextAsync().AsTask());

        async void Play_Click(object sender, RoutedEventArgs e)
        {
            await ExecuteMediaCommandAsync(PlayBtn, "toggle playback",
                session => session.TryTogglePlayPauseAsync().AsTask());
        }

        async Task ExecuteMediaCommandAsync(
            Button button,
            string operation,
            Func<GlobalSystemMediaTransportControlsSession, Task<bool>> command)
        {
            GlobalSystemMediaTransportControlsSession session = _session;
            if (session == null)
            {
                MessageBox.Show(this, "No media session is available to control.",
                    "Playback unavailable", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            button.IsEnabled = false;
            try
            {
                bool accepted = await command(session);
                if (!accepted)
                    throw new InvalidOperationException("The current media session did not accept the command.");

                await Task.Delay(150);
                if (!ReferenceEquals(session, _session))
                    return;

                RefreshPlayback();
                if (ReferenceEquals(button, PlayBtn))
                    ShowPlaybackFeedback(_isPlaying);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, $"Could not {operation}.\n\n{ex.Message}",
                    "Playback control failed", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            finally
            {
                button.IsEnabled = true;
            }
        }

        void ShowPlaybackFeedback(bool isPlaying)
        {
            if (!_settings.ShowPlaybackFeedback)
                return;

            _playbackFeedbackTimer.Stop();
            PlaybackFeedbackText.Text = isPlaying ? "Playing" : "Paused";
            PlaybackFeedbackText.Visibility = Visibility.Visible;
            PlaybackFeedbackText.Opacity = 1;
            _playbackFeedbackTimer.Interval = TimeSpan.FromMilliseconds(1500);
            _playbackFeedbackTimer.Start();
        }

        void HidePlaybackFeedback()
        {
            _playbackFeedbackTimer.Stop();
            PlaybackFeedbackText.Visibility = Visibility.Collapsed;
        }

        void Track_MouseDown(object sender, MouseButtonEventArgs e)
        {
            if (_session == null || TrackHit.ActualWidth <= 0) return;
            try
            {
                var t = _session.GetTimelineProperties();
                double frac = Math.Max(0, Math.Min(1, e.GetPosition(TrackHit).X / TrackHit.ActualWidth));
                long ticks = t.StartTime.Ticks + (long)((t.EndTime - t.StartTime).Ticks * frac);
                _ = _session.TryChangePlaybackPositionAsync(ticks);
            }
            catch { }
        }

        void Quit_Click(object sender, RoutedEventArgs e) => Application.Current.Shutdown();

        // ================= Startup Shortcut Registration =================

        string GetStartupShortcutPath()
        {
            string folder = Environment.GetFolderPath(Environment.SpecialFolder.Startup);
            return Path.Combine(folder, "GlassIsland.lnk");
        }

        void CheckStartupStatus()
        {
            try
            {
                MenuStartup.IsChecked = File.Exists(GetStartupShortcutPath());
                _settings.LaunchAtSignIn = MenuStartup.IsChecked;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Checking the sign-in shortcut failed: {ex}");
            }
        }

        void Startup_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                SetStartupShortcut(MenuStartup.IsChecked);
                _settings.LaunchAtSignIn = MenuStartup.IsChecked;
                SettingsStore.Save(_settings);
            }
            catch (Exception ex)
            {
                try { SetStartupShortcut(!MenuStartup.IsChecked); }
                catch (Exception rollbackException)
                {
                    Debug.WriteLine($"Restoring the sign-in shortcut failed: {rollbackException}");
                }
                CheckStartupStatus();
                MessageBox.Show(this, $"The sign-in setting could not be changed.\n\n{ex.Message}",
                    "Startup setting failed", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        void SetStartupShortcut(bool enabled)
        {
            string shortcut = GetStartupShortcutPath();
            if (!enabled)
            {
                if (File.Exists(shortcut))
                    File.Delete(shortcut);
                return;
            }

            Type shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType == null)
                throw new InvalidOperationException("Windows Script Host is not available to create the sign-in shortcut.");

            string processPath = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(processPath))
                throw new InvalidOperationException("The current Glass Island executable path is unavailable.");

            dynamic shell = Activator.CreateInstance(shellType);
            dynamic shortcutObject = shell.CreateShortcut(shortcut);
            if (string.Equals(Path.GetFileNameWithoutExtension(processPath), "dotnet",
                    StringComparison.OrdinalIgnoreCase))
            {
                string entryAssembly = System.Reflection.Assembly.GetEntryAssembly()?.Location;
                if (string.IsNullOrWhiteSpace(entryAssembly))
                    throw new InvalidOperationException("The Glass Island application assembly path is unavailable.");
                shortcutObject.TargetPath = processPath;
                shortcutObject.Arguments = $"\"{entryAssembly}\"";
            }
            else
            {
                shortcutObject.TargetPath = processPath;
                shortcutObject.Arguments = "";
            }
            shortcutObject.WorkingDirectory = AppContext.BaseDirectory;
            shortcutObject.Description = "Glass Island";
            shortcutObject.Save();
        }

        // ================= Win32 Interop =================

        const int GWL_EXSTYLE = -20;
        const int WS_EX_TOOLWINDOW = 0x00000080;
        const int SW_RESTORE = 9;
        const int WM_LBUTTONDOWN = 0x0201;
        const int WM_MOUSEMOVE = 0x0200;
        const int WH_MOUSE_LL = 14;
        const int SWP_NOSIZE = 0x0001;
        const int SWP_NOMOVE = 0x0002;
        const int SWP_NOACTIVATE = 0x0010;
        const int SWP_SHOWWINDOW = 0x0040;
        const int SWP_NOOWNERZORDER = 0x0200;
        static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);

        delegate bool MonitorEnumProc(IntPtr monitor, IntPtr hdc, ref NativeRect monitorBounds, IntPtr data);
        delegate IntPtr LowLevelMouseProc(int code, IntPtr message, IntPtr data);
        delegate bool EnumWindowsProc(IntPtr window, IntPtr data);

        [StructLayout(LayoutKind.Sequential)]
        struct NativeRect
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct NativePoint
        {
            public int X;
            public int Y;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct SYSTEM_POWER_STATUS
        {
            public byte ACLineStatus;
            public byte BatteryFlag;
            public byte BatteryLifePercent;
            public byte SystemStatusFlag;
            public int BatteryLifeTime;
            public int BatteryFullLifeTime;
        }

        [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr hwnd, int index);
        [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr hwnd, int index, int value);
        [DllImport("user32.dll", SetLastError = true)] static extern IntPtr SetWindowsHookEx(int hookType, LowLevelMouseProc callback, IntPtr module, uint threadId);
        [DllImport("user32.dll", SetLastError = true)] static extern bool UnhookWindowsHookEx(IntPtr hook);
        [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr message, IntPtr data);
        [DllImport("user32.dll", SetLastError = true)] static extern bool SetWindowPos(IntPtr hwnd, IntPtr insertAfter, int x, int y, int width, int height, uint flags);
        [DllImport("user32.dll")] static extern bool GetCursorPos(out NativePoint point);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd, out NativeRect lpRect);
        [DllImport("user32.dll")] static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, MonitorEnumProc callback, IntPtr data);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern IntPtr GetShellWindow();
        [DllImport("user32.dll")] static extern bool EnumWindows(EnumWindowsProc callback, IntPtr data);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr hwnd, StringBuilder className, int maxCount);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr hwnd, StringBuilder text, int maxCount);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);
        [DllImport("user32.dll")] static extern bool IsWindow(IntPtr hwnd);
        [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr hwnd, int command);
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hwnd);
        [DllImport("user32.dll")] static extern bool BringWindowToTop(IntPtr hwnd);
        [DllImport("user32.dll")] static extern IntPtr SetActiveWindow(IntPtr hwnd);
        [DllImport("user32.dll")] static extern bool AttachThreadInput(uint attach, uint attachTo, bool attachState);
        [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(uint processId);
        [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
        [DllImport("kernel32.dll")] public static extern bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS lpSystemPowerStatus);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool SetProcessWorkingSetSize(IntPtr hProcess, IntPtr dwMinimumWorkingSetSize, IntPtr dwMaximumWorkingSetSize);
    }
}
