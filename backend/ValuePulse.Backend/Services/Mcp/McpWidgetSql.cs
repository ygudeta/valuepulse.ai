using System.Text;

namespace ValuePulse.Backend.API.Services.Mcp;

/// <summary>
/// Reads the SQL an outside client wrote for a dashboard widget and refuses anything it does not understand (fail
/// closed): only listed functions, no SELECT ... INTO, only the product's tables, and, for people who may not see
/// owners-only data, no SELECT * and no whole-row references. Text inside strings and quoted names is never read as code.
/// </summary>
public static class McpWidgetSql
{
    /// <summary>
    /// The tables the query may read (full names), and whether the caller may see every column of them. Columns: the
    /// real column names of those tables. When known, "table.name" must name one of them for a caller who may not see
    /// everything (PostgreSQL reads table.f as f(table), the whole row, when f is not a column).
    /// </summary>
    public sealed record Scope(IReadOnlyCollection<string> Tables, bool SeesEverything, IReadOnlyCollection<string>? Columns = null);

    private enum Kind { Word, Quoted, Text, Number, Punct }

    private readonly record struct Token(Kind Kind, string Value)
    {
        public bool Is(string word) => Kind == Kind.Word && string.Equals(Value, word, StringComparison.OrdinalIgnoreCase);
        public bool Punc(char c) => Kind == Kind.Punct && Value[0] == c;
        public bool IsName => Kind is Kind.Word or Kind.Quoted;
    }

    private static HashSet<string> Set(string words) => new(words.Split(' ', StringSplitOptions.RemoveEmptyEntries), StringComparer.OrdinalIgnoreCase);

    // functions that only compute: nothing here writes, sleeps, reads files or settings, or returns a whole row
    private static readonly HashSet<string> Functions = Set(
        "count sum avg min max round abs ceil ceiling floor coalesce nullif cast try_cast safe_cast extract date_trunc date_part " +
        "lower upper trim ltrim rtrim length len substring substr concat left right replace to_char to_date format_date " +
        "year month day quarter week dayofweek datediff date_diff timestamp_diff dateadd date_add date_sub date timestamp datetime " +
        "iif if greatest least power sqrt ln log exp mod sign row_number rank dense_rank lag lead first_value last_value ntile " +
        "stddev variance percentile_cont percentile_disc median approx_count_distinct countif safe_divide isnull ifnull nvl now " +
        "current_date current_timestamp getdate numeric decimal varchar nvarchar char");

    // words that may stand before "(" without being a function
    private static readonly HashSet<string> Keywords = Set(
        "select from join in exists as over filter group on and or not where case when then else by distinct all any some union " +
        "intersect except having values is between like ilike with using top");

    // "update" / "delete" ... also refuse a data-modifying WITH (WITH x AS (DELETE ... RETURNING ...)) on their own
    private static readonly HashSet<string> Forbidden = Set(
        "into table lateral procedure outfile dumpfile straight_join insert update delete merge drop alter create truncate " +
        "grant revoke copy call exec execute returning");

    // reserved words: they end a list of tables, or cannot be a table's alias
    private static readonly HashSet<string> EndsFrom = Set("where group order having limit union intersect except");
    private static readonly HashSet<string> NotAlias = Set(
        "join left right inner outer full cross natural on using where group order having limit union intersect except offset window fetch for as");

    // "alias.name" can mean name(alias) in PostgreSQL, which would return the whole row. Only used when the tables'
    // columns are unknown; with them, "table.name" must be a real column (an allow-list).
    private static readonly HashSet<string> RowFunctions = Set(
        "row_to_json to_json to_jsonb json_agg jsonb_agg array_agg string_agg text varchar bpchar cstring hstore quote_literal quote_nullable record_out record_send concat concat_ws format " +
        "json_build_array jsonb_build_array json_build_object jsonb_build_object json_object jsonb_object json_strip_nulls jsonb_strip_nulls jsonb_pretty " +
        "any_value array row num_nulls num_nonnulls hstore_to_json hstore_to_jsonb to_char to_tsvector xmlforest xmlagg xmlelement table_to_xml query_to_xml " +
        "cardinality array_to_string array_to_json json_populate_record jsonb_populate_record min max first_value last_value mode count");

    private static McpInputException Refuse(string why) => new(why + " Nothing was created.");

    private static List<Token> Read(string s)
    {
        if (s.Contains('\\') || s.Contains("'''") || s.Contains("\"\"\""))
            throw Refuse("A widget's SQL must not contain backslashes or triple quotes.");
        var list = new List<Token>();
        for (var i = 0; i < s.Length;)
        {
            var c = s[i];
            if (c is ' ' or '\t' or '\r' or '\n') { i++; continue; }
            // comments of any dialect (-- and /* everywhere, // on Snowflake, # on MySQL): text after them is not code
            // to the database but would be to this reader, so none is allowed
            if (c == '-' && CharAt(s, i + 1) == '-' || c == '/' && CharAt(s, i + 1) is '/' or '*')
                throw Refuse("A widget's SQL must not contain comments.");
            if (c is '\'' or '"' or '`' or '[')
            {
                var close = c == '[' ? ']' : c;
                var text = new StringBuilder();
                var j = i + 1;
                for (; j < s.Length; j++)
                {
                    if (s[j] != close) { text.Append(s[j]); continue; }
                    if (j + 1 < s.Length && s[j + 1] == close)
                    {
                        if (c != '\'') throw Refuse("A widget's SQL has a quoted name with a quote inside it.");
                        text.Append(close); j++; continue;
                    }
                    break;
                }
                if (j >= s.Length) throw Refuse("A widget's SQL has a quote that is not closed.");
                var value = text.ToString();
                // [ ] only around a plain name (no spaces): PostgreSQL and BigQuery read [x] as an array of x, so
                // "[emp ]" would carry a whole row past a name check that compares "emp " with "emp"
                if (c == '[' && !(value.Length > 0 && char.IsLetter(value[0]) && value.All(ch => char.IsLetterOrDigit(ch) || ch == '_')))
                    throw Refuse("A widget's SQL must not use [ ] except around a name.");
                list.Add(new Token(c == '\'' ? Kind.Text : Kind.Quoted, value));
                i = j + 1; continue;
            }
            if (char.IsAsciiDigit(c))
            {
                var j = i + 1;
                while (j < s.Length && (char.IsAsciiDigit(s[j]) || s[j] == '.')) j++;
                if (j + 1 < s.Length && s[j] is 'e' or 'E' && (char.IsAsciiDigit(s[j + 1]) || s[j + 1] is '+' or '-'))
                    for (j += 2; j < s.Length && char.IsAsciiDigit(s[j]); j++) { }
                if (j < s.Length && (char.IsLetter(s[j]) || s[j] == '_')) throw Refuse("A widget's SQL has a name that starts with a digit; quote it.");
                list.Add(new Token(Kind.Number, s[i..j]));
                i = j; continue;
            }
            if (char.IsLetter(c) || c == '_')
            {
                var j = i + 1;
                while (j < s.Length && (char.IsLetterOrDigit(s[j]) || s[j] == '_')) j++;
                list.Add(new Token(Kind.Word, s[i..j]));
                i = j; continue;
            }
            if ("().,*+-/%=<>!|:^~".IndexOf(c) < 0) throw Refuse($"A widget's SQL uses '{c}', which is not allowed.");
            list.Add(new Token(Kind.Punct, c.ToString()));
            i++;
        }
        return list;
    }

    private static char CharAt(string s, int i) => i < s.Length ? s[i] : '\0';

    private sealed class Frame
    {
        public bool InFrom;
        /// <summary>extract / substring / trim: a FROM inside is part of the function, not a list of tables.</summary>
        public bool FromIsArgument;
        public string? Cte;
    }

    /// <summary>A table reference matches when it is the table's name, or its name with leading parts left out.</summary>
    private static bool Allowed(IReadOnlyList<string> parts, IEnumerable<string> tables) => tables.Any(t =>
    {
        var full = t.Split('.').Select(p => p.Trim('"', '`', '[', ']')).ToArray();
        return parts.Count <= full.Length && parts.Select((p, i) => string.Equals(p, full[full.Length - parts.Count + i], StringComparison.OrdinalIgnoreCase)).All(x => x);
    });

    public static void Check(string sql, Scope? scope)
    {
        var t = Read(sql);
        var n = t.Count;
        Token At(int i) => i >= 0 && i < n ? t[i] : new Token(Kind.Punct, ";");

        var frames = new Stack<Frame>();
        frames.Push(new Frame());
        // exact spelling: a reference written another way (other case, quoted) is checked as a real table, fail closed
        var ctes = new HashSet<string>(StringComparer.Ordinal);
        var tableNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var realTables = new HashSet<string>(StringComparer.OrdinalIgnoreCase); // real tables and their aliases (not WITH names)
        var declared = new HashSet<int>(); // tokens that name a table or its alias where it is declared
        var expectTable = false;
        var ctePrelude = n > 0 && t[0].Is("with");

        for (var i = ctePrelude ? 1 : 0; i < n; i++)
        {
            var tok = t[i];
            var frame = frames.Peek();

            if (ctePrelude && frames.Count == 1)
            {
                if (!tok.IsName || !At(i + 1).Is("as") || !At(i + 2).Punc('(')) throw Refuse("A widget's WITH must be 'name AS (SELECT …)'.");
                // databases fold unquoted names (PostgreSQL to lower case, Snowflake to upper case) and keep quoted ones
                // exact, so a quoted "Payroll" is not the table payroll. Only plain names are accepted, and later
                // references match them only when spelled exactly the same (see below): anything else is read as a table.
                if (tok.Kind != Kind.Word) throw Refuse("A widget's WITH name must be a plain name, not quoted.");
                if (!At(i + 3).Is("select")) throw Refuse("A widget's WITH must be 'name AS (SELECT …)': only a SELECT may be named.");
                frames.Push(new Frame { Cte = tok.Value });
                declared.Add(i);
                i += 2;
                continue;
            }

            if (expectTable)
            {
                expectTable = false;
                if (tok.Punc('('))
                {
                    if (!At(i + 1).Is("select") && !At(i + 1).Is("values")) throw Refuse("A widget's FROM must name a table or a sub-query.");
                    frames.Push(new Frame());
                    continue;
                }
                if (!tok.IsName) throw Refuse("A widget's FROM must name a table or a sub-query.");
                var parts = new List<string>();
                var first = i;
                while (true)
                {
                    var name = t[i];
                    if (name.Kind == Kind.Quoted && name.Value.Contains('`')) throw Refuse("A widget's table name could not be read.");
                    // BigQuery quotes a whole path at once: `project.dataset.table`
                    parts.AddRange(name.Value.Split('.'));
                    declared.Add(i);
                    if (!At(i + 1).Punc('.') || !At(i + 2).IsName) break;
                    i += 2;
                }
                if (At(i + 1).Punc('(') || At(i + 1).Punc('.')) throw Refuse("A widget must not read from a function.");
                var isCte = i == first && t[i].Kind == Kind.Word && ctes.Contains(t[i].Value);
                if (!isCte)
                {
                    if (scope != null && !Allowed(parts, scope.Tables)) throw Refuse($"A widget reads '{string.Join('.', parts)}', which is not one of the product's tables you may see.");
                    tableNames.Add(parts[^1]);
                    realTables.Add(parts[^1]);
                }
                var a = At(i + 1).Is("as") ? i + 2 : i + 1;
                if (At(a).Kind == Kind.Quoted || At(a).Kind == Kind.Word && !NotAlias.Contains(At(a).Value))
                {
                    tableNames.Add(At(a).Value);
                    if (!isCte) realTables.Add(At(a).Value);
                    declared.Add(a);
                    if (At(a + 1).Punc('(')) throw Refuse("A widget must not rename a table's columns.");
                    i = a;
                }
                // only a clause this reader knows may follow, so no other kind of join can pass as an alias
                if (i + 1 < n && !At(i + 1).Punc(',') && !At(i + 1).Punc(')') && !(At(i + 1).Kind == Kind.Word && NotAlias.Contains(At(i + 1).Value)))
                    throw Refuse($"A widget's SQL has '{At(i + 1).Value}' after a table, which could not be read.");
                continue;
            }

            if (tok.Punc('('))
            {
                var before = At(i - 1);
                var isFunction = before.Kind == Kind.Quoted || before.Kind == Kind.Word && (At(i - 2).Punc('.') || !Keywords.Contains(before.Value));
                if (isFunction && (before.Kind == Kind.Quoted || At(i - 2).Punc('.') || !Functions.Contains(before.Value)))
                    throw Refuse($"A widget uses the function '{before.Value}', which is not allowed here.");
                frames.Push(new Frame { FromIsArgument = before.Is("extract") || before.Is("substring") || before.Is("trim") });
            }
            else if (tok.Punc(')'))
            {
                if (frames.Count == 1) throw Refuse("A widget's SQL has unbalanced brackets.");
                var closed = frames.Pop();
                if (closed.Cte != null)
                {
                    ctes.Add(closed.Cte);
                    if (At(i + 1).Punc(',')) i++;
                    else ctePrelude = false;
                }
            }
            else if (tok.Punc(','))
            {
                if (frame.InFrom) expectTable = true;
            }
            else if (tok.Punc('*'))
            {
                if (scope is { SeesEverything: false } && IsStar(At, i))
                    throw Refuse("List the columns a widget needs instead of SELECT *: some columns may only be seen by the product's owners.");
            }
            else if (tok.Kind == Kind.Word && !At(i - 1).Punc('.'))
            {
                if (Forbidden.Contains(tok.Value)) throw Refuse($"A widget's SQL must only read data ('{tok.Value}' is not allowed).");
                if (tok.Is("with")) throw Refuse("A widget may use WITH only at the start of its SQL.");
                if (tok.Is("from"))
                {
                    var distinctFrom = At(i - 1).Is("distinct") && (At(i - 2).Is("is") || At(i - 2).Is("not"));
                    if (!frame.FromIsArgument && !distinctFrom) { frame.InFrom = true; expectTable = true; }
                }
                else if (tok.Is("join") || tok.Is("apply")) { frame.InFrom = true; expectTable = true; }
                else if (EndsFrom.Contains(tok.Value)) frame.InFrom = false;
            }
        }
        if (frames.Count != 1 || expectTable || ctePrelude) throw Refuse("A widget's SQL is not complete.");

        if (scope is not { SeesEverything: false }) return;
        HashSet<string>? columns = scope.Columns == null ? null : new(scope.Columns.Where(c => !string.IsNullOrEmpty(c)), StringComparer.Ordinal);
        bool IsColumn(Token name) => columns != null && (name.Kind == Kind.Word
            ? columns.Any(c => string.Equals(c, name.Value, StringComparison.OrdinalIgnoreCase))
            : columns.Contains(name.Value));
        for (var i = 0; i < n; i++)
        {
            if (At(i - 1).Punc('.') && t[i].IsName && !declared.Contains(i))
            {
                // "table.name": with the columns known, only a real column of a real table (anything else could be a
                // function applied to the whole row); without them, the known whole-row functions are refused
                var onRealTable = At(i - 2).IsName && realTables.Contains(At(i - 2).Value.Trim());
                if (columns != null ? onRealTable && !IsColumn(t[i]) : RowFunctions.Contains(t[i].Value))
                    throw Refuse($"A widget uses '.{t[i].Value}', which is not a column it may read here.");
            }
            if (t[i].IsName && !declared.Contains(i) && tableNames.Contains(t[i].Value.Trim()) && !At(i + 1).Punc('.') && !At(i - 1).Punc('.') && !At(i - 1).Is("as"))
                throw Refuse($"A widget uses '{t[i].Value}' as a whole row. Name the columns it needs (table.column).");
        }
    }

    /// <summary>True when the "*" at i selects columns (not count(*) and not a multiplication).</summary>
    private static bool IsStar(Func<int, Token> at, int i)
    {
        var before = at(i - 1);
        var after = at(i + 1);
        if (before.Punc('(') && at(i - 2).Is("count") && after.Punc(')')) return false;
        var operandBefore = before.Kind is Kind.Number or Kind.Quoted or Kind.Text || before.Punc(')')
                            || before.Kind == Kind.Word && !before.Is("select") && !before.Is("distinct") && !before.Is("all");
        var operandAfter = after.Kind is Kind.Number or Kind.Quoted or Kind.Text || after.Punc('(') || after.Punc('-') || after.Punc('+')
                           || after.Kind == Kind.Word && !after.Is("from") && !after.Is("except") && !after.Is("exclude") && !after.Is("replace")
                              && !after.Is("ilike") && !after.Is("where") && !after.Is("union");
        return !(operandBefore && operandAfter);
    }
}
