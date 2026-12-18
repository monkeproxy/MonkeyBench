using System.Runtime.InteropServices;

namespace MonkeyBench.App.Platform;

public sealed class KeepAwakeService : IDisposable
{
    [Flags]
    private enum ExecutionState : uint
    {
        EsSystemRequired = 0x00000001,
        EsDisplayRequired = 0x00000002,
        EsContinuous = 0x80000000
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern ExecutionState SetThreadExecutionState(ExecutionState esFlags);

    private bool _active;
    private bool _disposed;

    public void SetKeepAwake(bool enabled)
    {
        if (_disposed || _active == enabled)
        {
            return;
        }

        _active = enabled;
        try
        {
            if (enabled)
            {
                SetThreadExecutionState(
                    ExecutionState.EsContinuous |
                    ExecutionState.EsSystemRequired |
                    ExecutionState.EsDisplayRequired);
            }
            else
            {
                SetThreadExecutionState(ExecutionState.EsContinuous);
            }
        }
        catch
        {
            // Ignore errors in restricted WinPE environments.
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        SetKeepAwake(false);
        _disposed = true;
    }
}
