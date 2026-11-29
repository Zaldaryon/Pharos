using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace Zaldaryon.Pharos.Scenarios;

/// <summary>How a scenario handles mod operations outside its sandbox.</summary>
public enum SandboxMode
{
    /// <summary>Do not record or block guarded operations.</summary>
    Off,

    /// <summary>Record guarded operations and allow them to continue.</summary>
    Report,

    /// <summary>Record and throw before a guarded operation can continue.</summary>
    Enforce,
}

/// <summary>Sets the sandbox mode for a test assembly, class, or scenario method.</summary>
[AttributeUsage(AttributeTargets.Assembly | AttributeTargets.Class | AttributeTargets.Method, Inherited = true)]
public sealed class SandboxAttribute(SandboxMode mode) : Attribute
{
    /// <summary>The mode to use for scenarios in the attributed scope.</summary>
    public SandboxMode Mode { get; } = mode;
}

/// <summary>A managed operation by a mod that crossed a scenario sandbox boundary.</summary>
/// <param name="Test">The test display name.</param>
/// <param name="Mod">The owning mod ID identified from the caller's assembly.</param>
/// <param name="Operation">The guarded operation.</param>
/// <param name="Target">The sanitized target. Credential values, process arguments, and URL paths are omitted.</param>
/// <param name="Blocked">Whether the sandbox stopped the operation.</param>
public sealed record SandboxEvent(string Test, string Mod, string Operation, string Target, bool Blocked);

/// <summary>The managed-operation sandbox for one scenario attempt.</summary>
public sealed class Sandbox
{
    private readonly object _gate = new();
    private readonly HashSet<string> _allowedRoots = new(PathComparer);
    private readonly List<SandboxEvent> _events = [];
    private readonly HashSet<(string Mod, string Operation, string Target, bool Blocked)> _eventKeys = [];

    internal Sandbox(string test, SandboxMode mode, IEnumerable<string>? allowedRoots = null)
    {
        Test = test;
        Mode = mode;
        if (allowedRoots == null)
        {
            AddAllowedRoot(Path.GetTempPath());
            if (Environment.GetEnvironmentVariable("VINTAGE_STORY") is { Length: > 0 } gamePath)
                AddAllowedRoot(gamePath);
        }
        else
        {
            foreach (string root in allowedRoots) AddAllowedRoot(root);
        }
    }

    /// <summary>The test display name, including theory arguments.</summary>
    public string Test { get; }

    /// <summary>The effective guard mode for this scenario.</summary>
    public SandboxMode Mode { get; }

    /// <summary>A snapshot of recorded operations, in the order Pharos observed them.</summary>
    public IReadOnlyList<SandboxEvent> Events
    {
        get
        {
            lock (_gate) return _events.ToArray();
        }
    }

    internal void AddAllowedRoot(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        try
        {
            string fullPath = Path.TrimEndingDirectorySeparator(CanonicalPath(path));
            lock (_gate) _allowedRoots.Add(fullPath);
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            // A malformed optional root must not turn into an unrestricted path.
        }
    }

    internal bool AllowsPath(string path)
    {
        string fullPath;
        try { fullPath = CanonicalPath(path); }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or NotSupportedException) { return false; }

        lock (_gate)
        {
            foreach (string root in _allowedRoots)
            {
                if (PathComparer.Equals(root, fullPath)) return true;

                // A volume root already ends in a separator; checking it against its own
                // volume prefix keeps C:\ allowed without also allowing D:\ or another drive.
                if (PathComparer.Equals(root, Path.GetPathRoot(root)))
                {
                    if (fullPath.StartsWith(root, PathComparison)) return true;
                    continue;
                }

                if (fullPath.StartsWith(root + Path.DirectorySeparatorChar, PathComparison) ||
                    Path.AltDirectorySeparatorChar != Path.DirectorySeparatorChar &&
                    fullPath.StartsWith(root + Path.AltDirectorySeparatorChar, PathComparison))
                    return true;
            }
        }

        return false;
    }

    private static string CanonicalPath(string path) => CanonicalPath(path, 0);

    private static string CanonicalPath(string path, int linkDepth)
    {
        // Match .NET's normalization of the path supplied to the guarded API first.
        // Link targets are handled separately because the OS resolves their raw path
        // segments, including `..`, as it follows the link.
        string absolutePath = Path.GetFullPath(path);
        return ResolvePathComponents(absolutePath, linkDepth);
    }

    private static string ResolvePathComponents(string absolutePath, int linkDepth)
    {
        if (!Path.IsPathFullyQualified(absolutePath))
            throw new IOException("Cannot safely resolve a path without a complete root.");
        string root = Path.GetPathRoot(absolutePath) ?? throw new ArgumentException("Path has no root.", nameof(absolutePath));
        string current = root;
        foreach (string segment in absolutePath[root.Length..].Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries))
        {
            if (segment == ".") continue;
            if (segment == "..")
            {
                current = Directory.GetParent(current)?.FullName ?? current;
                continue;
            }

            current = Path.Combine(current, segment);
            FileSystemInfo info = Directory.Exists(current)
                ? new DirectoryInfo(current)
                : new FileInfo(current);
            string? linkTarget;
            try { linkTarget = info.LinkTarget; }
            catch (FileNotFoundException) { linkTarget = null; }
            catch (DirectoryNotFoundException) { linkTarget = null; }
            if (linkTarget == null) continue;
            if (linkDepth >= 40) throw new IOException("Too many symbolic links in path.");
            string targetPath;
            if (Path.IsPathFullyQualified(linkTarget))
            {
                targetPath = linkTarget;
            }
            else if (OperatingSystem.IsWindows() && Path.IsPathRooted(linkTarget))
            {
                if (Path.GetPathRoot(linkTarget) != Path.DirectorySeparatorChar.ToString())
                    throw new IOException("Cannot safely resolve a drive-relative symbolic link target.");
                string volumeRoot = Path.GetPathRoot(current)
                    ?? throw new IOException("Symbolic link has no volume root.");
                targetPath = volumeRoot + linkTarget.TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            }
            else
            {
                targetPath = Path.Combine(Path.GetDirectoryName(current)!, linkTarget);
            }

            current = ResolvePathComponents(targetPath, linkDepth + 1);
        }

        return Path.GetFullPath(current);
    }

    internal static string CanonicalizePath(string path) => CanonicalPath(path);

    internal void RegisterMod(Assembly? assembly, string modId)
        => ModSandboxRuntime.RegisterMod(assembly, modId);

    internal string? FindMod(Assembly? assembly) => ModSandboxRuntime.FindMod(assembly);

    internal void Check(string mod, string operation, string target)
    {
        if (Mode == SandboxMode.Off) return;
        bool blocked = Mode == SandboxMode.Enforce;
        Record(mod, operation, target, blocked);
        if (blocked) throw new SandboxViolationException(new SandboxEvent(Test, mod, operation, target, true));
    }

    internal void Redact(string mod, string operation, string target)
    {
        if (Mode != SandboxMode.Off) Record(mod, operation, target, blocked: true);
    }

    private void Record(string mod, string operation, string target, bool blocked)
    {
        SandboxEvent violation;
        lock (_gate)
        {
            violation = new SandboxEvent(Test, mod, operation, target, blocked);
            if (_eventKeys.Add((mod, operation, target, blocked))) _events.Add(violation);
        }
    }

    private static readonly StringComparer PathComparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
    private static readonly StringComparison PathComparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
}

/// <summary>Thrown when a scenario in <see cref="SandboxMode.Enforce"/> attempts a guarded operation.</summary>
public sealed class SandboxViolationException(SandboxEvent violation)
    : InvalidOperationException($"Sandbox blocked {violation.Mod}: {violation.Operation} {violation.Target} in {violation.Test}.")
{
    /// <summary>The event that caused the operation to be blocked.</summary>
    public SandboxEvent Violation { get; } = violation;
}

internal static class ModSandboxRuntime
{
    private static readonly AsyncLocal<Sandbox?> s_current = new();
    private static readonly object s_modGate = new();
    private static readonly ConditionalWeakTable<Assembly, ModOwner> s_modOwners = new();

    public static Sandbox? Current => s_current.Value;

    public static Sandbox Create(ScenarioTestInfo test, IEnumerable<string>? allowedRoots = null)
    {
        SandboxMode mode = test.Method?.GetCustomAttribute<SandboxAttribute>(inherit: true)?.Mode
            ?? test.TestClass.GetCustomAttribute<SandboxAttribute>(inherit: true)?.Mode
            ?? test.TestClass.Assembly.GetCustomAttribute<SandboxAttribute>()?.Mode
            ?? (IsCi() ? SandboxMode.Enforce : SandboxMode.Off);
        return new Sandbox(test.DisplayName, mode, allowedRoots);
    }

    public static IDisposable Enter(Sandbox? sandbox)
    {
        Sandbox? previous = s_current.Value;
        s_current.Value = sandbox;
        return new Scope(previous);
    }

    public static string? FindModCaller(Sandbox sandbox)
    {
        foreach (StackFrame frame in new StackTrace(skipFrames: 2, fNeedFileInfo: false).GetFrames() ?? [])
        {
            Assembly? assembly = frame.GetMethod()?.DeclaringType?.Assembly;
            string? mod = sandbox.FindMod(assembly);
            if (mod != null) return mod;
        }

        return null;
    }

    public static void AddAllowedRoot(string path) => Current?.AddAllowedRoot(path);

    public static void RegisterMod(Assembly? assembly, string modId)
    {
        if (assembly == null || string.IsNullOrWhiteSpace(modId)) return;
        lock (s_modGate)
        {
            s_modOwners.Remove(assembly);
            s_modOwners.Add(assembly, new ModOwner(modId));
        }
    }

    internal static void UnregisterMod(Assembly? assembly, string modId)
    {
        if (assembly == null || string.IsNullOrWhiteSpace(modId)) return;
        lock (s_modGate)
        {
            if (s_modOwners.TryGetValue(assembly, out ModOwner? owner) && owner.ModId == modId)
                s_modOwners.Remove(assembly);
        }
    }

    public static string? FindMod(Assembly? assembly)
    {
        if (assembly == null) return null;
        lock (s_modGate) return s_modOwners.TryGetValue(assembly, out ModOwner? owner) ? owner.ModId : null;
    }

    private static bool IsCi() => Environment.GetEnvironmentVariable("CI") is { } value
        && (string.Equals(value, "true", StringComparison.OrdinalIgnoreCase) || value == "1");

    private sealed class Scope(Sandbox? previous) : IDisposable
    {
        private Sandbox? _previous = previous;
        private bool _disposed;

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            s_current.Value = _previous;
            _previous = null;
        }
    }

    private sealed record ModOwner(string ModId);
}
