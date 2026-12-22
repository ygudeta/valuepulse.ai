using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using ValuePulse.Backend.Connectors.Lineage;
using ValuePulse.Backend.Models.Graph.DTO;
using ValuePulse.Backend.Repository.Repository;
using Xunit;

namespace ValuePulse.Backend.IntegrationTests
{
    public class SnowflakeLineageEscapeTests
    {
        private sealed class FakeClient : SnowflakeLineageClient
        {
            private readonly Func<string, List<Dictionary<string, object>>> _run;
            public List<string> Sql { get; } = new List<string>();
            public FakeClient(Func<string, List<Dictionary<string, object>>> run, ILogger logger = null) : base("x", logger) { _run = run; }
            protected override Task<List<Dictionary<string, object>>> ExecuteQueryAsync(string sqlQuery)
            {
                Sql.Add(sqlQuery);
                return Task.FromResult(_run(sqlQuery));
            }
        }

        private sealed class ListLogger : ILogger
        {
            public List<(LogLevel Level, string Message)> Entries { get; } = new List<(LogLevel, string)>();
            public IDisposable BeginScope<TState>(TState state) => null;
            public bool IsEnabled(LogLevel logLevel) => true;
            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception exception, Func<TState, Exception, string> formatter)
                => Entries.Add((logLevel, formatter(state, exception)));
        }

        private static Dictionary<string, object> Row() => new Dictionary<string, object>
        {
            ["SOURCE_OBJECT_DATABASE"] = "DB", ["SOURCE_OBJECT_SCHEMA"] = "S", ["SOURCE_OBJECT_NAME"] = "A", ["SOURCE_OBJECT_DOMAIN"] = "TABLE",
            ["TARGET_OBJECT_DATABASE"] = "DB", ["TARGET_OBJECT_SCHEMA"] = "S", ["TARGET_OBJECT_NAME"] = "B", ["TARGET_OBJECT_DOMAIN"] = "TABLE",
        };

        [Fact]
        public void A1_QuoteInNameIsDoubled()
        {
            var sql = SnowflakeLineageClient.BuildLineageSql("DB.SCH.O'Brien", "TABLE", "UPSTREAM", 5);
            sql.Should().Contain("'DB.SCH.O''BRIEN'");
            sql.Replace("''", "").Should().NotContain("O'B");
        }

        [Fact]
        public void A2_InjectionStaysInsideOneLiteral()
        {
            var sql = SnowflakeLineageClient.BuildLineageSql("X'); DROP TABLE T; --", "TABLE", "UPSTREAM", 5);
            sql.Should().Contain("'X''); DROP TABLE T; --'");
            sql.Should().NotContain("'X');");
        }

        [Fact]
        public void BackslashIsDoubled()
        {
            SnowflakeLineageClient.BuildLineageSql("A\\", "TABLE", "UPSTREAM", 5).Should().Contain("'A\\\\'");
        }

        [Fact]
        public async Task A3_BothDirectionsFail_ReturnsUnavailable()
        {
            var client = new FakeClient(_ => throw new InvalidOperationException("Executing command on a non-opened connection"));
            var result = await client.GetFullLineageWithStatus("DB.S.T");
            result.Unavailable.Should().BeTrue();
            result.Relationships.Should().BeEmpty();
        }

        [Fact]
        public async Task A4_OneDirectionFails_KeepsGoodRowsAndIsAvailable()
        {
            var client = new FakeClient(sql =>
            {
                if (sql.Contains("'UPSTREAM'")) throw new InvalidOperationException("boom");
                return new List<Dictionary<string, object>> { Row() };
            });
            var result = await client.GetFullLineageWithStatus("DB.S.T");
            result.Unavailable.Should().BeFalse();
            result.Relationships.Should().HaveCount(1);
        }

        [Fact]
        public async Task A5_EachFailedDirectionLogsOneWarning()
        {
            var logger = new ListLogger();
            var client = new FakeClient(_ => throw new InvalidOperationException("non-opened connection"), logger);
            await client.GetFullLineageWithStatus("DB.S.T");
            var warnings = logger.Entries.Where(e => e.Level == LogLevel.Warning).ToList();
            warnings.Should().HaveCount(2);
            warnings.Should().Contain(w => w.Message.Contains("UPSTREAM") && w.Message.Contains("non-opened connection"));
            warnings.Should().Contain(w => w.Message.Contains("DOWNSTREAM") && w.Message.Contains("non-opened connection"));
        }

        [Fact]
        public void A8_FlagIsStoredWhenUnavailableAndClearedByLaterSuccess()
        {
            var down = SnowflakeRepository.LineageForStorage(null, true, false);
            down.LineageUnavailable.Should().BeTrue();

            var cleared = SnowflakeRepository.LineageForStorage(null, false, true);
            cleared.Should().NotBeNull();
            cleared.LineageUnavailable.Should().BeNull();

            var withRows = SnowflakeRepository.LineageForStorage(new TableLineageResponse { LineageUnavailable = true }, false, true);
            withRows.LineageUnavailable.Should().BeNull();

            SnowflakeRepository.LineageForStorage(null, false, false).Should().BeNull();
        }

        [Fact]
        public void LineageStoredEarlierIsKeptWhenSourceIsUnavailable()
        {
            var stored = new TableLineageResponse
            {
                Upstreams = new List<LineageTableReference> { new LineageTableReference() },
                Downstreams = new List<LineageTableReference>(),
                ColumnLineage = new List<ColumnLineageEntry>()
            };
            var kept = SnowflakeRepository.LineageForStorage(null, true, false, stored);
            kept.Should().BeSameAs(stored);
            kept.Upstreams.Should().HaveCount(1);
            kept.LineageUnavailable.Should().BeTrue();

            var emptyStored = new TableLineageResponse { Upstreams = new List<LineageTableReference>() };
            var flagged = SnowflakeRepository.LineageForStorage(null, true, false, emptyStored);
            flagged.Should().NotBeSameAs(emptyStored);
            flagged.LineageUnavailable.Should().BeTrue();
            flagged.Upstreams.Should().BeEmpty();
        }
    }
}
