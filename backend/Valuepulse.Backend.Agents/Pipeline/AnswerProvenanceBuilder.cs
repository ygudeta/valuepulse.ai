using System.Text.RegularExpressions;
using ValuePulse.Backend.API.Hubs.Mapper;

namespace Valuepulse.Backend.Agents.Pipeline
{
    /// <summary>
    /// Builds the provenance of an answer's numbers from what the answer already holds (SQL, tables, definitions, row
    /// counts). Pure and synchronous: no model call, no query. Unknown details stay unknown (null / empty).
    /// </summary>
    public static class AnswerProvenanceBuilder
    {
        private static readonly string[] Enders = { "GROUP", "ORDER", "HAVING", "LIMIT", "QUALIFY", "UNION", "WINDOW", "FETCH", "OFFSET", "INTERSECT", "EXCEPT" };

        /// <param name="visibleTables">Tables the SQL read, already limited to those the reader may see.</param>
        /// <param name="resultRows">Rows of the answer's result (null when not known).</param>
        /// <param name="singleValue">The number of a one-row, one-aggregate answer (null when not known).</param>
        public static AnswerProvenanceDto Build(string? sql, string? product, IEnumerable<string> visibleTables,
            IEnumerable<ProvenanceMetricDto> metrics, long? resultRows, double? singleValue, IEnumerable<string>? hiddenColumns = null, IEnumerable<string>? measureColumns = null, IEnumerable<string>? hiddenTables = null, IEnumerable<string>? primaryKeys = null, bool withholdQuery = false)
        {
            var p = new AnswerProvenanceDto
            {
                Product = string.IsNullOrWhiteSpace(product) ? null : product,
                Tables = visibleTables.Where(t => !string.IsNullOrWhiteSpace(t)).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
                Metrics = metrics.ToList(),
                Sql = string.IsNullOrWhiteSpace(sql) ? null : sql,
                MeasureColumns = (measureColumns ?? Enumerable.Empty<string>()).Where(c => !string.IsNullOrWhiteSpace(c)).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
            };
            (p.Filters, p.FiltersKnown) = Filters(sql);
            // fail closed: a condition on a column the reader may not see could give its values away, so no filter is
            // listed and the SQL is not offered from the popover
            var hidden = (hiddenColumns ?? Enumerable.Empty<string>()).Where(h => !string.IsNullOrWhiteSpace(h)).ToList();
            bool Mentions(string text, string col) => Regex.IsMatch(text, @"(?<![A-Za-z0-9_])" + Regex.Escape(col) + @"(?![A-Za-z0-9_])", RegexOptions.IgnoreCase);
            if (hidden.Count > 0 && p.Filters.Any(f => hidden.Any(h => Mentions(f, h))))
            {
                p.Filters = new List<string>();
                p.FiltersKnown = false;
            }
            // SQL: fail closed. A query can read a restricted column without naming it (SELECT *, alias.*, a CTE or a
            // subquery), so when the reader has restricted columns in the tables read, the SQL is withheld unless it
            // names its columns plainly (no wildcard, no CTE, no subquery) and none of them is restricted. An SQL that
            // names an owner-only table is always withheld.
            var ownerOnly = (hiddenTables ?? Enumerable.Empty<string>()).Where(t => !string.IsNullOrWhiteSpace(t)).ToList();
            var namesOwnerOnly = p.Sql != null && ownerOnly.Any(t => Mentions(p.Sql, t));
            var opaque = p.Sql != null && (Regex.IsMatch(Regex.Replace(p.Sql, @"COUNT\s*\(\s*\*\s*\)", "", RegexOptions.IgnoreCase), @"\*")
                || Regex.IsMatch(p.Sql, @"\bWITH\b|\(\s*SELECT\b", RegexOptions.IgnoreCase));
            if (p.Sql != null && (namesOwnerOnly || (hidden.Count > 0 && (opaque || hidden.Any(h => Mentions(p.Sql!, h))))))
                p.Sql = null;
            if (namesOwnerOnly)
            {
                p.Filters = new List<string>();
                p.FiltersKnown = false;
            }
            // metric name, formula and meaning can name a restricted column (SUM(salary)): withhold the text. A name may be
            // the expression itself or a readable form of an alias ("base_salary" -> "Base salary"), so "_" and spaces
            // count as the same.
            bool NameMentions(string name, string hiddenName) => Regex.IsMatch(name,
                @"(?<![A-Za-z0-9])" + string.Join(@"[_\s]+", Regex.Split(hiddenName, @"[_\s]+").Select(Regex.Escape)) + @"(?![A-Za-z0-9])",
                RegexOptions.IgnoreCase);
            foreach (var mt in p.Metrics)
            {
                if (hidden.Concat(ownerOnly).Any(h => NameMentions(mt.Name, h)))
                    (mt.Name, mt.Certification) = ("", null);
                if (mt.Formula != null && (hidden.Any(h => Mentions(mt.Formula, h)) || ownerOnly.Any(t => Mentions(mt.Formula, t))))
                    mt.Formula = null;
                if (mt.Meaning != null && (hidden.Any(h => Mentions(mt.Meaning, h)) || ownerOnly.Any(t => Mentions(mt.Meaning, t))))
                    mt.Meaning = null;
            }
            // the columns of something the SQL reads are not known, so what may be protected is not known either; nor is
            // it when there is something to protect and the SQL's own text can't be read for sure. The columns of an owner-only
            // table are not listed as protected, so a formula over it (SUM(base_pay)) is withheld too
            if (withholdQuery || namesOwnerOnly || ((hidden.Count > 0 || ownerOnly.Count > 0) && !string.IsNullOrWhiteSpace(sql) && Ambiguous(sql)))
            {
                p.Sql = null;
                p.Filters = new List<string>();
                p.FiltersKnown = false;
                foreach (var mt in p.Metrics)
                {
                    (mt.Formula, mt.Meaning) = (null, null);
                    // a composed metric is named from the query's own text (its expression or alias): withheld with it
                    if (mt.Kind == "composed") mt.Name = "";
                }
            }

            var aggregates = string.IsNullOrWhiteSpace(sql) ? new List<string>() : Aggregates(sql);
            // COUNT(*), or a count of a table's primary key (distinct or not) over a single table: each row has its own key,
            // so the number is the rows it counted
            var keys = (primaryKeys ?? Enumerable.Empty<string>()).Where(k => !string.IsNullOrWhiteSpace(k)).ToList();
            // The label for the row count of a one-number count, or null when the number does not say how many rows it counted.
            // A key known from the metadata: "rows aggregated". A column that merely follows the naming of a table's own
            // identifier ("id", "<table>_id") is said as what it is: distinct values of that column.
            string? CountLabel(string aggregate)
            {
                if (Regex.IsMatch(aggregate, @"^COUNT\s*\(\s*\*\s*\)$", RegexOptions.IgnoreCase)) return "rows aggregated";
                var key = Regex.Match(aggregate, @"^COUNT\s*\(\s*(DISTINCT\s+)?(?:[`""\w]+\.)?[`""]?(\w+)[`""]?\s*\)$", RegexOptions.IgnoreCase);
                if (!key.Success || Regex.IsMatch(sql ?? "", @"\bJOIN\b|\bWITH\b|\(\s*SELECT\b|\bGROUP\s+BY\b", RegexOptions.IgnoreCase)) return null;
                var col = key.Groups[2].Value;
                if (keys.Any(k => string.Equals(k, col, StringComparison.OrdinalIgnoreCase))) return "rows aggregated";
                var named = string.Equals(col, "id", StringComparison.OrdinalIgnoreCase)
                    || p.Tables.Any(t => string.Equals(col, t.Split('.').Last().Trim('`') + "_id", StringComparison.OrdinalIgnoreCase));
                // without DISTINCT, COUNT(col) counts the non-null values of that column
                return !named ? null : key.Groups[1].Success ? $"distinct {col} values" : $"non-null {col} values";
            }
            var countLabel = aggregates.Count == 1 ? CountLabel(aggregates[0]) : null;
            if (resultRows == 1 && singleValue is { } v && v >= 0 && v == Math.Floor(v) && countLabel != null && IsPlainCount(sql))
            {
                // one count over one group: the number is what it counted
                p.RowCount = (long)v;
                p.RowCountLabel = countLabel;
            }
            else if (resultRows is > 1)
            {
                p.RowCount = resultRows;
                p.RowCountLabel = "rows in the result";
            }
            return p;
        }

        /// <summary>
        /// True when the number shown is the count itself: the outer SELECT list is one COUNT (optionally named), with no
        /// arithmetic or other function around it, and no GROUP BY, DISTINCT rows or set operation anywhere (a count over
        /// a grouped subquery or CTE counts groups). Anything else says nothing about how many rows were aggregated.
        /// </summary>
        private static bool IsPlainCount(string? sql)
        {
            if (string.IsNullOrWhiteSpace(sql)) return false;
            var text = Regex.Replace(sql, @"--[^\n]*|/\*[\s\S]*?\*/", " ").Trim().TrimEnd(';');
            if (Regex.IsMatch(Code(text), @"\b(GROUP\s+BY|SELECT\s+DISTINCT|UNION|INTERSECT|EXCEPT)\b", RegexOptions.IgnoreCase)) return false;
            var depth = 0;
            int select = -1, from = -1;
            for (var i = 0; i < text.Length; i++)
            {
                var c = text[i];
                if (c == '\'' || c == '"' || c == '`') { i = SkipQuoted(text, i); continue; }
                if (c == '(') { depth++; continue; }
                if (c == ')') { depth--; continue; }
                if (depth != 0 || !char.IsLetter(c) || (i > 0 && (char.IsLetterOrDigit(text[i - 1]) || text[i - 1] == '_'))) continue;
                var word = ReadWord(text, i).ToUpperInvariant();
                if (word == "SELECT" && select < 0) select = i + word.Length;
                else if (word == "FROM" && select >= 0 && from < 0) from = i;
                i += word.Length - 1;
            }
            return select >= 0 && from >= 0
                && Regex.IsMatch(text[select..from], @"^\s*COUNT\s*\((?:[^()]|\([^()]*\))*\)(\s+(AS\s+)?[`""]?\w+[`""]?)?\s*$", RegexOptions.IgnoreCase);
        }

        /// <summary>
        /// Whether a saved query's text may be shown to a reader. <paramref name="readableTables"/> holds only the tables
        /// the reader may see, each with its protected columns. Fails closed: a table that is not among them, a query whose
        /// tables can't be told for sure, or one that could read a protected column (named, or through a wildcard) says no.
        /// </summary>
        public static bool MayShowQuery(string? sql, IReadOnlyDictionary<string, IReadOnlyCollection<string>> readableTables)
        {
            var names = TablesRead(sql);
            var tables = new Dictionary<string, IReadOnlyCollection<string>>(readableTables, StringComparer.OrdinalIgnoreCase);
            if (names == null || names.Count == 0 || names.Any(n => !tables.ContainsKey(n))) return false;
            var hidden = names.SelectMany(n => tables[n]).ToList();
            if (hidden.Count == 0) return true;
            // what is shown is the query's text, over tables already checked: it may not name a protected column, nor read
            // columns through a wildcard. A CTE or subquery that names its columns is as plain as a flat query.
            return !Regex.Replace(Code(sql!), @"COUNT\s*\(\s*\*\s*\)", "", RegexOptions.IgnoreCase).Contains('*')
                && !hidden.Any(h => Regex.IsMatch(sql!, @"(?<![A-Za-z0-9_])" + Regex.Escape(h) + @"(?![A-Za-z0-9_])", RegexOptions.IgnoreCase));
        }

        /// <summary>The readable tables without those the reader is denied at table level (a query naming one then fails <see cref="MayShowQuery"/>).</summary>
        public static IReadOnlyDictionary<string, IReadOnlyCollection<string>> WithoutTables(
            IReadOnlyDictionary<string, IReadOnlyCollection<string>> readableTables, IEnumerable<string> deniedTables)
        {
            var denied = new HashSet<string>(deniedTables ?? Array.Empty<string>(), StringComparer.OrdinalIgnoreCase);
            return readableTables.Where(t => !denied.Contains(t.Key)).ToDictionary(t => t.Key, t => t.Value, StringComparer.OrdinalIgnoreCase);
        }

        /// <summary>
        /// A dashboard widget's query details: its query and, when it has one, the template board filters are applied to
        /// must both pass, so a filter is never described over a table or column the reader may not see.
        /// </summary>
        public static bool MayShowWidgetQuery(string? sql, string? template, IReadOnlyDictionary<string, IReadOnlyCollection<string>> readableTables) =>
            MayShowQuery(sql, readableTables) && (string.IsNullOrWhiteSpace(template) || MayShowQuery(template, readableTables));

        /// <summary>The SQL without comments and with its text values emptied. Quoted names are kept whole, so an
        /// apostrophe inside one ("o'brien") does not start a text value that would swallow the SQL after it.</summary>
        private static string Code(string sql) =>
            Regex.Replace(sql, @"""(?:[^""\\]|\\.|"""")*""|`[^`]*`|\[[A-Za-z_][^\[\]]*\]|'(?:[^'\\]|\\.|'')*'|--[^\n]*|/\*[\s\S]*?\*/",
                m => m.Value[0] switch { '\'' => "''", '-' or '/' => " ", _ => m.Value });

        /// <summary>
        /// True when dialects disagree on where a value, a name or a comment in the SQL ends (or one never ends), so what
        /// is text and what is SQL can't be told: any backslash, triple or q'..' quoting, U&amp; names, and outside quotes
        /// and comments a "#" or "$"; a "--" not followed by a space; a nested or executable block comment.
        /// </summary>
        private static bool Ambiguous(string sql)
        {
            if (sql.Contains('\\') || sql.Contains("'''") || sql.Contains("\"\"\"")) return true;
            for (var i = 0; i < sql.Length; i++)
            {
                var c = sql[i];
                var next = i + 1 < sql.Length ? sql[i + 1] : ' ';
                if (c is '\'' or '"' or '`' || (c == '[' && (char.IsLetter(next) || next == '_')))
                {
                    var close = c == '[' ? ']' : c;
                    var end = sql.IndexOf(close, i + 1);
                    if (end < 0) return true;
                    i = end; // a doubled quote reads as two values side by side, which hides nothing
                }
                else if (c == '-' && next == '-')
                {
                    if (i + 2 < sql.Length && !char.IsWhiteSpace(sql[i + 2]) && sql[i + 2] != '-') return true;
                    var end = sql.IndexOf('\n', i);
                    i = end < 0 ? sql.Length : end;
                }
                else if (c == '/' && next == '*')
                {
                    var end = sql.IndexOf("*/", i + 2, StringComparison.Ordinal);
                    if (end < 0 || sql[i + 2] == '!' || sql[(i + 2)..end].Contains("/*")) return true;
                    i = end + 1;
                }
                else if (c is '#' or '$') return true;
                else if (c is 'q' or 'Q' or 'u' or 'U' && (i == 0 || !(char.IsLetterOrDigit(sql[i - 1]) || sql[i - 1] == '_') || sql[i - 1] is 'n' or 'N')
                    && next == (c is 'q' or 'Q' ? '\'' : '&')) return true;
            }
            return false;
        }

        /// <summary>
        /// The tables the SQL reads (last part of each name, CTE names left out), or null when that can't be told for sure:
        /// a comma join, a parenthesised table, or another form not read here. A name is a CTE only after that CTE of the
        /// leading WITH has closed; before that, or inside its own body, it is the real table of the same name.
        /// </summary>
        public static List<string>? TablesRead(string? sql)
        {
            if (string.IsNullOrWhiteSpace(sql) || Ambiguous(sql)) return null;
            // EXTRACT(year FROM d), TRIM(x FROM y): a FROM that names no table. A subquery inside one does read a table,
            // and is not read here, so it can't be told.
            var subquery = false;
            var code = Regex.Replace(Code(sql), @"\b(EXTRACT|SUBSTRING|SUBSTR|TRIM|OVERLAY|POSITION)\s*\((?:[^()]|\([^()]*\))*\)", m =>
            {
                subquery |= Regex.IsMatch(m.Value, @"\bSELECT\b", RegexOptions.IgnoreCase);
                return "0";
            }, RegexOptions.IgnoreCase);
            if (subquery) return null;
            var t = Regex.Matches(code, @"`[^`]*`|""[^""]*""|\[[\w .$-]*\]|[\w-]+|\S").Select(m => m.Value).ToList();
            bool Is(int i, string word) => i < t.Count && t[i].Equals(word, StringComparison.OrdinalIgnoreCase);
            bool IsName(int i) => i < t.Count && (char.IsLetterOrDigit(t[i][0]) || t[i][0] is '_' or '`' or '"' || (t[i][0] == '[' && t[i].Length > 1));
            static string Unquote(string s) => s.Trim('`', '"', '[', ']').Split('.').Last();
            int Closing(int open)
            {
                var depth = 0;
                for (var i = open; i < t.Count; i++)
                    if (t[i] == "(") depth++;
                    else if (t[i] == ")" && --depth == 0) return i;
                return -1;
            }

            var tables = new List<string>();
            var steps = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase); // CTE name -> where its body closes
            for (var i = 0; i < t.Count; i++)
            {
                if (t[i] == ";") { steps.Clear(); continue; }
                if (Is(i, "TABLE") || Is(i, "APPLY") || Is(i, "STRAIGHT_JOIN")) return null;
                if (Is(i, "WITH") && (i == 0 || t[i - 1] == ";"))
                {
                    var c = Is(i + 1, "RECURSIVE") ? i + 2 : i + 1;
                    while (true)
                    {
                        if (!IsName(c)) return null;
                        var step = Unquote(t[c++]);
                        if (Is(c, "("))
                        {
                            c = Closing(c) + 1;
                            if (c == 0) return null;
                        }
                        if (!Is(c++, "AS")) return null;
                        if (Is(c, "NOT")) c++;
                        if (Is(c, "MATERIALIZED")) c++;
                        var end = Is(c, "(") ? Closing(c) : -1;
                        if (end < 0) return null;
                        steps[step] = end;
                        if (!Is(end + 1, ",")) break;
                        c = end + 2;
                    }
                    continue;
                }
                var from = Is(i, "FROM");
                if (!from && !Is(i, "JOIN")) continue;
                var j = i + 1;
                int rest;
                if (Is(j, "("))
                {
                    var inner = j;
                    while (Is(inner, "(")) inner++;
                    if (!Is(inner, "SELECT") && !Is(inner, "WITH")) return null;
                    rest = j; // the subquery's own FROM is read when the loop gets there
                }
                else
                {
                    if (!IsName(j)) return null;
                    var parts = 1;
                    while (Is(j + 1, ".") && IsName(j + 2)) { j += 2; parts++; }
                    var name = Unquote(t[j]);
                    if (!(parts == 1 && steps.TryGetValue(name, out var closed) && closed < i)) tables.Add(name);
                    rest = j + 1;
                }
                if (!from) continue;
                // the rest of this FROM clause: a comma at its own level names another table
                var level = 0;
                for (var k = rest; k < t.Count && t[k] != ";"; k++)
                {
                    if (t[k] == "(") level++;
                    else if (t[k] == ")") { if (--level < 0) break; }
                    else if (level > 0) continue;
                    else if (t[k] == ",") return null;
                    else if (Is(k, "WHERE") || Enders.Any(e => Is(k, e))) break;
                }
            }
            return tables.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        /// <summary>
        /// Every cell of every measure column, with its column and row identity, so a number in the summary text can be
        /// matched to the cell it quotes. A row is known by its position only: no other value of the row goes along.
        /// </summary>
        public static List<ProvenanceColumnDto> CellsOf(IList<string>? names, IEnumerable<IEnumerable<object?>>? rows, IEnumerable<string>? hiddenColumns = null)
        {
            var cells = new List<ProvenanceColumnDto>();
            var data = rows?.Select(r => r.ToList()).ToList();
            var (measures, _) = MeasuresOf(names, data);
            if (names == null || data == null || measures.Count == 0) return cells;
            var hidden = new HashSet<string>(hiddenColumns ?? Enumerable.Empty<string>(), StringComparer.OrdinalIgnoreCase);
            for (var c = 0; c < names.Count; c++)
            {
                if (!measures.Contains(names[c]) || hidden.Contains(names[c])) continue;
                var values = data.Select(r => Number(c < r.Count ? r[c] : null)).ToList();
                var words = names[c].Replace('_', ' ');
                var format = Regex.IsMatch(words, @"\b(rate|share|ratio|pct|percent|percentage)s?\b", RegexOptions.IgnoreCase)
                    ? (values.Max(v => Math.Abs(v ?? 0)) <= 1.0001 ? "percent" : "percent100")
                    : Regex.IsMatch(words, @"\b(revenue|sales|cost|price|fare|spend|profit|income|amount)s?\b", RegexOptions.IgnoreCase) ? "currency" : "number";
                cells.Add(new ProvenanceColumnDto { Column = names[c], Format = format, Values = values });
            }
            return cells;
        }

        private static double? Number(object? cell) =>
            double.TryParse(cell?.ToString()?.Replace(",", ""), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var d) && double.IsFinite(d) ? d : null;

        /// <summary>
        /// The measure columns of a result and their values (read from the result itself): a column is a measure when
        /// every filled cell is a number and its name does not say id, key, code, year, month, date, zip or rank.
        /// </summary>
        public static (List<string> Columns, List<double> Values) MeasuresOf(IList<string>? names, IEnumerable<IEnumerable<object?>>? rows)
        {
            var columns = new List<string>();
            var values = new List<double>();
            if (names == null || rows == null) return (columns, values);
            var data = rows.Select(r => r.ToList()).ToList();
            if (data.Count == 0) return (columns, values);
            for (var c = 0; c < names.Count; c++)
            {
                var name = names[c];
                if (string.IsNullOrWhiteSpace(name) || Regex.IsMatch(name, @"(^|_|\s)(id|key|code|year|month|day|date|zip|zipcode|rank|number)$|^(id|year|month|date)(_|\s|$)", RegexOptions.IgnoreCase)) continue;
                var cells = data.Select(r => c < r.Count ? r[c] : null).Where(x => x != null && x.ToString() != "").ToList();
                if (cells.Count == 0) continue;
                var parsed = new List<double>();
                foreach (var cell in cells)
                {
                    if (!double.TryParse(cell!.ToString()!.Replace(",", ""), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var d)) { parsed = null!; break; }
                    parsed.Add(d);
                }
                if (parsed == null) continue;
                columns.Add(name);
                values.AddRange(parsed);
            }
            return (columns, values);
        }

        /// <summary>The conditions of the query's outer WHERE; known=false when a WHERE exists only where it can't be read safely.</summary>
        public static (List<string> Filters, bool Known) Filters(string? sql)
        {
            var list = new List<string>();
            if (string.IsNullOrWhiteSpace(sql)) return (list, false);
            var text = sql.Trim().TrimEnd(';');
            var depth = 0;
            var start = -1;
            var end = text.Length;
            for (var i = 0; i < text.Length; i++)
            {
                var c = text[i];
                if (c == '\'' || c == '"' || c == '`') { i = SkipQuoted(text, i); continue; }
                if (c == '(') { depth++; continue; }
                if (c == ')') { depth--; continue; }
                if (depth != 0 || !char.IsLetter(c) || (i > 0 && (char.IsLetterOrDigit(text[i - 1]) || text[i - 1] == '_'))) continue;
                var word = ReadWord(text, i);
                if (start < 0 && word.Equals("WHERE", StringComparison.OrdinalIgnoreCase)) start = i + word.Length;
                else if (start >= 0 && Enders.Any(e => e.Equals(word, StringComparison.OrdinalIgnoreCase))) { end = i; break; }
                i += word.Length - 1;
            }
            if (start < 0)
                // no outer WHERE: no filter, unless the SQL filters inside a subquery or CTE we do not read, or elsewhere
                return (list, !Regex.IsMatch(text, @"\bWHERE\b", RegexOptions.IgnoreCase) && !FiltersOutsideWhere(text));
            list = SplitAnd(text[start..end]);
            // another WHERE (in a CTE or subquery) filters too: the list is then not the whole story
            var whereCount = Regex.Matches(Regex.Replace(text, @"'(?:[^']|'')*'", "''"), @"\bWHERE\b", RegexOptions.IgnoreCase).Count;
            return (list, whereCount <= 1 && !FiltersOutsideWhere(text));
        }

        // each part starts with a letter or "_", so a number such as 1.5 is not read as a column
        private const string ColumnName = @"[`""]?[A-Za-z_]\w*[`""]?(?:\.[`""]?[A-Za-z_]\w*[`""]?)+";

        private const string MatchingColumns = ColumnName + @"\s*=\s*" + ColumnName +
            @"(?:\s+AND\s+" + ColumnName + @"\s*=\s*" + ColumnName + @")*";

        // a join condition that only matches columns ("a.id = b.id AND a.year = b.year"), bracketed as a whole or not at
        // all, up to the next clause: "(a.id = b.id) AND a.state = 'TX'" is a filter
        private const string MatchingJoin = @"\bON\b\s*(?:\(\s*" + MatchingColumns + @"\s*\)|" + MatchingColumns + @")\s*" +
            @"(?=$|[;),]|\b(?:JOIN|LEFT|RIGHT|INNER|FULL|CROSS|NATURAL|WHERE|GROUP|ORDER|HAVING|LIMIT|QUALIFY|WINDOW|FETCH|OFFSET|UNION|INTERSECT|EXCEPT)\b)";

        /// <summary>True when the query may filter outside a WHERE: HAVING, QUALIFY, a set operation, or a JOIN ON that does more than match columns.</summary>
        private static bool FiltersOutsideWhere(string sql)
        {
            var code = Code(sql);
            return Regex.IsMatch(code, @"\b(HAVING|QUALIFY|UNION|INTERSECT|EXCEPT)\b", RegexOptions.IgnoreCase)
                || Regex.Matches(code, @"\bON\b", RegexOptions.IgnoreCase).Count != Regex.Matches(code, MatchingJoin, RegexOptions.IgnoreCase).Count;
        }

        private static List<string> SplitAnd(string clause)
        {
            var parts = new List<string>();
            var depth = 0;
            var last = 0;
            var between = false;
            for (var i = 0; i < clause.Length; i++)
            {
                var c = clause[i];
                if (c == '\'' || c == '"' || c == '`') { i = SkipQuoted(clause, i); continue; }
                if (c == '(') { depth++; continue; }
                if (c == ')') { depth--; continue; }
                if (depth != 0 || !char.IsLetter(c) || (i > 0 && (char.IsLetterOrDigit(clause[i - 1]) || clause[i - 1] == '_'))) continue;
                var word = ReadWord(clause, i);
                if (word.Equals("BETWEEN", StringComparison.OrdinalIgnoreCase)) between = true;
                else if (word.Equals("AND", StringComparison.OrdinalIgnoreCase))
                {
                    if (between) between = false;
                    else { parts.Add(clause[last..i]); last = i + word.Length; }
                }
                i += word.Length - 1;
            }
            parts.Add(clause[last..]);
            return parts.Select(Tidy).Where(s => s.Length > 0).ToList();
        }

        private static string Tidy(string condition)
        {
            var s = Regex.Replace(condition, @"\s+", " ").Trim();
            // "(a = 1)" reads "a = 1" when the parentheses wrap the whole condition
            while (s.StartsWith('(') && s.EndsWith(')') && Balanced(s[1..^1])) s = s[1..^1].Trim();
            // qualifiers ("f.year") and quoting marks are noise for a reader
            // text inside single quotes is a value and stays exactly as written ('%acme.com')
            var pieces = Regex.Split(s, @"('(?:[^']|'')*')");
            for (var i = 0; i < pieces.Length; i += 2)
                pieces[i] = Regex.Replace(pieces[i], @"\b[A-Za-z_][A-Za-z0-9_]*\.(?=[A-Za-z_`""\[])", "").Replace("`", "");
            return string.Concat(pieces);
        }

        private static bool Balanced(string s)
        {
            var depth = 0;
            foreach (var c in s)
            {
                if (c == '(') depth++;
                else if (c == ')' && --depth < 0) return false;
            }
            return depth == 0;
        }

        /// <summary>Aggregate calls of the SELECT list (COUNT(*), SUM(x)): used to tell whether the number counts rows.</summary>
        private static List<string> Aggregates(string sql)
        {
            var found = new List<string>();
            foreach (Match m in Regex.Matches(sql, @"\b(SUM|COUNT|AVG|MIN|MAX)\s*\(", RegexOptions.IgnoreCase))
            {
                var depth = 0;
                var i = m.Index + m.Length - 1;
                for (; i < sql.Length; i++)
                {
                    if (sql[i] == '(') depth++;
                    else if (sql[i] == ')' && --depth == 0) break;
                }
                if (i < sql.Length) found.Add(sql[m.Index..(i + 1)]);
            }
            return found;
        }

        private static string ReadWord(string s, int at)
        {
            var e = at;
            while (e < s.Length && (char.IsLetterOrDigit(s[e]) || s[e] == '_')) e++;
            return s[at..e];
        }

        private static int SkipQuoted(string s, int at)
        {
            var q = s[at];
            for (var i = at + 1; i < s.Length; i++)
                if (s[i] == q) return i;
            return s.Length - 1;
        }
    }
}
