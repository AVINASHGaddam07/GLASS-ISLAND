using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace GlassIsland
{
    public enum PowerEventType
    {
        None,
        FullyCharged,
        PluggedIn,
        Unplugged,
        LowBattery,
        CriticalBattery,
        ChargeLimitReached,
        BatterySaverChanged
    }

    public sealed class PowerEventInfo
    {
        public PowerEventType EventType { get; set; }
        public bool HasBattery { get; set; }
        public bool IsCharging { get; set; }
        public byte Percent { get; set; }
        public int EstimatedSecondsRemaining { get; set; } // -1 if unknown
        public bool IsBatterySaver { get; set; }
        public string Title { get; set; }
        public string Subtitle { get; set; }
        public string Metric { get; set; }
    }

    public sealed class PowerNotificationService : IDisposable
    {
        const int WM_POWERBROADCAST = 0x0218;
        const int PBT_APMPOWERSTATUSCHANGE = 0x000A;
        const int PBT_POWERSETTINGCHANGE = 0x8013;
        const int PBT_APMRESUMEAUTOMATIC = 0x0012;
        const int DEVICE_NOTIFY_WINDOW_HANDLE = 0;

        static readonly Guid GUID_ACDC_POWER_SOURCE = new Guid("5d3e9a59-e9ae-4600-9e0a-22df30e583cc");
        static readonly Guid GUID_BATTERY_PERCENTAGE_REMAINING = new Guid("a7ad8041-b45a-4cae-87a3-eecbb468a9e1");
        static readonly Guid GUID_POWER_SAVING_STATUS = new Guid("e0094558-9a10-449e-a092-b80f5ed55103");

        [StructLayout(LayoutKind.Sequential)]
        struct POWERBROADCAST_SETTING
        {
            public Guid PowerSetting;
            public int DataLength;
            // Data follows in unmanaged memory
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

        [DllImport("user32.dll", SetLastError = true)]
        static extern IntPtr RegisterPowerSettingNotification(IntPtr hRecipient, ref Guid PowerSettingGuid, uint Flags);

        [DllImport("user32.dll", SetLastError = true)]
        static extern bool UnregisterPowerSettingNotification(IntPtr Handle);

        [DllImport("kernel32.dll")]
        public static extern bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS lpSystemPowerStatus);

        IntPtr _hSource;
        IntPtr _hAcdc;
        IntPtr _hPercent;
        IntPtr _hSaver;
        HwndSource _source;
        System.Threading.Timer _pollTimer;
        readonly object _stateLock = new object();

        bool _isInitialized;
        bool _lastIsCharging;
        byte _lastPercent = 255;
        bool _lastHasBattery;
        bool _lastIsBatterySaver;
        DateTime _lastEventTime = DateTime.MinValue;
        PowerEventType _lastDispatchedType = PowerEventType.None;

        bool _hasNotifiedLow;
        bool _hasNotifiedCritical;
        bool _hasNotifiedChargeLimit;

        public event Action<PowerEventInfo> PowerEventOccurred;
        public event Action<bool> BatterySaverChanged;

        public AppSettings Settings { get; set; }

        public bool IsInitialized => _isInitialized;

        public void Initialize(Window window, AppSettings settings)
        {
            if (_isInitialized)
                return;
            Settings = settings;
            var helper = new WindowInteropHelper(window);
            IntPtr hwnd = helper.Handle;
            if (hwnd == IntPtr.Zero)
                return;

            _hSource = hwnd;
            _source = HwndSource.FromHwnd(hwnd);
            _source?.AddHook(WndProc);

            // Register event notifications for AC/DC transitions, percentage updates, and battery saver
            Guid acdc = GUID_ACDC_POWER_SOURCE;
            Guid pct = GUID_BATTERY_PERCENTAGE_REMAINING;
            Guid saver = GUID_POWER_SAVING_STATUS;

            _hAcdc = RegisterPowerSettingNotification(hwnd, ref acdc, DEVICE_NOTIFY_WINDOW_HANDLE);
            _hPercent = RegisterPowerSettingNotification(hwnd, ref pct, DEVICE_NOTIFY_WINDOW_HANDLE);
            _hSaver = RegisterPowerSettingNotification(hwnd, ref saver, DEVICE_NOTIFY_WINDOW_HANDLE);

            // Seed initial state without emitting plug/unplug event on launch
            UpdateState(isInitialSeed: true);
            _isInitialized = true;

            // Start lightweight backup polling timer (every 4s) to catch battery drain or AC changes
            _pollTimer = new System.Threading.Timer(_ =>
            {
                try { UpdateState(isInitialSeed: false); } catch { }
            }, null, TimeSpan.FromSeconds(4), TimeSpan.FromSeconds(4));
        }

        IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == WM_POWERBROADCAST)
            {
                int code = wParam.ToInt32();
                if (code == PBT_APMPOWERSTATUSCHANGE || code == PBT_APMRESUMEAUTOMATIC)
                {
                    UpdateState(isInitialSeed: false);
                }
                else if (code == PBT_POWERSETTINGCHANGE && lParam != IntPtr.Zero)
                {
                    try
                    {
                        var setting = Marshal.PtrToStructure<POWERBROADCAST_SETTING>(lParam);
                        IntPtr dataPtr = IntPtr.Add(lParam, Marshal.SizeOf<POWERBROADCAST_SETTING>());

                        if (setting.PowerSetting == GUID_ACDC_POWER_SOURCE && setting.DataLength >= 4)
                        {
                            int val = Marshal.ReadInt32(dataPtr);
                            // 0 = AC, 1 = Battery, 2 = Short term
                            bool isCharging = val == 0;
                            if (isCharging != _lastIsCharging)
                                UpdateState(isInitialSeed: false);
                        }
                        else if (setting.PowerSetting == GUID_BATTERY_PERCENTAGE_REMAINING && setting.DataLength >= 4)
                        {
                            int pct = Marshal.ReadInt32(dataPtr);
                            if (pct >= 0 && pct <= 100 && (byte)pct != _lastPercent)
                                UpdateState(isInitialSeed: false);
                        }
                        else if (setting.PowerSetting == GUID_POWER_SAVING_STATUS && setting.DataLength >= 4)
                        {
                            int saverVal = Marshal.ReadInt32(dataPtr);
                            bool saverOn = saverVal != 0;
                            if (saverOn != _lastIsBatterySaver)
                            {
                                _lastIsBatterySaver = saverOn;
                                BatterySaverChanged?.Invoke(saverOn);
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        Debug.WriteLine($"Error processing power setting change: {ex.Message}");
                    }
                }
            }

            return IntPtr.Zero;
        }

        public PowerEventInfo GetCurrentStatus()
        {
            if (!GetSystemPowerStatus(out var status))
            {
                return new PowerEventInfo
                {
                    HasBattery = false,
                    IsCharging = true,
                    Percent = 100,
                    EstimatedSecondsRemaining = -1,
                    Title = "Power",
                    Subtitle = "Connected to AC Power",
                    Metric = "100%"
                };
            }

            bool hasBattery = (status.BatteryFlag & 128) == 0 && status.BatteryLifePercent <= 100;
            bool isCharging = status.ACLineStatus == 1;
            byte percent = hasBattery ? Math.Min((byte)100, status.BatteryLifePercent) : (byte)100;

            return new PowerEventInfo
            {
                HasBattery = hasBattery,
                IsCharging = isCharging,
                Percent = percent,
                EstimatedSecondsRemaining = status.BatteryLifeTime,
                IsBatterySaver = _lastIsBatterySaver,
                Title = isCharging ? "Charging" : "Battery",
                Subtitle = FormatRemainingTime(status.BatteryLifeTime, isCharging),
                Metric = $"{percent}%"
            };
        }

        public void CheckImmediateStatus()
        {
            UpdateState(isInitialSeed: false);
        }

        void UpdateState(bool isInitialSeed)
        {
            lock (_stateLock)
            {
                if (!GetSystemPowerStatus(out var status))
                    return;

                bool hasBattery = (status.BatteryFlag & 128) == 0 && status.BatteryLifePercent <= 100;
                bool isCharging = status.ACLineStatus == 1;
                byte percent = hasBattery ? Math.Min((byte)100, status.BatteryLifePercent) : (byte)100;
                int remainingSeconds = status.BatteryLifeTime;

                if (isInitialSeed)
                {
                    _lastHasBattery = hasBattery;
                    _lastIsCharging = isCharging;
                    _lastPercent = percent;
                    _hasNotifiedLow = percent <= (Settings?.LowBatteryThreshold ?? 20);
                    _hasNotifiedCritical = percent <= (Settings?.CriticalBatteryThreshold ?? 10);
                    return;
                }

                // Determine what event occurred
                PowerEventType detectedType = PowerEventType.None;
                DateTime now = DateTime.UtcNow;

                // Debounce flapping cables (2-second window for identical opposite events)
                bool isFlapping = (now - _lastEventTime).TotalSeconds < 2.0;

                if (isCharging != _lastIsCharging)
                {
                    if (isFlapping && detectedType == _lastDispatchedType)
                    {
                        // Ignore rapid flapping
                        return;
                    }

                    if (isCharging)
                    {
                        detectedType = (percent >= 100) ? PowerEventType.FullyCharged : PowerEventType.PluggedIn;
                    }
                    else
                    {
                        detectedType = PowerEventType.Unplugged;
                    }
                }
                else if (percent != _lastPercent)
                {
                    if (isCharging && percent >= 100 && _lastPercent < 100)
                    {
                        detectedType = PowerEventType.FullyCharged;
                    }
                    else if (isCharging && Settings != null && Settings.ChargeLimitReminderEnabled &&
                             percent >= Settings.ChargeLimitPercent && _lastPercent < Settings.ChargeLimitPercent && !_hasNotifiedChargeLimit)
                    {
                        detectedType = PowerEventType.ChargeLimitReached;
                        _hasNotifiedChargeLimit = true;
                    }
                    else if (!isCharging)
                    {
                        int critThresh = Settings?.CriticalBatteryThreshold ?? 10;
                        int lowThresh = Settings?.LowBatteryThreshold ?? 20;

                        if (percent <= critThresh && !_hasNotifiedCritical)
                        {
                            detectedType = PowerEventType.CriticalBattery;
                            _hasNotifiedCritical = true;
                        }
                        else if (percent <= lowThresh && !_hasNotifiedLow && percent > critThresh)
                        {
                            detectedType = PowerEventType.LowBattery;
                            _hasNotifiedLow = true;
                        }
                    }
                }

                // Reset threshold flags if charging restored battery
                if (percent > (Settings?.LowBatteryThreshold ?? 20))
                {
                    _hasNotifiedLow = false;
                    _hasNotifiedCritical = false;
                }
                if (percent < (Settings?.ChargeLimitPercent ?? 80))
                {
                    _hasNotifiedChargeLimit = false;
                }

                _lastHasBattery = hasBattery;
                _lastIsCharging = isCharging;
                _lastPercent = percent;

                if (detectedType != PowerEventType.None)
                {
                    _lastEventTime = now;
                    _lastDispatchedType = detectedType;

                    var info = BuildEventInfo(detectedType, percent, isCharging, remainingSeconds, hasBattery);
                    PowerEventOccurred?.Invoke(info);
                }
            }
        }

        PowerEventInfo BuildEventInfo(PowerEventType type, byte percent, bool isCharging, int remainingSeconds, bool hasBattery)
        {
            string title;
            string subtitle;
            string metric = $"{percent}%";

            switch (type)
            {
                case PowerEventType.PluggedIn:
                    title = "Charging";
                    subtitle = $"{percent}% • Connected to Power";
                    break;
                case PowerEventType.FullyCharged:
                    title = "Fully Charged";
                    subtitle = "100% • Battery Full";
                    metric = "100%";
                    break;
                case PowerEventType.Unplugged:
                    title = "Unplugged";
                    subtitle = FormatRemainingTime(remainingSeconds, isCharging: false);
                    break;
                case PowerEventType.LowBattery:
                    title = "Low Battery";
                    subtitle = $"{percent}% remaining — connect power soon";
                    break;
                case PowerEventType.CriticalBattery:
                    title = "Critical Battery";
                    subtitle = $"{percent}% remaining — plug in immediately";
                    break;
                case PowerEventType.ChargeLimitReached:
                    title = "Charge Limit Reached";
                    subtitle = $"{percent}% target reached — unplug to protect battery";
                    break;
                default:
                    title = "Power";
                    subtitle = isCharging ? "Connected" : "On Battery";
                    break;
            }

            return new PowerEventInfo
            {
                EventType = type,
                HasBattery = hasBattery,
                IsCharging = isCharging,
                Percent = percent,
                EstimatedSecondsRemaining = remainingSeconds,
                IsBatterySaver = _lastIsBatterySaver,
                Title = title,
                Subtitle = subtitle,
                Metric = metric
            };
        }

        public static string FormatRemainingTime(int seconds, bool isCharging)
        {
            if (seconds <= 0 || seconds > 86400)
            {
                return isCharging ? "Connected to AC Power" : "On Battery Power";
            }

            TimeSpan ts = TimeSpan.FromSeconds(seconds);
            if (ts.TotalHours >= 1)
            {
                return $"{(int)ts.TotalHours}h {ts.Minutes}m remaining";
            }
            return $"{ts.Minutes}m remaining";
        }

        public void Dispose()
        {
            if (_pollTimer != null)
            {
                try { _pollTimer.Dispose(); } catch { }
                _pollTimer = null;
            }

            if (_hAcdc != IntPtr.Zero)
            {
                UnregisterPowerSettingNotification(_hAcdc);
                _hAcdc = IntPtr.Zero;
            }
            if (_hPercent != IntPtr.Zero)
            {
                UnregisterPowerSettingNotification(_hPercent);
                _hPercent = IntPtr.Zero;
            }
            if (_hSaver != IntPtr.Zero)
            {
                UnregisterPowerSettingNotification(_hSaver);
                _hSaver = IntPtr.Zero;
            }

            if (_source != null)
            {
                try { _source.RemoveHook(WndProc); } catch { }
                _source = null;
            }
        }
    }
}
