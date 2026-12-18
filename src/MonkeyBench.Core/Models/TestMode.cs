namespace MonkeyBench.Core.Models;

public enum TestMode
{
    Stability = 0,
    Performance = 1,
    Gaming = 2
}

public enum CpuAuxLoadLevel
{
    Off = 0,
    Medium = 1,
    High = 2
}

public enum FpsLimitMode
{
    Limit30 = 0,
    Limit60 = 1,
    VSync = 2,
    Unlimited = 3
}

public enum RenderDensity
{
    Low = 0,
    Standard = 1,
    High = 2
}

public enum GamingSubcycleMode
{
    Auto = 0,
    Fps = 1,
    Horde = 2
}

public enum SessionRunState
{
    Stopped = 0,
    Running = 1,
    Paused = 2
}

public enum ThrottlingLevel
{
    Normal = 0,
    Warning = 1,
    Active = 2
}
