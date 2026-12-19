namespace ValuePulse.Backend.API.Services.WorkTracker;

/// <summary>
/// The value of one thing over time, rebuilt from history: what it was before its first recorded change, and each change.
/// Reading it "as of" an instant never looks at today's state, so a day that has ended keeps its figure.
/// </summary>
public sealed class Timeline<T>
{
    public T Initial { get; }
    public IReadOnlyList<(DateTime At, T Value)> Changes { get; }

    public Timeline(T initial, IEnumerable<(DateTime At, T Value)>? changes = null)
    {
        Initial = initial;
        // a stable sort: changes made at the same instant keep the order they were recorded in
        Changes = (changes ?? Enumerable.Empty<(DateTime, T)>()).Select((c, i) => (c, i)).OrderBy(x => x.c.At).ThenBy(x => x.i).Select(x => x.c).ToList();
    }

    /// <summary>The value after every change made at or before the instant.</summary>
    public T At(DateTime instant)
    {
        var value = Initial;
        foreach (var (at, v) in Changes) { if (at > instant) break; value = v; }
        return value;
    }

    /// <summary>Each change with the value it replaced.</summary>
    public IEnumerable<(DateTime At, T From, T To)> Transitions()
    {
        var before = Initial;
        foreach (var (at, v) in Changes) { yield return (at, before, v); before = v; }
    }
}

/// <summary>One item as history says it was: the sprint it was in, its status and its story points (null: not estimated).</summary>
public sealed record BurnItem(long Id, Timeline<long?> Sprint, Timeline<string> Status, Timeline<int?> Points);

/// <summary>An item as it counted at one moment.</summary>
public sealed record BurnEntry(long ItemId, int? Points, string Status);

/// <summary>An item that entered or left the sprint, or was completed, at a moment.</summary>
public sealed record BurnMove(long ItemId, int? Points, DateTime At);

public sealed record BurnDay(DateTime Date, bool HasLine, int? Remaining, double Ideal, List<BurnEntry> RemainingItems,
    List<BurnMove> Added, List<BurnMove> Removed, List<BurnMove> Completed);

public sealed record BurnResult(int StartScope, List<BurnEntry> StartItems, List<BurnDay> Days, int NotEstimated);

public sealed record VelocityResult(int Committed, int Completed, List<BurnEntry> CommittedItems, List<BurnEntry> CompletedItems,
    List<BurnMove> Added, List<BurnMove> Removed);

/// <summary>
/// Burndown and velocity arithmetic. Pure: it takes what history says and gives figures, so it can be tested with a table
/// of dated events. remaining(D) = points of the items in the sprint at the end of day D that are not Done at the end of D.
/// </summary>
public static class WorkBurndown
{
    public const string Done = "Done";

    private static int Sum(IEnumerable<BurnEntry> entries) => entries.Sum(e => e.Points ?? 0);

    private static List<BurnEntry> InSprint(IReadOnlyList<BurnItem> items, long sprintId, DateTime at) =>
        items.Where(i => i.Sprint.At(at) == sprintId).Select(i => new BurnEntry(i.Id, i.Points.At(at), i.Status.At(at))).ToList();

    /// <summary>Items that entered (<paramref name="entering"/>) or left the sprint after <paramref name="after"/>, up to and including <paramref name="upTo"/>.</summary>
    private static List<BurnMove> Moves(IReadOnlyList<BurnItem> items, long sprintId, DateTime after, DateTime upTo, bool entering)
    {
        var moves = new List<BurnMove>();
        foreach (var item in items)
            foreach (var (at, from, to) in item.Sprint.Transitions())
                if (at > after && at <= upTo && (entering ? from != sprintId && to == sprintId : from == sprintId && to != sprintId))
                    moves.Add(new BurnMove(item.Id, item.Points.At(at), at));
        return moves.OrderBy(m => m.At).ThenBy(m => m.ItemId).ToList();
    }

    private static List<BurnMove> Completions(IReadOnlyList<BurnItem> items, long sprintId, DateTime after, DateTime upTo)
    {
        var moves = new List<BurnMove>();
        foreach (var item in items)
            foreach (var (at, from, to) in item.Status.Transitions())
                if (at > after && at <= upTo && from != Done && to == Done && item.Sprint.At(at) == sprintId)
                    moves.Add(new BurnMove(item.Id, item.Points.At(at), at));
        return moves.OrderBy(m => m.At).ThenBy(m => m.ItemId).ToList();
    }

    /// <param name="startedAt">The instant the sprint was started: what is in it then is its starting scope.</param>
    /// <param name="startDate">First day of the chart (a calendar day).</param>
    /// <param name="endDate">Last day of the chart (a calendar day).</param>
    /// <param name="completedAt">When the sprint was completed; nothing after it counts.</param>
    /// <param name="nowUtc">Now; days after it have no line (no projection).</param>
    public static BurnResult Burndown(IReadOnlyList<BurnItem> items, long sprintId, DateTime startedAt, DateTime startDate, DateTime endDate, DateTime? completedAt, DateTime nowUtc)
    {
        var first = startDate.Date;
        var count = Math.Max(1, (int)(endDate.Date - first).TotalDays + 1);
        var cap = completedAt ?? nowUtc;
        var start = InSprint(items, sprintId, startedAt);
        var scope = Sum(start);
        var days = new List<BurnDay>();
        List<BurnEntry> latest = start;
        for (var d = 0; d < count; d++)
        {
            var day = first.AddDays(d);
            var dayEnd = day.AddDays(1);
            var ideal = scope * (double)(count - 1 - d) / Math.Max(1, count - 1);
            if (day > cap)
            {
                days.Add(new BurnDay(day, false, null, ideal, new(), new(), new(), new()));
                continue;
            }
            // a finished day is read at its last moment; today as of now (final at the end of the day)
            var upTo = dayEnd <= cap ? dayEnd.AddTicks(-1) : cap;
            var lower = day > startedAt ? day.AddTicks(-1) : startedAt;
            var inSprint = InSprint(items, sprintId, upTo);
            latest = inSprint;
            days.Add(new BurnDay(day, true, Sum(inSprint.Where(e => e.Status != Done)), ideal, inSprint.Where(e => e.Status != Done).ToList(),
                Moves(items, sprintId, Max(lower, startedAt), upTo, true), Moves(items, sprintId, Max(lower, startedAt), upTo, false),
                Completions(items, sprintId, Max(lower, startedAt), upTo)));
        }
        return new BurnResult(scope, start, days, latest.Count(e => e.Points == null));
    }

    private static DateTime Max(DateTime a, DateTime b) => a > b ? a : b;

    /// <summary>A completed sprint's committed points (at its start) and completed points (Done at its completion).</summary>
    public static VelocityResult Velocity(IReadOnlyList<BurnItem> items, long sprintId, DateTime startedAt, DateTime completedAt)
    {
        var committed = InSprint(items, sprintId, startedAt);
        var end = InSprint(items, sprintId, completedAt);
        var done = end.Where(e => e.Status == Done).ToList();
        // the committed items with the status they ended with
        var finalStatus = items.ToDictionary(i => i.Id, i => i.Status.At(completedAt));
        return new VelocityResult(Sum(committed), Sum(done), committed.Select(c => c with { Status = finalStatus[c.ItemId] }).ToList(), done,
            Moves(items, sprintId, startedAt, completedAt, true), Moves(items, sprintId, startedAt, completedAt, false));
    }
}
