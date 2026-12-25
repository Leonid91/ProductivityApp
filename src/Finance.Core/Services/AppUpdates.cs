using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ProductivityApp.Finance.Services;

/// <summary>Why an update could not be checked, downloaded or installed, in the person's words.</summary>
public sealed class UpdateException(string message, Exception? inner = null) : InvalidOperationException(message, inner);

/// <summary>A file of a published version, beside the update file: its name, its size in bytes and its SHA-256 (hexadecimal).</summary>
public sealed record UpdateFile(string Name, long Size, string Sha256);

/// <summary>
/// The update file (release/latest.json): the version published and its file for each system, signed with the key of the
/// computer the versions are made on. The app holds the other half of that key, and refuses a file signed with any other.
/// </summary>
public sealed partial class UpdateManifest
{
    public required Version Version { get; init; }

    /// <summary>By system: windows-x64, macos-arm64, macos-x64, linux-x64, linux-arm64, linux-x64-deb, linux-arm64-deb.</summary>
    public required IReadOnlyDictionary<string, UpdateFile> Files { get; init; }

    /// <summary>Reads the update file; one that is not whole, or not signed with the key, is refused.</summary>
    public static UpdateManifest Read(byte[] json, string publicKey)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            var files = root.GetProperty("files").EnumerateObject().ToDictionary(f => f.Name, f => new UpdateFile(
                f.Value.GetProperty("name").GetString() ?? "", f.Value.GetProperty("size").GetInt64(), f.Value.GetProperty("sha256").GetString() ?? ""));
            var manifest = new UpdateManifest { Version = ParseVersion(root.GetProperty("version").GetString() ?? ""), Files = files };
            using var key = ECDsa.Create();
            key.ImportFromPem(publicKey);
            if (!key.VerifyData(manifest.Signed(), Convert.FromBase64String(root.GetProperty("signature").GetString() ?? ""), HashAlgorithmName.SHA256))
                throw new UpdateException("The update was refused: it is not signed by the author of the app.");
            if (files.Values.Any(f => !FileName().IsMatch(f.Name) || f.Size <= 0)) throw new FormatException("A file of the update has no valid name or size.");
            return manifest;
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or FormatException or CryptographicException or ArgumentException
            || e is InvalidOperationException and not UpdateException)
        {
            throw new UpdateException("The information about the latest version cannot be read.", e);
        }
    }

    /// <summary>The text of the update file, signed with the private key.</summary>
    public string Write(string privateKey)
    {
        using var key = ECDsa.Create();
        key.ImportFromPem(privateKey);
        var signature = Convert.ToBase64String(key.SignData(Signed(), HashAlgorithmName.SHA256));
        var lines = Files.OrderBy(f => f.Key, StringComparer.Ordinal).Select(f =>
            $"    \"{f.Key}\": {{ \"name\": \"{f.Value.Name}\", \"size\": {f.Value.Size.ToString(CultureInfo.InvariantCulture)}, \"sha256\": \"{f.Value.Sha256}\" }}");
        return $"{{\n  \"version\": \"{Version.ToString(3)}\",\n  \"files\": {{\n{string.Join(",\n", lines)}\n  }},\n  \"signature\": \"{signature}\"\n}}\n";
    }

    /// <summary>What the signature covers: the version, and every file with its size and content.</summary>
    private byte[] Signed() => Encoding.UTF8.GetBytes("ProductivityApp update\n" + Version.ToString(3) + "\n" + string.Concat(
        Files.OrderBy(f => f.Key, StringComparer.Ordinal).Select(f => $"{f.Key} {f.Value.Name} {f.Value.Size.ToString(CultureInfo.InvariantCulture)} {f.Value.Sha256}\n")));

    /// <summary>A version as three numbers ("0.2.0"), whatever its parts beyond.</summary>
    public static Version ParseVersion(string text) => ThreeParts(Version.Parse(text));

    public static Version ThreeParts(Version v) => new(v.Major, v.Minor, Math.Max(v.Build, 0));

    /// <summary>A plain file name: never a path.</summary>
    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9._-]{0,120}$")]
    private static partial Regex FileName();
}

/// <summary>What a check found: the version in use, the latest one, whether it is newer, and the size of its download.</summary>
public sealed record UpdateStatus(string Current, string Latest, bool Available, long Size);

/// <summary>
/// The latest published version of the app: compared with the one in use, and its file for this system downloaded and
/// checked (size and content) against the signed update file.
/// </summary>
public sealed class AppUpdates(string address, string publicKey, Version current, string system, Func<HttpClient>? web = null)
{
    private const int MaxManifestBytes = 64 * 1024;
    /// <summary>A download that receives nothing for this long has failed (the small update file: as a whole).</summary>
    private static readonly TimeSpan Stalled = TimeSpan.FromSeconds(60);

    private readonly Version _current = UpdateManifest.ThreeParts(current);

    /// <summary>Raised while downloading: bytes received and expected, each time one more hundredth has come.</summary>
    public event Action<long, long>? Progress;

    public async Task<UpdateStatus> CheckAsync(CancellationToken ct = default)
    {
        using var client = Client();
        var manifest = await ManifestAsync(client, ct).ConfigureAwait(false);
        return new UpdateStatus(_current.ToString(3), manifest.Version.ToString(3), manifest.Version > _current, manifest.Files.GetValueOrDefault(system)?.Size ?? 0);
    }

    /// <summary>Downloads the latest version's file for this system into a folder; gives its path and its version.</summary>
    public async Task<(string Path, Version Version)> DownloadAsync(string folder, CancellationToken ct = default)
    {
        using var client = Client();
        var manifest = await ManifestAsync(client, ct).ConfigureAwait(false);
        if (manifest.Version <= _current) throw new UpdateException("The latest version is already installed.");
        if (!manifest.Files.TryGetValue(system, out var file)) throw new UpdateException("The new version has no file for this system.");
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, file.Name);
        try
        {
            await FetchAsync(client, new Uri(new Uri(address), file.Name), file, path, ct).ConfigureAwait(false);
            return (path, manifest.Version);
        }
        catch (Exception e)
        {
            File.Delete(path);
            if (Explained(e, ct) is { } why) throw why;
            throw;
        }
    }

    private async Task FetchAsync(HttpClient client, Uri from, UpdateFile file, string path, CancellationToken ct)
    {
        using var stalled = CancellationTokenSource.CreateLinkedTokenSource(ct);
        stalled.CancelAfter(Stalled);
        using var response = await client.GetAsync(from, HttpCompletionOption.ResponseHeadersRead, stalled.Token).ConfigureAwait(false);
        Accept(response);
        await using var source = await response.Content.ReadAsStreamAsync(stalled.Token).ConfigureAwait(false);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        await using (var target = File.Create(path))
        {
            var buffer = new byte[128 * 1024];
            long received = 0, told = -1;
            int read;
            while ((read = await source.ReadAsync(buffer, stalled.Token).ConfigureAwait(false)) > 0)
            {
                stalled.CancelAfter(Stalled);
                received += read;
                if (received > file.Size) break;
                hash.AppendData(buffer, 0, read);
                await target.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                if (received * 100 / file.Size is var hundredth && hundredth != told)
                {
                    told = hundredth;
                    Progress?.Invoke(received, file.Size);
                }
            }
        }
        if (!string.Equals(Convert.ToHexString(hash.GetHashAndReset()), file.Sha256, StringComparison.OrdinalIgnoreCase))
            throw new UpdateException("The downloaded file is not the one published. Nothing was installed. Try again in a few minutes.");
    }

    private async Task<UpdateManifest> ManifestAsync(HttpClient client, CancellationToken ct)
    {
        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(Stalled);
            using var response = await client.GetAsync(address, limit.Token).ConfigureAwait(false);
            Accept(response);
            return UpdateManifest.Read(await response.Content.ReadAsByteArrayAsync(limit.Token).ConfigureAwait(false), publicKey);
        }
        catch (Exception e) when (Explained(e, ct) is not null) { throw Explained(e, ct)!; }
    }

    private HttpClient Client()
    {
        var client = web?.Invoke() ?? new HttpClient();
        client.Timeout = Timeout.InfiniteTimeSpan;
        client.DefaultRequestHeaders.UserAgent.ParseAdd("ProductivityApp/1.0");
        client.DefaultRequestHeaders.CacheControl = new() { NoCache = true };
        return client;
    }

    private static void Accept(HttpResponseMessage response)
    {
        if (response.StatusCode == HttpStatusCode.NotFound) throw new UpdateException("No published version was found (404).");
        if (!response.IsSuccessStatusCode) throw new UpdateException($"The server answered with an error ({(int)response.StatusCode}).");
    }

    /// <summary>A failure of the network, in the person's words (null for any other, and when the person cancelled).</summary>
    private static UpdateException? Explained(Exception e, CancellationToken ct) => e switch
    {
        OperationCanceledException when !ct.IsCancellationRequested => new UpdateException("The server took too long to answer.", e),
        HttpRequestException or HttpIOException => new UpdateException("The server could not be reached. Check the connection to the Internet.", e),
        _ => null,
    };
}
