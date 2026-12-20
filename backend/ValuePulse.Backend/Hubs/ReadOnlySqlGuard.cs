namespace ValuePulse.Backend.API.Hubs;

/// <summary>
/// The lexical read-only check for SQL that is stored and then run verbatim for other people (verified answers). It tokenizes
/// the SQL the way a database would (comments, nested block comments, quoted strings, E'' escape strings, dollar quotes,
/// quoted identifiers), so comments or quotes can't hide a write, and then requires exactly one statement that starts with
/// SELECT or WITH and names no write keyword, row lock or function with side effects. Because engines disagree on quoting
/// (backslash escapes, dollar quotes, nested comments, [bracket] identifiers) the SQL is read under every combination of
/// those rules and must pass under each one that reads it cleanly. It runs before the sqlglot parser check, not instead of it.
/// <para>
/// On SQL Server (and Snowflake) the engine has no read-only transaction, so the run is BEGIN TRAN; query; ROLLBACK and this
/// guard is the enforcement for everything a rollback does not undo: sequence calls (NEXT VALUE FOR, seq.NEXTVAL, nextval()),
/// LAST_INSERT_ID(expr), locks, waits, OPENROWSET/OPENQUERY/OPENDATASOURCE, xp_/sp_ procedures, DBCC, KILL, BACKUP, Service
/// Broker, variable assignment (@x = / @x :=), SELECT ... INTO, IDENTITY_INSERT, and T-SQL's statements that need no ';'
/// between them. When in doubt it refuses: a column that shares a refused name can be written as a quoted identifier.
/// </para>
/// </summary>
public static class ReadOnlySqlGuard
{
    public const string NotReadOnly = "Only read-only SELECT queries can be verified";

    private enum Kind { Word, Quoted, Literal, Punct }

    private readonly record struct Tok(Kind Kind, string Text);

    private sealed record Rules(bool Backslash, bool Dollar, bool Nested, bool Brackets, bool MySqlDash);

    private static readonly Rules[] AllRules =
        (from b in new[] { false, true } from d in new[] { false, true } from n in new[] { false, true } from k in new[] { false, true }
         from m in new[] { false, true }
         select new Rules(b, d, n, k, m)).ToArray();

    /// <summary>Keywords that write, lock or change session state; a plain read never needs them (bare words only).</summary>
    private static readonly HashSet<string> WriteKeywords = new(StringComparer.Ordinal)
    {
        "insert", "update", "delete", "merge", "upsert", "into", "create", "alter", "drop", "truncate", "grant", "revoke",
        "call", "exec", "execute", "copy", "vacuum", "lock", "set", "listen", "notify", "prepare", "deallocate", "discard",
        "reset", "begin", "commit", "rollback", "savepoint", "refresh", "reindex", "checkpoint",
        // T-SQL needs no ';' between statements, so a second statement can follow a SELECT directly: refuse the statement
        // words that act outside the transaction (waits, DBCC, kill, backup/restore, Service Broker, variables, control flow)
        "waitfor", "dbcc", "kill", "shutdown", "reconfigure", "backup", "restore", "declare", "raiserror", "goto", "while",
        "deny", "revert", "setuser", "receive", "send", "writetext", "updatetext", "bulk",
    };

    /// <summary>Functions with side effects (sleep, kill, files, sequences, settings, SQL run from a string, remote calls).</summary>
    private static readonly HashSet<string> SideEffectFunctions = new(StringComparer.Ordinal)
    {
        "pg_sleep", "pg_sleep_for", "pg_sleep_until", "pg_terminate_backend", "pg_cancel_backend", "pg_reload_conf",
        "pg_rotate_logfile", "pg_switch_wal", "pg_switch_xlog", "pg_create_restore_point", "pg_promote", "pg_read_file",
        "pg_read_binary_file", "pg_write_file", "pg_file_write", "pg_file_unlink", "pg_file_rename", "pg_ls_dir", "pg_stat_file",
        "pg_logical_emit_message", "pg_notify", "pg_export_snapshot", "pg_import_system_collations", "pg_drop_replication_slot",
        "set_config", "nextval", "setval", "txid_current", "pg_current_xact_id", "query_to_xml", "query_to_xmlschema",
        "query_to_xml_and_xmlschema", "cursor_to_xml", "cursor_to_xmlschema", "load_file", "sys_exec", "sys_eval",
        "xp_cmdshell", "get_lock", "release_lock", "release_all_locks",
        // sequences (Oracle/Snowflake seq.nextval, Postgres nextval) and identity tricks
        "identity_insert",
        // SQL Server remote/ad-hoc sources: run SQL or read files elsewhere, outside the rolled-back transaction
        "openrowset", "openquery", "opendatasource",
        // Oracle packages with effects outside the transaction (locks, pipes, jobs, network, files, SQL from a string)
        "dbms_lock", "dbms_pipe", "dbms_alert", "dbms_scheduler", "dbms_job", "dbms_sql", "dbms_xmlgen", "dbms_aq",
        "utl_http", "utl_file", "utl_tcp", "utl_smtp", "utl_inaddr", "httpuritype",
    };

    /// <summary>Name prefixes of side-effect function families (any name that starts with one is refused).</summary>
    private static readonly string[] SideEffectPrefixes =
    {
        "dblink", "pg_advisory", "pg_try_advisory", "pg_create_", "pg_replication_origin", "system$",
    };

    /// <summary>Names refused only when called, as a column could share the name (sleep(), benchmark(), lo_import() ...).</summary>
    private static readonly HashSet<string> SideEffectCalls = new(StringComparer.Ordinal)
    {
        "sleep", "benchmark", "reflect", "java_method",
    };

    private static readonly string[] SideEffectCallPrefixes = { "lo_", "xp_", "sp_" };

    /// <summary>
    /// System/admin namespaces: a function called through one of them (system.ai.x(), SNOWFLAKE.CORTEX.COMPLETE(),
    /// sys.fn_x(), master.dbo.x()) is refused on every platform; those namespaces hold procedures, notifications, model and
    /// network calls, not plain reads.
    /// </summary>
    private static readonly HashSet<string> AdminNamespaces = new(StringComparer.Ordinal)
    {
        "system", "snowflake", "sys", "master", "msdb", "mysql",
    };

    /// <summary>
    /// Databricks (guard-only, no engine enforcement) refuses these words outright: statements that change tables, caches or
    /// the session, and functions that call out (HTTP, models, secrets, vector search).
    /// </summary>
    private static readonly HashSet<string> DatabricksWords = new(StringComparer.Ordinal)
    {
        "msck", "cache", "uncache", "optimize", "zorder", "analyze", "fsck", "clone", "repair", "add", "jar", "overwrite",
        "http_request", "secret", "try_secret", "vector_search", "ai_query", "remote_query",
    };

    private static readonly string[] DatabricksPrefixes = { "ai_" };

    /// <summary>
    /// ClickHouse statements and table functions that act outside the query: other statements that can follow a SELECT
    /// (attach/detach/rename/exchange/optimize/system/watch/kill), per-query SETTINGS, and table functions that read or write
    /// files, URLs, object stores and other servers, or reach local tables the SQL doesn't name (merge('db', '^re$'), loop,
    /// dictionary, mergeTreeIndex), which table-level access checks can't see. Refused on ClickHouse connections (the server also runs the query with
    /// readonly=1, so this is the second layer, and it names the cause in plain words).
    /// </summary>
    private static readonly HashSet<string> ClickHouseWords = new(StringComparer.Ordinal)
    {
        "attach", "detach", "rename", "exchange", "optimize", "system", "watch", "settings", "outfile", "format",
    };

    private static readonly HashSet<string> ClickHouseCalls = new(StringComparer.Ordinal)
    {
        "url", "urlcluster", "file", "filecluster", "s3", "s3cluster", "hdfs", "hdfscluster", "remote", "remotesecure",
        "cluster", "clusterallreplicas", "mysql", "postgresql", "mongodb", "redis", "jdbc", "odbc", "executable", "input",
        "azureblobstorage", "gcs", "deltalake", "iceberg", "hudi", "sqlite",
        "azureblobstoragecluster", "deltalakecluster", "icebergs3", "icebergazure", "iceberghdfs", "iceberglocal",
        "icebergcluster", "hudicluster", "arrowflight", "paimon", "ytsaurus",
        "merge", "loop", "dictionary", "mergetreeindex", "mergetreeprojection",
    };

    private static bool IsDatabricks(string? platform) => string.Equals(platform?.Trim(), "databricks", StringComparison.OrdinalIgnoreCase);

    private static bool IsClickHouse(string? platform) => string.Equals(platform?.Trim(), "clickhouse", StringComparison.OrdinalIgnoreCase);

    /// <summary>Why this SQL may not be stored or served as a verified answer; null when it is a single read-only query.</summary>
    public static string? Check(string? sql) => Check(sql, null);

    /// <summary>
    /// The check for one platform. Databricks has no engine-level read-only run, so it is deny-by-default: besides the common
    /// rules it refuses any qualified (catalog.schema.fn) function call, which can be a user function with side effects, and
    /// the Databricks statements and functions in <see cref="DatabricksWords"/>.
    /// </summary>
    public static string? Check(string? sql, string? platform)
    {
        if (string.IsNullOrWhiteSpace(sql)) return "Write the SQL first.";
        var readable = 0;
        string? lexError = null;
        foreach (var rules in AllRules)
        {
            var (tokens, error) = Lex(sql, rules);
            if (error != null)
            {
                // an engine that reads quotes this way would refuse the SQL as a syntax error, so nothing hides there
                lexError ??= error;
                continue;
            }
            readable++;
            if (Inspect(tokens, IsDatabricks(platform), IsClickHouse(platform)) is { } why) return why;
        }
        return readable == 0 ? $"{NotReadOnly} ({lexError})." : null;
    }

    private static string? Inspect(List<Tok> tokens, bool databricks, bool clickhouse = false)
    {
        var end = tokens.Count;
        while (end > 0 && tokens[end - 1] is { Kind: Kind.Punct, Text: ";" }) end--;
        if (end == 0) return "Write the SQL first.";
        for (var i = 0; i < end; i++)
            if (tokens[i] is { Kind: Kind.Punct, Text: ";" })
                return $"{NotReadOnly}, one statement only (remove the ';' and what follows it).";

        var first = 0;
        while (first < end && tokens[first] is { Kind: Kind.Punct, Text: "(" }) first++;
        if (first >= end || tokens[first].Kind != Kind.Word || tokens[first].Text is not ("select" or "with"))
            return $"{NotReadOnly} (it must start with SELECT or WITH).";

        for (var i = 0; i < end; i++)
        {
            var t = tokens[i];
            var name = t.Text;
            var called = i + 1 < end && tokens[i + 1] is { Kind: Kind.Punct, Text: "(" };
            if (t.Kind == Kind.Word && WriteKeywords.Contains(name)) return Refused(name);
            if (t.Kind == Kind.Punct && t.Text == "@var") return Refused("@variable");
            if (t.Kind == Kind.Punct && t.Text == ":=") return Refused(":=");
            // Snowflake client commands (!set, !source, !system ...) and notebook magics (%sh, %python, %run)
            if (t.Kind == Kind.Punct && t.Text == "!") return Refused("!");
            if (t.Kind == Kind.Punct && t.Text == "%magic") return Refused("%magic");
            if (t.Kind != Kind.Word && t.Kind != Kind.Quoted) continue;
            // NEXT VALUE FOR seq (SQL Server / ANSI) advances the sequence even when the transaction is rolled back
            if (t.Kind == Kind.Word && name == "next" && i + 2 < end && tokens[i + 1] is { Kind: Kind.Word, Text: "value" }
                && tokens[i + 2] is { Kind: Kind.Word, Text: "for" })
                return Refused("next value for");
            // MySQL LAST_INSERT_ID(expr) sets the value the session returns next; LAST_INSERT_ID() only reads it
            if (name == "last_insert_id" && called && !(i + 2 < end && tokens[i + 2] is { Kind: Kind.Punct, Text: ")" }))
                return Refused("last_insert_id(expr)");
            // T-SQL USE db switches the session's database; MySQL's USE INDEX / USE KEY hint is a plain read
            if (t.Kind == Kind.Word && name == "use" && !(i + 1 < end && tokens[i + 1] is { Kind: Kind.Word, Text: "index" or "key" }))
                return Refused("use");
            // T-SQL OPEN/CLOSE SYMMETRIC KEY / MASTER KEY change what the session can decrypt
            if (t.Kind == Kind.Word && name is "open" or "close" && i + 1 < end
                && tokens[i + 1] is { Kind: Kind.Word, Text: "symmetric" or "master" or "all" })
                return Refused(name + " " + tokens[i + 1].Text);
            if (t.Kind == Kind.Word && name == "for" && i + 1 < end && tokens[i + 1] is { Kind: Kind.Word, Text: "share" or "key" or "no" })
                return Refused("for " + tokens[i + 1].Text);
            if (SideEffectFunctions.Contains(name) || SideEffectPrefixes.Any(p => name.StartsWith(p, StringComparison.Ordinal)))
                return Refused(name);
            if (called && (SideEffectCalls.Contains(name) || SideEffectCallPrefixes.Any(p => name.StartsWith(p, StringComparison.Ordinal))))
                return Refused(name);
            if (called && Namespace(tokens, i) is { } ns)
            {
                if (AdminNamespaces.Contains(ns)) return Refused(ns + "." + name);
                if (databricks) return Refused(ns + "." + name + " (qualified functions can't be verified on Databricks)");
            }
            // a quoted column that shares a name stays readable; the bare word, or any call by that name, is refused
            if (clickhouse && ((t.Kind == Kind.Word && ClickHouseWords.Contains(name)) || (called && ClickHouseCalls.Contains(name))))
                return Refused(name);
            if (databricks && ((t.Kind == Kind.Word && DatabricksWords.Contains(name))
                || (called && (DatabricksWords.Contains(name) || DatabricksPrefixes.Any(p => name.StartsWith(p, StringComparison.Ordinal))))))
                return Refused(name);
        }
        return null;
    }

    /// <summary>The first part of a qualified name ending at <paramref name="i"/> (a.b.fn: "a"); null when it is not qualified.</summary>
    private static string? Namespace(List<Tok> tokens, int i)
    {
        string? first = null;
        var j = i;
        while (j >= 2 && tokens[j - 1] is { Kind: Kind.Punct, Text: "." } && tokens[j - 2].Kind is Kind.Word or Kind.Quoted)
        {
            first = tokens[j - 2].Text;
            j -= 2;
        }
        return first;
    }

    private static string Refused(string what) => $"{NotReadOnly} ('{what}' isn't allowed).";

    private static bool AtLineStart(string s, int i)
    {
        for (var k = i - 1; k >= 0; k--)
        {
            if (s[k] == '\n' || s[k] == '\r') return true;
            if (!char.IsWhiteSpace(s[k])) return false;
        }
        return true;
    }

    private static bool IdentStart(char c) => char.IsLetter(c) || c == '_';
    private static bool IdentPart(char c) => char.IsLetterOrDigit(c) || c == '_' || c == '$';

    private static (List<Tok> Tokens, string? Error) Lex(string s, Rules rules)
    {
        var tokens = new List<Tok>();
        var i = 0;
        while (i < s.Length)
        {
            var c = s[i];
            var next = i + 1 < s.Length ? s[i + 1] : '\0';
            if (char.IsWhiteSpace(c)) { i++; continue; }

            // MySQL: '--' starts a comment only when followed by whitespace/control char (or the end); 'SELECT 1--1 INTO ...' is not a comment there
            var dashComment = c == '-' && next == '-'
                && (!rules.MySqlDash || i + 2 >= s.Length || char.IsWhiteSpace(s[i + 2]) || char.IsControl(s[i + 2]));
            if (dashComment)
            {
                while (i < s.Length && s[i] != '\n') i++;
                continue;
            }

            if (c == '/' && next == '*')
            {
                if (i + 2 < s.Length && s[i + 2] == '!') return (tokens, "executable /*! */ comments aren't allowed");
                var depth = 1;
                i += 2;
                while (i < s.Length && depth > 0)
                {
                    if (rules.Nested && s[i] == '/' && i + 1 < s.Length && s[i + 1] == '*') { depth++; i += 2; }
                    else if (s[i] == '*' && i + 1 < s.Length && s[i + 1] == '/') { depth--; i += 2; }
                    else i++;
                }
                if (depth > 0) return (tokens, "a /* comment is never closed");
                continue;
            }

            if (c == '\'')
            {
                // E'...' (Postgres) always takes backslash escapes; other strings only when the rules say so
                var escapes = rules.Backslash;
                // Oracle alternative quoting q'[...]' / nq'{...}' has its own delimiters, so the plain quote rules would
                // read its body as tokens (or end it early). Refuse it under every rule set instead of guessing.
                if (i > 0 && (s[i - 1] == 'q' || s[i - 1] == 'Q') && tokens.Count > 0
                    && tokens[^1] is { Kind: Kind.Word, Text: "q" or "nq" })
                    return (tokens, "Oracle q'...' quoted strings aren't allowed");
                if (tokens.Count > 0 && tokens[^1] is { Kind: Kind.Word, Text: "e" } && i > 0 && (s[i - 1] == 'e' || s[i - 1] == 'E'))
                {
                    tokens.RemoveAt(tokens.Count - 1);
                    escapes = true;
                }
                if (!ReadQuoted(s, ref i, '\'', escapes, out _)) return (tokens, "a quote is never closed");
                tokens.Add(new Tok(Kind.Literal, "'"));
                continue;
            }

            if (c == '"' || c == '`')
            {
                if (!ReadQuoted(s, ref i, c, c == '"' && rules.Backslash, out var body)) return (tokens, "a quoted name is never closed");
                tokens.Add(new Tok(Kind.Quoted, body.ToLowerInvariant()));
                continue;
            }

            if (c == '[' && rules.Brackets)
            {
                if (!ReadQuoted(s, ref i, ']', false, out var body)) return (tokens, "a [name] is never closed");
                tokens.Add(new Tok(Kind.Quoted, body.ToLowerInvariant()));
                continue;
            }

            if (c == '&' && (next == '"' || next == '\'') && i > 0 && (s[i - 1] == 'u' || s[i - 1] == 'U')
                && tokens.Count > 0 && tokens[^1] is { Kind: Kind.Word, Text: "u" })
                return (tokens, "U&'...' escaped names aren't allowed");

            if (c == '$' && rules.Dollar)
            {
                var j = i + 1;
                while (j < s.Length && (j == i + 1 ? IdentStart(s[j]) : (char.IsLetterOrDigit(s[j]) || s[j] == '_'))) j++;
                if (j < s.Length && s[j] == '$')
                {
                    var tag = s.Substring(i, j - i + 1);
                    var close = s.IndexOf(tag, j + 1, StringComparison.Ordinal);
                    if (close < 0) return (tokens, "a $$ quote is never closed");
                    tokens.Add(new Tok(Kind.Literal, "$"));
                    i = close + tag.Length;
                    continue;
                }
            }

            if (IdentStart(c))
            {
                var start = i;
                while (i < s.Length && IdentPart(s[i])) i++;
                tokens.Add(new Tok(Kind.Word, s[start..i].ToLowerInvariant()));
                continue;
            }

            if (char.IsDigit(c) || (c == '.' && char.IsDigit(next)))
            {
                while (i < s.Length && (char.IsDigit(s[i]) || s[i] == '.')) i++;
                if (i < s.Length && (s[i] == 'e' || s[i] == 'E'))
                {
                    var k = i + 1;
                    if (k < s.Length && (s[k] == '+' || s[k] == '-')) k++;
                    if (k < s.Length && char.IsDigit(s[k])) { i = k; while (i < s.Length && char.IsDigit(s[i])) i++; }
                }
                tokens.Add(new Tok(Kind.Literal, "0"));
                continue;
            }

            if (c == '@')
            {
                // '@@name' is a system value (read); '@name', '@"name"', '@`name`', '@'name'' is a local/user variable
                // (T-SQL SELECT @x = ..., MySQL @x := ...) or a Snowflake stage: refused
                if (next == '@') { tokens.Add(new Tok(Kind.Punct, "@@")); i += 2; continue; }
                if (IdentStart(next) || next is '"' or '`' or '\'' or '[') { tokens.Add(new Tok(Kind.Punct, "@var")); i++; continue; }
            }

            if (c == ':' && next == '=') { tokens.Add(new Tok(Kind.Punct, ":=")); i += 2; continue; }
            if (c == '!' && next == '=') { tokens.Add(new Tok(Kind.Punct, "!=")); i += 2; continue; }
            if (c == '%' && IdentStart(next) && AtLineStart(s, i)) { tokens.Add(new Tok(Kind.Punct, "%magic")); i++; continue; }

            tokens.Add(new Tok(Kind.Punct, c.ToString()));
            i++;
        }
        return (tokens, null);
    }

    /// <summary>Reads a quoted run starting at <paramref name="i"/> (the opening char); a doubled closing char is part of it.</summary>
    private static bool ReadQuoted(string s, ref int i, char close, bool backslash, out string body)
    {
        var sb = new System.Text.StringBuilder();
        i++; // past the opening quote
        while (i < s.Length)
        {
            var c = s[i];
            if (backslash && c == '\\' && i + 1 < s.Length) { sb.Append(s[i + 1]); i += 2; continue; }
            if (c == close)
            {
                if (i + 1 < s.Length && s[i + 1] == close) { sb.Append(close); i += 2; continue; }
                i++;
                body = sb.ToString();
                return true;
            }
            sb.Append(c);
            i++;
        }
        body = sb.ToString();
        return false;
    }
}
