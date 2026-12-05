using System.Security.Cryptography;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using Zaldaryon.Pharos.Cli;
using Zaldaryon.Pharos.Mods;

namespace Zaldaryon.Pharos.Tests.Mods;

public sealed class ModPackTests
{
    [Fact]
    public void Resolve_UsesManifestDirectoryForLocalModsAndPreservesOrder()
    {
        using TemporaryDirectory directory = new();
        Directory.CreateDirectory(Path.Combine(directory.Path, "mods", "first"));
        File.WriteAllText(Path.Combine(directory.Path, "mods", "second.zip"), "zip");
        string manifest = WriteManifest(directory.Path, """
            {"schemaVersion":1,"mods":[{"path":"mods/first"},{"path":"mods/second.zip"}]}
            """);

        IReadOnlyList<ResolvedModPackEntry> resolved = ModPackResolver.Resolve(manifest, directory.Path);

        Assert.Collection(resolved,
            first => Assert.Equal(Path.Combine(directory.Path, "mods", "first"), first.Path),
            second => Assert.Equal(Path.Combine(directory.Path, "mods", "second.zip"), second.Path));
    }

    [Fact]
    public void Resolve_RequiresMatchingLockAndVerifiedCachedModDbArtifact()
    {
        using TemporaryDirectory directory = new();
        string manifest = WriteManifest(directory.Path, """
            {"schemaVersion":1,"mods":[{"modDbId":"carrycapacity","version":"1.2.3"}]}
            """);
        Assert.Throws<InvalidDataException>(() => ModPackResolver.Resolve(manifest, directory.Path));

        byte[] bytes = "mod archive"u8.ToArray();
        string hash = Convert.ToHexStringLower(SHA256.HashData(bytes));
        string cache = Path.Combine(directory.Path, "pharos", "mods", hash, "carrycapacity.zip");
        Directory.CreateDirectory(Path.GetDirectoryName(cache)!);
        File.WriteAllBytes(cache, bytes);
        File.WriteAllText(manifest + ModPackResolver.LockFileSuffix, JsonSerializer.Serialize(new ModPackLock
        {
            ManifestSha256 = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(manifest))),
            Mods = [new ModPackLockEntry(0, "carrycapacity", "1.2.3", "carrycapacity.zip", hash)],
        }, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase }));

        ResolvedModPackEntry resolved = Assert.Single(ModPackResolver.Resolve(manifest, directory.Path));
        Assert.Equal(cache, resolved.Path);
        Assert.Equal(hash, resolved.Sha256);

        File.WriteAllText(cache, "changed archive");
        Assert.Throws<InvalidDataException>(() => ModPackResolver.Resolve(manifest, directory.Path));
    }

    [Theory]
    [InlineData("{\"schemaVersion\":2,\"mods\":[{\"path\":\"a.zip\"}]}")]
    [InlineData("{\"schemaVersion\":1,\"mods\":[]}")]
    [InlineData("{\"schemaVersion\":1,\"mods\":[{\"path\":\"a.zip\",\"modDbId\":\"abc\",\"version\":\"1.0\"}]}")]
    [InlineData("{\"schemaVersion\":1,\"mods\":[{\"modDbId\":\"abc\"}]}")]
    [InlineData("{\"schemaVersion\":1,\"mods\":[{\"path\":\"a.zip\",\"unknown\":true}]}")]
    public void Load_RejectsUnsupportedOrMalformedManifest(string json)
    {
        using TemporaryDirectory directory = new();
        string manifest = WriteManifest(directory.Path, json);

        Assert.ThrowsAny<Exception>(() => ModPackDefinition.Load(manifest));
    }

    [Fact]
    public void Restore_LocksAnExactModDbVersionAndRuntimeResolutionUsesOnlyTheCache()
    {
        using TemporaryDirectory directory = new();
        string manifest = WriteManifest(directory.Path, """
            {"schemaVersion":1,"mods":[{"modDbId":"carrycapacity","version":"1.2.3"}]}
            """);
        byte[] archive = BuildModArchive("carrycapacity", "1.2.3");
        using HttpClient client = new(new FakeModDbHandler(archive));
        PackOptions options = Assert.IsType<PackOptions>(PackCommand.Parse(["restore", "--pack", manifest, "--cache", directory.Path]));

        int exit = PackCommand.Restore(options, new StringWriter(), new StringWriter(), client);

        Assert.Equal(0, exit);
        Assert.True(File.Exists(manifest + ModPackResolver.LockFileSuffix));
        ResolvedModPackEntry resolved = Assert.Single(ModPackResolver.Resolve(manifest, directory.Path));
        Assert.Equal("carrycapacity", resolved.ModDbId);
        Assert.Equal("1.2.3", resolved.Version);
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(archive)), resolved.Sha256);

        SmokeOptions smoke = Assert.IsType<SmokeOptions>(SmokeCommand.Parse(["--pack", manifest, "--cache", directory.Path]));
        Assert.Equal(resolved.Path, Assert.Single(smoke.Mods));
        PackOptions bisect = Assert.IsType<PackOptions>(PackCommand.Parse(["bisect", "--pack", manifest, "--test", "PackTests", "--cache", directory.Path]));
        Assert.Equal(directory.Path, bisect.CacheRoot);
    }

    [Fact]
    public void Restore_RejectsRedirectsToAnUntrustedHostBeforeSendingAnotherRequest()
    {
        using TemporaryDirectory directory = new();
        string manifest = WriteManifest(directory.Path, """
            {"schemaVersion":1,"mods":[{"modDbId":"carrycapacity","version":"1.2.3"}]}
            """);
        FakeModDbHandler handler = new(BuildModArchive("carrycapacity", "1.2.3"), "https://127.0.0.1/internal");
        using HttpClient client = new(handler);
        PackOptions options = Assert.IsType<PackOptions>(PackCommand.Parse(["restore", "--pack", manifest, "--cache", directory.Path]));

        Assert.Throws<InvalidDataException>(() => PackCommand.Restore(options, new StringWriter(), new StringWriter(), client));

        Assert.Equal(2, handler.Requests.Count);
        Assert.All(handler.Requests, request => Assert.Equal("mods.vintagestory.at", request.Host));
    }

    [Fact]
    public void Restore_FollowsTheOfficialModDbCdnRedirect()
    {
        using TemporaryDirectory directory = new();
        string manifest = WriteManifest(directory.Path, """
            {"schemaVersion":1,"mods":[{"modDbId":"carrycapacity","version":"1.2.3"}]}
            """);
        FakeModDbHandler handler = new(BuildModArchive("carrycapacity", "1.2.3"),
            "https://moddbcdn.vintagestory.at/download/17/carrycapacity-1.2.3.zip");
        using HttpClient client = new(handler);
        PackOptions options = Assert.IsType<PackOptions>(PackCommand.Parse(["restore", "--pack", manifest, "--cache", directory.Path]));

        int exit = PackCommand.Restore(options, new StringWriter(), new StringWriter(), client);

        Assert.Equal(0, exit);
        Assert.Collection(handler.Requests,
            request => Assert.Equal("mods.vintagestory.at", request.Host),
            request => Assert.Equal("mods.vintagestory.at", request.Host),
            request => Assert.Equal("moddbcdn.vintagestory.at", request.Host));
        Assert.Single(ModPackResolver.Resolve(manifest, directory.Path));
    }

    [Fact]
    public void PackCommand_HelpAndArgumentValidationDoNotStartTheGame()
    {
        StringWriter stdout = new();
        StringWriter stderr = new();

        Assert.Equal(0, PackCommand.Run(["--help"], stdout, stderr));
        Assert.Contains("pharos pack restore", stdout.ToString(), StringComparison.Ordinal);
        Assert.Equal(2, PackCommand.Run(["bisect", "--pack", "pack.json"], stdout, stderr));
        Assert.Contains("needs --test", stderr.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void SmokeParse_ResolvesLocalPackWithoutAConnection()
    {
        using TemporaryDirectory directory = new();
        string mod = Path.Combine(directory.Path, "mod.zip");
        File.WriteAllText(mod, "archive");
        string manifest = WriteManifest(directory.Path, """
            {"schemaVersion":1,"mods":[{"path":"mod.zip"}]}
            """);

        SmokeOptions options = Assert.IsType<SmokeOptions>(SmokeCommand.Parse(["--pack", manifest]));

        Assert.Equal(Path.GetFullPath(manifest), options.PackPath);
        Assert.Equal(mod, Assert.Single(options.Mods));
    }

    [Fact]
    public void SmokeParse_RejectsCacheOverrideWithoutPack()
    {
        using TemporaryDirectory directory = new();

        Assert.Throws<ArgumentException>(() => SmokeCommand.Parse(["--mod", "mod.zip", "--cache", directory.Path]));
    }

    private static byte[] BuildModArchive(string modId, string version)
    {
        using MemoryStream memory = new();
        using (ZipArchive archive = new(memory, ZipArchiveMode.Create, leaveOpen: true))
        {
            ZipArchiveEntry entry = archive.CreateEntry("modinfo.json");
            using StreamWriter writer = new(entry.Open());
            writer.Write(JsonSerializer.Serialize(new { modid = modId, version }));
        }
        return memory.ToArray();
    }

    private static string WriteManifest(string directory, string json)
    {
        string path = Path.Combine(directory, "pack.json");
        File.WriteAllText(path, json);
        return path;
    }

    private sealed class TemporaryDirectory : IDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "pharos-mod-pack-" + Guid.NewGuid().ToString("N"));

        public TemporaryDirectory() => Directory.CreateDirectory(Path);

        public void Dispose()
        {
            if (Directory.Exists(Path)) Directory.Delete(Path, recursive: true);
        }
    }

    private sealed class FakeModDbHandler(byte[] archive, string? redirectTarget = null) : HttpMessageHandler
    {
        public List<Uri> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request.RequestUri!);
            string json = """
                {"data":{"carrycapacity":{"fileName":"carrycapacity-1.2.3.zip","fileUrl":"/download/17/carrycapacity-1.2.3.zip"}}}
                """;
            HttpResponseMessage response;
            if (request.RequestUri!.AbsolutePath.Contains("install-information", StringComparison.Ordinal))
                response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
            else if (redirectTarget != null && request.RequestUri.Host == "mods.vintagestory.at")
                response = new HttpResponseMessage(HttpStatusCode.Redirect) { Headers = { Location = new Uri(redirectTarget) } };
            else
                response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(archive) };
            response.RequestMessage = request;
            return Task.FromResult(response);
        }
    }
}
