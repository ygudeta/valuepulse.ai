// WorkIQ for desktop: keeps a folder on this computer in sync with its WorkIQ folder (shown under WorkIQ › Computers).
//
//   workiq-sync pair --server https://valuepulse.example.com/api --code ABCD-EFGH --folder ~/WorkIQ [--name "My laptop"]
//   workiq-sync run [--interval 30] [--once]     watch the folder and sync every N seconds
//   workiq-sync status                           what is linked and when it last synced
//   workiq-sync unlink                           forget the link on this computer (revoke it in WorkIQ too)
//
// Two-way: new, changed and deleted files and folders. A file changed on both sides keeps both copies (yours is
// renamed "name (conflict <date> <computer>).ext"). Files deleted in WorkIQ go to <folder>/.workiq-trash here; files
// deleted here go to WorkIQ's Trash. The device token is stored in ~/.workiq-sync/config.json (readable by you only).
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;

var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".workiq-sync");
Directory.CreateDirectory(dir);
var configPath = Path.Combine(dir, "config.json");
var statePath = Path.Combine(dir, "state.json");
var json = new JsonSerializerOptions { PropertyNameCaseInsensitive = true, WriteIndented = true };
string? Arg(string name) { var i = Array.IndexOf(args, name); return i >= 0 && i + 1 < args.Length ? args[i + 1] : null; }
string Expand(string p) => p.StartsWith("~") ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), p.TrimStart('~', '/')) : Path.GetFullPath(p);

switch (args.FirstOrDefault())
{
    case "pair":
    {
        var server = Arg("--server")?.TrimEnd('/') ?? throw new ArgumentException("--server is required");
        var code = Arg("--code") ?? throw new ArgumentException("--code is required (WorkIQ › Computers › Add a computer)");
        var folder = Expand(Arg("--folder") ?? "~/WorkIQ");
        var name = Arg("--name") ?? Environment.MachineName;
        Directory.CreateDirectory(folder);
        using var http = new HttpClient();
        var res = await http.PostAsync($"{server}/workiq/sync/claim", Json(new { code, name, platform = Platform(), localPath = folder }));
        var body = await res.Content.ReadAsStringAsync();
        if (!res.IsSuccessStatusCode) { Console.Error.WriteLine("Pairing failed: " + Message(body)); return 1; }
        var claim = JsonSerializer.Deserialize<Claim>(body, json)!;
        var cfg = new Config(server, claim.Token, folder, claim.Device.Name);
        await File.WriteAllTextAsync(configPath, JsonSerializer.Serialize(cfg, json));
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(configPath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        if (File.Exists(statePath)) File.Delete(statePath);
        Console.WriteLine($"Linked \"{cfg.Name}\". Syncing {folder} with WorkIQ › Computers › {cfg.Name}. Run: workiq-sync run");
        return 0;
    }
    case "status":
    {
        if (!File.Exists(configPath)) { Console.WriteLine("Not linked. Run workiq-sync pair."); return 1; }
        var cfg = JsonSerializer.Deserialize<Config>(await File.ReadAllTextAsync(configPath), json)!;
        var st = LoadState();
        Console.WriteLine($"{cfg.Name}: {cfg.Folder} ⇄ {cfg.Server} · {st.Files.Count} items tracked · last sync {(st.LastSync?.ToLocalTime().ToString("g") ?? "never")}");
        return 0;
    }
    case "unlink":
        foreach (var f in new[] { configPath, statePath }) if (File.Exists(f)) File.Delete(f);
        Console.WriteLine("Unlinked on this computer. Remove it under WorkIQ › Computers to revoke its token.");
        return 0;
    case "run":
    {
        if (!File.Exists(configPath)) { Console.Error.WriteLine("Not linked. Run workiq-sync pair first."); return 1; }
        var cfg = JsonSerializer.Deserialize<Config>(await File.ReadAllTextAsync(configPath), json)!;
        var interval = int.TryParse(Arg("--interval"), out var n) ? Math.Max(5, n) : 30;
        var once = args.Contains("--once");
        var sync = new Syncer(cfg, statePath, json);
        if (once)
        {
            try { var r = await sync.CycleAsync(); Console.WriteLine(r); return r.Errors > 0 ? 2 : 0; }
            catch (UnauthorizedAccessException ex) { Console.Error.WriteLine(ex.Message); return 3; }
            catch (HttpRequestException ex) { Console.Error.WriteLine("Offline: " + ex.Message); return 4; }
        }
        using var watcher = new FileSystemWatcher(cfg.Folder) { IncludeSubdirectories = true, EnableRaisingEvents = true };
        var poke = new SemaphoreSlim(0);
        watcher.Changed += (_, _) => poke.Release(); watcher.Created += (_, _) => poke.Release();
        watcher.Deleted += (_, _) => poke.Release(); watcher.Renamed += (_, _) => poke.Release();
        Console.WriteLine($"Syncing {cfg.Folder} every {interval}s and on changes. Ctrl+C to stop.");
        while (true)
        {
            try { var r = await sync.CycleAsync(); if (r.Changed > 0 || r.Errors > 0) Console.WriteLine($"{DateTime.Now:T} {r}"); }
            catch (HttpRequestException ex) { Console.Error.WriteLine($"{DateTime.Now:T} offline: {ex.Message}"); }
            catch (UnauthorizedAccessException ex) { Console.Error.WriteLine(ex.Message); return 3; }
            await poke.WaitAsync(TimeSpan.FromSeconds(interval));
            await Task.Delay(1500); // let a burst of saves settle
            while (poke.CurrentCount > 0) poke.Wait(0);
        }
    }
    default:
        Console.WriteLine("workiq-sync pair --server <url> --code <code> --folder <path> [--name <computer>] | run [--interval 30] [--once] | status | unlink");
        return args.Length == 0 ? 0 : 1;
}

State LoadState() => File.Exists(statePath) ? JsonSerializer.Deserialize<State>(File.ReadAllText(statePath), json) ?? new State() : new State();
static StringContent Json(object o) => new(JsonSerializer.Serialize(o), System.Text.Encoding.UTF8, "application/json");
static string Message(string body) { try { return JsonDocument.Parse(body).RootElement.GetProperty("message").GetString() ?? body; } catch { return body; } }
static string Platform() => OperatingSystem.IsMacOS() ? "macOS" : OperatingSystem.IsWindows() ? "Windows" : OperatingSystem.IsLinux() ? "Linux" : "Other";

record Config(string Server, string Token, string Folder, string Name);
record Claim(string Token, ClaimDevice Device);
record ClaimDevice(Guid Id, string Name);
record Entry(Guid Id, string Path, string Kind, int Version, long Size, DateTime Updated);
record Manifest(string Device, List<Entry> Entries);
sealed class Tracked { public Guid Id { get; set; } public int Version { get; set; } public string Hash { get; set; } = ""; public long Size { get; set; } public DateTime Mtime { get; set; } public string Kind { get; set; } = "file"; }
sealed class State { public Dictionary<string, Tracked> Files { get; set; } = new(StringComparer.Ordinal); public DateTime? LastSync { get; set; } }
sealed record Result(int Up, int Down, int Deleted, int Conflicts, int Errors) { public int Changed => Up + Down + Deleted + Conflicts; public override string ToString() => $"↑{Up} ↓{Down} ✕{Deleted} conflicts {Conflicts} errors {Errors}"; }

sealed class Syncer
{
    private static readonly string[] Ignore = { ".DS_Store", "Thumbs.db", "desktop.ini" };
    private readonly Config _cfg; private readonly string _statePath; private readonly JsonSerializerOptions _json; private readonly HttpClient _http;
    public Syncer(Config cfg, string statePath, JsonSerializerOptions json)
    {
        _cfg = cfg; _statePath = statePath; _json = json;
        _http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        _http.DefaultRequestHeaders.Add("X-WorkIQ-Device", cfg.Token);
    }

    private static bool Skip(string rel) =>
        rel.Split('/').Any(p => p.StartsWith(".workiq") || p.StartsWith("~$") || p.StartsWith(".~lock") || Ignore.Contains(p) || p.EndsWith(".tmp") || p.EndsWith(".part"));
    private string Local(string rel) => Path.Combine(_cfg.Folder, rel.Replace('/', Path.DirectorySeparatorChar));
    private static string Sha(string file) { using var s = File.OpenRead(file); return Convert.ToHexString(SHA256.HashData(s)); }

    private async Task<HttpResponseMessage> Send(HttpMethod m, string url, HttpContent? content = null)
    {
        var res = await _http.SendAsync(new HttpRequestMessage(m, _cfg.Server + url) { Content = content });
        if (res.StatusCode == HttpStatusCode.Unauthorized) throw new UnauthorizedAccessException("This computer is no longer linked to WorkIQ. Pair it again.");
        return res;
    }

    public async Task<Result> CycleAsync()
    {
        int up = 0, down = 0, del = 0, conflicts = 0, errors = 0;
        var st = File.Exists(_statePath) ? JsonSerializer.Deserialize<State>(await File.ReadAllTextAsync(_statePath), _json) ?? new State() : new State();
        var mres = await Send(HttpMethod.Get, "/workiq/sync/manifest");
        mres.EnsureSuccessStatusCode();
        var remote = (JsonSerializer.Deserialize<Manifest>(await mres.Content.ReadAsStringAsync(), _json)!.Entries).Where(e => !Skip(e.Path)).ToDictionary(e => e.Path, StringComparer.Ordinal);

        // local scan (hash only what changed since last time)
        var local = new Dictionary<string, (string Kind, string Hash, long Size, DateTime Mtime)>(StringComparer.Ordinal);
        foreach (var d in Directory.EnumerateDirectories(_cfg.Folder, "*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(_cfg.Folder, d).Replace(Path.DirectorySeparatorChar, '/');
            if (!Skip(rel)) local[rel] = ("folder", "", 0, default);
        }
        foreach (var f in Directory.EnumerateFiles(_cfg.Folder, "*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(_cfg.Folder, f).Replace(Path.DirectorySeparatorChar, '/');
            if (Skip(rel)) continue;
            var info = new FileInfo(f);
            var t = st.Files.GetValueOrDefault(rel);
            var hash = t != null && t.Size == info.Length && t.Mtime == info.LastWriteTimeUtc ? t.Hash : Sha(f);
            local[rel] = ("file", hash, info.Length, info.LastWriteTimeUtc);
        }

        async Task Download(Entry r, string rel)
        {
            var res = await Send(HttpMethod.Get, $"/workiq/sync/file/{r.Id}");
            res.EnsureSuccessStatusCode();
            var path = Local(rel);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var tmp = path + ".workiq-part";
            await using (var fs = File.Create(tmp)) await res.Content.CopyToAsync(fs);
            File.Move(tmp, path, true);
            var info = new FileInfo(path);
            st.Files[rel] = new Tracked { Id = r.Id, Version = r.Version, Hash = Sha(path), Size = info.Length, Mtime = info.LastWriteTimeUtc };
            down++;
        }
        async Task<Entry?> Upload(string rel, int? baseVersion)
        {
            await using var fs = File.OpenRead(Local(rel));
            var content = new StreamContent(fs); content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
            var res = await Send(HttpMethod.Put, $"/workiq/sync/file?path={Uri.EscapeDataString(rel)}{(baseVersion != null ? $"&baseVersion={baseVersion}" : "")}", content);
            if (res.StatusCode == HttpStatusCode.Conflict) return null;
            res.EnsureSuccessStatusCode();
            var e = JsonSerializer.Deserialize<Entry>(await res.Content.ReadAsStringAsync(), _json)!;
            var info = new FileInfo(Local(rel));
            st.Files[rel] = new Tracked { Id = e.Id, Version = e.Version, Hash = local[rel].Hash, Size = info.Length, Mtime = info.LastWriteTimeUtc };
            up++;
            return e;
        }
        async Task Conflict(string rel, Entry r)
        {
            // keep both: ours under a conflict name (uploaded too), theirs at the original path
            var ext = Path.GetExtension(rel); var stem = rel[..^ext.Length];
            var copy = $"{stem} (conflict {DateTime.Now:yyyy-MM-dd HHmm} {_cfg.Name}){ext}";
            File.Move(Local(rel), Local(copy));
            local[copy] = local[rel];
            await Upload(copy, null);
            await Download(r, rel);
            conflicts++;
        }
        void ToLocalTrash(string rel)
        {
            var trash = Path.Combine(_cfg.Folder, ".workiq-trash", DateTime.Now.ToString("yyyy-MM-dd"));
            var dest = Path.Combine(trash, rel.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            File.Move(Local(rel), dest, true);
        }

        // folders first (both ways), then files
        foreach (var (rel, l) in local.Where(x => x.Value.Kind == "folder").OrderBy(x => x.Key))
            if (!remote.ContainsKey(rel) && !st.Files.ContainsKey(rel))
            {
                try { var res = await Send(HttpMethod.Put, $"/workiq/sync/folder?path={Uri.EscapeDataString(rel)}"); res.EnsureSuccessStatusCode(); st.Files[rel] = new Tracked { Kind = "folder" }; up++; }
                catch (Exception ex) when (ex is not UnauthorizedAccessException) { errors++; Console.Error.WriteLine($"{rel}: {ex.Message}"); }
            }
        foreach (var r in remote.Values.Where(e => e.Kind == "folder"))
            if (!local.ContainsKey(r.Path)) { Directory.CreateDirectory(Local(r.Path)); st.Files[r.Path] = new Tracked { Id = r.Id, Kind = "folder" }; }

        var paths = local.Where(x => x.Value.Kind == "file").Select(x => x.Key)
            .Union(remote.Values.Where(e => e.Kind == "file").Select(e => e.Path))
            .Union(st.Files.Where(x => x.Value.Kind == "file").Select(x => x.Key)).ToList();
        foreach (var rel in paths)
        {
            try
            {
                var hasL = local.TryGetValue(rel, out var l) && l.Kind == "file";
                var r = remote.GetValueOrDefault(rel);
                var t = st.Files.GetValueOrDefault(rel);
                if (hasL && t == null && r == null) await Upload(rel, null);
                else if (hasL && t == null && r != null) { if (await Upload(rel, r.Version) == null) await Conflict(rel, r); }
                else if (hasL && t != null && r != null)
                {
                    var lc = l.Hash != t.Hash; var rc = r.Version != t.Version;
                    if (lc && !rc) { if (await Upload(rel, t.Version) == null) await Conflict(rel, r); }
                    else if (!lc && rc) await Download(r, rel);
                    else if (lc && rc) await Conflict(rel, r);
                }
                else if (hasL && t != null && r == null)
                {
                    if (l.Hash == t.Hash) { ToLocalTrash(rel); st.Files.Remove(rel); del++; } // deleted in WorkIQ
                    else { st.Files.Remove(rel); await Upload(rel, null); }             // changed here: keep it
                }
                else if (!hasL && t != null && r != null)
                {
                    if (r.Version == t.Version) { var res = await Send(HttpMethod.Delete, $"/workiq/sync/file/{r.Id}"); res.EnsureSuccessStatusCode(); st.Files.Remove(rel); del++; }
                    else await Download(r, rel); // changed in WorkIQ since: bring it back
                }
                else if (!hasL && t == null && r != null) await Download(r, rel);
                else if (!hasL && t != null && r == null) st.Files.Remove(rel);
            }
            catch (Exception ex) when (ex is not UnauthorizedAccessException) { errors++; Console.Error.WriteLine($"{rel}: {ex.Message}"); }
        }
        foreach (var gone in st.Files.Where(x => x.Value.Kind == "folder" && !local.ContainsKey(x.Key) && !remote.ContainsKey(x.Key)).Select(x => x.Key).ToList()) st.Files.Remove(gone);

        st.LastSync = DateTime.UtcNow;
        await File.WriteAllTextAsync(_statePath, JsonSerializer.Serialize(st, _json));
        var files = st.Files.Values.Count(x => x.Kind == "file");
        await Send(HttpMethod.Post, "/workiq/sync/heartbeat", new StringContent(JsonSerializer.Serialize(new { files, bytes = st.Files.Values.Sum(x => x.Size) }), System.Text.Encoding.UTF8, "application/json"));
        return new Result(up, down, del, conflicts, errors);
    }
}
