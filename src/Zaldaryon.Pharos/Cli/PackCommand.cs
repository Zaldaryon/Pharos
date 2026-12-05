using System.IO.Compression;
using System.Diagnostics;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using System.Xml.Linq;
using Zaldaryon.Pharos.Mods;
using Zaldaryon.Pharos.XUnit;

namespace Zaldaryon.Pharos.Cli;

/// <summary>Restores offline mod packs and runs a test against progressively smaller pack subsets.</summary>
internal static class PackCommand
{
    private const long MaximumArtifactBytes = ModPackResolver.MaximumArtifactBytes;
    private static readonly Uri s_modDbBase = new("https://mods.vintagestory.at/");
    private static readonly HashSet<string> s_trustedModDbHosts = new(StringComparer.OrdinalIgnoreCase)
    {
        s_modDbBase.Host,
        "moddbcdn.vintagestory.at",
    };

    /// <summary>The help text.</summary>
    public static string HelpText => """
        pharos pack - restore and investigate mod packs

        Usage:
          pharos pack restore --pack <manifest> [--cache <dir>]
          pharos pack bisect --pack <manifest> --test <name> [--project <path>] [--filter <filter>] [--cache <dir>]

        Restore resolves exact Vintage Story ModDB releases and writes a lock file beside the
        manifest. Tests and smoke runs only use local files and the restored cache; they never
        access the network.

        Options:
          --pack <path>       Pack manifest (required)
          --test <name>       Test name or fully-qualified-name fragment (bisect only)
          --project <path>    Test project to run (bisect defaults to the project in this directory)
          --filter <filter>   Additional dotnet test filter (bisect only)
          --cache <dir>       Cache root for restore and bisect (default: $PHAROS_CACHE or the per-user Pharos cache)
          -h, --help          Show this help
        """;

    /// <summary>Runs <c>pharos pack</c>.</summary>
    public static int Run(IReadOnlyList<string> args, TextWriter stdout, TextWriter stderr)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(stdout);
        ArgumentNullException.ThrowIfNull(stderr);
        try
        {
            PackOptions? options = Parse(args);
            if (options == null)
            {
                stdout.WriteLine(HelpText);
                return PhCliRunner.ExitCodeSuccess;
            }
            return options.Command switch
            {
                "restore" => Restore(options, stdout, stderr),
                "bisect" => Bisect(options, stdout, stderr),
                _ => throw new ArgumentException($"Unknown pack command '{options.Command}'."),
            };
        }
        catch (ArgumentException exception)
        {
            stderr.WriteLine("Error: " + exception.Message);
            stderr.WriteLine();
            stderr.WriteLine(HelpText);
            return PhCliRunner.ExitCodeError;
        }
        catch (Exception exception) when (exception is IOException or HttpRequestException or JsonException or TaskCanceledException)
        {
            stderr.WriteLine("Error: " + exception.Message);
            return PhCliRunner.ExitCodeError;
        }
        catch (Exception exception) when (exception is InvalidOperationException or UnauthorizedAccessException or System.Xml.XmlException or System.ComponentModel.Win32Exception)
        {
            stderr.WriteLine("Error: " + exception.Message);
            return PhCliRunner.ExitCodeError;
        }
    }

    /// <summary>Parses pack arguments. Returns null for help.</summary>
    public static PackOptions? Parse(IReadOnlyList<string> args)
    {
        if (args.Count == 0 || args[0] is "-h" or "--help") return null;
        string command = args[0];
        if (command is not ("restore" or "bisect")) throw new ArgumentException($"Unknown pack command '{command}'.");

        string? pack = null, test = null, project = null, filter = null, cache = null;
        for (int index = 1; index < args.Count; index++)
        {
            string arg = args[index];
            if (arg is "-h" or "--help") return null;
            switch (arg)
            {
                case "--pack": pack = Value(args, ref index, arg); break;
                case "--test": test = Value(args, ref index, arg); break;
                case "--project": project = Value(args, ref index, arg); break;
                case "--filter": filter = Value(args, ref index, arg); break;
                case "--cache": cache = Value(args, ref index, arg); break;
                default: throw new ArgumentException($"Unknown option '{arg}'.");
            }
        }

        if (string.IsNullOrWhiteSpace(pack)) throw new ArgumentException("--pack needs a manifest path.");
        if (command == "restore" && (test != null || project != null || filter != null))
            throw new ArgumentException("--test, --project and --filter are only valid with 'pack bisect'.");
        if (command == "bisect" && string.IsNullOrWhiteSpace(test))
            throw new ArgumentException("'pack bisect' needs --test.");
        return new PackOptions(command, Path.GetFullPath(pack), test, project, filter, cache == null ? null : Path.GetFullPath(cache));
    }

    internal static int Restore(PackOptions options, TextWriter stdout, TextWriter stderr, HttpClient? client = null)
    {
        ModPackDefinition definition = ModPackDefinition.Load(options.PackPath);
        string manifestDirectory = Path.GetDirectoryName(options.PackPath)!;
        foreach (ModPackEntry local in definition.Mods.Where(entry => entry.Path != null))
        {
            string path = Path.GetFullPath(Path.IsPathRooted(local.Path!) ? local.Path! : Path.Combine(manifestDirectory, local.Path!));
            if (!File.Exists(path) && !Directory.Exists(path))
                throw new FileNotFoundException($"Mod pack lists missing local mod path '{local.Path}'.", path);
        }
        ModPackEntry[] remote = definition.Mods.Select((entry, index) => (entry, index))
            .Where(item => item.entry.Path == null)
            .Select(item => item.entry)
            .ToArray();
        if (remote.Length == 0)
        {
            foreach (ResolvedModPackEntry local in ModPackResolver.Resolve(options.PackPath, options.CacheRoot))
                stdout.WriteLine($"Local mod: {local.Path}");
            stdout.WriteLine("Pack has no ModDB entries to restore.");
            return PhCliRunner.ExitCodeSuccess;
        }

        bool ownsClient = client == null;
        client ??= new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
        {
            Timeout = TimeSpan.FromMinutes(2),
        };
        try
        {
            client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("Pharos", "1.0"));
            string cacheRoot = Path.GetFullPath(options.CacheRoot ?? ModPackResolver.GetCacheRoot());
            List<ModPackLockEntry> locked = [];
            for (int index = 0; index < definition.Mods.Count; index++)
            {
                ModPackEntry entry = definition.Mods[index];
                if (entry.Path != null) continue;
                (string fileName, Uri fileUri) = ResolveModDbFile(client, entry.ModDbId!, entry.Version!);
                string tempRoot = Path.Combine(cacheRoot, "pharos", "mods", ".restore");
                Directory.CreateDirectory(tempRoot);
                string temp = Path.Combine(tempRoot, Guid.NewGuid().ToString("N") + ".download");
                string hash;
                try
                {
                    hash = Download(client, fileUri, temp);
                    VerifyModArchive(temp, entry.ModDbId!, entry.Version!);
                    string artifactDirectory = Path.Combine(cacheRoot, "pharos", "mods", hash);
                    Directory.CreateDirectory(artifactDirectory);
                    string artifact = Path.Combine(artifactDirectory, fileName);
                    if (File.Exists(artifact))
                    {
                        string existingHash = HashFile(artifact);
                        if (!string.Equals(existingHash, hash, StringComparison.OrdinalIgnoreCase))
                            throw new InvalidDataException($"Cached file '{artifact}' has changed; remove it and restore again.");
                        File.Delete(temp);
                    }
                    else
                    {
                        try
                        {
                            File.Move(temp, artifact);
                        }
                        catch (IOException) when (File.Exists(artifact))
                        {
                            string existingHash = HashFile(artifact);
                            if (!string.Equals(existingHash, hash, StringComparison.OrdinalIgnoreCase)) throw;
                            File.Delete(temp);
                        }
                    }
                    locked.Add(new ModPackLockEntry(index, entry.ModDbId!, entry.Version!, fileName, hash));
                    stdout.WriteLine($"Restored {entry.ModDbId}@{entry.Version} ({hash[..12]})");
                }
                finally
                {
                    if (File.Exists(temp)) File.Delete(temp);
                }
            }

            byte[] manifest = File.ReadAllBytes(options.PackPath);
            ModPackLock packLock = new()
            {
                ManifestSha256 = Convert.ToHexStringLower(SHA256.HashData(manifest)),
                Mods = locked.AsReadOnly(),
            };
            string lockPath = options.PackPath + ModPackResolver.LockFileSuffix;
            WriteAtomically(lockPath, JsonSerializer.Serialize(packLock, new JsonSerializerOptions(ModPackDefinition.JsonOptions) { WriteIndented = true }) + Environment.NewLine);
            stdout.WriteLine($"Wrote lock file {lockPath}");
            return PhCliRunner.ExitCodeSuccess;
        }
        finally
        {
            if (ownsClient) client.Dispose();
        }
    }

    private static (string FileName, Uri FileUri) ResolveModDbFile(HttpClient client, string modId, string version)
    {
        Uri request = new(s_modDbBase, $"api/v2/mods/install-information?ids={Uri.EscapeDataString(modId + "@" + version)}");
        using HttpResponseMessage response = SendTrustedGet(client, request);
        response.EnsureSuccessStatusCode();
        Uri final = response.RequestMessage?.RequestUri ?? request;
        EnsureModDbUri(final, "API response");
        using Stream stream = response.Content.ReadAsStream();
        using JsonDocument document = JsonDocument.Parse(stream);
        JsonElement root = document.RootElement;
        if (root.TryGetProperty("data", out JsonElement data)) root = data;
        if (!root.TryGetProperty(modId, out JsonElement mod))
        {
            mod = root.EnumerateObject().FirstOrDefault(pair => pair.Name.Equals(modId, StringComparison.OrdinalIgnoreCase)).Value;
        }
        if (mod.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException($"ModDB did not return {modId}@{version}.");
        if (mod.TryGetProperty("errorCode", out JsonElement error))
            throw new InvalidDataException($"ModDB could not resolve {modId}@{version} (error {error}).");
        string fileName = mod.TryGetProperty("fileName", out JsonElement name) ? name.GetString() ?? "" : "";
        string fileUrl = mod.TryGetProperty("fileUrl", out JsonElement url) ? url.GetString() ?? "" : "";
        ValidateRemoteFileName(fileName);
        if (!Uri.TryCreate(s_modDbBase, fileUrl, out Uri? fileUri))
            throw new InvalidDataException($"ModDB returned an invalid download URI for {modId}@{version}.");
        EnsureModDbUri(fileUri, "download URI");
        return (fileName, fileUri);
    }

    private static string Download(HttpClient client, Uri uri, string destination)
    {
        using HttpResponseMessage response = SendTrustedGet(client, uri, HttpCompletionOption.ResponseHeadersRead);
        response.EnsureSuccessStatusCode();
        Uri final = response.RequestMessage?.RequestUri ?? uri;
        EnsureModDbUri(final, "download redirect");
        if (response.Content.Headers.ContentLength is > MaximumArtifactBytes)
            throw new InvalidDataException($"ModDB artifact exceeds the {MaximumArtifactBytes / (1024 * 1024)} MB limit.");

        using Stream input = response.Content.ReadAsStream();
        using FileStream output = new(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, FileOptions.SequentialScan);
        using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        byte[] buffer = new byte[81920];
        long total = 0;
        int read;
        while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
        {
            total += read;
            if (total > MaximumArtifactBytes) throw new InvalidDataException("ModDB artifact exceeds the 512 MB limit.");
            output.Write(buffer, 0, read);
            hash.AppendData(buffer, 0, read);
        }
        output.Flush(flushToDisk: true);
        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }

    private static void VerifyModArchive(string archivePath, string expectedModId, string expectedVersion)
    {
        using FileStream file = File.OpenRead(archivePath);
        using ZipArchive archive = new(file, ZipArchiveMode.Read, leaveOpen: false);
        ZipArchiveEntry[] metadataEntries = archive.Entries.Where(entry =>
            entry.FullName.Equals("modinfo.json", StringComparison.OrdinalIgnoreCase)).ToArray();
        if (metadataEntries.Length > 1) throw new InvalidDataException($"ModDB file for {expectedModId}@{expectedVersion} has multiple root modinfo.json entries.");
        ZipArchiveEntry? modInfoEntry = metadataEntries.FirstOrDefault();
        if (modInfoEntry == null) throw new InvalidDataException($"ModDB file for {expectedModId}@{expectedVersion} has no root modinfo.json.");
        if (modInfoEntry.Length > 1024 * 1024) throw new InvalidDataException("ModDB modinfo.json exceeds the 1 MB limit.");
        using Stream stream = modInfoEntry.Open();
        using JsonDocument document = JsonDocument.Parse(stream);
        JsonElement info = document.RootElement;
        string? modId = info.TryGetProperty("modid", out JsonElement id) ? id.GetString() : null;
        string? version = info.TryGetProperty("version", out JsonElement value) ? value.GetString() : null;
        if (!string.Equals(modId, expectedModId, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(version, expectedVersion, StringComparison.Ordinal))
            throw new InvalidDataException($"ModDB archive identifies itself as {modId ?? "(no modid)"}@{version ?? "(no version)"}, not {expectedModId}@{expectedVersion}.");
    }

    private static void EnsureModDbUri(Uri uri, string source)
    {
        if (!uri.IsAbsoluteUri || uri.Scheme != Uri.UriSchemeHttps
            || !s_trustedModDbHosts.Contains(uri.Host) || !uri.IsDefaultPort || !string.IsNullOrEmpty(uri.UserInfo))
            throw new InvalidDataException($"ModDB returned an untrusted {source}; only HTTPS URLs on {string.Join(" or ", s_trustedModDbHosts.Order(StringComparer.Ordinal))} are accepted.");
    }

    private static HttpResponseMessage SendTrustedGet(
        HttpClient client,
        Uri uri,
        HttpCompletionOption completionOption = HttpCompletionOption.ResponseContentRead)
    {
        Uri current = uri;
        for (int redirects = 0; redirects <= 5; redirects++)
        {
            EnsureModDbUri(current, "request URI");
            using HttpRequestMessage request = new(HttpMethod.Get, current);
            HttpResponseMessage response = client.SendAsync(request, completionOption).GetAwaiter().GetResult();
            if ((int)response.StatusCode is not (301 or 302 or 303 or 307 or 308)) return response;

            Uri? location = response.Headers.Location;
            response.Dispose();
            if (location == null)
                throw new InvalidDataException("ModDB returned a redirect without a Location header.");
            current = new Uri(current, location);
            EnsureModDbUri(current, "redirect URI");
        }
        throw new InvalidDataException("ModDB returned too many redirects.");
    }

    private static void ValidateRemoteFileName(string fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName) || fileName != Path.GetFileName(fileName)
            || fileName.Contains('/') || fileName.Contains('\\') || fileName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            throw new InvalidDataException("ModDB returned an invalid artifact file name.");
    }

    private static string HashFile(string path)
    {
        using FileStream file = File.OpenRead(path);
        return Convert.ToHexStringLower(SHA256.HashData(file));
    }

    private static void WriteAtomically(string path, string contents)
    {
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temp, contents);
            File.Move(temp, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
        }
    }

    private static int Bisect(PackOptions options, TextWriter stdout, TextWriter stderr)
    {
        string project = ResolveProject(options.ProjectPath);
        string cacheRoot = options.CacheRoot ?? ModPackResolver.GetCacheRoot();
        ResolvedModPackEntry[] pack = ModPackResolver.Resolve(options.PackPath, cacheRoot).ToArray();
        if (pack.Length < 2)
        {
            stderr.WriteLine("Error: pack bisect needs at least two mods.");
            return PhCliRunner.ExitCodeError;
        }

        Dictionary<string, PackMod> byId = [];
        List<PackMod> mods = [];
        foreach (ResolvedModPackEntry entry in pack)
        {
            PackMod mod = ReadMod(entry);
            if (!byId.TryAdd(mod.Id, mod))
                throw new InvalidDataException($"Pack contains more than one mod with ID '{mod.Id}'.");
            mods.Add(mod);
        }

        string artifactRoot = Path.Combine(Directory.GetCurrentDirectory(), "pharos-artifacts", "pack-bisect-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture) + "-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(artifactRoot);
        stdout.WriteLine($"Bisecting {mods.Count} mods for '{options.Test}' in {project}");
        stdout.WriteLine($"Run artifacts: {artifactRoot}");
        RunDotnetBuild(project, stdout, artifactRoot);

        int runNumber = 0;
        bool Run(IReadOnlyList<PackMod> subset)
        {
            runNumber++;
            string manifest = Path.Combine(artifactRoot, $"subset-{runNumber:D3}.json");
            string results = Path.Combine(artifactRoot, $"results-{runNumber:D3}");
            Directory.CreateDirectory(results);
            ModPackDefinition subsetPack = new()
            {
                Mods = subset.Select(mod => new ModPackEntry { Path = mod.Path }).ToArray(),
            };
            File.WriteAllText(manifest, JsonSerializer.Serialize(subsetPack, ModPackDefinition.JsonOptions));
            string filter = $"FullyQualifiedName~{options.Test}";
            if (!string.IsNullOrWhiteSpace(options.Filter)) filter = $"({options.Filter})&({filter})";
            string trx = $"bisect-{runNumber:D3}.trx";
            ProcessStartInfo start = new("dotnet")
            {
                WorkingDirectory = Path.GetDirectoryName(project)!,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
            };
            start.ArgumentList.Add("test");
            start.ArgumentList.Add(project);
            start.ArgumentList.Add("--configuration");
            start.ArgumentList.Add("Release");
            start.ArgumentList.Add("--no-restore");
            start.ArgumentList.Add("--no-build");
            start.ArgumentList.Add("--filter");
            start.ArgumentList.Add(filter);
            start.ArgumentList.Add("--logger");
            start.ArgumentList.Add($"trx;LogFileName={trx}");
            start.ArgumentList.Add("--results-directory");
            start.ArgumentList.Add(results);
            start.Environment[ScenarioAttributes.PackOverrideVariable] = manifest;
            start.Environment[ModPackResolver.CacheEnvironmentVariable] = cacheRoot;

            using Process process = Process.Start(start) ?? throw new InvalidOperationException("Could not start dotnet test.");
            Task<string> output = process.StandardOutput.ReadToEndAsync();
            Task<string> error = process.StandardError.ReadToEndAsync();
            process.WaitForExit();
            string log = output.GetAwaiter().GetResult() + error.GetAwaiter().GetResult();
            File.WriteAllText(Path.Combine(artifactRoot, $"run-{runNumber:D3}.log"), log);
            if (process.ExitCode != 0 && !Directory.EnumerateFiles(results, "*.trx").Any())
                throw new InvalidOperationException($"The test runner failed before producing results for subset {runNumber}. See {Path.Combine(artifactRoot, $"run-{runNumber:D3}.log")}.");
            string trxPath = Directory.EnumerateFiles(results, "*.trx").FirstOrDefault()
                ?? throw new InvalidOperationException($"The test runner produced no TRX result for subset {runNumber}.");
            XDocument document = XDocument.Load(trxPath);
            XElement counters = document.Descendants().FirstOrDefault(element => element.Name.LocalName == "Counters")
                ?? throw new InvalidDataException($"TRX result '{trxPath}' has no test counters.");
            int executed = (int?)counters.Attribute("executed") ?? 0;
            int failed = (int?)counters.Attribute("failed") ?? 0;
            if (executed != 1)
                throw new InvalidOperationException($"Filter '{filter}' selected {executed} tests; bisect requires exactly one. See {trxPath}.");
            bool passed = failed == 0 && process.ExitCode == 0;
            stdout.WriteLine($"  Run {runNumber}: {(passed ? "PASS" : "FAIL")} with {subset.Count} mods [{string.Join(", ", subset.Select(mod => mod.Id))}]");
            return passed;
        }

        List<PackMod> current = mods;
        if (Run(current))
        {
            stdout.WriteLine("The test passes with the full pack; there is no failing subset to isolate.");
            return PhCliRunner.ExitCodeSuccess;
        }

        int partitions = 2;
        while (current.Count >= 2)
        {
            List<List<PackMod>> chunks = Split(current, Math.Min(partitions, current.Count));
            bool reduced = false;
            foreach (List<PackMod> chunk in chunks)
            {
                List<PackMod> candidate = DependencyClosure(current.Except(chunk).ToList());
                if (candidate.Count == current.Count || Run(candidate)) continue;
                current = candidate;
                partitions = Math.Max(partitions - 1, 2);
                reduced = true;
                break;
            }
            if (reduced) continue;

            foreach (List<PackMod> chunk in chunks)
            {
                List<PackMod> candidate = DependencyClosure(chunk);
                if (candidate.Count == current.Count || Run(candidate)) continue;
                current = candidate;
                partitions = Math.Max(partitions - 1, 2);
                reduced = true;
                break;
            }
            if (reduced) continue;
            if (partitions >= current.Count) break;
            partitions = Math.Min(current.Count, partitions * 2);
        }

        // Reconfirm the reported subset and its one-mod reductions. This makes the result a
        // reproducible 1-minimal failure under the test's dependency closure.
        if (Run(current)) throw new InvalidOperationException("The candidate subset passed during confirmation; the test result was not reproducible.");
        bool simplified;
        do
        {
            simplified = false;
            foreach (PackMod mod in current.ToArray())
            {
                List<PackMod> candidate = DependencyClosure(current.Where(item => item != mod).ToList());
                if (candidate.Count == current.Count || Run(candidate)) continue;
                current = candidate;
                simplified = true;
                break;
            }
        }
        while (simplified);
        stdout.WriteLine($"1-minimal failing subset found ({current.Count} mod(s)): {string.Join(", ", current.Select(mod => mod.Id))}");
        stdout.WriteLine($"Artifacts: {artifactRoot}");
        return PhCliRunner.ExitCodeSuccess;

        List<PackMod> DependencyClosure(List<PackMod> selected)
        {
            HashSet<string> included = selected.Select(mod => mod.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
            Queue<PackMod> queue = new(selected);
            while (queue.TryDequeue(out PackMod? mod))
            {
                foreach (string dependency in mod.Dependencies)
                {
                    if (!byId.TryGetValue(dependency, out PackMod? required) || !included.Add(required.Id)) continue;
                    queue.Enqueue(required);
                }
            }
            return mods.Where(mod => included.Contains(mod.Id)).ToList();
        }
    }

    private static void RunDotnetBuild(string project, TextWriter stdout, string artifacts)
    {
        ProcessStartInfo start = new("dotnet")
        {
            WorkingDirectory = Path.GetDirectoryName(project)!,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        start.ArgumentList.Add("build");
        start.ArgumentList.Add(project);
        start.ArgumentList.Add("--configuration");
        start.ArgumentList.Add("Release");
        using Process process = Process.Start(start) ?? throw new InvalidOperationException("Could not start dotnet build.");
        Task<string> output = process.StandardOutput.ReadToEndAsync();
        Task<string> error = process.StandardError.ReadToEndAsync();
        process.WaitForExit();
        string log = output.GetAwaiter().GetResult() + error.GetAwaiter().GetResult();
        File.WriteAllText(Path.Combine(artifacts, "build.log"), log);
        if (process.ExitCode != 0) throw new InvalidOperationException($"Building '{project}' failed. See {Path.Combine(artifacts, "build.log")}.");
        stdout.WriteLine("Built the test project once before bisecting.");
    }

    private static string ResolveProject(string? path)
    {
        if (path != null)
        {
            string full = Path.GetFullPath(path);
            if (Directory.Exists(full))
            {
                string[] projects = Directory.GetFiles(full, "*.csproj", SearchOption.TopDirectoryOnly);
                if (projects.Length == 1) return projects[0];
                throw new ArgumentException($"Project directory '{full}' must contain exactly one .csproj file.");
            }
            if (File.Exists(full) && Path.GetExtension(full).Equals(".csproj", StringComparison.OrdinalIgnoreCase)) return full;
            throw new FileNotFoundException($"Test project '{path}' does not exist.", full);
        }

        string[] inCurrentDirectory = Directory.GetFiles(Directory.GetCurrentDirectory(), "*.csproj", SearchOption.TopDirectoryOnly);
        if (inCurrentDirectory.Length == 1) return inCurrentDirectory[0];
        throw new ArgumentException("Could not choose a test project in the current directory; pass --project <path-to-csproj>.");
    }

    private static List<List<PackMod>> Split(List<PackMod> mods, int pieces)
    {
        List<List<PackMod>> chunks = [];
        int chunkSize = (mods.Count + pieces - 1) / pieces;
        for (int start = 0; start < mods.Count; start += chunkSize)
            chunks.Add(mods.Skip(start).Take(chunkSize).ToList());
        return chunks;
    }

    private static PackMod ReadMod(ResolvedModPackEntry entry)
    {
        string? json = null;
        if (Directory.Exists(entry.Path))
        {
            string path = Path.Combine(entry.Path, "modinfo.json");
            if (File.Exists(path)) json = File.ReadAllText(path);
        }
        else if (Path.GetExtension(entry.Path).Equals(".zip", StringComparison.OrdinalIgnoreCase))
        {
            using FileStream file = File.OpenRead(entry.Path);
            using ZipArchive archive = new(file, ZipArchiveMode.Read);
            ZipArchiveEntry? metadata = archive.Entries.FirstOrDefault(item => item.FullName.Equals("modinfo.json", StringComparison.OrdinalIgnoreCase));
            if (metadata != null)
            {
                using Stream stream = metadata.Open();
                using StreamReader reader = new(stream);
                json = reader.ReadToEnd();
            }
        }
        else if (Path.GetExtension(entry.Path).Equals(".dll", StringComparison.OrdinalIgnoreCase))
        {
            string metadataPath = Path.Combine(Path.GetDirectoryName(entry.Path)!, "modinfo.json");
            if (File.Exists(metadataPath)) json = File.ReadAllText(metadataPath);
        }
        string id = entry.ModDbId ?? Path.GetFileNameWithoutExtension(entry.Path);
        List<string> dependencies = [];
        if (json == null)
            throw new InvalidDataException($"Could not inspect modinfo.json for '{entry.Path}'; pack bisect needs mod metadata to preserve dependency closure.");
        if (json != null)
        {
            using JsonDocument info = JsonDocument.Parse(json);
            JsonElement root = info.RootElement;
            if (entry.ModDbId == null && root.TryGetProperty("modid", out JsonElement modId) && modId.GetString() is { Length: > 0 } value) id = value;
            if (root.TryGetProperty("dependencies", out JsonElement required) && required.ValueKind == JsonValueKind.Object)
            {
                dependencies.AddRange(required.EnumerateObject().Select(property => property.Name));
            }
        }
        if (string.IsNullOrWhiteSpace(id)) throw new InvalidDataException($"Could not identify mod '{entry.Path}' for bisect dependency closure.");
        return new PackMod(entry.Index, id, entry.Path, dependencies);
    }

    private sealed record PackMod(int Index, string Id, string Path, IReadOnlyList<string> Dependencies);

    private static string Value(IReadOnlyList<string> args, ref int index, string option)
    {
        if (index + 1 >= args.Count || args[index + 1].StartsWith("--", StringComparison.Ordinal))
            throw new ArgumentException($"{option} needs a value.");
        return args[++index];
    }
}

/// <summary>Parsed arguments for a mod pack command.</summary>
internal sealed record PackOptions(string Command, string PackPath, string? Test, string? ProjectPath, string? Filter, string? CacheRoot);
