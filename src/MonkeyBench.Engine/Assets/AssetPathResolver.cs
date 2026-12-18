namespace MonkeyBench.Engine.Assets;

public static class AssetPathResolver
{
    public static string? ResolveFile(params string[] relativeSegments)
    {
        string rel = Path.Combine(relativeSegments);

        // 1. Standard runtime location next to MonkeyBench.exe
        string baseCandidate = Path.Combine(AppContext.BaseDirectory, rel);
        if (File.Exists(baseCandidate))
        {
            return baseCandidate;
        }

        // 2. Current working directory
        string cwdCandidate = Path.Combine(Environment.CurrentDirectory, rel);
        if (File.Exists(cwdCandidate))
        {
            return cwdCandidate;
        }

        // 3. Walk up parent directories (supports running directly from bin/Debug or bin/Release in dev)
        string? dir = AppContext.BaseDirectory;
        for (int i = 0; i < 6 && !string.IsNullOrEmpty(dir); i++)
        {
            string probe = Path.Combine(dir, rel);
            if (File.Exists(probe))
            {
                return probe;
            }
            dir = Directory.GetParent(dir)?.FullName;
        }

        return null;
    }
}
