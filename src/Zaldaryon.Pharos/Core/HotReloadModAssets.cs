namespace Zaldaryon.Pharos.Core;

/// <summary>The source and staged paths for one project-backed mod that permits asset reloads.</summary>
internal sealed class HotReloadModSource(string modId, string sourceAssetsDirectory, string stagedModDirectory)
{
    public string ModId { get; } = modId;
    public string SourceAssetsDirectory { get; } = sourceAssetsDirectory;
    public string StagedModDirectory { get; } = stagedModDirectory;
    public HashSet<string> ManagedAssets { get; } = new(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
}

/// <summary>Copies project-root assets and removes stale files previously copied from that tree.</summary>
internal static class HotReloadModAssets
{
    public static void Sync(HotReloadModSource source, CancellationToken cancellationToken)
    {
        string sourceRoot = Path.GetFullPath(source.SourceAssetsDirectory);
        string stagedRoot = Path.GetFullPath(Path.Combine(source.StagedModDirectory, "assets"));
        if (sourceRoot.Equals(stagedRoot, PathComparison))
        {
            throw new InvalidOperationException("The source and staged mod asset directories must be different.");
        }
        cancellationToken.ThrowIfCancellationRequested();
        string[] sourceFiles = Directory.Exists(sourceRoot)
            ? Directory.GetFiles(sourceRoot, "*", SearchOption.AllDirectories)
            : [];
        HashSet<string> sourcePaths = sourceFiles
            .Select(file => Path.GetRelativePath(sourceRoot, file))
            .ToHashSet(PathComparer);

        foreach (string previousSourcePath in source.ManagedAssets)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!sourcePaths.Contains(previousSourcePath))
            {
                string staleFile = Path.Combine(stagedRoot, previousSourcePath);
                if (File.Exists(staleFile)) File.Delete(staleFile);
            }
        }

        foreach (string sourceFile in sourceFiles)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string relativePath = Path.GetRelativePath(sourceRoot, sourceFile);
            string stagedFile = Path.Combine(stagedRoot, relativePath);
            Directory.CreateDirectory(Path.GetDirectoryName(stagedFile)!);
            File.Copy(sourceFile, stagedFile, overwrite: true);
        }

        source.ManagedAssets.Clear();
        source.ManagedAssets.UnionWith(sourcePaths);
        RemoveEmptyDirectories(stagedRoot);
    }

    private static void RemoveEmptyDirectories(string root)
    {
        if (!Directory.Exists(root)) return;
        foreach (string directory in Directory.GetDirectories(root, "*", SearchOption.AllDirectories)
                     .OrderByDescending(path => path.Length))
        {
            if (!Directory.EnumerateFileSystemEntries(directory).Any()) Directory.Delete(directory);
        }
    }

    private static StringComparer PathComparer => OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
    private static StringComparison PathComparison => OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
}
