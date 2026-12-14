using System.Formats.Tar;
using FluentAssertions;
using ValuePulse.Backend.API.Services.Sandboxes;
using Xunit;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>What is copied from the server into a sandbox after the checkout.</summary>
public class SandboxCopyTests
{
    [Fact]
    public async Task Copy_keeps_git_and_dot_files_and_never_follows_a_link()
    {
        var root = Directory.CreateTempSubdirectory("factory-test-copy-").FullName;
        try
        {
            var repository = Directory.CreateDirectory(Path.Combine(root, "repository")).FullName;
            var server = Directory.CreateDirectory(Path.Combine(root, "server")).FullName;
            File.WriteAllText(Path.Combine(server, "server-only.txt"), "must stay on the server");
            Directory.CreateDirectory(Path.Combine(repository, ".git"));
            File.WriteAllText(Path.Combine(repository, ".git", "HEAD"), "ref: refs/heads/main");
            File.WriteAllText(Path.Combine(repository, ".env.example"), "A=");
            Directory.CreateSymbolicLink(Path.Combine(repository, "outside"), server);

            using var tar = new MemoryStream();
            await LocalDockerProvider.WriteTarAsync(repository, tar, default);
            tar.Position = 0;
            var entries = new Dictionary<string, TarEntryType>();
            await using var reader = new TarReader(tar);
            while (await reader.GetNextEntryAsync() is { } entry) entries[entry.Name.TrimEnd('/')] = entry.EntryType;

            entries.Keys.Should().Contain(new[] { ".git/HEAD", ".env.example" });
            entries["outside"].Should().Be(TarEntryType.SymbolicLink);
            entries.Keys.Should().NotContain(name => name.Contains("server-only"));
        }
        finally { Directory.Delete(root, true); }
    }
}
