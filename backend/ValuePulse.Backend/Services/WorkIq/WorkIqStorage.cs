using Amazon;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using Azure.Storage;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;

namespace ValuePulse.Backend.API.Services.WorkIq;

/// <summary>Object store for Work IQ file bytes. One implementation per destination (local disk, Azure Blob, Amazon S3).</summary>
public interface IWorkIqBlobStore
{
    string Provider { get; }
    Task PutAsync(string key, Stream content, string? contentType, CancellationToken ct);
    /// <summary>
    /// A write labelled with who made it (company, file, version, the person's id and email, the file's name): the bucket
    /// itself shows who created what, as object metadata, even though keys are ids (renames and moves never move objects).
    /// Stores without metadata support ignore the labels.
    /// </summary>
    Task PutAsync(string key, Stream content, string? contentType, IReadOnlyDictionary<string, string>? metadata, CancellationToken ct) =>
        PutAsync(key, content, contentType, ct);
    Task<Stream> GetAsync(string key, CancellationToken ct);
    /// <summary>
    /// The object as a stream that can seek, so HTTP range requests work. Local files and GCS (buffered) already can;
    /// stores whose network stream cannot override this with ranged reads.
    /// </summary>
    Task<Stream> OpenSeekableAsync(string key, CancellationToken ct) => GetAsync(key, ct);
    Task DeleteAsync(string key, CancellationToken ct);
    Task CopyAsync(string fromKey, string toKey, CancellationToken ct);
    /// <summary>Writes, reads back and deletes a small probe object; throws with the provider's message on failure.</summary>
    async Task TestAsync(CancellationToken ct)
    {
        var key = $"_valuepulse-probe/{Guid.NewGuid():N}.txt";
        var bytes = System.Text.Encoding.UTF8.GetBytes("valuepulse work iq connection test");
        await PutAsync(key, new MemoryStream(bytes), "text/plain", ct);
        await using (var s = await GetAsync(key, ct))
        {
            using var ms = new MemoryStream(); await s.CopyToAsync(ms, ct);
            if (!ms.ToArray().SequenceEqual(bytes)) throw new InvalidOperationException("Read-back did not match what was written.");
        }
        await DeleteAsync(key, ct);
    }
}

/// <summary>Development default: files under a folder on the server.</summary>
public sealed class LocalWorkIqBlobStore : IWorkIqBlobStore
{
    private readonly string _root;
    public LocalWorkIqBlobStore(string root) { _root = Path.GetFullPath(root); Directory.CreateDirectory(_root); }
    public string Provider => "local";
    private string PathOf(string key)
    {
        var full = Path.GetFullPath(Path.Combine(_root, key.Replace('/', Path.DirectorySeparatorChar)));
        if (!full.StartsWith(_root + Path.DirectorySeparatorChar, StringComparison.Ordinal)) throw new ArgumentException("Invalid storage key.");
        return full;
    }
    public async Task PutAsync(string key, Stream content, string? contentType, CancellationToken ct)
    {
        var p = PathOf(key); Directory.CreateDirectory(Path.GetDirectoryName(p)!);
        var tmp = p + ".tmp";
        await using (var f = File.Create(tmp)) await content.CopyToAsync(f, ct);
        File.Move(tmp, p, overwrite: true);
    }
    public Task<Stream> GetAsync(string key, CancellationToken ct) => Task.FromResult<Stream>(File.OpenRead(PathOf(key)));
    public Task DeleteAsync(string key, CancellationToken ct) { var p = PathOf(key); if (File.Exists(p)) File.Delete(p); return Task.CompletedTask; }
    public Task CopyAsync(string fromKey, string toKey, CancellationToken ct)
    {
        var to = PathOf(toKey); Directory.CreateDirectory(Path.GetDirectoryName(to)!);
        File.Copy(PathOf(fromKey), to, overwrite: true); return Task.CompletedTask;
    }
}

/// <summary>Azure Blob Storage: a connection string, an account name and key, or a container URL with a SAS token.</summary>
public sealed class AzureWorkIqBlobStore : IWorkIqBlobStore
{
    private readonly BlobContainerClient _container;
    private readonly string _prefix;
    public AzureWorkIqBlobStore(IReadOnlyDictionary<string, string?> s)
    {
        string? Get(string k) => s.TryGetValue(k, out var v) && !string.IsNullOrWhiteSpace(v) ? v.Trim() : null;
        var container = Get("container") ?? throw new ArgumentException("Container is required.");
        _prefix = WorkIqStorageKeys.NormalizePrefix(Get("prefix"));
        if (Get("connectionString") is { } cs) _container = new BlobContainerClient(cs, container);
        else if (Get("accountName") is { } name && Get("accountKey") is { } key)
            _container = new BlobContainerClient(new Uri($"https://{name}.blob.core.windows.net/{container}"), new StorageSharedKeyCredential(name, key));
        else if (Get("sasUrl") is { } sas) _container = new BlobContainerClient(new Uri(sas));
        else throw new ArgumentException("Give a connection string, an account name and key, or a container SAS URL.");
    }
    public string Provider => "azure";
    public Task PutAsync(string key, Stream content, string? contentType, CancellationToken ct) => PutAsync(key, content, contentType, null, ct);
    public async Task PutAsync(string key, Stream content, string? contentType, IReadOnlyDictionary<string, string>? metadata, CancellationToken ct) =>
        await _container.GetBlobClient(_prefix + key).UploadAsync(content, new BlobUploadOptions
        {
            HttpHeaders = new BlobHttpHeaders { ContentType = contentType ?? "application/octet-stream" },
            // Azure metadata names are C# identifiers (no hyphens) and values ASCII
            Metadata = metadata?.ToDictionary(kv => kv.Key.Replace('-', '_'), kv => WorkIqStorageKeys.Ascii(kv.Value)),
        }, ct);
    public async Task<Stream> GetAsync(string key, CancellationToken ct) =>
        (await _container.GetBlobClient(_prefix + key).DownloadStreamingAsync(cancellationToken: ct)).Value.Content;
    public async Task<Stream> OpenSeekableAsync(string key, CancellationToken ct)
    {
        var blob = _container.GetBlobClient(_prefix + key);
        var length = (await blob.GetPropertiesAsync(cancellationToken: ct)).Value.ContentLength;
        return new WorkIqRangeStream(length, async (from, count, token) =>
            (await blob.DownloadStreamingAsync(new BlobDownloadOptions { Range = new Azure.HttpRange(from, count) }, token)).Value.Content);
    }
    public async Task DeleteAsync(string key, CancellationToken ct) =>
        await _container.GetBlobClient(_prefix + key).DeleteIfExistsAsync(cancellationToken: ct);
    public async Task CopyAsync(string fromKey, string toKey, CancellationToken ct)
    {
        await using var s = await GetAsync(fromKey, ct);
        await PutAsync(toKey, s, null, ct);
    }
}

/// <summary>Amazon S3, or an S3-compatible service through a custom service URL (MinIO, Cloudflare R2, Wasabi).</summary>
public sealed class S3WorkIqBlobStore : IWorkIqBlobStore, IDisposable
{
    private readonly AmazonS3Client _client;
    private readonly string _bucket, _prefix;
    public S3WorkIqBlobStore(IReadOnlyDictionary<string, string?> s)
    {
        string? Get(string k) => s.TryGetValue(k, out var v) && !string.IsNullOrWhiteSpace(v) ? v.Trim() : null;
        _bucket = Get("bucket") ?? throw new ArgumentException("Bucket is required.");
        _prefix = WorkIqStorageKeys.NormalizePrefix(Get("prefix"));
        var config = new AmazonS3Config();
        if (Get("serviceUrl") is { } url) { config.ServiceURL = url; config.ForcePathStyle = Get("forcePathStyle") != "false"; }
        else config.RegionEndpoint = RegionEndpoint.GetBySystemName(Get("region") ?? throw new ArgumentException("Region is required."));
        if (Get("region") is { } region && Get("serviceUrl") != null) config.AuthenticationRegion = region;
        _client = Get("accessKeyId") is { } id && Get("secretAccessKey") is { } secret
            ? new AmazonS3Client(new BasicAWSCredentials(id, secret), config)
            : new AmazonS3Client(config); // instance role / environment credentials
    }
    public string Provider => "s3";
    public Task PutAsync(string key, Stream content, string? contentType, CancellationToken ct) => PutAsync(key, content, contentType, null, ct);
    public async Task PutAsync(string key, Stream content, string? contentType, IReadOnlyDictionary<string, string>? metadata, CancellationToken ct)
    {
        // S3 needs a length: buffer non-seekable streams
        Stream body = content;
        if (!content.CanSeek) { var ms = new MemoryStream(); await content.CopyToAsync(ms, ct); ms.Position = 0; body = ms; }
        var request = new PutObjectRequest
        { BucketName = _bucket, Key = _prefix + key, InputStream = body, ContentType = contentType ?? "application/octet-stream", AutoCloseStream = false };
        // x-amz-meta-*: ASCII only (names are URL-encoded)
        foreach (var (k, v) in metadata ?? new Dictionary<string, string>()) request.Metadata.Add(k, WorkIqStorageKeys.Ascii(v));
        await _client.PutObjectAsync(request, ct);
    }
    public async Task<Stream> GetAsync(string key, CancellationToken ct) =>
        (await _client.GetObjectAsync(_bucket, _prefix + key, ct)).ResponseStream;
    public async Task<Stream> OpenSeekableAsync(string key, CancellationToken ct)
    {
        var length = (await _client.GetObjectMetadataAsync(_bucket, _prefix + key, ct)).ContentLength;
        return new WorkIqRangeStream(length, async (from, count, token) =>
            (await _client.GetObjectAsync(new GetObjectRequest
            { BucketName = _bucket, Key = _prefix + key, ByteRange = new ByteRange(from, from + count - 1) }, token)).ResponseStream);
    }
    public async Task DeleteAsync(string key, CancellationToken ct) =>
        await _client.DeleteObjectAsync(_bucket, _prefix + key, ct);
    public async Task CopyAsync(string fromKey, string toKey, CancellationToken ct) =>
        await _client.CopyObjectAsync(_bucket, _prefix + fromKey, _bucket, _prefix + toKey, ct);
    public void Dispose() => _client.Dispose();
}

/// <summary>
/// Google Cloud Storage with a service account key (the JSON Google issues): objects in a bucket under the prefix, written
/// with their creator's labels as object metadata.
/// </summary>
public sealed class GcsWorkIqBlobStore : IWorkIqBlobStore, IDisposable
{
    private readonly Google.Cloud.Storage.V1.StorageClient _client;
    private readonly string _bucket, _prefix;
    /// <param name="endpoint">a GCS-compatible endpoint (the fake-gcs-server emulator for local development): no credentials</param>
    public GcsWorkIqBlobStore(string bucket, string? prefix, string serviceAccountJson, string? endpoint = null)
    {
        _bucket = string.IsNullOrWhiteSpace(bucket) ? throw new ArgumentException("Bucket is required.") : bucket.Trim();
        _prefix = WorkIqStorageKeys.NormalizePrefix(prefix);
        if (!string.IsNullOrWhiteSpace(endpoint))
        {
            _client = new Google.Cloud.Storage.V1.StorageClientBuilder
            {
                BaseUri = endpoint.TrimEnd('/') + "/storage/v1/",
                UnauthenticatedAccess = true,
            }.Build();
            return;
        }
        if (string.IsNullOrWhiteSpace(serviceAccountJson)) throw new ArgumentException("A service account key is required.");
#pragma warning disable CS0618 // same loader as the BigQuery connector
        var credential = Google.Apis.Auth.OAuth2.GoogleCredential.FromJson(serviceAccountJson)
            .CreateScoped(Google.Apis.Storage.v1.StorageService.Scope.DevstorageReadWrite);
#pragma warning restore CS0618
        _client = Google.Cloud.Storage.V1.StorageClient.Create(credential);
    }
    public string Provider => "gcs";
    public Task PutAsync(string key, Stream content, string? contentType, CancellationToken ct) => PutAsync(key, content, contentType, null, ct);
    public async Task PutAsync(string key, Stream content, string? contentType, IReadOnlyDictionary<string, string>? metadata, CancellationToken ct)
    {
        var obj = new Google.Apis.Storage.v1.Data.Object
        {
            Bucket = _bucket,
            Name = _prefix + key,
            ContentType = contentType ?? "application/octet-stream",
            Metadata = metadata?.ToDictionary(kv => kv.Key, kv => kv.Value),
        };
        await _client.UploadObjectAsync(obj, content, cancellationToken: ct);
    }
    public async Task<Stream> GetAsync(string key, CancellationToken ct)
    {
        var ms = new MemoryStream();
        try { await _client.DownloadObjectAsync(_bucket, _prefix + key, ms, cancellationToken: ct); }
        catch (Google.GoogleApiException e) when (e.HttpStatusCode == System.Net.HttpStatusCode.NotFound) { throw new FileNotFoundException(key); }
        ms.Position = 0;
        return ms;
    }
    public async Task DeleteAsync(string key, CancellationToken ct)
    {
        // already gone is done, as with the other stores (Google alone answers 404)
        try { await _client.DeleteObjectAsync(_bucket, _prefix + key, cancellationToken: ct); }
        catch (Google.GoogleApiException e) when (e.HttpStatusCode == System.Net.HttpStatusCode.NotFound) { }
    }
    public async Task CopyAsync(string fromKey, string toKey, CancellationToken ct) =>
        await _client.CopyObjectAsync(_bucket, _prefix + fromKey, _bucket, _prefix + toKey, cancellationToken: ct);
    public void Dispose() => _client.Dispose();
}

public static class WorkIqStorageKeys
{
    public static bool IsStoragePlatform(string? platform) => platform?.ToLowerInvariant() is "s3" or "adls" or "gcs";

    /// <summary>Metadata value safe for S3 headers (non-ASCII URL-encoded).</summary>
    public static string Ascii(string v) => v.All(c => c < 128) ? v : Uri.EscapeDataString(v);

    /// <summary>The service account JSON from a connection's credentials (the same fields the BigQuery connection stores).</summary>
    public static string ServiceAccountJson(ValuePulse.Backend.Models.API.Resources.Credentials? c, string? project)
    {
        if (c?.ExtensionData == null || c.ExtensionData.Count == 0) return c?.Password ?? "";
        var dict = new Dictionary<string, string>();
        foreach (var kv in c.ExtensionData)
        {
            var value = kv.Value.ValueKind == System.Text.Json.JsonValueKind.String ? kv.Value.GetString() ?? "" : kv.Value.GetRawText();
            // a key pasted from the JSON file keeps "\n" escapes: real newlines for the PEM
            dict[kv.Key] = kv.Key == "private_key" ? value.Replace("\\n", "\n") : value;
        }
        dict.TryAdd("type", "service_account");
        if (!string.IsNullOrWhiteSpace(project)) dict.TryAdd("project_id", project);
        return System.Text.Json.JsonSerializer.Serialize(dict);
    }

    /// <summary>
    /// A store from a Connections-page storage connection: Amazon S3 (access key or the server's IAM role; custom endpoint for
    /// S3-compatible services) or Azure Data Lake Storage Gen2 (account key, SAS token or connection string; Gen2 takes
    /// the Blob API).
    /// </summary>
    public static IWorkIqBlobStore FromConnection(string? platform, ValuePulse.Backend.Models.API.Resources.ResourceDetailPost? r,
        string? authMethod, ValuePulse.Backend.Models.API.Resources.Credentials? c)
    {
        string? Cred(string key) =>
            c?.ExtensionData != null && c.ExtensionData.TryGetValue(key, out var v) && v.ValueKind == System.Text.Json.JsonValueKind.String
                ? v.GetString() : null;
        switch (platform?.ToLowerInvariant())
        {
            case "s3":
                return new S3WorkIqBlobStore(new Dictionary<string, string?>
                {
                    ["bucket"] = r?.Bucket, ["region"] = r?.Region, ["prefix"] = r?.Prefix, ["serviceUrl"] = r?.Endpoint,
                    ["accessKeyId"] = authMethod == "iamrole" ? null : Cred("accessKeyId") ?? c?.Username,
                    ["secretAccessKey"] = authMethod == "iamrole" ? null : Cred("secretAccessKey") ?? c?.Password,
                });
            case "adls":
                var account = r?.Account; var container = r?.Container;
                var sas = Cred("sasToken")?.TrimStart('?');
                return new AzureWorkIqBlobStore(new Dictionary<string, string?>
                {
                    ["container"] = container, ["prefix"] = r?.Prefix,
                    ["connectionString"] = authMethod == "connectionstring" ? Cred("connectionString") : null,
                    ["accountName"] = authMethod == "accountkey" ? account : null,
                    ["accountKey"] = authMethod == "accountkey" ? Cred("accountKey") : null,
                    ["sasUrl"] = authMethod == "sastoken" && sas != null ? $"https://{account}.blob.core.windows.net/{container}?{sas}" : null,
                });
            case "gcs":
                // Google Cloud Storage: a service account key (native API), or HMAC keys through Google's S3-compatible endpoint
                if (authMethod == "accesskey")
                    return new S3WorkIqBlobStore(new Dictionary<string, string?>
                    {
                        ["bucket"] = r?.Bucket, ["region"] = "auto", ["prefix"] = r?.Prefix, ["serviceUrl"] = "https://storage.googleapis.com",
                        ["accessKeyId"] = Cred("accessKeyId") ?? c?.Username, ["secretAccessKey"] = Cred("secretAccessKey") ?? c?.Password,
                    });
                return new GcsWorkIqBlobStore(r?.Bucket ?? "", r?.Prefix, ServiceAccountJson(c, r?.Project), r?.Endpoint);
            default:
                throw new ArgumentException($"{platform} is not a storage connection.");
        }
    }

    public static string NormalizePrefix(string? p) => string.IsNullOrWhiteSpace(p) ? "" : p.Trim().Trim('/') + "/";
    /// <summary>companies/{company}/files/{file id}/v{version}: versions never overwrite each other.</summary>
    public static string For(long companyId, Guid fileId, int version) => $"companies/{companyId}/files/{fileId:N}/v{version}";

    /// <summary>Settings fields per provider; secret ones are write-only.</summary>
    public static readonly IReadOnlyDictionary<string, (string Key, bool Secret)[]> Fields = new Dictionary<string, (string, bool)[]>
    {
        ["local"] = Array.Empty<(string, bool)>(),
        ["azure"] = new[] { ("container", false), ("prefix", false), ("accountName", false), ("accountKey", true), ("connectionString", true), ("sasUrl", true) },
        ["s3"] = new[] { ("bucket", false), ("region", false), ("prefix", false), ("serviceUrl", false), ("forcePathStyle", false), ("accessKeyId", false), ("secretAccessKey", true) },
    };
}
