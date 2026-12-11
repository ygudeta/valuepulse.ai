using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using ValuePulse.Backend.API.Services.AiModels;
using ValuePulse.Backend.Connectors.AI;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

public class AiUsageLoggerTests
{
    [Fact]
    public async Task LogAsync_PersistsUsageWithUserModelAndComponent()
    {
        await using var db = CreateDbContext();
        var logger = CreateLogger(db);

        await logger.LogAsync(new AiUsageLogEntry
        {
            Context = new AiModelRequestContext
            {
                CompanyId = 7,
                UserId = 3,
                SessionId = "session-1",
                ThreadId = "thread-1",
                ComponentId = "summary-tool",
                ComponentName = "Summary Tool",
                TierKey = "tier3",
                ProviderId = "wfrdzzmkiy",
                ModelId = "gpt-4.1-mini"
            },
            Usage = new AiTokenUsage
            {
                InputTokens = 12,
                OutputTokens = 8,
                IsEstimated = true
            },
            LatencyMs = 250,
            Succeeded = true
        });

        var row = await db.AiUsageRecords.SingleAsync();
        row.CompanyId.Should().Be(7);
        row.UserId.Should().Be(3);
        row.ComponentId.Should().Be("summary-tool");
        row.ProviderId.Should().Be("wfrdzzmkiy");
        row.ModelId.Should().Be("gpt-4.1-mini");
        row.InputTokens.Should().Be(12);
        row.OutputTokens.Should().Be(8);
        row.TotalTokens.Should().Be(20);
        row.LatencyMs.Should().Be(250);
        row.Succeeded.Should().BeTrue();
        row.IsEstimated.Should().BeTrue();
    }

    [Fact]
    public async Task LogAsync_PersistsExactProviderMetadataWhenNotEstimated()
    {
        await using var db = CreateDbContext();
        var logger = CreateLogger(db);

        await logger.LogAsync(new AiUsageLogEntry
        {
            Context = new AiModelRequestContext
            {
                CompanyId = 7,
                UserId = 3,
                ComponentId = "dashboard-sql-generation-tool",
                ProviderId = "bkx4e4x0gr",
                ModelId = "claude-opus-4-7"
            },
            Usage = new AiTokenUsage
            {
                InputTokens = 100,
                OutputTokens = 40,
                ReasoningTokens = 25,
                CacheReadTokens = 10,
                CacheWriteTokens = 5,
                IsEstimated = false
            },
            LatencyMs = 1200,
            Succeeded = false,
            ErrorCode = "rate_limited"
        });

        var row = await db.AiUsageRecords.SingleAsync();
        row.ReasoningTokens.Should().Be(25);
        row.CacheReadTokens.Should().Be(10);
        row.CacheWriteTokens.Should().Be(5);
        row.TotalTokens.Should().Be(180);
        row.IsEstimated.Should().BeFalse("provider returned exact usage metadata");
        row.Succeeded.Should().BeFalse();
        row.ErrorCode.Should().Be("rate_limited");
    }

    [Fact]
    public async Task LogAsync_SkipsRowsWithoutCompany()
    {
        await using var db = CreateDbContext();
        var logger = CreateLogger(db);

        await logger.LogAsync(new AiUsageLogEntry
        {
            Context = new AiModelRequestContext { CompanyId = null, ProviderId = "wfrdzzmkiy", ModelId = "gpt-4.1-mini" },
            Usage = new AiTokenUsage { InputTokens = 5, OutputTokens = 5 },
            Succeeded = true
        });

        (await db.AiUsageRecords.CountAsync()).Should().Be(0, "usage cannot be attributed without a company");
    }

    // The logger writes in its own scope; hand every scope the test's in-memory context so rows land where the test reads.
    private static AiUsageLogger CreateLogger(AppDbContext db) =>
        new(
            new ServiceCollection().AddSingleton(db).BuildServiceProvider().GetRequiredService<IServiceScopeFactory>(),
            NullLogger<AiUsageLogger>.Instance);

    private static AppDbContext CreateDbContext()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        return new AppDbContext(options);
    }
}
