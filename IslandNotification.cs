using System;

namespace GlassIsland
{
    public sealed class IslandNotification : EventArgs
    {
        public string AppName { get; }
        public string Title { get; }
        public string Message { get; }
        public string Time { get; }
        public byte[] AppIconBytes { get; }
        public string AppUserModelId { get; }
        public bool IsWhatsApp =>
            AppName.IndexOf("WhatsApp", StringComparison.OrdinalIgnoreCase) >= 0 ||
            AppUserModelId.IndexOf("WhatsApp", StringComparison.OrdinalIgnoreCase) >= 0 ||
            Title.IndexOf("WhatsApp", StringComparison.OrdinalIgnoreCase) >= 0;

        public IslandNotification(
            string appName,
            string title,
            string message,
            byte[] appIconBytes = null,
            string appUserModelId = null)
        {
            AppName = appName;
            Title = title;
            Message = message;
            AppIconBytes = appIconBytes;
            AppUserModelId = appUserModelId ?? "";
            Time = DateTime.Now.ToString("t");
        }
    }
}
