using System.IO.Pipes;
using System.Reflection;
using System.Runtime.Loader;

namespace Zaldaryon.Pharos.ClientHost;

internal static class Program
{
    private static async Task<int> Main(string[] args)
    {
        try
        {
            string pipeName = ReadPipeName(args);
            string handshake = Environment.GetEnvironmentVariable("PHAROS_REMOTE_HANDSHAKE")
                ?? throw new InvalidOperationException("The remote-client handshake was not supplied.");
            string corePath = Environment.GetEnvironmentVariable("PHAROS_REMOTE_CORE_PATH")
                ?? FindCoreAssembly();
            string coreDirectory = Path.GetDirectoryName(Path.GetFullPath(corePath))!;

            // The host package deliberately does not carry Vintage Story assemblies. Resolve the
            // Pharos and game dependencies from the consuming test application's output instead.
            AssemblyLoadContext.Default.Resolving += (_, name) =>
            {
                string candidate = Path.Combine(coreDirectory, name.Name + ".dll");
                return File.Exists(candidate)
                    ? AssemblyLoadContext.Default.LoadFromAssemblyPath(candidate)
                    : null;
            };

            await using NamedPipeClientStream pipe = new(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
            using CancellationTokenSource connectTimeout = new(TimeSpan.FromSeconds(30));
            await pipe.ConnectAsync(connectTimeout.Token).ConfigureAwait(false);

            Assembly core = AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.GetFullPath(corePath));
            Type runtime = core.GetType("Zaldaryon.Pharos.Network.RemoteClientHostRuntime", throwOnError: true)!;
            MethodInfo run = runtime.GetMethod("RunAsync", BindingFlags.Public | BindingFlags.Static, [typeof(Stream), typeof(string)])
                ?? throw new MissingMethodException(runtime.FullName, "RunAsync(Stream, string)");
            object? invocation = run.Invoke(null, [pipe, handshake]);
            if (invocation is not Task<int> task)
            {
                throw new InvalidOperationException("The Pharos remote-client runtime returned an invalid task.");
            }

            return await task.ConfigureAwait(false);
        }
        catch (TargetInvocationException ex) when (ex.InnerException != null)
        {
            Console.Error.WriteLine(ex.InnerException);
            return 1;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex);
            return 1;
        }
    }

    private static string ReadPipeName(string[] args)
    {
        if (args.Length != 2 || args[0] != "--pipe" || args[1].Length is < 16 or > 96
            || args[1].Any(c => !char.IsAsciiLetterOrDigit(c) && c != '-'))
        {
            throw new ArgumentException("Expected --pipe followed by a valid Pharos pipe name.");
        }

        return args[1];
    }

    private static string FindCoreAssembly()
    {
        string[] candidates =
        [
            Path.Combine(AppContext.BaseDirectory, "Zaldaryon.Pharos.dll"),
            Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "Zaldaryon.Pharos.dll")),
        ];

        return candidates.FirstOrDefault(File.Exists)
            ?? throw new FileNotFoundException("Could not locate Zaldaryon.Pharos.dll next to the ClientHost asset.");
    }
}
