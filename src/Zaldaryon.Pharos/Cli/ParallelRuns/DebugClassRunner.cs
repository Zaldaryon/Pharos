using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using System.Runtime.Versioning;
using Xunit;
using Xunit.Runner.Common;
using Xunit.Sdk;
using Xunit.v3;

namespace Zaldaryon.Pharos.Cli.ParallelRuns;

/// <summary>Runs one xUnit class inside the Pharos process so a debugger can attach to test code.</summary>
internal static class DebugClassRunner
{
    public static async Task<int> RunAsync(RunOptions options, TextWriter stdout, TextWriter stderr, CancellationToken ct)
    {
        string dotnet = Worker.DotnetHost();
        string assemblyPath;
        try
        {
            assemblyPath = await RunCommand.ResolveAssemblyAsync(options, dotnet, stderr, ct).ConfigureAwait(false);
        }
        catch (RunCommand.RunSetupException ex)
        {
            stderr.WriteLine($"Error: {ex.Message}");
            return RunCommand.ExitError;
        }

        if (ct.IsCancellationRequested) return RunCommand.ExitFailed;

        using DebugAssemblyResolver resolver = new(assemblyPath);
        try
        {
            Assembly assembly = resolver.LoadTestAssembly(assemblyPath);
            Type testClass = ResolveClass(assembly, options.DebugClass!);
            ValidateFilter(options.Filter, testClass);

            Dictionary<string, string?> previousEnvironment = ApplyDebugEnvironment(options);
            try
            {
                stdout.WriteLine($"Running {testClass.FullName} in-process (PID {Environment.ProcessId}).");
                using InProcessTestMessageSink sink = new(stdout, stderr);
                XunitProjectAssembly projectAssembly = ProjectAssembly(assemblyPath, assembly);
                XunitFilters filters = new();
                filters.AddIncludedClassFilter(testClass.FullName!);

                IFrontController controller = XunitFrontController.Create(
                    projectAssembly,
                    testProcessLauncher: InProcessTestProcessLauncher.Instance)
                    ?? throw new RunCommand.RunSetupException($"{assemblyPath} is not an xUnit test assembly.");

                try
                {
                    controller.FindAndRun(sink, new FrontControllerFindAndRunSettings(
                        TestFrameworkOptions.ForDiscovery(projectAssembly.Configuration),
                        TestFrameworkOptions.ForExecution(projectAssembly.Configuration),
                        filters));
                    sink.WaitForCompletion();
                }
                finally
                {
                    controller.DisposeAsync().AsTask().GetAwaiter().GetResult();
                }

                if (sink.Summary is not { } summary || summary.TestsTotal == 0)
                {
                    stderr.WriteLine($"Error: no tests were found in {testClass.FullName}.");
                    return RunCommand.ExitError;
                }

                int passed = summary.TestsTotal - summary.TestsFailed - summary.TestsSkipped - summary.TestsNotRun;
                stdout.WriteLine($"Debug class summary: {passed} passed, {summary.TestsFailed} failed, {summary.TestsSkipped} skipped.");
                return summary.TestsFailed > 0 || summary.TestsNotRun > 0 || sink.Errors > 0
                    ? RunCommand.ExitFailed
                    : RunCommand.ExitPassed;
            }
            finally
            {
                RestoreEnvironment(previousEnvironment);
            }
        }
        catch (RunCommand.RunSetupException ex)
        {
            stderr.WriteLine($"Error: {ex.Message}");
            return RunCommand.ExitError;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException and not AccessViolationException)
        {
            stderr.WriteLine($"Error: could not run {options.DebugClass} in-process: {ex.Message}");
            return RunCommand.ExitError;
        }
    }

    private static XunitProjectAssembly ProjectAssembly(string assemblyPath, Assembly assembly)
    {
        int xunitVersion = assembly.GetReferencedAssemblies().Any(reference => reference.Name is "xunit.v3.core" or "xunit.v3.mtp-v1" or "xunit.v3.mtp-v2") ? 3
            : assembly.GetReferencedAssemblies().Any(reference => reference.Name is "xunit.core" or "xunit.execution.dotnet") ? 2
            : throw new RunCommand.RunSetupException($"{assemblyPath} does not reference xUnit v2 or v3: --debug-class runs xUnit classes only. For NUnit, MSTest or TUnit, run the class under the IDE's test runner with the debugger attached.");
        string targetFramework = assembly.GetCustomAttribute<TargetFrameworkAttribute>()?.FrameworkName
            ?? throw new RunCommand.RunSetupException($"Could not determine the target framework of {assemblyPath}.");

        string configPath = Path.Combine(Path.GetDirectoryName(assemblyPath)!, "xunit.runner.json");
        XunitProject project = new();
        XunitProjectAssembly projectAssembly = new(project, assemblyPath, new AssemblyMetadata(xunitVersion, targetFramework))
        {
            Assembly = assembly,
            AutoEnableExplicit = true,
        };
        if (File.Exists(configPath)) projectAssembly.ConfigFileName = configPath;
        return projectAssembly;
    }

    private static Type ResolveClass(Assembly assembly, string requested)
    {
        Type[] types;
        try
        {
            types = assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException ex)
        {
            types = ex.Types.OfType<Type>().ToArray();
        }

        string normalized = requested.Replace('.', '+');
        Type[] matches = types.Where(type =>
            string.Equals(type.FullName, requested, StringComparison.Ordinal) ||
            string.Equals(type.FullName, normalized, StringComparison.Ordinal) ||
            string.Equals(type.Name, requested, StringComparison.Ordinal)).ToArray();

        return matches.Length switch
        {
            1 => matches[0],
            0 => throw new RunCommand.RunSetupException($"No test class named '{requested}' was found in {assembly.GetName().Name}. Use its fully qualified class name."),
            _ => throw new RunCommand.RunSetupException($"'{requested}' matches more than one class in {assembly.GetName().Name}. Use its fully qualified class name."),
        };
    }

    private static void ValidateFilter(string? filter, Type testClass)
    {
        if (filter == null) return;

        const string property = "FullyQualifiedName~";
        string trimmed = filter.Trim();
        string expected = property + testClass.FullName;
        bool matches = trimmed.StartsWith(property, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(trimmed[property.Length..], testClass.FullName, StringComparison.Ordinal);
        if (!matches)
            throw new RunCommand.RunSetupException($"With --debug-class, --filter may only repeat the matching class filter: --filter \"{expected}\".");
    }

    private static Dictionary<string, string?> ApplyDebugEnvironment(RunOptions options)
    {
        Dictionary<string, string?> previous = new(StringComparer.Ordinal);
        void Set(string name, string? value)
        {
            if (!previous.ContainsKey(name)) previous[name] = Environment.GetEnvironmentVariable(name);
            Environment.SetEnvironmentVariable(name, value);
        }

        foreach ((string name, string value) in options.WorkerEnvironment) Set(name, value);
        if (options.GamePath != null) Set("VINTAGE_STORY", Path.GetFullPath(options.GamePath));
        Set(ScenarioGate.RunExplicitVariable, "1");
        Set(Reporting.FailureArtifactWriter.RunIdVariable,
            Environment.GetEnvironmentVariable(Reporting.FailureArtifactWriter.RunIdVariable) ?? Guid.NewGuid().ToString("N")[..12]);
        return previous;
    }

    private static void RestoreEnvironment(IReadOnlyDictionary<string, string?> previous)
    {
        foreach ((string name, string? value) in previous) Environment.SetEnvironmentVariable(name, value);
    }

    private sealed class InProcessTestMessageSink(TextWriter stdout, TextWriter stderr) : IMessageSink, IDisposable
    {
        private readonly ManualResetEventSlim finished = new();
        private readonly MessageMetadataCache metadata = new();
        private int errors;

        public IExecutionSummaryMetadata? Summary { get; private set; }
        public int Errors => Volatile.Read(ref errors);

        public bool OnMessage(IMessageSinkMessage message)
        {
            try
            {
                if (message is ITestCaseStarting testCaseStarting) metadata.Set(testCaseStarting);
                if (message is ITestStarting testStarting) metadata.Set(testStarting);

                if (message is ITestPassed)
                    stdout.WriteLine($"  PASS {TestDisplayName(message)}");
                else if (message is ITestFailed failed)
                {
                    stderr.WriteLine($"  FAIL {TestDisplayName(message)}");
                    WriteError(failed);
                }
                else if (message is ITestSkipped skipped)
                    stdout.WriteLine($"  SKIP {TestDisplayName(message)}: {skipped.Reason}");
                else if (message is ITestOutput output)
                    stdout.Write(output.Output);
                else if (message is IErrorMessage error)
                {
                    Interlocked.Increment(ref errors);
                    stderr.WriteLine("xUnit runner error:");
                    WriteError(error);
                }

                if (message is ITestAssemblyFinished assemblyFinished)
                {
                    Summary = assemblyFinished;
                    finished.Set();
                }
            }
            catch (Exception ex)
            {
                Interlocked.Increment(ref errors);
                stderr.WriteLine($"Error handling xUnit message {message.GetType().Name}: {ex.Message}");
            }

            return true;
        }

        public void WaitForCompletion() => finished.Wait();

        public void Dispose() => finished.Dispose();

        private void WriteError(IErrorMetadata error)
        {
            foreach (string message in error.Messages) stderr.WriteLine(message);
            foreach (string? stackTrace in error.StackTraces)
                if (!string.IsNullOrWhiteSpace(stackTrace)) stderr.WriteLine(stackTrace);
        }

        private string TestDisplayName(IMessageSinkMessage message)
        {
            if (message is ITestMetadata directMetadata) return directMetadata.TestDisplayName;
            if (message is ITestMessage testMessage && metadata.TryGetTestMetadata(testMessage) is { } testMetadata)
                return testMetadata.TestDisplayName;
            if (message is ITestCaseMessage testCaseMessage && metadata.TryGetTestCaseMetadata(testCaseMessage) is { } testCaseMetadata)
                return testCaseMetadata.TestCaseDisplayName;

            return "(unknown test)";
        }
    }

    private sealed class DebugAssemblyResolver : IDisposable
    {
        private readonly string assemblyDirectory;
        private readonly AssemblyDependencyResolver resolver;
        private readonly Func<AssemblyLoadContext, AssemblyName, Assembly?> resolveAssembly;
        private readonly Func<Assembly, string, IntPtr> resolveUnmanaged;
        private readonly AssemblyLoadContext context = AssemblyLoadContext.Default;

        public DebugAssemblyResolver(string assemblyPath)
        {
            assemblyDirectory = Path.GetDirectoryName(assemblyPath)!;
            resolver = new AssemblyDependencyResolver(assemblyPath);
            resolveAssembly = ResolveAssembly;
            resolveUnmanaged = ResolveUnmanaged;
            context.Resolving += resolveAssembly;
            context.ResolvingUnmanagedDll += resolveUnmanaged;
        }

        public Assembly LoadTestAssembly(string assemblyPath)
        {
            string fullPath = Path.GetFullPath(assemblyPath);
            Assembly? alreadyLoaded = context.Assemblies.FirstOrDefault(assembly =>
                string.Equals(assembly.GetName().Name, Path.GetFileNameWithoutExtension(fullPath), StringComparison.OrdinalIgnoreCase));
            if (alreadyLoaded != null)
            {
                if (!string.Equals(Path.GetFullPath(alreadyLoaded.Location), fullPath, StringComparison.OrdinalIgnoreCase))
                    throw new RunCommand.RunSetupException($"A different assembly named {alreadyLoaded.GetName().Name} is already loaded in this process.");
                LoadXunitV3InProcessRunner(assemblyPath);
                return alreadyLoaded;
            }

            Assembly result = context.LoadFromAssemblyPath(fullPath);
            LoadXunitV3InProcessRunner(assemblyPath);
            return result;
        }

        private void LoadXunitV3InProcessRunner(string assemblyPath)
        {
            if (!RunCommand.IsTestingPlatform(assemblyPath)) return;
            const string runnerName = "xunit.v3.runner.inproc.console";
            if (context.Assemblies.Any(assembly => assembly.GetName().Name == runnerName)) return;

            string path = Path.Combine(assemblyDirectory, runnerName + ".dll");
            if (!File.Exists(path))
                throw new RunCommand.RunSetupException($"Could not find {runnerName}.dll beside {assemblyPath}; rebuild the xUnit v3 test project before using --debug-class.");

            context.LoadFromAssemblyPath(path);
        }

        private Assembly? ResolveAssembly(AssemblyLoadContext loadContext, AssemblyName name)
        {
            string? path = resolver.ResolveAssemblyToPath(name);
            if (path == null && name.Name != null)
            {
                string besideAssembly = Path.Combine(assemblyDirectory, name.Name + ".dll");
                if (File.Exists(besideAssembly)) path = besideAssembly;
            }
            return path == null ? null : loadContext.LoadFromAssemblyPath(path);
        }

        private IntPtr ResolveUnmanaged(Assembly assembly, string name)
        {
            string? path = resolver.ResolveUnmanagedDllToPath(name);
            if (path == null) return IntPtr.Zero;
            return NativeLibrary.Load(path);
        }

        public void Dispose()
        {
            context.Resolving -= resolveAssembly;
            context.ResolvingUnmanagedDll -= resolveUnmanaged;
        }
    }
}
