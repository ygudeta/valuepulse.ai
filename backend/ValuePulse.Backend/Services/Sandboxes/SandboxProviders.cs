using System.Diagnostics;
using System.Formats.Tar;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace ValuePulse.Backend.API.Services.Sandboxes;

public sealed record SandboxSpec(Guid SandboxId, string Image, decimal Cpu, int MemoryMb, string Network);
public sealed record SandboxExec(int ExitCode, byte[] Output, bool Truncated)
{
    public string Text => Encoding.UTF8.GetString(Output);
}
public sealed record SandboxCapacity(decimal Cpu, long MemoryMb);
public sealed record SandboxUsage(double CpuPercent, string Memory);

/// <summary>A place sandboxes run. Everything above it (quotas, spend, audit, access) is the same for every provider.</summary>
public interface ISandboxProvider
{
    string Key { get; }
    /// <summary>The network policies this provider can actually enforce; others are refused before anything starts.</summary>
    IReadOnlyCollection<string> EnforcedNetworks { get; }
    Task<SandboxCapacity> TestAsync(CancellationToken ct);
    Task<string> CreateAsync(SandboxSpec spec, CancellationToken ct);
    Task<SandboxExec> ExecAsync(string id, string script, TimeSpan timeout, int cap, Stream? input, CancellationToken ct);
    /// <summary>Starts a long-running process and returns at once.</summary>
    Task StartProcessAsync(string id, string script, CancellationToken ct);
    Task CopyInAsync(string id, string localDirectory, string targetDirectory, CancellationToken ct);
    Task<SandboxUsage?> UsageAsync(string id, CancellationToken ct);
    Task StopAsync(string id, CancellationToken ct);
    Task DestroyAsync(string id, CancellationToken ct);
    /// <summary>Containers of this installation: sandbox id → container id.</summary>
    Task<IReadOnlyDictionary<Guid, string>> ListAsync(CancellationToken ct);
}

public static class SandboxProviderCatalog
{
    public const string LocalDocker = "local-docker";

    public static readonly IReadOnlyList<(string Key, string Label, bool Available)> All = new[]
    {
        (LocalDocker, "Local Docker", true),
        ("remote-docker", "Remote Docker", false),
        ("kubernetes", "Kubernetes", false),
        ("aws", "AWS", false),
        ("azure", "Azure", false),
        ("gcp", "GCP", false),
    };
}

public sealed record ProcessResult(int ExitCode, byte[] Output, bool Truncated, string Error);

public interface ISandboxProcessRunner
{
    Task<ProcessResult> RunAsync(string file, IReadOnlyList<string> args, Stream? input, TimeSpan timeout, int cap, CancellationToken ct);
}

/// <summary>Runs a program with an argument list (never through a shell on the server).</summary>
public sealed class SandboxProcessRunner : ISandboxProcessRunner
{
    public async Task<ProcessResult> RunAsync(string file, IReadOnlyList<string> args, Stream? input, TimeSpan timeout, int cap, CancellationToken ct)
    {
        var info = new ProcessStartInfo(file) { RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true, UseShellExecute = false };
        foreach (var a in args) info.ArgumentList.Add(a);
        info.Environment["GIT_TERMINAL_PROMPT"] = "0";
        using var process = Process.Start(info) ?? throw new InvalidOperationException($"Could not start {file}.");
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(timeout);
        try
        {
            var output = ReadCappedAsync(process.StandardOutput.BaseStream, cap, limit.Token);
            var error = ReadCappedAsync(process.StandardError.BaseStream, 16_384, limit.Token);
            if (input != null) await input.CopyToAsync(process.StandardInput.BaseStream, limit.Token);
            process.StandardInput.Close();
            await process.WaitForExitAsync(limit.Token);
            var (bytes, cut) = await output;
            var (errorBytes, _) = await error;
            return new ProcessResult(process.ExitCode, bytes, cut, Encoding.UTF8.GetString(errorBytes).Trim());
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { /* already gone */ }
            return new ProcessResult(124, Array.Empty<byte>(), false, "Timed out.");
        }
    }

    private static async Task<(byte[], bool)> ReadCappedAsync(Stream stream, int cap, CancellationToken ct)
    {
        var kept = new MemoryStream();
        var buffer = new byte[16_384];
        var cut = false;
        int read;
        while ((read = await stream.ReadAsync(buffer, ct)) > 0)
        {
            var room = (int)Math.Min(read, cap - kept.Length);
            if (room > 0) kept.Write(buffer, 0, room);
            if (room < read) cut = true; // keep draining so the program isn't blocked
        }
        return (kept.ToArray(), cut);
    }
}

/// <summary>
/// Containers on the server's own container engine. The engine is highly privileged, so it is used only when
/// Sandboxes:LocalDocker:Enabled is true, and only from here. No privileged mode, no host socket, no host folders,
/// non-root, every capability dropped, no privilege escalation, CPU, memory and process limits.
/// </summary>
public sealed class LocalDockerProvider : ISandboxProvider
{
    private const string SandboxLabel = "valuepulse.sandbox";
    private const string InstanceLabel = "valuepulse.instance";
    private const string User = "1000:1000";
    private static readonly TimeSpan Quick = TimeSpan.FromSeconds(60);

    private readonly ISandboxProcessRunner _runner;
    private readonly bool _enabled;
    private readonly string _docker;
    private readonly string _instance;

    public LocalDockerProvider(ISandboxProcessRunner runner, IConfiguration config)
    {
        _runner = runner;
        _enabled = string.Equals(config["Sandboxes:LocalDocker:Enabled"], "true", StringComparison.OrdinalIgnoreCase);
        _docker = config["Sandboxes:LocalDocker:Command"] is { Length: > 0 } command ? command : "docker";
        // copies of this server with their own databases must not remove each other's containers
        var key = config["Sandboxes:InstanceId"] ?? config.GetConnectionString("DefaultConnection") ?? Environment.MachineName;
        _instance = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(key)))[..16];
    }

    public string Key => SandboxProviderCatalog.LocalDocker;
    public IReadOnlyCollection<string> EnforcedNetworks { get; } = new[] { "none" };

    private async Task<ProcessResult> DockerAsync(IReadOnlyList<string> args, CancellationToken ct, TimeSpan? timeout = null, Stream? input = null, int cap = 1_048_576)
    {
        if (!_enabled) throw new SandboxException(409, "Local Docker is switched off in the server settings (Sandboxes:LocalDocker:Enabled).");
        try { return await _runner.RunAsync(_docker, args, input, timeout ?? Quick, cap, ct); }
        catch (System.ComponentModel.Win32Exception) { throw new SandboxException(409, "The server can't run the container engine. Check that Docker is installed."); }
    }

    private async Task<string> CheckedAsync(IReadOnlyList<string> args, CancellationToken ct, TimeSpan? timeout = null)
    {
        var result = await DockerAsync(args, ct, timeout);
        if (result.ExitCode != 0) throw new SandboxException(409, "Docker: " + SandboxMask.Apply(result.Error.Split('\n').Last()));
        return Encoding.UTF8.GetString(result.Output).Trim();
    }

    public async Task<SandboxCapacity> TestAsync(CancellationToken ct)
    {
        var parts = (await CheckedAsync(new[] { "info", "--format", "{{.NCPU}};{{.MemTotal}}" }, ct)).Split(';');
        if (parts.Length != 2 || !decimal.TryParse(parts[0], CultureInfo.InvariantCulture, out var cpu) || !long.TryParse(parts[1], out var bytes) || bytes <= 0)
            throw new SandboxException(409, "Docker did not report its capacity. Check that the engine is running.");
        return new SandboxCapacity(cpu, bytes / (1024 * 1024));
    }

    public IReadOnlyList<string> CreateArguments(SandboxSpec spec) => new[]
    {
        "run", "-d",
        "--name", $"vp-sandbox-{spec.SandboxId:N}",
        "--label", $"{SandboxLabel}={spec.SandboxId}",
        "--label", $"{InstanceLabel}={_instance}",
        "--network", "none",
        "--user", User,
        "--cap-drop", "ALL",
        "--security-opt", "no-new-privileges",
        "--pids-limit", "512",
        "--cpus", spec.Cpu.ToString(CultureInfo.InvariantCulture),
        "--memory", $"{spec.MemoryMb}m",
        "--memory-swap", $"{spec.MemoryMb}m",
        "--env", "HOME=/tmp",
        "--entrypoint", "sleep",
        spec.Image, "infinity",
    };

    public Task<string> CreateAsync(SandboxSpec spec, CancellationToken ct)
    {
        if (!EnforcedNetworks.Contains(spec.Network)) throw new SandboxException(409, "Local Docker can only enforce the network policy None.");
        return CheckedAsync(CreateArguments(spec), ct, TimeSpan.FromMinutes(10)); // may pull the image
    }

    public async Task<SandboxExec> ExecAsync(string id, string script, TimeSpan timeout, int cap, Stream? input, CancellationToken ct)
    {
        var args = new List<string> { "exec" };
        if (input != null) args.Add("-i");
        // the limit is also enforced inside the container: ending the client alone would leave the command running
        args.AddRange(new[] { "--user", User, id, "timeout", ((int)timeout.TotalSeconds).ToString(), "sh", "-c", script });
        var result = await DockerAsync(args, ct, timeout + TimeSpan.FromSeconds(15), input, cap);
        var output = result.Output.Length == 0 && result.ExitCode != 0 ? Encoding.UTF8.GetBytes(result.Error) : result.Output;
        return new SandboxExec(result.ExitCode, output, result.Truncated);
    }

    public Task StartProcessAsync(string id, string script, CancellationToken ct) =>
        CheckedAsync(new[] { "exec", "-d", "--user", User, id, "sh", "-c", script }, ct);

    public async Task CopyInAsync(string id, string localDirectory, string targetDirectory, CancellationToken ct)
    {
        // unpacked inside the container by its own user, so the files belong to it
        using var tar = new MemoryStream();
        await TarFile.CreateFromDirectoryAsync(localDirectory, tar, includeBaseDirectory: false, ct);
        tar.Position = 0;
        var args = new[] { "exec", "-i", "--user", User, id, "sh", "-c", $"mkdir -p {targetDirectory} && tar -xf - -C {targetDirectory}" };
        var result = await DockerAsync(args, ct, TimeSpan.FromMinutes(5), tar);
        if (result.ExitCode != 0) throw new SandboxException(409, "The files could not be copied into the sandbox.");
    }

    public async Task<SandboxUsage?> UsageAsync(string id, CancellationToken ct)
    {
        var result = await DockerAsync(new[] { "stats", "--no-stream", "--format", "{{.CPUPerc}};{{.MemUsage}}", id }, ct);
        var parts = Encoding.UTF8.GetString(result.Output).Trim().Split(';');
        return result.ExitCode == 0 && parts.Length == 2 && double.TryParse(parts[0].TrimEnd('%'), CultureInfo.InvariantCulture, out var cpu)
            ? new SandboxUsage(cpu, parts[1]) : null;
    }

    public Task StopAsync(string id, CancellationToken ct) => CheckedAsync(new[] { "stop", "-t", "5", id }, ct);

    public async Task DestroyAsync(string id, CancellationToken ct)
    {
        var result = await DockerAsync(new[] { "rm", "-f", "-v", id }, ct);
        if (result.ExitCode != 0 && !result.Error.Contains("No such container", StringComparison.OrdinalIgnoreCase))
            throw new SandboxException(409, "The container could not be removed.");
    }

    public async Task<IReadOnlyDictionary<Guid, string>> ListAsync(CancellationToken ct)
    {
        var text = await CheckedAsync(new[] { "ps", "-a", "--no-trunc", "--filter", $"label={InstanceLabel}={_instance}", "--format", "{{.Label \"" + SandboxLabel + "\"}};{{.ID}}" }, ct);
        var found = new Dictionary<Guid, string>();
        foreach (var line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = line.Trim().Split(';');
            if (parts.Length == 2 && Guid.TryParse(parts[0], out var sandbox)) found[sandbox] = parts[1];
        }
        return found;
    }
}

public sealed class SandboxException(int status, string message) : Exception(message)
{
    public int Status { get; } = status;
}

/// <summary>Hides values that look like keys or passwords before anything is stored or returned.</summary>
public static class SandboxMask
{
    private const string Hidden = "••••";
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(2);

    private static readonly (Regex Pattern, string Replacement)[] Rules =
    {
        (Make(@"-----BEGIN [A-Z ]*PRIVATE KEY-----[\s\S]*?(-----END [A-Z ]*PRIVATE KEY-----|\z)"), Hidden),
        (Make(@"(?<=://[^/\s:@]{0,100}:)[^/\s@]{1,200}(?=@)"), Hidden),
        (Make(@"(?<=\b(bearer|basic)\s+)[A-Za-z0-9._~+/=-]{8,}"), Hidden),
        (Make(@"(?<=(password|passwd|pwd|secret|token|api[_-]?key|access[_-]?key)[""']?\s*[=:]\s*[""']?)[^\s""';&]+"), Hidden),
        (Make(@"\b(sk-[A-Za-z0-9_-]{16,}|gh[pousr]_[A-Za-z0-9]{20,}|AKIA[0-9A-Z]{16}|eyJ[A-Za-z0-9_-]{10,}\.[A-Za-z0-9_-]{10,}\.[A-Za-z0-9_-]+)"), Hidden),
    };

    private static Regex Make(string pattern) => new(pattern, RegexOptions.IgnoreCase | RegexOptions.Compiled, Limit);

    public static string Apply(string? text)
    {
        var value = text ?? "";
        try { foreach (var (pattern, replacement) in Rules) value = pattern.Replace(value, replacement); }
        catch (RegexMatchTimeoutException) { return Hidden; }
        return value.Replace("\0", "");
    }
}
