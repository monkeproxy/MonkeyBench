using System.Reflection;

namespace MonkeyBench.Engine;

public static class EmbeddedShaderLoader
{
    public static byte[] LoadRequired(Assembly assembly, string logicalName)
    {
        using Stream? stream = assembly.GetManifestResourceStream(logicalName);
        if (stream is null)
        {
            throw new InvalidOperationException(
                $"Embedded compiled shader '{logicalName}' was not found in assembly '{assembly.GetName().Name}'. " +
                "Ensure HLSL shaders were precompiled with scripts/compile-shaders.ps1 before building.");
        }

        using var ms = new MemoryStream();
        stream.CopyTo(ms);
        return ms.ToArray();
    }
}
