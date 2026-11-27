using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Windows.Foundation;
using Windows.Storage.Streams;
using Windows.UI.Notifications;
using Windows.UI.Notifications.Management;

namespace GlassIsland
{
    internal sealed class AppNotificationListener : IDisposable
    {
        readonly HashSet<string> _seenNotifications = new HashSet<string>(StringComparer.Ordinal);
        readonly Queue<string> _seenOrder = new Queue<string>();
        UserNotificationListener _listener;
        int _refreshInProgress;

        public event EventHandler<IslandNotification> NotificationReceived;

        public UserNotificationListenerAccessStatus AccessStatus
            => _listener?.GetAccessStatus() ?? UserNotificationListenerAccessStatus.Unspecified;

        Timer _pollingTimer;

        public void Initialize()
        {
            try
            {
                _listener = UserNotificationListener.Current;
                Subscribe();
                if (_listener.GetAccessStatus() == UserNotificationListenerAccessStatus.Allowed)
                {
                    _ = RefreshNotificationsAsync(false);
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"AppNotificationListener initialization error: {ex}");
            }
        }

        public async Task<UserNotificationListenerAccessStatus> RequestAccessAsync()
        {
            if (_listener == null)
                Initialize();

            if (_listener == null)
                return UserNotificationListenerAccessStatus.Denied;

            UserNotificationListenerAccessStatus status = await _listener.RequestAccessAsync();
            if (status == UserNotificationListenerAccessStatus.Allowed)
            {
                Subscribe();
                await RefreshNotificationsAsync(false);
            }
            return status;
        }

        void Subscribe()
        {
            try
            {
                _listener.NotificationChanged -= OnNotificationChanged;
                _listener.NotificationChanged += OnNotificationChanged;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"NotificationChanged event subscription failed: {ex}");
            }

            if (_pollingTimer == null)
            {
                // Backup poll every 1.2s to guarantee delivery even if WinRT suppresses background events
                _pollingTimer = new Timer(_ => _ = RefreshNotificationsAsync(true), null, 1200, 1200);
            }
        }

        void OnNotificationChanged(UserNotificationListener sender, UserNotificationChangedEventArgs args)
        {
            if (args.ChangeKind == UserNotificationChangedKind.Added)
                _ = RefreshNotificationsAsync(true);
        }

        async Task RefreshNotificationsAsync(bool publishNew)
        {
            if (Interlocked.Exchange(ref _refreshInProgress, 1) != 0)
                return;

            try
            {
                if (_listener.GetAccessStatus() != UserNotificationListenerAccessStatus.Allowed)
                    return;

                IReadOnlyList<UserNotification> notifications =
                    await _listener.GetNotificationsAsync(NotificationKinds.Toast);
                foreach (UserNotification notification in notifications.OrderBy(item => item.CreationTime))
                {
                    string aumid = notification.AppInfo?.AppUserModelId ?? "unknown";
                    string key = $"{aumid}|{notification.Id}|{notification.CreationTime.UtcTicks}";
                    if (!Remember(key))
                        continue;

                    if (!publishNew)
                        continue;

                    IslandNotification item = await CreateIslandNotificationAsync(notification);
                    if (item != null)
                        NotificationReceived?.Invoke(this, item);
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Reading Windows notifications failed: {ex}");
            }
            finally
            {
                Interlocked.Exchange(ref _refreshInProgress, 0);
            }
        }

        bool Remember(string key)
        {
            if (!_seenNotifications.Add(key))
                return false;

            _seenOrder.Enqueue(key);
            while (_seenOrder.Count > 256)
                _seenNotifications.Remove(_seenOrder.Dequeue());
            return true;
        }

        static async Task<IslandNotification> CreateIslandNotificationAsync(UserNotification notification)
        {
            string appName = notification.AppInfo?.DisplayInfo?.DisplayName;
            string aumid = notification.AppInfo?.AppUserModelId ?? "";
            if (string.IsNullOrWhiteSpace(appName))
            {
                if (aumid.IndexOf("whatsapp", StringComparison.OrdinalIgnoreCase) >= 0)
                    appName = "WhatsApp";
                else if (aumid.IndexOf("telegram", StringComparison.OrdinalIgnoreCase) >= 0)
                    appName = "Telegram";
                else if (aumid.IndexOf("discord", StringComparison.OrdinalIgnoreCase) >= 0)
                    appName = "Discord";
            }

            string title = null;
            var messageParts = new List<string>();
            NotificationBinding binding = notification.Notification?.Visual?.GetBinding(
                KnownNotificationBindings.ToastGeneric);
            if (binding != null)
            {
                foreach (AdaptiveNotificationText text in binding.GetTextElements())
                {
                    if (string.IsNullOrWhiteSpace(text.Text))
                        continue;

                    if (string.IsNullOrWhiteSpace(title))
                        title = text.Text;
                    else if (messageParts.Count < 2)
                        messageParts.Add(text.Text);
                }
            }

            if (string.IsNullOrWhiteSpace(appName) &&
                string.IsNullOrWhiteSpace(title) &&
                messageParts.Count == 0)
                return null;

            string message = string.Join(" · ", messageParts);
            byte[] appIcon = await LoadAppIconAsync(notification);
            return new IslandNotification(
                string.IsNullOrWhiteSpace(appName) ? "Notification" : appName,
                string.IsNullOrWhiteSpace(title) ? "Notification" : title,
                message,
                appIcon,
                aumid);
        }

        static async Task<byte[]> LoadAppIconAsync(UserNotification notification)
        {
            try
            {
                RandomAccessStreamReference logo = notification.AppInfo?.DisplayInfo?.GetLogo(new Size(64, 64));
                if (logo == null)
                    return null;

                using (IRandomAccessStream stream = await logo.OpenReadAsync())
                {
                    if (stream.Size == 0 || stream.Size > 1024 * 1024)
                        return null;

                    uint size = (uint)stream.Size;
                    using (var reader = new DataReader(stream.GetInputStreamAt(0)))
                    {
                        await reader.LoadAsync(size);
                        var bytes = new byte[size];
                        reader.ReadBytes(bytes);
                        return bytes;
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Loading notification app icon failed: {ex}");
                return null;
            }
        }

        public void Dispose()
        {
            if (_pollingTimer != null)
            {
                _pollingTimer.Dispose();
                _pollingTimer = null;
            }
            if (_listener != null)
            {
                try { _listener.NotificationChanged -= OnNotificationChanged; } catch { }
            }
        }
    }
}
