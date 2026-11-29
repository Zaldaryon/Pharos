using System.Collections;
using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Microsoft.Win32.SafeHandles;
using Zaldaryon.Pharos.Scenarios;

namespace Zaldaryon.Pharos.Platform;

/// <summary>Installs managed guards for file, network, process, and environment access by scenario mods.</summary>
internal static class ModSandboxGuard
{
    private static readonly object s_gate = new();
    private static readonly object s_fileHandlePathGate = new();
    private static readonly Harmony s_harmony = new("zaldaryon.pharos.sandbox");
    private static readonly List<string> s_unavailableHooks = [];
    private static readonly ConditionalWeakTable<SafeFileHandle, FileHandlePath> s_fileHandlePaths = new();
    private static readonly ConditionalWeakTable<FileStream, FileHandlePath> s_fileStreamPaths = new();
    private static readonly Func<SafeFileHandle, string?>? s_runtimeFileHandlePath = CreateRuntimeFileHandlePathAccessor();
    private static bool s_installed;

    internal static IReadOnlyList<string> UnavailableHooks
    {
        get { lock (s_gate) return s_unavailableHooks.ToArray(); }
    }

    public static void Install()
    {
        lock (s_gate)
        {
            if (s_installed) return;
            try
            {
                PatchMethods(typeof(File), IsFileWrite, nameof(PrefixFile));
                PatchMethods(typeof(File), method => method.Name == nameof(File.OpenHandle), prefix: null, postfix: nameof(PostfixFileOpenHandle));
                PatchMethods(typeof(Directory), IsDirectoryWrite, nameof(PrefixFile));
                PatchMethods(typeof(FileInfo), IsFileInfoWrite, nameof(PrefixFile));
                PatchMethods(typeof(DirectoryInfo), IsDirectoryInfoWrite, nameof(PrefixFile));
                PatchMethods(typeof(FileSystemInfo), IsFileSystemInfoWrite, nameof(PrefixFile));
                PatchMethods(typeof(FileStream), method => IsFileStreamWrite(method) && !method.GetParameters().Any(parameter => parameter.ParameterType.IsByRefLike), nameof(PrefixFile));
                PatchMethods(typeof(FileStream), method => method is ConstructorInfo, prefix: null, postfix: nameof(PostfixFileStreamConstructor));
                PatchMethods(typeof(FileStream), method => method.Name == "get_SafeFileHandle", prefix: null, postfix: nameof(PostfixFileStreamSafeFileHandle));
                PatchMethods(typeof(StreamWriter), method => method is ConstructorInfo, nameof(PrefixFile));
                MethodInfo? spanWrite = AccessTools.Method(typeof(FileStream), nameof(FileStream.Write), [typeof(ReadOnlySpan<byte>)]);
                if (spanWrite != null)
                    s_harmony.Patch(spanWrite, prefix: new HarmonyMethod(typeof(ModSandboxGuard), nameof(PrefixFileStreamSpan)));
                PatchMethods(typeof(RandomAccess), method => method.Name is "Write" or "WriteAsync" or "WriteGather" or "WriteGatherAsync" or "SetLength" or "FlushToDisk", nameof(PrefixRandomAccess));
                PatchRandomAccessSpanMethods();
                PatchMethods(typeof(Socket), method => method.Name is "Connect" or "ConnectAsync" or "SendTo" or "SendToAsync", nameof(PrefixSocket));
                PatchSocketSpanSendToMethods();
                PatchMethods(typeof(Dns), method => method.Name is "GetHostEntry" or "GetHostAddresses" or "GetHostEntryAsync" or "GetHostAddressesAsync", nameof(PrefixDns));
                PatchMethods(typeof(HttpClient), method => method.Name is "Send" or "SendAsync", nameof(PrefixHttp));
                PatchMethods(typeof(WebRequest), method => method.Name is "Create" or "CreateHttp", nameof(PrefixWebRequest));
                PatchMethods(typeof(HttpWebRequest), method => method.Name is "GetResponse" or "GetResponseAsync" or "GetRequestStream" or
                    "GetRequestStreamAsync" or "BeginGetResponse" or "BeginGetRequestStream", nameof(PrefixWebRequest));
                PatchMethods(typeof(Process), method => method.Name == "Start", nameof(PrefixProcess));

                foreach (MethodInfo method in typeof(Environment).GetMethods(BindingFlags.Public | BindingFlags.Static)
                             .Where(method => method.Name == nameof(Environment.GetEnvironmentVariable) && method.GetParameters().Length > 0))
                {
                    s_harmony.Patch(method, prefix: new HarmonyMethod(typeof(ModSandboxGuard), nameof(PrefixEnvironmentVariable)));
                }

                foreach (MethodInfo method in typeof(Environment).GetMethods(BindingFlags.Public | BindingFlags.Static)
                             .Where(method => method.Name == nameof(Environment.GetEnvironmentVariables)))
                {
                    s_harmony.Patch(method, postfix: new HarmonyMethod(typeof(ModSandboxGuard), nameof(PostfixEnvironmentVariables)));
                }

                s_installed = true;
            }
            catch
            {
                s_harmony.UnpatchAll(s_harmony.Id);
                throw;
            }
        }
    }

    public static void RegisterMod(Assembly? assembly, string modId) => ModSandboxRuntime.RegisterMod(assembly, modId);

    public static void AddAllowedRoot(string path) => ModSandboxRuntime.AddAllowedRoot(path);

    private static void PatchMethods(Type type, Func<MethodBase, bool> predicate, string? prefix, string? postfix = null)
    {
        foreach (MethodBase method in type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
                     .Cast<MethodBase>().Concat(type.GetConstructors(BindingFlags.Public | BindingFlags.Instance)))
        {
            if (method.GetParameters().Any(parameter => parameter.ParameterType.IsByRefLike)) continue;
            if (!predicate(method)) continue;
            try
            {
                s_harmony.Patch(method,
                    prefix: prefix == null ? null : new HarmonyMethod(typeof(ModSandboxGuard), prefix),
                    postfix: postfix == null ? null : new HarmonyMethod(typeof(ModSandboxGuard), postfix));
            }
            catch (Exception ex)
            {
                s_unavailableHooks.Add($"{method.DeclaringType?.FullName}.{method.Name}({string.Join(", ", method.GetParameters().Select(parameter => parameter.ParameterType.Name))}): {ex.GetType().Name}");
            }
        }
    }

    private static void PatchSocketSpanSendToMethods()
    {
        foreach (MethodInfo method in typeof(Socket).GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                     .Where(method => method.Name == "SendTo" && method.GetParameters().Any(parameter => parameter.ParameterType.IsByRefLike)))
        {
            string prefix = method.GetParameters().Last().ParameterType == typeof(EndPoint)
                ? nameof(PrefixSocketSpanSendToEndPoint)
                : nameof(PrefixSocketSpanSendToSocketAddress);
            try
            {
                s_harmony.Patch(method, prefix: new HarmonyMethod(typeof(ModSandboxGuard), prefix));
            }
            catch (Exception ex)
            {
                s_unavailableHooks.Add($"{method.DeclaringType?.FullName}.{method.Name}({string.Join(", ", method.GetParameters().Select(parameter => parameter.ParameterType.Name))}): {ex.GetType().Name}");
            }
        }
    }

    private static void PatchRandomAccessSpanMethods()
    {
        foreach (MethodInfo method in typeof(RandomAccess).GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly)
                     .Where(method => (method.Name is "Write" or "WriteGather") && method.GetParameters().Any(parameter => parameter.ParameterType.IsByRefLike)))
        {
            try
            {
                s_harmony.Patch(method, prefix: new HarmonyMethod(typeof(ModSandboxGuard), nameof(PrefixRandomAccess)));
            }
            catch (Exception ex)
            {
                s_unavailableHooks.Add($"{method.DeclaringType?.FullName}.{method.Name}({string.Join(", ", method.GetParameters().Select(parameter => parameter.ParameterType.Name))}): {ex.GetType().Name}");
            }
        }
    }

    private static bool IsFileWrite(MethodBase method) => method.Name switch
    {
        "Create" or "CreateText" or "OpenWrite" or "AppendAllText" or "AppendAllLines" or
        "AppendAllTextAsync" or "AppendAllLinesAsync" or "WriteAllBytes" or "WriteAllText" or "WriteAllLines" or
        "WriteAllBytesAsync" or "WriteAllTextAsync" or "WriteAllLinesAsync" or "Delete" or "Move" or "Replace" or "Copy" or
        "CreateSymbolicLink" or "CreateHardLink" or
        "SetAttributes" or "SetCreationTime" or "SetCreationTimeUtc" or "SetLastAccessTime" or
        "SetLastAccessTimeUtc" or "SetLastWriteTime" or "SetLastWriteTimeUtc" or "SetUnixFileMode" => true,
        "Open" => method.GetParameters().Any(parameter => parameter.ParameterType == typeof(FileAccess) ||
                                                           parameter.ParameterType == typeof(FileMode) ||
                                                           parameter.ParameterType == typeof(FileStreamOptions)),
        "OpenHandle" => method.GetParameters().Any(parameter => parameter.ParameterType == typeof(FileAccess)) ||
                        method.GetParameters().Any(parameter => parameter.ParameterType == typeof(FileMode)),
        _ => false,
    };

    private static bool IsDirectoryWrite(MethodBase method) => method.Name is "CreateDirectory" or "CreateSymbolicLink" or "Delete" or "Move" or
        "SetCreationTime" or "SetCreationTimeUtc" or "SetLastAccessTime" or "SetLastAccessTimeUtc" or
        "SetLastWriteTime" or "SetLastWriteTimeUtc";

    private static bool IsFileInfoWrite(MethodBase method) => method.Name is "Create" or "CreateText" or "AppendText" or
        "OpenWrite" or "Delete" or "MoveTo" or "CopyTo" or "Replace" or "SetAccessControl" or "CreateAsSymbolicLink" or "CreateAsHardLink" ||
        method.Name is "set_Attributes" or "set_CreationTime" or "set_CreationTimeUtc" or "set_LastAccessTime" or
            "set_LastAccessTimeUtc" or "set_LastWriteTime" or "set_LastWriteTimeUtc" or "set_IsReadOnly" or "set_UnixFileMode" or "set_LinkTarget" ||
        method.Name == "Open" && method.GetParameters().Any(parameter => parameter.ParameterType == typeof(FileAccess) ||
                                                                         parameter.ParameterType == typeof(FileMode) ||
                                                                         parameter.ParameterType == typeof(FileStreamOptions));

    private static bool IsDirectoryInfoWrite(MethodBase method) => method.Name is "Create" or "CreateSubdirectory" or "Delete" or
        "MoveTo" or "SetAccessControl" or "CreateAsSymbolicLink" or "CreateAsHardLink" or
        "set_Attributes" or "set_CreationTime" or "set_CreationTimeUtc" or "set_LastAccessTime" or "set_LastAccessTimeUtc" or
        "set_LastWriteTime" or "set_LastWriteTimeUtc" or "set_UnixFileMode" or "set_LinkTarget";

    private static bool IsFileSystemInfoWrite(MethodBase method) => method.Name is "CreateAsSymbolicLink" or "CreateAsHardLink" or
        "set_Attributes" or "set_CreationTime" or "set_CreationTimeUtc" or "set_LastAccessTime" or "set_LastAccessTimeUtc" or
        "set_LastWriteTime" or "set_LastWriteTimeUtc" or "set_UnixFileMode" or "set_LinkTarget";

    private static bool IsFileStreamWrite(MethodBase method)
    {
        if (method is ConstructorInfo) return true;
        return method.Name is "Write" or "WriteAsync" or "WriteByte" or "SetLength" or "Flush" or "FlushAsync";
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void PrefixFile(object? __instance, MethodBase __originalMethod, object?[] __args)
    {
        Sandbox? sandbox = ModSandboxRuntime.Current;
        if (sandbox == null || sandbox.Mode == SandboxMode.Off) return;

        string method = __originalMethod.Name;
        if ((method is "Open" or "OpenHandle") && !FileOpenWrites(__originalMethod, __args))
            return;

        if (__originalMethod.DeclaringType == typeof(FileStream))
        {
            if (__originalMethod is ConstructorInfo)
            {
                if (!FileStreamConstructorWrites(__originalMethod, __args)) return;
                if (ArgumentPath(__args, 0) is { } path)
                    CheckPath(sandbox, "file write", path);
                else if (__args.OfType<SafeFileHandle>().FirstOrDefault() is { } handle)
                    CheckFileHandle(sandbox, "file write", handle);
                else
                    Check(sandbox, "file write", "opaque file handle");
                return;
            }

            if (__instance is FileStream stream && stream.CanWrite)
                CheckPath(sandbox, "file write", SafeStreamPath(stream));
            return;
        }

        string? instancePath = __instance switch
        {
            FileInfo file => file.FullName,
            DirectoryInfo directory => directory.FullName,
            _ => null,
        };
        List<string> paths = [];
        if (instancePath != null && method != "CopyTo") paths.Add(instancePath);

        if (method is "Move" or "MoveTo" or "Replace")
        {
            foreach (object? argument in __args)
            {
                if (ArgumentPath([argument], 0) is { } path) paths.Add(path);
            }
        }
        else if (method is "CopyTo" or "Copy")
        {
            string? destination = method == "Copy" ? ArgumentPath(__args, 1) : ArgumentPath(__args, 0);
            if (destination != null) paths.Add(destination);
        }
        else if (paths.Count == 0 && ArgumentPath(__args, 0) is { } path)
        {
            paths.Add(path);
        }

        foreach (string path in paths.Distinct(StringComparer.Ordinal))
        {
            CheckPath(sandbox, "file write", path);
            if (method is "Delete" or "Move" or "MoveTo" or "Replace")
                CheckPath(sandbox, "file write", EntryParent(path));
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void PrefixFileStreamSpan(FileStream __instance, ReadOnlySpan<byte> buffer)
    {
        if (!__instance.CanWrite || ModSandboxRuntime.Current is not { Mode: not SandboxMode.Off } sandbox) return;
        CheckPath(sandbox, "file write", SafeStreamPath(__instance));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void PrefixRandomAccess(SafeFileHandle handle, MethodBase __originalMethod)
    {
        if (ModSandboxRuntime.Current is not { Mode: not SandboxMode.Off } sandbox) return;
        CheckFileHandle(sandbox, $"file {__originalMethod.Name}", handle);
    }

    private static void CheckFileHandle(Sandbox sandbox, string operation, SafeFileHandle handle)
    {
        FileHandlePath? knownPath = GetFileHandlePath(handle);
        if (knownPath != null)
            CheckPath(sandbox, operation, knownPath.Path);
        else
            Check(sandbox, operation, "opaque file handle");
    }

    private static void PostfixFileOpenHandle(object?[] __args, SafeFileHandle __result)
    {
        if (ArgumentPath(__args, 0) is { } path) RegisterFileHandlePath(__result, path);
    }

    private static void PostfixFileStreamConstructor(FileStream __instance, object?[] __args)
    {
        if (ArgumentPath(__args, 0) is { } path)
            RegisterFileStreamPath(__instance, path);
        else if (__args.OfType<SafeFileHandle>().FirstOrDefault() is { } handle && GetFileHandlePath(handle) is { } handlePath)
            RegisterFileStreamPath(__instance, handlePath.Path);
    }

    private static void PostfixFileStreamSafeFileHandle(FileStream __instance, ref SafeFileHandle __result)
    {
        FileHandlePath? knownPath = GetFileStreamPath(__instance);
        if (knownPath != null) RegisterFileHandlePath(__result, knownPath.Path);
    }

    private static FileHandlePath? GetFileHandlePath(SafeFileHandle handle)
    {
        lock (s_fileHandlePathGate)
        {
            if (s_fileHandlePaths.TryGetValue(handle, out FileHandlePath? knownPath)) return knownPath;
        }

        string? path;
        try { path = s_runtimeFileHandlePath?.Invoke(handle); }
        catch { return null; }
        if (string.IsNullOrWhiteSpace(path)) return null;

        RegisterFileHandlePath(handle, path);
        return GetCachedFileHandlePath(handle);
    }

    private static FileHandlePath? GetCachedFileHandlePath(SafeFileHandle handle)
    {
        lock (s_fileHandlePathGate)
        {
            s_fileHandlePaths.TryGetValue(handle, out FileHandlePath? knownPath);
            return knownPath;
        }
    }

    private static Func<SafeFileHandle, string?>? CreateRuntimeFileHandlePathAccessor()
    {
        try
        {
            MethodInfo? getter = typeof(SafeFileHandle).GetProperty("Path", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetMethod;
            return getter?.CreateDelegate<Func<SafeFileHandle, string?>>();
        }
        catch
        {
            return null;
        }
    }

    private static FileHandlePath? GetFileStreamPath(FileStream stream)
    {
        lock (s_fileHandlePathGate)
        {
            s_fileStreamPaths.TryGetValue(stream, out FileHandlePath? knownPath);
            return knownPath;
        }
    }

    private static void RegisterFileHandlePath(SafeFileHandle handle, string path)
    {
        string? canonicalPath = CaptureCanonicalPath(path);
        if (canonicalPath == null) return;
        lock (s_fileHandlePathGate)
        {
            s_fileHandlePaths.Remove(handle);
            s_fileHandlePaths.Add(handle, new FileHandlePath(canonicalPath));
        }
    }

    private static void RegisterFileStreamPath(FileStream stream, string path)
    {
        string? canonicalPath = CaptureCanonicalPath(path);
        if (canonicalPath == null) return;
        lock (s_fileHandlePathGate)
        {
            s_fileStreamPaths.Remove(stream);
            s_fileStreamPaths.Add(stream, new FileHandlePath(canonicalPath));
        }
    }

    private static string? CaptureCanonicalPath(string path)
    {
        try { return Sandbox.CanonicalizePath(path); }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return null;
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void PrefixSocket(MethodBase __originalMethod, object?[] __args, object? __instance)
    {
        Sandbox? sandbox = ModSandboxRuntime.Current;
        if (sandbox == null || sandbox.Mode == SandboxMode.Off) return;
        EndPoint? endpoint = __args.OfType<EndPoint>().FirstOrDefault();
        endpoint ??= __args.OfType<SocketAsyncEventArgs>().Select(args => args.RemoteEndPoint).FirstOrDefault(value => value != null);
        Socket? socket = __instance as Socket;
        if (endpoint == null && __args.OfType<SocketAddress>().FirstOrDefault() is { } socketAddress)
        {
            if (socket?.AddressFamily == AddressFamily.Unix) return;
            endpoint = CreateEndpoint(socketAddress);
        }
        if (endpoint == null && __args.OfType<string>().FirstOrDefault() is { } host && __args.OfType<int>().FirstOrDefault() is { } remotePort)
            endpoint = new DnsEndPoint(host, remotePort);
        string? target = endpoint == null ? null : DescribeEndpoint(endpoint);
        if (endpoint != null && IsLoopback(endpoint)) return;
        if (endpoint == null && __args.OfType<IPAddress[]>().FirstOrDefault() is { Length: > 0 } addresses)
        {
            IPAddress? address = addresses.FirstOrDefault(item => item != null && !IPAddress.IsLoopback(item.IsIPv4MappedToIPv6 ? item.MapToIPv4() : item));
            if (address == null) return;
            int arrayPort = __args.OfType<int>().FirstOrDefault();
            target = new IPEndPoint(address, arrayPort).ToString();
        }
        if (target == null && __args.OfType<SocketAddress>().Any()) target = "non-loopback endpoint";
        if (target == null) return;
        string operation = __originalMethod.Name switch
        {
            "ConnectAsync" => "socket connect async",
            "SendTo" or "SendToAsync" => "socket send to",
            _ => "socket connect",
        };
        CheckNetwork(sandbox, operation, target);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void PrefixSocketSpanSendToEndPoint(MethodBase __originalMethod, EndPoint remoteEP)
    {
        Sandbox? sandbox = ModSandboxRuntime.Current;
        if (sandbox == null || sandbox.Mode == SandboxMode.Off || IsLoopback(remoteEP)) return;
        CheckNetwork(sandbox, "socket send to", DescribeEndpoint(remoteEP));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void PrefixSocketSpanSendToSocketAddress(Socket __instance, SocketAddress socketAddress)
    {
        Sandbox? sandbox = ModSandboxRuntime.Current;
        if (sandbox == null || sandbox.Mode == SandboxMode.Off || __instance.AddressFamily == AddressFamily.Unix) return;
        EndPoint? endpoint = CreateEndpoint(socketAddress);
        if (endpoint != null && IsLoopback(endpoint)) return;
        CheckNetwork(sandbox, "socket send to", endpoint == null ? "non-loopback endpoint" : DescribeEndpoint(endpoint));
    }

    private static EndPoint? CreateEndpoint(SocketAddress socketAddress)
    {
        try
        {
            return socketAddress.Family switch
            {
                AddressFamily.InterNetwork => new IPEndPoint(IPAddress.Any, 0).Create(socketAddress),
                AddressFamily.InterNetworkV6 => new IPEndPoint(IPAddress.IPv6Any, 0).Create(socketAddress),
                _ => null,
            };
        }
        catch (Exception ex) when (ex is ArgumentException or SocketException or NotSupportedException)
        {
            return null;
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void PrefixDns(MethodBase __originalMethod, object?[] __args)
    {
        Sandbox? sandbox = ModSandboxRuntime.Current;
        if (sandbox == null || sandbox.Mode == SandboxMode.Off) return;
        string? host = __args.OfType<string>().FirstOrDefault();
        if (host != null)
        {
            if (!IsLoopbackHost(host)) CheckNetwork(sandbox, "DNS lookup", SanitizeHost(host));
            return;
        }

        if (__args.OfType<IPAddress>().FirstOrDefault() is { } address && !IPAddress.IsLoopback(address))
            CheckNetwork(sandbox, "DNS lookup", address.ToString());
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void PrefixHttp(object? __instance, MethodBase __originalMethod, object?[] __args)
    {
        Sandbox? sandbox = ModSandboxRuntime.Current;
        if (sandbox == null || sandbox.Mode == SandboxMode.Off) return;
        HttpRequestMessage? request = __args.OfType<HttpRequestMessage>().FirstOrDefault();
        Uri? uri = request?.RequestUri;
        if (uri is { IsAbsoluteUri: false } && __instance is HttpClient client && client.BaseAddress is { } baseAddress)
            uri = new Uri(baseAddress, uri);
        if (uri is not { IsAbsoluteUri: true } || IsLoopbackHost(uri.Host)) return;
        int port = uri.IsDefaultPort ? uri.Scheme == Uri.UriSchemeHttps ? 443 : 80 : uri.Port;
        string target = uri.GetComponents(UriComponents.HostAndPort, UriFormat.Unescaped);
        if (port > 0 && !target.Contains(':')) target += ":" + port.ToString(System.Globalization.CultureInfo.InvariantCulture);
        CheckNetwork(sandbox, "HTTP request", target);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void PrefixWebRequest(object? __instance, object?[] __args)
    {
        Sandbox? sandbox = ModSandboxRuntime.Current;
        if (sandbox == null || sandbox.Mode == SandboxMode.Off) return;

        Uri? uri = __args.OfType<Uri>().FirstOrDefault();
        if (uri == null && __args.OfType<string>().FirstOrDefault() is { } address && Uri.TryCreate(address, UriKind.Absolute, out Uri? parsed))
            uri = parsed;
        uri ??= (__instance as WebRequest)?.RequestUri;
        if (uri is not { IsAbsoluteUri: true } || string.IsNullOrEmpty(uri.Host) || IsLoopbackHost(uri.Host)) return;

        string target = uri.GetComponents(UriComponents.HostAndPort, UriFormat.Unescaped);
        if (!target.Contains(':')) target += ":" + uri.Port.ToString(System.Globalization.CultureInfo.InvariantCulture);
        CheckNetwork(sandbox, "HTTP request", target);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void PrefixProcess(MethodBase __originalMethod, object?[] __args, object? __instance)
    {
        Sandbox? sandbox = ModSandboxRuntime.Current;
        if (sandbox == null || sandbox.Mode == SandboxMode.Off) return;
        string? executable = __args.OfType<ProcessStartInfo>().FirstOrDefault()?.FileName
            ?? __args.OfType<string>().FirstOrDefault()
            ?? (__instance as Process)?.StartInfo.FileName;
        if (string.IsNullOrWhiteSpace(executable)) executable = "<unspecified executable>";
        Check(sandbox, "process start", Path.GetFileName(executable));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool PrefixEnvironmentVariable(MethodBase __originalMethod, object?[] __args, ref string? __result)
    {
        Sandbox? sandbox = ModSandboxRuntime.Current;
        if (sandbox == null || sandbox.Mode == SandboxMode.Off || __args.FirstOrDefault() is not string name || !IsSensitiveVariable(name)) return true;
        string? mod = ModSandboxRuntime.FindModCaller(sandbox);
        if (mod == null) return true;
        sandbox.Redact(mod, "environment read", name);
        __result = null;
        return false;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void PostfixEnvironmentVariables(ref IDictionary __result)
    {
        Sandbox? sandbox = ModSandboxRuntime.Current;
        if (sandbox == null || sandbox.Mode == SandboxMode.Off) return;
        string? mod = ModSandboxRuntime.FindModCaller(sandbox);
        if (mod == null) return;

        IDictionary visible = new Hashtable();
        foreach (DictionaryEntry variable in __result)
        {
            string name = variable.Key?.ToString() ?? "";
            if (!IsSensitiveVariable(name))
            {
                visible[variable.Key!] = variable.Value;
                continue;
            }

            sandbox.Redact(mod, "environment enumeration", name);
        }

        __result = visible;
    }

    internal static bool IsSensitiveVariable(string name) =>
        name.StartsWith("NUGET_", StringComparison.OrdinalIgnoreCase)
        || name.StartsWith("PHAROS_VS_", StringComparison.OrdinalIgnoreCase)
        || name.StartsWith("NIGHTVEIL_VS_", StringComparison.OrdinalIgnoreCase)
        || HasToken(name, "TOKEN") || HasToken(name, "KEY") || HasToken(name, "SECRET")
        || HasToken(name, "PASSWORD") || HasToken(name, "CREDENTIAL") || HasToken(name, "PAT")
        || HasToken(name, "BEARER") || name.EndsWith("APIKEY", StringComparison.OrdinalIgnoreCase)
        || name.EndsWith("TOKEN", StringComparison.OrdinalIgnoreCase)
        || name.EndsWith("SECRET", StringComparison.OrdinalIgnoreCase)
        || name.EndsWith("PASSWORD", StringComparison.OrdinalIgnoreCase)
        || name.EndsWith("CREDENTIAL", StringComparison.OrdinalIgnoreCase)
        || name.EndsWith("BEARER", StringComparison.OrdinalIgnoreCase)
        || name.EndsWith("SECRETKEY", StringComparison.OrdinalIgnoreCase)
        || name.EndsWith("CREDENTIALKEY", StringComparison.OrdinalIgnoreCase)
        || name.EndsWith("ACCESSKEY", StringComparison.OrdinalIgnoreCase)
        || name.EndsWith("PRIVATEKEY", StringComparison.OrdinalIgnoreCase)
        || name.EndsWith("SESSIONKEY", StringComparison.OrdinalIgnoreCase)
        || name.EndsWith("SIGNATURE", StringComparison.OrdinalIgnoreCase);

    private static void CheckPath(Sandbox sandbox, string operation, string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || sandbox.AllowsPath(path)) return;
        string? mod = ModSandboxRuntime.FindModCaller(sandbox);
        if (mod == null) return;
        string target;
        try { target = Sandbox.CanonicalizePath(path); }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or NotSupportedException) { target = path; }
        sandbox.Check(mod, operation, target);
    }

    internal static string EntryParent(string path)
    {
        string trimmedPath = Path.TrimEndingDirectorySeparator(path);
        string? parent = Path.GetDirectoryName(trimmedPath);
        if (!string.IsNullOrEmpty(parent)) return parent;
        string? root = Path.GetPathRoot(trimmedPath);
        return string.IsNullOrEmpty(root) ? Environment.CurrentDirectory : root;
    }

    private static void CheckNetwork(Sandbox sandbox, string operation, string target)
    {
        string? mod = ModSandboxRuntime.FindModCaller(sandbox);
        if (mod != null) sandbox.Check(mod, operation, target);
    }

    private static void Check(Sandbox sandbox, string operation, string target)
    {
        string? mod = ModSandboxRuntime.FindModCaller(sandbox);
        if (mod != null) sandbox.Check(mod, operation, target);
    }

    private static string? ArgumentPath(object?[] args, int index) => index < args.Length ? args[index] switch
    {
        string path => path,
        FileSystemInfo info => info.FullName,
        _ => null,
    } : null;

    private static bool FileStreamConstructorWrites(MethodBase method, object?[] args)
    {
        if (args.FirstOrDefault(value => value is FileStreamOptions) is FileStreamOptions options)
            return FileStreamOptionsWrites(options);

        object? accessArgument = args.FirstOrDefault(value => value is FileAccess);
        if (accessArgument is FileAccess access && access != FileAccess.Read) return true;
        object? modeArgument = args.FirstOrDefault(value => value is FileMode);
        FileMode? mode = modeArgument is FileMode fileMode ? fileMode : null;
        if (mode is { } openMode && openMode != FileMode.Open) return true;
        if (args.OfType<FileOptions>().Any(options => (options & FileOptions.DeleteOnClose) != 0)) return true;
        if (accessArgument is FileAccess) return false;
        if (mode.HasValue) return true; // The overload without FileAccess opens for read/write.
        return method.GetParameters().Length == 1; // FileStream(path) opens an existing file for read/write.
    }

    private static bool FileOpenWrites(MethodBase method, object?[] args)
    {
        if (args.FirstOrDefault(value => value is FileStreamOptions) is FileStreamOptions options)
            return FileStreamOptionsWrites(options);

        object? accessArgument = args.FirstOrDefault(value => value is FileAccess);
        FileAccess? access = accessArgument is FileAccess fileAccessValue ? fileAccessValue : null;
        object? modeArgument = args.FirstOrDefault(value => value is FileMode);
        FileMode? mode = modeArgument is FileMode fileModeValue ? fileModeValue : null;
        if (access is { } fileAccess && fileAccess != FileAccess.Read) return true;
        if (mode is { } fileMode && fileMode != FileMode.Open) return true;
        if (args.OfType<FileOptions>().Any(options => (options & FileOptions.DeleteOnClose) != 0)) return true;
        if (access.HasValue) return false;

        // File.Open(path, mode) and FileInfo.Open(mode) default to read/write. File.OpenHandle defaults to read.
        return method.Name == nameof(File.Open) && method.DeclaringType is { } declaringType &&
               (declaringType == typeof(File) || declaringType == typeof(FileInfo));
    }

    private static bool FileStreamOptionsWrites(FileStreamOptions options) =>
        options.Access != FileAccess.Read || options.Mode != FileMode.Open || (options.Options & FileOptions.DeleteOnClose) != 0;

    private sealed record FileHandlePath(string Path);

    private static string? SafeStreamName(FileStream stream)
    {
        try { return stream.Name; }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or NotSupportedException) { return null; }
    }

    private static string? SafeStreamPath(FileStream stream) => GetFileStreamPath(stream)?.Path ?? SafeStreamName(stream);

    private static bool IsLoopback(EndPoint endpoint) => endpoint switch
    {
        IPEndPoint ip => IPAddress.IsLoopback(ip.Address.IsIPv4MappedToIPv6 ? ip.Address.MapToIPv4() : ip.Address),
        DnsEndPoint dns => IsLoopbackHost(dns.Host),
        UnixDomainSocketEndPoint => true,
        _ => false,
    };

    private static bool IsLoopbackHost(string host) =>
        string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase)
        || host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase)
        || IPAddress.TryParse(host, out IPAddress? address) && IPAddress.IsLoopback(address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address);

    private static string DescribeEndpoint(EndPoint endpoint) => endpoint switch
    {
        IPEndPoint ip => $"{ip.Address}:{ip.Port}",
        DnsEndPoint dns => $"{SanitizeHost(dns.Host)}:{dns.Port}",
        UnixDomainSocketEndPoint => "Unix domain socket",
        _ => "non-loopback endpoint",
    };

    private static string SanitizeHost(string host)
    {
        if (Uri.TryCreate(host, UriKind.Absolute, out Uri? uri))
            return uri.GetComponents(UriComponents.HostAndPort, UriFormat.Unescaped);
        string sanitized = host.Split(['/', '?', '#'], 2)[0];
        int at = sanitized.LastIndexOf('@');
        return at >= 0 ? sanitized[(at + 1)..] : sanitized;
    }

    private static bool HasToken(string name, string token)
    {
        int start = 0;
        for (int index = 0; index <= name.Length; index++)
        {
            if (index < name.Length && name[index] is not ('_' or '-' or '.')) continue;
            if (name.AsSpan(start, index - start).Equals(token, StringComparison.OrdinalIgnoreCase)) return true;
            start = index + 1;
        }

        return false;
    }
}
