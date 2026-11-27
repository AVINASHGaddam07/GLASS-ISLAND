using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace GlassIsland
{
    public sealed class AppShortcut : INotifyPropertyChanged
    {
        public string Name { get; }
        public string Path { get; }
        public string Initial => string.IsNullOrEmpty(Name) ? "?" : Name.Substring(0, 1).ToUpperInvariant();
        public string PinLabel => IsPinned ? "Unpin" : "Pin to dock";
        public bool IsPinned { get; private set; }

        public event PropertyChangedEventHandler PropertyChanged;

        public AppShortcut(string name, string path, bool isPinned)
        {
            Name = name;
            Path = path;
            IsPinned = isPinned;
        }

        public void TogglePinned()
        {
            IsPinned = !IsPinned;
            OnPropertyChanged(nameof(IsPinned));
            OnPropertyChanged(nameof(PinLabel));
        }

        void OnPropertyChanged([CallerMemberName] string propertyName = null)
            => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}
