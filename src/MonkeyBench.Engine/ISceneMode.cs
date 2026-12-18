using MonkeyBench.Core.Models;
using Vortice.Direct3D11;

namespace MonkeyBench.Engine;

public interface ISceneMode : IDisposable
{
    TestMode Mode { get; }
    string? SubtleCornerTag { get; }

    void Initialize(ID3D11Device device);
    void Update(double deltaSeconds, AppSettings settings, bool isRunning);
    void Render(ID3D11DeviceContext context, int viewportWidth, int viewportHeight);
}
