using MonkeyBench.Core.Models;
using Vortice.Direct3D11;

namespace MonkeyBench.Engine;

public interface ISceneMode : IDisposable
{
    TestMode Mode { get; }
    string? SubtleCornerTag { get; }

    void Initialize(ID3D11Device device, ID3D11DeviceContext context, ulong adapterDedicatedVramBytes);
    void Update(double deltaSeconds, AppSettings settings, bool isRunning);
    void Render(ID3D11DeviceContext context, OffscreenViewportTarget outputTarget);
}
