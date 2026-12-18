namespace MonkeyBench.Core.Services;

public sealed class TelemetryHistoryBuffer
{
    public int Capacity { get; }
    public float[] TimeSeconds { get; }
    public float[] CpuTemp { get; }
    public float[] GpuTemp { get; }
    public float[] Fps { get; }
    public int Count { get; private set; }

    public TelemetryHistoryBuffer(int capacity = 60)
    {
        if (capacity < 2)
        {
            throw new ArgumentOutOfRangeException(nameof(capacity));
        }

        Capacity = capacity;
        TimeSeconds = new float[capacity];
        CpuTemp = new float[capacity];
        GpuTemp = new float[capacity];
        Fps = new float[capacity];

        for (int i = 0; i < capacity; i++)
        {
            TimeSeconds[i] = i;
        }
    }

    public void Push(float cpuTempC, float gpuTempC, float fps)
    {
        if (Count < Capacity)
        {
            CpuTemp[Count] = cpuTempC;
            GpuTemp[Count] = gpuTempC;
            Fps[Count] = fps;
            Count++;
            return;
        }

        Array.Copy(CpuTemp, 1, CpuTemp, 0, Capacity - 1);
        Array.Copy(GpuTemp, 1, GpuTemp, 0, Capacity - 1);
        Array.Copy(Fps, 1, Fps, 0, Capacity - 1);

        CpuTemp[Capacity - 1] = cpuTempC;
        GpuTemp[Capacity - 1] = gpuTempC;
        Fps[Capacity - 1] = fps;
    }

    public void Clear()
    {
        Array.Clear(CpuTemp);
        Array.Clear(GpuTemp);
        Array.Clear(Fps);
        Count = 0;
    }
}
