using System;

namespace GlassIsland
{
    public interface IIslandActivityProvider : IDisposable
    {
        string ProviderId { get; }
        string DisplayName { get; }
        bool IsActive { get; }
        void Initialize();
    }
}
