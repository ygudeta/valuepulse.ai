using System.Reflection;
using System.Runtime.CompilerServices;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using ValuePulse.Backend.API.Hubs.Mapper;
using ValuePulse.Backend.API.Service;
using ValuePulse.Backend.Models.API.Threads;
using Valuepulse.Backend.Agents.Pipeline;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>
/// When the SQL engine gives no answer to a short follow-up that carries filters ("and by month" after the cancelled
/// question), the orchestrator must answer with a plain message. A null answer would send the turn on to the ontology
/// trace and the SQL agent, which don't see the previous query and can drop its filters.
/// </summary>
public class FollowUpRefusalTests
{
    private const string Cancelled = "SELECT COUNT(*) AS cancelled_flights FROM flights WHERE cancelled = 1";
    private const string Asked = "How many flights were cancelled in total?";

    private sealed class NoScope : IServiceScope
    {
        public IServiceProvider ServiceProvider => null!;
        public void Dispose() { }
    }

    private static async Task<OrchestrationResult?> EngineAnswer(OrchestrationContext context, string? previousSql, Task<SqlEngineAnswer> engine)
    {
        const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
        var type = typeof(AgentOrchestrator);
        var orchestrator = (AgentOrchestrator)RuntimeHelpers.GetUninitializedObject(type);
        type.GetField("_logger", Private)!.SetValue(orchestrator, (ILogger<AgentOrchestrator>)NullLogger<AgentOrchestrator>.Instance);

        var startType = type.GetNestedType("EngineStart", BindingFlags.NonPublic)!;
        var start = Activator.CreateInstance(startType)!;
        void Set(string name, object? value) => startType.GetProperty(name)?.SetValue(start, value);
        Set("Task", engine);
        Set("Scope", new NoScope());
        Set("Cts", new CancellationTokenSource());
        Set("Clock", System.Diagnostics.Stopwatch.StartNew());
        Set("ProductId", 295L);
        Set("PreviousSql", previousSql);

        return await (Task<OrchestrationResult?>)type.GetMethod("EngineAnswerAsync", Private)!.Invoke(orchestrator, new[] { context, start })!;
    }

    private static OrchestrationContext Turn(string message) => new()
    {
        Message = message,
        SqlState = new SqlContext { LastExecutedSql = Cancelled, LastExecutedSqlQuestion = Asked },
    };

    private static Task<SqlEngineAnswer> NoAnswer() =>
        Task.FromResult(new SqlEngineAnswer { Success = false, Error = "This follow-up should keep the filters of the previous question, but no query that keeps them could be run." });

    private static string Text(OrchestrationResult? result) =>
        string.Join(" ", ((Conversation)result!.Output!).Chunks.OfType<FormatHtmlDto>().Select(c => c.Data));

    [Fact]
    public async Task A_refused_follow_up_is_answered_with_a_plain_message_not_passed_on()
    {
        var result = await EngineAnswer(Turn("and by month"), Cancelled, NoAnswer());

        result.Should().NotBeNull("a null answer falls back to paths that don't have the previous filters");
        result!.Success.Should().BeTrue();
        Text(result).Should().Contain("keep the filters");
    }

    [Fact]
    public async Task A_follow_up_whose_engine_run_fails_is_not_passed_on_either()
    {
        var result = await EngineAnswer(Turn("and by month"), Cancelled,
            Task.FromException<SqlEngineAnswer>(new InvalidOperationException("warehouse timeout")));

        result.Should().NotBeNull();
        Text(result).Should().Contain("keep the filters").And.NotContain("warehouse timeout");
    }

    // after a refusal the cancelled query still belongs to the conversation: the next follow-up, or the same one asked
    // again, carries it
    [Fact]
    public async Task The_next_follow_up_after_a_refusal_still_carries_the_filtered_query()
    {
        var context = Turn("and by month");
        await EngineAnswer(context, Cancelled, NoAnswer());

        AgentOrchestrator.PreviousTurnSql(context.SqlState, "and by month").Should().Be(Cancelled);
    }

    // a question of its own, or a follow-up with nothing to carry, falls back as before
    [Theory]
    [InlineData("and total flights by month", Cancelled)]
    [InlineData("How many flights were diverted?", Cancelled)]
    [InlineData("and by month", "SELECT COUNT(*) FROM flights")]
    [InlineData("and by month", null)]
    public async Task Other_questions_the_engine_cannot_answer_still_fall_back(string question, string? previousSql)
    {
        var result = await EngineAnswer(Turn(question), previousSql, NoAnswer());

        result.Should().BeNull();
    }
}
