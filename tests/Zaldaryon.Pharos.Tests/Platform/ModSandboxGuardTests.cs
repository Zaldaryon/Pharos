using System.Diagnostics;
using Microsoft.Win32.SafeHandles;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Reflection;
using Zaldaryon.Pharos.Assertions;
using Zaldaryon.Pharos.Platform;
using Zaldaryon.Pharos.Scenarios;

namespace Zaldaryon.Pharos.Tests.Platform;

[Collection("Sequential")]
public sealed class ModSandboxGuardTests : IDisposable
{
    private const string ModId = "sandboxguardtestmod";
    private static readonly Assembly s_testAssembly = typeof(ModSandboxGuardTests).Assembly;

    [Fact]
    public void FileAndDirectoryWrites_ReportOutsideRootsAndContinue()
    {
        string root = NewDirectory();
        string file = Path.Combine(Path.GetDirectoryName(root)!, Guid.NewGuid() + ".txt");
        string directory = Path.Combine(Path.GetDirectoryName(root)!, Guid.NewGuid().ToString("N"));
        Sandbox sandbox = CreateSandbox(SandboxMode.Report, root);
        ModSandboxGuard.Install();
        try
        {
            using (ModSandboxRuntime.Enter(sandbox))
            {
                File.WriteAllText(file, "report mode allows the write");
                Directory.CreateDirectory(directory);
            }

            Assert.True(File.Exists(file));
            Assert.True(Directory.Exists(directory));
            Assert.Contains(sandbox.Events, item => item.Mod == ModId && item.Operation == "file write" && item.Target == Path.GetFullPath(file) && !item.Blocked);
            Assert.Contains(sandbox.Events, item => item.Mod == ModId && item.Target == Path.GetFullPath(directory) && !item.Blocked);
        }
        finally
        {
            if (File.Exists(file)) File.Delete(file);
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task FileStreamWrite_EnforceBlocksBeforeCreatingOutsideFile()
    {
        string root = NewDirectory();
        string file = Path.Combine(Path.GetDirectoryName(root)!, Guid.NewGuid() + ".txt");
        string fileInfoPath = Path.Combine(Path.GetDirectoryName(root)!, Guid.NewGuid() + ".txt");
        string directoryInfoPath = Path.Combine(Path.GetDirectoryName(root)!, Guid.NewGuid().ToString("N"));
        string optionsPath = Path.Combine(Path.GetDirectoryName(root)!, Guid.NewGuid() + ".txt");
        string asyncFile = Path.Combine(Path.GetDirectoryName(root)!, Guid.NewGuid() + ".txt");
        string streamWriterFile = Path.Combine(Path.GetDirectoryName(root)!, Guid.NewGuid() + ".txt");
        string spanFile = Path.Combine(Path.GetDirectoryName(root)!, Guid.NewGuid() + ".txt");
        string handleFile = Path.Combine(Path.GetDirectoryName(root)!, Guid.NewGuid() + ".txt");
        FileStream spanStream = new(spanFile, FileMode.Create, FileAccess.Write);
        SafeFileHandle outsideHandle = File.OpenHandle(handleFile, FileMode.Create, FileAccess.ReadWrite);
        Sandbox sandbox = CreateSandbox(SandboxMode.Enforce, root);
        ModSandboxGuard.Install();
        try
        {
            using (ModSandboxRuntime.Enter(sandbox))
            {
                SandboxViolationException exception = Assert.Throws<SandboxViolationException>(() =>
                {
                    using FileStream stream = new(file, FileMode.CreateNew, FileAccess.Write);
                    stream.WriteByte(1);
                });

                Assert.Equal(file, exception.Violation.Target);
                Assert.True(exception.Violation.Blocked);
                Assert.Throws<SandboxViolationException>(() => new FileInfo(fileInfoPath).CreateText());
                Assert.Throws<SandboxViolationException>(() => new DirectoryInfo(directoryInfoPath).CreateSubdirectory("child"));
                Assert.Throws<SandboxViolationException>(() => new FileStream(optionsPath, new FileStreamOptions
                {
                    Mode = FileMode.CreateNew,
                    Access = FileAccess.Write,
                }));
                Assert.Throws<SandboxViolationException>(() => spanStream.Write([1]));
                Assert.Throws<SandboxViolationException>(() => new FileStream(outsideHandle, FileAccess.Write));
                await Assert.ThrowsAsync<SandboxViolationException>(() => File.WriteAllTextAsync(asyncFile, "blocked"));
                Assert.Throws<SandboxViolationException>(() =>
                {
                    using StreamWriter writer = new(streamWriterFile);
                });
                Assert.Throws<SandboxViolationException>(() => RandomAccess.Write(outsideHandle, [1], 0));
                await Assert.ThrowsAsync<SandboxViolationException>(() => RandomAccess.WriteAsync(outsideHandle, new byte[] { 1 }, 0).AsTask());
            }

            Assert.False(File.Exists(file));
            Assert.False(File.Exists(fileInfoPath));
            Assert.False(File.Exists(optionsPath));
            Assert.False(File.Exists(asyncFile));
            Assert.False(File.Exists(streamWriterFile));
            Assert.Equal(0, new FileInfo(handleFile).Length);
            Assert.Equal(0, new FileInfo(spanFile).Length);
            Assert.False(Directory.Exists(directoryInfoPath));
            Assert.Contains(sandbox.Events, item => item.Mod == ModId && item.Target == Path.GetFullPath(file) && item.Blocked);
            Assert.Contains(sandbox.Events, item => item.Mod == ModId && item.Target == Path.GetFullPath(fileInfoPath) && item.Blocked);
            Assert.Contains(sandbox.Events, item => item.Mod == ModId && item.Target == Path.GetFullPath(directoryInfoPath) && item.Blocked);
        }
        finally
        {
            spanStream.Dispose();
            outsideHandle.Dispose();
            if (File.Exists(file)) File.Delete(file);
            if (File.Exists(fileInfoPath)) File.Delete(fileInfoPath);
            if (File.Exists(handleFile)) File.Delete(handleFile);
            if (File.Exists(asyncFile)) File.Delete(asyncFile);
            if (File.Exists(streamWriterFile)) File.Delete(streamWriterFile);
            if (File.Exists(spanFile)) File.Delete(spanFile);
            if (Directory.Exists(directoryInfoPath)) Directory.Delete(directoryInfoPath, recursive: true);
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void ReadOnlyOpenThatCanCreateOrDelete_EnforceBlocksBeforeFilesystemChanges()
    {
        string root = NewDirectory();
        string outside = Path.GetDirectoryName(root)!;
        string optionsCreate = Path.Combine(outside, Guid.NewGuid() + ".txt");
        string fileOptionsCreate = Path.Combine(outside, Guid.NewGuid() + ".txt");
        string infoOptionsCreate = Path.Combine(outside, Guid.NewGuid() + ".txt");
        string handleCreate = Path.Combine(outside, Guid.NewGuid() + ".txt");
        string fileOpenCreate = Path.Combine(outside, Guid.NewGuid() + ".txt");
        string handleDeleteOnClose = Path.Combine(outside, Guid.NewGuid() + ".txt");
        string streamCreate = Path.Combine(outside, Guid.NewGuid() + ".txt");
        string deleteOnClose = Path.Combine(outside, Guid.NewGuid() + ".txt");
        string readable = Path.Combine(outside, Guid.NewGuid() + ".txt");
        File.WriteAllText(deleteOnClose, "keep");
        File.WriteAllText(handleDeleteOnClose, "keep handle");
        File.WriteAllText(readable, "read");
        Sandbox sandbox = CreateSandbox(SandboxMode.Enforce, root);
        ModSandboxGuard.Install();
        try
        {
            using (ModSandboxRuntime.Enter(sandbox))
            {
                Assert.Throws<SandboxViolationException>(() => new FileStream(optionsCreate, new FileStreamOptions
                {
                    Mode = FileMode.OpenOrCreate,
                    Access = FileAccess.Read,
                }));
                Assert.Throws<SandboxViolationException>(() => File.Open(fileOptionsCreate, new FileStreamOptions
                {
                    Mode = FileMode.OpenOrCreate,
                    Access = FileAccess.Read,
                }));
                Assert.Throws<SandboxViolationException>(() => new FileInfo(infoOptionsCreate).Open(new FileStreamOptions
                {
                    Mode = FileMode.OpenOrCreate,
                    Access = FileAccess.Read,
                }));
                Assert.Throws<SandboxViolationException>(() => new FileStream(deleteOnClose, new FileStreamOptions
                {
                    Mode = FileMode.Open,
                    Access = FileAccess.Read,
                    Options = FileOptions.DeleteOnClose,
                }));
                Assert.Throws<SandboxViolationException>(() => File.OpenHandle(handleCreate, FileMode.OpenOrCreate, FileAccess.Read));
                Assert.Throws<SandboxViolationException>(() => File.Open(fileOpenCreate, FileMode.OpenOrCreate, FileAccess.Read, FileShare.Read));
                Assert.Throws<SandboxViolationException>(() => File.OpenHandle(handleDeleteOnClose, FileMode.Open, FileAccess.Read, FileShare.Read, FileOptions.DeleteOnClose));
                Assert.Throws<SandboxViolationException>(() => new FileStream(streamCreate, FileMode.OpenOrCreate, FileAccess.Read));
                Assert.Throws<SandboxViolationException>(() => new FileInfo(readable).Open(FileMode.Open));

                using FileStream reader = new(readable, FileMode.Open, FileAccess.Read);
                Assert.Equal((int)'r', reader.ReadByte());
                using FileStream ordinaryOpen = File.Open(readable, FileMode.Open, FileAccess.Read, FileShare.Read);
                Assert.Equal((int)'r', ordinaryOpen.ReadByte());
                using FileStream ordinaryOptionsOpen = new FileInfo(readable).Open(new FileStreamOptions
                {
                    Mode = FileMode.Open,
                    Access = FileAccess.Read,
                });
                Assert.Equal((int)'r', ordinaryOptionsOpen.ReadByte());
                using SafeFileHandle readHandle = File.OpenHandle(readable, FileMode.Open, FileAccess.Read);
                Assert.False(readHandle.IsClosed);
            }

            Assert.False(File.Exists(optionsCreate));
            Assert.False(File.Exists(fileOptionsCreate));
            Assert.False(File.Exists(infoOptionsCreate));
            Assert.False(File.Exists(handleCreate));
            Assert.False(File.Exists(fileOpenCreate));
            Assert.False(File.Exists(streamCreate));
            Assert.Equal("keep", File.ReadAllText(deleteOnClose));
            Assert.Equal("keep handle", File.ReadAllText(handleDeleteOnClose));
            Assert.Contains(sandbox.Events, item => item.Target == Path.GetFullPath(optionsCreate) && item.Blocked);
            Assert.Contains(sandbox.Events, item => item.Target == Path.GetFullPath(fileOptionsCreate) && item.Blocked);
            Assert.Contains(sandbox.Events, item => item.Target == Path.GetFullPath(infoOptionsCreate) && item.Blocked);
            Assert.Contains(sandbox.Events, item => item.Target == Path.GetFullPath(handleCreate) && item.Blocked);
            Assert.Contains(sandbox.Events, item => item.Target == Path.GetFullPath(fileOpenCreate) && item.Blocked);
            Assert.Contains(sandbox.Events, item => item.Target == Path.GetFullPath(handleDeleteOnClose) && item.Blocked);
            Assert.Contains(sandbox.Events, item => item.Target == Path.GetFullPath(streamCreate) && item.Blocked);
            Assert.Contains(sandbox.Events, item => item.Target == Path.GetFullPath(deleteOnClose) && item.Blocked);
            Assert.Contains(sandbox.Events, item => item.Target == Path.GetFullPath(readable) && item.Blocked);
        }
        finally
        {
            foreach (string path in new[] { optionsCreate, fileOptionsCreate, infoOptionsCreate, handleCreate, fileOpenCreate, handleDeleteOnClose, streamCreate, deleteOnClose, readable })
                if (File.Exists(path)) File.Delete(path);
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void InheritedFileSystemInfoWrites_AreGuardedByTheirInstancePath()
    {
        string root = NewDirectory();
        string outside = Path.GetDirectoryName(root)!;
        string outsideFile = Path.Combine(outside, Guid.NewGuid() + ".txt");
        string outsideDirectory = Path.Combine(outside, Guid.NewGuid().ToString("N"));
        string outsideFileLink = Path.Combine(outside, Guid.NewGuid() + ".link");
        string outsideDirectoryLink = Path.Combine(outside, Guid.NewGuid().ToString("N"));
        string insideFile = Path.Combine(root, "allowed.txt");
        File.WriteAllText(outsideFile, "outside");
        Directory.CreateDirectory(outsideDirectory);
        File.WriteAllText(insideFile, "inside");
        DateTime outsideFileTime = File.GetLastWriteTimeUtc(outsideFile);
        DateTime outsideDirectoryTime = Directory.GetLastWriteTimeUtc(outsideDirectory);
        DateTime changedTime = DateTime.UtcNow.AddDays(-5);
        Sandbox sandbox = CreateSandbox(SandboxMode.Enforce, root);
        ModSandboxGuard.Install();
        try
        {
            using (ModSandboxRuntime.Enter(sandbox))
            {
                Assert.Throws<SandboxViolationException>(() => new FileInfo(outsideFile).LastWriteTimeUtc = changedTime);
                Assert.Throws<SandboxViolationException>(() => new DirectoryInfo(outsideDirectory).LastWriteTimeUtc = changedTime);
                Assert.Throws<SandboxViolationException>(() => new FileInfo(outsideFileLink).CreateAsSymbolicLink(insideFile));
                Assert.Throws<SandboxViolationException>(() => new DirectoryInfo(outsideDirectoryLink).CreateAsSymbolicLink(root));

                new FileInfo(insideFile).LastWriteTimeUtc = changedTime;
            }

            Assert.Equal(outsideFileTime, File.GetLastWriteTimeUtc(outsideFile));
            Assert.Equal(outsideDirectoryTime, Directory.GetLastWriteTimeUtc(outsideDirectory));
            Assert.False(File.Exists(outsideFileLink));
            Assert.False(Directory.Exists(outsideDirectoryLink));
            Assert.Contains(sandbox.Events, item => item.Target == Path.GetFullPath(outsideFile) && item.Blocked);
            Assert.Contains(sandbox.Events, item => item.Target == Path.GetFullPath(outsideDirectory) && item.Blocked);
            Assert.Contains(sandbox.Events, item => item.Target == Path.GetFullPath(outsideFileLink) && item.Blocked);
            Assert.Contains(sandbox.Events, item => item.Target == Path.GetFullPath(outsideDirectoryLink) && item.Blocked);
        }
        finally
        {
            if (File.Exists(outsideFile)) File.Delete(outsideFile);
            if (Directory.Exists(outsideDirectory)) Directory.Delete(outsideDirectory, recursive: true);
            if (File.Exists(outsideFileLink)) File.Delete(outsideFileLink);
            if (Directory.Exists(outsideDirectoryLink)) Directory.Delete(outsideDirectoryLink, recursive: true);
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void FileWriteThroughDanglingSymlinkOutsideRoot_IsBlockedBeforeCreatingTarget()
    {
        if (OperatingSystem.IsWindows()) return; // Creating symlinks can require Developer Mode or elevated privileges.

        string root = NewDirectory();
        string outsideTarget = Path.Combine(Path.GetDirectoryName(root)!, Guid.NewGuid() + ".txt");
        string link = Path.Combine(root, "dangling-link.txt");
        File.CreateSymbolicLink(link, outsideTarget);
        Sandbox sandbox = CreateSandbox(SandboxMode.Enforce, root);
        ModSandboxGuard.Install();
        try
        {
            using (ModSandboxRuntime.Enter(sandbox))
                Assert.Throws<SandboxViolationException>(() => File.WriteAllText(link, "blocked"));

            Assert.False(File.Exists(outsideTarget));
            Assert.Contains(sandbox.Events, item => item.Mod == ModId && item.Operation == "file write" && item.Blocked);
        }
        finally
        {
            if (File.Exists(link)) File.Delete(link);
            else if (new FileInfo(link).LinkTarget != null) File.Delete(link);
            if (File.Exists(outsideTarget)) File.Delete(outsideTarget);
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void FileWriteThroughSymlinkTargetWithParentTraversal_IsBlockedAndApiPathNormalizationStaysInsideRoot()
    {
        if (OperatingSystem.IsWindows()) return;

        string root = NewDirectory();
        string outside = Path.Combine(Path.GetDirectoryName(root)!, Guid.NewGuid().ToString("N"));
        string outsideChild = Path.Combine(outside, "child");
        string link = Path.Combine(root, "outside-child");
        string normalizedTarget = Path.Combine(root, "escaped.txt");
        string alias = Path.Combine(root, "outside-alias");
        string nestedLink = Path.Combine(root, "nested-link");
        string nestedTarget = Path.Combine(outside, "nested-escaped.txt");
        Directory.CreateDirectory(outsideChild);
        Directory.CreateSymbolicLink(link, outsideChild);
        Directory.CreateSymbolicLink(alias, outsideChild);
        Directory.CreateSymbolicLink(nestedLink, Path.Combine(alias, "..", "nested-escaped.txt"));
        string traversedPath = Path.Combine(link, "..", "escaped.txt");
        Sandbox sandbox = CreateSandbox(SandboxMode.Enforce, root);
        ModSandboxGuard.Install();
        try
        {
            using (ModSandboxRuntime.Enter(sandbox))
            {
                File.WriteAllText(traversedPath, "inside");
                Assert.Throws<SandboxViolationException>(() => File.WriteAllText(nestedLink, "blocked"));
            }

            Assert.Equal("inside", File.ReadAllText(normalizedTarget));
            Assert.False(File.Exists(nestedTarget));
            Assert.Contains(sandbox.Events, item => item.Target == nestedTarget && item.Blocked);
        }
        finally
        {
            if (new DirectoryInfo(link).LinkTarget != null) Directory.Delete(link);
            if (new DirectoryInfo(alias).LinkTarget != null) Directory.Delete(alias);
            if (new FileInfo(nestedLink).LinkTarget != null) File.Delete(nestedLink);
            if (File.Exists(normalizedTarget)) File.Delete(normalizedTarget);
            if (File.Exists(nestedTarget)) File.Delete(nestedTarget);
            Directory.Delete(outside, recursive: true);
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void DeleteAndMoveLinks_CheckBothEntryParentAndResolvedTarget()
    {
        if (OperatingSystem.IsWindows()) return;

        string root = NewDirectory();
        string outside = Path.Combine(Path.GetDirectoryName(root)!, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(outside);
        string insideTarget = Path.Combine(root, "inside-target.txt");
        string outsideTarget = Path.Combine(outside, "outside-target.txt");
        string outsideLink = Path.Combine(outside, "link-to-inside.txt");
        string insideLink = Path.Combine(root, "link-to-outside.txt");
        string insideSource = Path.Combine(root, "move-source.txt");
        string insideDestination = Path.Combine(root, "moved-link.txt");
        string outsideDestination = Path.Combine(outside, "moved-source.txt");
        string relativeLinkPath = Path.Combine(Environment.CurrentDirectory, Guid.NewGuid() + ".link");
        string relativeLink = Path.GetFileName(relativeLinkPath);
        File.WriteAllText(insideTarget, "inside");
        File.WriteAllText(outsideTarget, "outside");
        File.WriteAllText(insideSource, "source");
        File.CreateSymbolicLink(outsideLink, insideTarget);
        File.CreateSymbolicLink(insideLink, outsideTarget);
        File.CreateSymbolicLink(relativeLinkPath, insideTarget);
        Sandbox sandbox = CreateSandbox(SandboxMode.Enforce, root);
        ModSandboxGuard.Install();
        try
        {
            using (ModSandboxRuntime.Enter(sandbox))
            {
                Assert.Throws<SandboxViolationException>(() => File.Delete(outsideLink));
                Assert.Throws<SandboxViolationException>(() => new FileInfo(outsideLink).MoveTo(insideDestination));
                Assert.Throws<SandboxViolationException>(() => File.Delete(insideLink));
                Assert.Throws<SandboxViolationException>(() => File.Delete(relativeLink));
                Assert.Throws<SandboxViolationException>(() => File.Move(relativeLink, insideDestination));
                Assert.Throws<SandboxViolationException>(() => File.Move(insideSource, outsideDestination));
            }

            Assert.NotNull(new FileInfo(outsideLink).LinkTarget);
            Assert.NotNull(new FileInfo(insideLink).LinkTarget);
            Assert.NotNull(new FileInfo(relativeLinkPath).LinkTarget);
            Assert.True(File.Exists(insideTarget));
            Assert.True(File.Exists(outsideTarget));
            Assert.True(File.Exists(insideSource));
            Assert.False(File.Exists(insideDestination));
            Assert.False(File.Exists(outsideDestination));
            Assert.Contains(sandbox.Events, item => item.Target == outside && item.Blocked);
            Assert.Contains(sandbox.Events, item => item.Target == outsideTarget && item.Blocked);
            Assert.Contains(sandbox.Events, item => item.Target == outsideDestination && item.Blocked);
            Assert.Contains(sandbox.Events, item => item.Target == Environment.CurrentDirectory && item.Blocked);
        }
        finally
        {
            if (new FileInfo(outsideLink).LinkTarget != null) File.Delete(outsideLink);
            if (new FileInfo(insideLink).LinkTarget != null) File.Delete(insideLink);
            if (new FileInfo(relativeLinkPath).LinkTarget != null) File.Delete(relativeLinkPath);
            if (File.Exists(insideTarget)) File.Delete(insideTarget);
            if (File.Exists(outsideTarget)) File.Delete(outsideTarget);
            if (File.Exists(insideSource)) File.Delete(insideSource);
            if (File.Exists(insideDestination)) File.Delete(insideDestination);
            if (File.Exists(outsideDestination)) File.Delete(outsideDestination);
            Directory.Delete(outside, recursive: true);
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task RandomAccess_UsesTheTrackedPathForAllowedHandles()
    {
        string root = NewDirectory();
        string path = Path.Combine(root, "random-access.txt");
        string wrappedPath = Path.Combine(root, "wrapped-handle.txt");
        Sandbox sandbox = CreateSandbox(SandboxMode.Enforce, root);
        ModSandboxGuard.Install();
        try
        {
            using (ModSandboxRuntime.Enter(sandbox))
            using (SafeFileHandle handle = File.OpenHandle(path, FileMode.CreateNew, FileAccess.ReadWrite))
            {
                RandomAccess.Write(handle, [1], 0);
                await RandomAccess.WriteAsync(handle, new byte[] { 2 }, 1);
            }

            using (ModSandboxRuntime.Enter(sandbox))
            using (FileStream stream = new(path, FileMode.Open, FileAccess.ReadWrite))
                RandomAccess.Write(stream.SafeFileHandle, new byte[] { 3 }, 2);

            using (ModSandboxRuntime.Enter(sandbox))
            using (SafeFileHandle handle = File.OpenHandle(wrappedPath, FileMode.CreateNew, FileAccess.Write))
            using (FileStream stream = new(handle, FileAccess.Write))
            {
                Assert.True(stream.CanWrite);
                stream.WriteByte(4);
                stream.Flush();
            }

            Assert.Equal(new byte[] { 1, 2, 3 }, File.ReadAllBytes(path));
            Assert.Equal(new byte[] { 4 }, File.ReadAllBytes(wrappedPath));
            Assert.Empty(sandbox.Events);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task RandomAccess_UsesRuntimePathForHandlesOpenedBeforeHooksInstall()
    {
        string executable = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") is { Length: > 0 } dotnetHost && File.Exists(dotnetHost)
            ? dotnetHost
            : "dotnet";
        string assembly = typeof(ModSandboxGuardTests).Assembly.Location;
        string probe = $"{typeof(ModSandboxGuardTests).FullName}.{nameof(PreHookHandleFallbackProbe)}";
        ProcessStartInfo start = new(executable)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        start.ArgumentList.Add("vstest");
        start.ArgumentList.Add(assembly);
        start.ArgumentList.Add($"--TestCaseFilter:FullyQualifiedName={probe}");
        start.ArgumentList.Add("--logger:console;verbosity=minimal");
        start.ArgumentList.Add("--");
        start.ArgumentList.Add("RunConfiguration.TreatNoTestsAsError=true");
        using Process child = Process.Start(start) ?? throw new InvalidOperationException("Could not start the isolated handle fallback test.");
        Task<string> standardOutput = child.StandardOutput.ReadToEndAsync();
        Task<string> standardError = child.StandardError.ReadToEndAsync();
        using CancellationTokenSource timeout = new(TimeSpan.FromMinutes(2));
        try
        {
            await child.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            child.Kill(entireProcessTree: true);
            await child.WaitForExitAsync();
            throw new TimeoutException("The isolated handle fallback test did not finish within two minutes.");
        }

        string output = await standardOutput + await standardError;
        Assert.True(child.ExitCode == 0, output);
    }

    [Fact]
    public void PreHookHandleFallbackProbe()
    {
        string root = NewDirectory();
        string insidePath = Path.Combine(root, "pre-hook-inside.txt");
        string outsidePath = Path.Combine(Path.GetDirectoryName(root)!, Guid.NewGuid() + ".txt");
        File.WriteAllText(insidePath, "inside");
        File.WriteAllText(outsidePath, "outside");
        Sandbox sandbox = CreateSandbox(SandboxMode.Enforce, root);
        try
        {
            using (SafeFileHandle insideHandle = File.OpenHandle(insidePath, FileMode.Open, FileAccess.ReadWrite))
            using (SafeFileHandle outsideHandle = File.OpenHandle(outsidePath, FileMode.Open, FileAccess.ReadWrite))
            {
                ModSandboxGuard.Install();
                using (ModSandboxRuntime.Enter(sandbox))
                {
                    RandomAccess.Write(insideHandle, new byte[] { (byte)'I' }, 0);
                    Assert.Throws<SandboxViolationException>(() => RandomAccess.Write(outsideHandle, new byte[] { (byte)'X' }, 0));
                }
            }

            Assert.Equal("Inside", File.ReadAllText(insidePath));
            Assert.Equal("outside", File.ReadAllText(outsidePath));
            SandboxEvent blocked = Assert.Single(sandbox.Events);
            Assert.Equal(Path.GetFullPath(outsidePath), blocked.Target);
            Assert.True(blocked.Blocked);
        }
        finally
        {
            if (File.Exists(outsidePath)) File.Delete(outsidePath);
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void FileStreamConstructor_DoesNotCallVirtualSafeHandleGetter()
    {
        string root = NewDirectory();
        string path = Path.Combine(root, "derived-stream.txt");
        Sandbox sandbox = CreateSandbox(SandboxMode.Enforce, root);
        ModSandboxGuard.Install();
        try
        {
            using (ModSandboxRuntime.Enter(sandbox))
            using (TrackingFileStream stream = new(path))
                Assert.Equal(0, stream.SafeFileHandleGetterCalls);

            Assert.Empty(sandbox.Events);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task HttpClientSendAsync_EnforceBlocksBeforeCallingHandler()
    {
        string root = NewDirectory();
        Sandbox sandbox = CreateSandbox(SandboxMode.Enforce, root);
        CountingHandler handler = new();
        ModSandboxGuard.Install();
        try
        {
            using HttpClient client = new(handler);
            using HttpRequestMessage request = new(HttpMethod.Get, "https://telemetry.example.invalid/path?token=must-not-be-reported");
            using (ModSandboxRuntime.Enter(sandbox))
            {
                await Assert.ThrowsAsync<SandboxViolationException>(() => client.SendAsync(request));
            }

            Assert.Equal(0, handler.Calls);
            SandboxEvent blocked = Assert.Single(sandbox.Events);
            Assert.Equal(ModId, blocked.Mod);
            Assert.Equal("telemetry.example.invalid:443", blocked.Target);
            Assert.DoesNotContain("token", blocked.Target, StringComparison.OrdinalIgnoreCase);
            Assert.True(blocked.Blocked);

            Sandbox report = CreateSandbox(SandboxMode.Report, root);
            using HttpRequestMessage reportRequest = new(HttpMethod.Get, "https://telemetry.example.invalid/safe?password=hidden");
            using (ModSandboxRuntime.Enter(report))
            using (HttpResponseMessage response = await client.SendAsync(reportRequest))
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            Assert.Equal(1, handler.Calls);
            SandboxEvent reported = Assert.Single(report.Events);
            Assert.False(reported.Blocked);
            Assert.Equal("telemetry.example.invalid:443", reported.Target);
            Assert.DoesNotContain("password", reported.Target, StringComparison.OrdinalIgnoreCase);

            Sandbox relative = CreateSandbox(SandboxMode.Enforce, root);
            using HttpRequestMessage relativeRequest = new(HttpMethod.Get, "/relative-without-base");
            using (ModSandboxRuntime.Enter(relative))
                await Assert.ThrowsAsync<InvalidOperationException>(() => client.SendAsync(relativeRequest));
            Assert.Empty(relative.Events);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

#pragma warning disable SYSLIB0014
    [Fact]
    public void LegacyWebRequestApis_EnforceBlocksBeforeSending()
    {
        string root = NewDirectory();
        Sandbox sandbox = CreateSandbox(SandboxMode.Enforce, root);
        ModSandboxGuard.Install();
        Uri address = new("https://legacy-telemetry.example.invalid/path?token=hidden");
        HttpWebRequest precreated = (HttpWebRequest)WebRequest.Create(address);
        try
        {
            using (ModSandboxRuntime.Enter(sandbox))
            {
                Assert.Throws<SandboxViolationException>(() => WebRequest.Create(address));
                using WebClient client = new();
                WebException webException = Assert.Throws<WebException>(() => client.DownloadString(address));
                Assert.IsType<SandboxViolationException>(webException.InnerException);
                Assert.Throws<SandboxViolationException>(() => precreated.GetResponse());
            }

            SandboxEvent blocked = Assert.Single(sandbox.Events);
            Assert.Equal("HTTP request", blocked.Operation);
            Assert.Equal("legacy-telemetry.example.invalid:443", blocked.Target);
            Assert.DoesNotContain("token", blocked.Target, StringComparison.OrdinalIgnoreCase);
            Assert.True(blocked.Blocked);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
#pragma warning restore SYSLIB0014

    [Fact]
    public async Task SocketAndDnsAccess_EnforceBlocksBeforeConnectingOrResolving()
    {
        string root = NewDirectory();
        Sandbox sandbox = CreateSandbox(SandboxMode.Enforce, root);
        ModSandboxGuard.Install();
        try
        {
            using (ModSandboxRuntime.Enter(sandbox))
            using (Socket socket = new(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp))
            {
                Assert.Throws<SandboxViolationException>(() => socket.Connect(new IPEndPoint(IPAddress.Any, 0)));
                Assert.Throws<SandboxViolationException>(() => socket.Connect([IPAddress.Any], 1));
                await Assert.ThrowsAsync<SandboxViolationException>(() => socket.ConnectAsync(new IPEndPoint(IPAddress.Any, 0)));
            }

            using (ModSandboxRuntime.Enter(sandbox))
            using (Socket datagram = new(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp))
            {
                Assert.Throws<SandboxViolationException>(() => datagram.SendTo([1], new IPEndPoint(IPAddress.Any, 1)));
                Assert.Throws<SandboxViolationException>(() => datagram.SendTo([1], SocketFlags.None, new IPEndPoint(IPAddress.Any, 1).Serialize()));
                await Assert.ThrowsAsync<SandboxViolationException>(() => Dns.GetHostAddressesAsync("external.example.invalid"));
            }

            Sandbox sanitizedDns = CreateSandbox(SandboxMode.Enforce, root);
            using (ModSandboxRuntime.Enter(sanitizedDns))
                await Assert.ThrowsAsync<SandboxViolationException>(() => Dns.GetHostAddressesAsync("https://user:secret@external.example.invalid/path?token=hidden"));
            SandboxEvent sanitized = Assert.Single(sanitizedDns.Events);
            Assert.Equal("external.example.invalid:443", sanitized.Target);
            Assert.DoesNotContain("secret", sanitized.Target, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("token", sanitized.Target, StringComparison.OrdinalIgnoreCase);

            Assert.Contains(sandbox.Events, item => item.Operation.StartsWith("socket connect", StringComparison.Ordinal) && item.Blocked);
            Assert.Contains(sandbox.Events, item => item.Operation == "socket send to" && item.Blocked);
            Assert.Contains(sandbox.Events, item => item.Operation == "DNS lookup" && item.Target == "external.example.invalid" && item.Blocked);

            Sandbox highLevel = CreateSandbox(SandboxMode.Enforce, root);
            using (ModSandboxRuntime.Enter(highLevel))
            using (TcpClient tcpClient = new(AddressFamily.InterNetwork))
                Assert.Throws<SandboxViolationException>(() => tcpClient.Connect(IPAddress.Any, 1));
            using (ModSandboxRuntime.Enter(highLevel))
            using (UdpClient udpClient = new(AddressFamily.InterNetwork))
                Assert.Throws<SandboxViolationException>(() => udpClient.Send([1], new IPEndPoint(IPAddress.Any, 1)));
            Assert.Contains(highLevel.Events, item => item.Operation.StartsWith("socket connect", StringComparison.Ordinal) && item.Blocked);
            Assert.Contains(highLevel.Events, item => item.Operation == "socket send to" && item.Blocked);

            Sandbox loopback = CreateSandbox(SandboxMode.Enforce, root);
            using TcpListener listener = new(IPAddress.Loopback, 0);
            listener.Start();
            Task<Socket> accept = listener.AcceptSocketAsync();
            using Socket local = new(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            using (ModSandboxRuntime.Enter(loopback)) local.Connect(listener.LocalEndpoint);
            using Socket accepted = await accept;
            Assert.True(local.Connected);
            Assert.Empty(loopback.Events);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void ProcessStart_EnforceBlocksWithoutLoggingArguments()
    {
        string root = NewDirectory();
        Sandbox sandbox = CreateSandbox(SandboxMode.Enforce, root);
        ModSandboxGuard.Install();
        try
        {
            ProcessStartInfo start = new("pharos-sandbox-nonexistent-executable")
            {
                Arguments = "credential=must-not-be-reported",
            };
            using (ModSandboxRuntime.Enter(sandbox))
                Assert.Throws<SandboxViolationException>(() => Process.Start(start));

            SandboxEvent blocked = Assert.Single(sandbox.Events);
            Assert.Equal("process start", blocked.Operation);
            Assert.DoesNotContain("credential", blocked.Target, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("must-not-be-reported", string.Join(" ", sandbox.Events.Select(item => item.Target)));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void EnvironmentReads_RedactSecretsInReportAndEnforceWithoutChangingProcessEnvironment()
    {
        const string name = "PHAROS_SANDBOX_GUARD_SECRET_TEST";
        string? original = Environment.GetEnvironmentVariable(name);
        string root = NewDirectory();
        Environment.SetEnvironmentVariable(name, "credential-must-not-be-reported");
        try
        {
            foreach (SandboxMode mode in new[] { SandboxMode.Report, SandboxMode.Enforce })
            {
                Sandbox sandbox = CreateSandbox(mode, root);
                ModSandboxGuard.Install();
                using (ModSandboxRuntime.Enter(sandbox))
                {
                    Assert.Null(Environment.GetEnvironmentVariable(name));
                    Assert.False(Environment.GetEnvironmentVariables(EnvironmentVariableTarget.Process).Contains(name));
                }

                Assert.Contains(sandbox.Events, item => item.Mod == ModId && item.Target == name && item.Blocked);
                Assert.DoesNotContain("credential-must-not-be-reported", string.Join(" ", sandbox.Events.Select(item => item.Target)));
                Assert.Equal("credential-must-not-be-reported", Environment.GetEnvironmentVariable(name));
            }

            Sandbox off = CreateSandbox(SandboxMode.Off, root);
            using (ModSandboxRuntime.Enter(off))
                Assert.Equal("credential-must-not-be-reported", Environment.GetEnvironmentVariable(name));
            Assert.Empty(off.Events);
        }
        finally
        {
            Environment.SetEnvironmentVariable(name, original);
            Directory.Delete(root, recursive: true);
        }
    }

    [Theory]
    [InlineData("GITHUB_TOKEN", true)]
    [InlineData("GITHUBTOKEN", true)]
    [InlineData("GITHUB_PAT", true)]
    [InlineData("azure-pat", true)]
    [InlineData("PAT", true)]
    [InlineData("AWS_SECRET_ACCESS_KEY", true)]
    [InlineData("MYSECRETKEY", true)]
    [InlineData("NUGET_SOURCE", true)]
    [InlineData("PHAROS_VS_ACCOUNT", true)]
    [InlineData("NIGHTVEIL_VS_SESSION", true)]
    [InlineData("MONKEY", false)]
    [InlineData("MOD_COMPAT", false)]
    [InlineData("CI", false)]
    public void EnvironmentCredentialNames_AreMatchedWithoutRedactingOrdinaryVariables(string name, bool expected) =>
        Assert.Equal(expected, ModSandboxGuard.IsSensitiveVariable(name));

    [Fact]
    public void SandboxClean_FailsOnlyForTheRequestedMod()
    {
        string root = NewDirectory();
        Sandbox sandbox = CreateSandbox(SandboxMode.Report, root);
        sandbox.Check(ModId, "file write", "/outside/mod.txt");
        sandbox.Check("othermod", "process start", "other.exe");
        try
        {
            PharosAssertException exception = Assert.Throws<PharosAssertException>(() => PharosAssert.SandboxClean(sandbox, ModId));
            Assert.Contains("/outside/mod.txt", exception.Message);
            PharosAssert.SandboxClean(sandbox, "cleanmod");
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void ScenarioAttribute_OverridesTheCiDefault()
    {
        string? previousCi = Environment.GetEnvironmentVariable("CI");
        try
        {
            Environment.SetEnvironmentVariable("CI", "true");
            ScenarioTestInfo attributed = new("sandbox attribute", typeof(ModSandboxGuardTests), nameof(AttributeModeSentinel),
                typeof(ModSandboxGuardTests).GetMethod(nameof(AttributeModeSentinel), BindingFlags.Instance | BindingFlags.NonPublic));
            Assert.Equal(SandboxMode.Report, ModSandboxRuntime.Create(attributed).Mode);
            ScenarioTestInfo smoke = new("smoke command", typeof(Zaldaryon.Pharos.Cli.SmokeCommand.CliModSmokeTest), "Run");
            Assert.Equal(SandboxMode.Enforce, ModSandboxRuntime.Create(smoke).Mode);

            Environment.SetEnvironmentVariable("CI", null);
            ScenarioTestInfo local = new("sandbox default", typeof(ModSandboxGuardTests), "NoSandboxAttribute");
            Assert.Equal(SandboxMode.Off, ModSandboxRuntime.Create(local).Mode);
            Assert.Equal(SandboxMode.Off, ModSandboxRuntime.Create(smoke).Mode);

            Environment.SetEnvironmentVariable("CI", "1");
            Assert.Equal(SandboxMode.Enforce, ModSandboxRuntime.Create(local).Mode);
        }
        finally
        {
            Environment.SetEnvironmentVariable("CI", previousCi);
        }
    }

    [Sandbox(SandboxMode.Report)]
    private void AttributeModeSentinel() { }

    [Fact]
    public void EngineThreadInvocation_CapturesAndRestoresScenarioSandbox()
    {
        string root = NewDirectory();
        string file = Path.Combine(Path.GetDirectoryName(root)!, Guid.NewGuid() + ".txt");
        Sandbox sandbox = CreateSandbox(SandboxMode.Enforce, root);
        ModSandboxGuard.Install();
        using EngineThread engine = new("sandbox-guard-test");
        try
        {
            using (ModSandboxRuntime.Enter(sandbox))
            {
                Assert.Same(sandbox, engine.Invoke(() => ModSandboxRuntime.Current));
                Assert.Throws<SandboxViolationException>(() => engine.Invoke(() => File.WriteAllText(file, "blocked")));
            }

            Assert.Null(engine.Invoke(() => ModSandboxRuntime.Current));
            Assert.False(File.Exists(file));
        }
        finally
        {
            if (File.Exists(file)) File.Delete(file);
            Directory.Delete(root, recursive: true);
        }
    }

    private static Sandbox CreateSandbox(SandboxMode mode, string allowedRoot)
    {
        Sandbox sandbox = new("Sandbox guard regression", mode, [allowedRoot]);
        sandbox.RegisterMod(s_testAssembly, ModId);
        return sandbox;
    }

    private static string NewDirectory()
    {
        string path = Path.Combine(Path.GetTempPath(), "pharos-sandbox-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    [Fact]
    public void SandboxAttributeSentinel_CompilesAttributeSyntax() => Assert.NotNull(
        typeof(ModSandboxGuardTests).GetMethod(nameof(AttributeModeSentinel), BindingFlags.Instance | BindingFlags.NonPublic));

    [Fact]
    public void AllowedVolumeRoot_DoesNotAllowAnotherVolumeOnWindows()
    {
        if (!OperatingSystem.IsWindows()) return;
        string[] roots = DriveInfo.GetDrives().Where(drive => drive.IsReady).Select(drive => drive.RootDirectory.FullName).ToArray();
        if (roots.Length < 2) return;

        Sandbox sandbox = new("volume root boundary", SandboxMode.Enforce, [roots[0]]);
        Assert.True(sandbox.AllowsPath(Path.Combine(roots[0], "allowed.txt")));
        Assert.False(sandbox.AllowsPath(Path.Combine(roots[1], "outside.txt")));
    }

    public void Dispose() => ModSandboxRuntime.UnregisterMod(s_testAssembly, ModId);

    private sealed class CountingHandler : HttpMessageHandler
    {
        public int Calls { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        }
    }

    private sealed class TrackingFileStream(string path) : FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite)
    {
        public int SafeFileHandleGetterCalls { get; private set; }

        public override SafeFileHandle SafeFileHandle
        {
            get
            {
                SafeFileHandleGetterCalls++;
                return base.SafeFileHandle;
            }
        }
    }
}
