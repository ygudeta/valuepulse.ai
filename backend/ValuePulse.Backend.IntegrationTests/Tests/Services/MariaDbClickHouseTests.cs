using System.Net.Sockets;
using FluentAssertions;
using ValuePulse.Backend.API.Hubs;
using ValuePulse.Backend.Connectors.Model;
using ValuePulse.Backend.Connectors.Model.ClickHouse;
using ValuePulse.Backend.Connectors.Model.MySQL;
using ValuePulse.Backend.Connectors.Profiling;
using ValuePulse.Backend.Connectors.Providers;
using ValuePulse.Backend.Connectors.SqLGlot;
using ValuePulse.Backend.DialectRules;
using ValuePulse.Backend.Models.API.Enum;
using ValuePulse.Backend.Repository.Helper;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>
/// MariaDB and ClickHouse connections (A47): dialect mapping, identifier quoting, profile provider, type notes, value
/// normalisation, plain-words connection errors, the read-only guard and the masking-policy refusal. Pure, no database.
/// </summary>
public class MariaDbClickHouseTests
{
    // ---- platform list and dialect mapping (A1, A18) ----

    [Fact]
    public void Platform_list_offers_MariaDB_and_ClickHouse_with_host_port_database()
    {
        var all = PlatformProvider.GetPlatforms();
        foreach (var key in new[] { "mariadb", "clickhouse" })
        {
            var p = all.Single(x => x.Key == key);
            p.Resource.Select(r => r.Key).Should().Equal("host", "port", "database");
            p.Auth.Should().Contain("userpass");
        }
        all.Single(x => x.Key == "mariadb").Resource.Single(r => r.Key == "port").Fallback.Should().Be(3306);
        all.Single(x => x.Key == "clickhouse").Resource.Single(r => r.Key == "port").Fallback.Should().Be(8123);
    }

    [Theory]
    [InlineData("mariadb", "mysql")]
    [InlineData("MariaDB", "mysql")]
    [InlineData("clickhouse", "clickhouse")]
    [InlineData("ClickHouse", "clickhouse")]
    [InlineData("mysql", "mysql")]
    public void Platform_maps_to_the_sqlglot_dialect(string platform, string dialect)
    {
        SqlDialectMapper.MapPlatformToSqlDialectString(platform).Should().Be(dialect);
        SqlDialectMapper.MapPlatformToSqlDialect(platform).Should().NotBeNull();
        DialectNormalizer.NormalizeForRules(platform).Should().Be(dialect);
    }

    [Theory]
    [InlineData("mariadb", "MariaDB")]
    [InlineData("clickhouse", "ClickHouse")]
    public void Llm_prompt_names_the_engine_and_its_quoting(string platform, string engine)
    {
        SqlDialectMapper.GetLlmDialectPromptName(platform).Should().StartWith(engine).And.Contain("Read-only");
        SqlDialectPromptRules.GetBaseRules(platform).Should().Contain("Quote identifiers");
    }

    // ---- identifier quoting (A10) ----

    [Theory]
    [InlineData("mariadb", "SELECT * FROM my-db.order-items", "`my-db`.`order-items`")]
    [InlineData("clickhouse", "SELECT * FROM my-db.order-items", "\"my-db\".\"order-items\"")]
    public void Hyphenated_names_are_quoted_for_the_dialect(string dialect, string sql, string expected)
        => SqlIdentifierQuoter.QuoteIdentifiers(sql, dialect).Should().Contain(expected);

    [Fact]
    public void Quoter_leaves_plain_names_alone()
        => SqlIdentifierQuoter.QuoteIdentifiers("SELECT a FROM t", "clickhouse").Should().Be("SELECT a FROM t");

    [Theory]
    [InlineData("order", "`order`")]
    [InlineData("my col", "`my col`")]
    [InlineData("a`b", "`a``b`")]
    public void Mariadb_profile_provider_quotes_with_backticks(string name, string expected)
        => new MySqlProfileProvider().QuoteIdentifier(name).Should().Be(expected);

    [Theory]
    [InlineData("order", "`order`")]
    [InlineData("my col", "`my col`")]
    [InlineData("a`b", "`a\\`b`")]
    public void Clickhouse_profile_provider_quotes_with_escaped_backticks(string name, string expected)
        => new ClickHouseProfileProvider().QuoteIdentifier(name).Should().Be(expected);

    [Fact]
    public void Profile_provider_factory_knows_both_engines()
    {
        var f = new DialectProviderFactory();
        f.GetProvider("mariadb").Should().BeOfType<MySqlProfileProvider>();
        f.GetProvider("clickhouse").Should().BeOfType<ClickHouseProfileProvider>();
        f.GetProviderForKpiDialect("ClickHouse").Should().BeOfType<ClickHouseProfileProvider>();
    }

    // ---- profile provider (A14, A18) ----

    private static UnifiedTable Table() => new() { Schema = "bird", Name = "lap times", Columns = new List<UnifiedColumn> { new() { Name = "driver id" }, new() { Name = "time" } } };

    [Fact]
    public void Clickhouse_profile_sql_uses_clickhouse_functions()
    {
        var p = new ClickHouseProfileProvider();
        p.GetQualifiedTableName(Table()).Should().Be("`bird`.`lap times`");
        p.BuildSampleRowsSelectSql(Table(), 5).Should().Be("SELECT `driver id`, `time` FROM `bird`.`lap times` LIMIT 5");
        p.GetCastedMinExpression("time", "Nullable(Decimal(12, 2))").Should().Be("toString(min(`time`))");
        p.GetDistinctCountExpression("time", "UInt32").Should().Be("toInt64(uniqExact(`time`))");
        p.GetSafeNumericCast("time", "Nullable(Decimal(12, 2))").Should().Be("toFloat64(`time`)");
        p.GetSafeNumericCast("d", "Date").Should().Be("toFloat64(toUnixTimestamp(`d`))");
        p.GetSafeNumericCast("s", "String").Should().Be("NULL");
        p.GetCastedAverageExpression("toFloat64(`time`)").Should().Be("toString(avg(toFloat64(`time`)))");
        p.GetCastedStandardDeviationExpression("toFloat64(`time`)").Should().Be("toString(stddevPop(toFloat64(`time`)))");
        p.GetCastedPercentileExpression("toFloat64(`time`)", 0.5).Should().Be("toString(quantileExact(0.5)(toFloat64(`time`)))");
        p.GetCastedMaxLengthExpression("name", "Nullable(String)").Should().Be("toInt64(max(lengthUTF8(`name`)))");
        p.GetCastedMaxLengthExpression("n", "UInt32").Should().Contain("NULL");
    }

    [Theory]
    [InlineData("Array(String)")]
    [InlineData("Map(String, UInt64)")]
    [InlineData("Array(Nullable(Int32))")]
    public void Clickhouse_profile_skips_min_max_distinct_on_arrays_and_maps(string type)
    {
        var p = new ClickHouseProfileProvider();
        p.GetCastedMinExpression("c", type).Should().Contain("NULL");
        p.GetCastedMaxExpression("c", type).Should().Contain("NULL");
        p.GetDistinctCountExpression("c", type).Should().Contain("NULL");
    }

    [Fact]
    public void Clickhouse_regex_expression_escapes_the_pattern()
        => new ClickHouseProfileProvider().GetRegexFailureCountExpression("e", "^[a-z]+\\d'$")
            .Should().Be("SUM(CASE WHEN `e` IS NOT NULL AND NOT match(toString(`e`), '^[a-z]+\\\\d\\'$') THEN 1 ELSE 0 END)");

    // ---- metadata extractor helpers (A7, A18) ----

    [Fact]
    public void Clickhouse_literal_cannot_end_the_string()
        => DatabaseSchemaExtractor.ClickHouseSchemaExtractor.Lit("a'b\\").Should().Be("'a\\'b\\\\'");

    [Theory]
    [InlineData("Nullable(Decimal(12, 2))", "Decimal(12, 2)", true)]
    [InlineData("LowCardinality(Nullable(String))", "String", true)]
    [InlineData("Array(String)", "Array(String)", false)]
    [InlineData("DateTime64(3, 'UTC')", "DateTime64(3, 'UTC')", false)]
    [InlineData("UInt32", "UInt32", false)]
    public void Clickhouse_base_type_and_nullability(string full, string baseType, bool nullable)
        => ColumnTypeNotes.ClickHouseBase(full).Should().Be((baseType, nullable));

    [Fact]
    public void Clickhouse_notes_explain_unusual_types()
    {
        ColumnTypeNotes.ClickHouseNote("UInt32").Should().BeNull();
        ColumnTypeNotes.ClickHouseNote("Nullable(String)").Should().Be("Can be empty (NULL).");
        ColumnTypeNotes.ClickHouseNote("Decimal(12, 2)").Should().Contain("12 digits with 2 after the point").And.Contain("without rounding");
        ColumnTypeNotes.ClickHouseNote("Array(String)").Should().Contain("list of String");
        ColumnTypeNotes.ClickHouseNote("Array(Nullable(Int32))").Should().Contain("items can be NULL");
        ColumnTypeNotes.ClickHouseNote("DateTime64(3, 'Europe/Berlin')").Should().Contain("3 decimal places").And.Contain("Europe/Berlin");
        ColumnTypeNotes.ClickHouseNote("DateTime('UTC')").Should().Contain("time zone UTC");
        ColumnTypeNotes.ClickHouseNote("UInt128").Should().Contain("shown as text");
    }

    [Fact]
    public void Mariadb_notes_explain_unusual_types()
    {
        ColumnTypeNotes.MySqlNote("int(11)", "NO").Should().BeNull();
        ColumnTypeNotes.MySqlNote("varchar(20)", "YES").Should().Be("Can be empty (NULL).");
        ColumnTypeNotes.MySqlNote("decimal(12,2) unsigned", "NO").Should().Contain("12 digits with 2 after the point").And.Contain("never negative");
        ColumnTypeNotes.MySqlNote("datetime", "NO").Should().Contain("zero dates");
        ColumnTypeNotes.MySqlNote("timestamp", "NO").Should().Contain("UTC");
        ColumnTypeNotes.MySqlNote("enum('a','b')", "NO").Should().Contain("fixed list");
    }

    [Fact]
    public void Clickhouse_values_keep_decimals_arrays_and_big_numbers_exact()
    {
        ClickHouseValues.Normalize(null).Should().BeNull();
        ClickHouseValues.Normalize(DBNull.Value).Should().BeNull();
        ClickHouseValues.Normalize(12.30m).Should().Be(12.30m);
        ClickHouseValues.Normalize(new[] { 1, 2, 3 }).Should().BeEquivalentTo(new object?[] { 1, 2, 3 });
        ClickHouseValues.Normalize(new[] { "a", null }).Should().BeEquivalentTo(new object?[] { "a", null });
        ClickHouseValues.Normalize(new System.Numerics.BigInteger(123456789012345) * 1000000).Should().Be("123456789012345000000");
        ClickHouseValues.Normalize(System.Net.IPAddress.Parse("10.0.0.1")).Should().Be("10.0.0.1");
        var d = new DateTime(2024, 5, 6, 7, 8, 9, DateTimeKind.Utc);
        ClickHouseValues.Normalize(d).Should().Be(d);
        ClickHouseValues.Normalize(new Dictionary<string, int> { ["a"] = 1 }).Should().Be("{a: 1}");
        ClickHouseValues.Normalize(Guid.Empty).Should().Be("00000000-0000-0000-0000-000000000000");
    }

    // ---- connection strings and errors (A3, A4, A5) ----

    [Fact]
    public void Clickhouse_connection_string_is_built_safely()
    {
        var cs = new ClickHouseConnectionParameters { Host = "h", Port = 8123, Database = "d;Host=evil", Username = "u", Password = "p;Password=x" }.BuildConnectionString();
        cs.Should().Contain("Protocol=http").And.Contain("Host=h");
        new System.Data.Common.DbConnectionStringBuilder { ConnectionString = cs }["Database"].Should().Be("d;Host=evil");
        new ClickHouseConnectionParameters { Host = "h", Port = 8443 }.BuildConnectionString().Should().Contain("Protocol=https");
    }

    [Fact]
    public void Mysql_connection_string_is_built_safely_for_mariadb()
    {
        var cs = new MySqlConnectionParameters { Host = "h", Port = 3308, Database = "bird", Username = "u", Password = "a;b" }.BuildConnectionString();
        new System.Data.Common.DbConnectionStringBuilder { ConnectionString = cs }["Pwd"].Should().Be("a;b");
    }

    [Fact]
    public void Unreachable_host_is_explained_in_one_sentence_with_a_fix()
    {
        var ex = new HttpRequestException("Connection refused", new SocketException(111));
        ConnectionErrorExplainer.Classify(ex).Should().Be(ConnectionErrorExplainer.Cause.Unreachable);
        var text = ConnectionErrorExplainer.Explain("ClickHouse", "db.invalid", 8123, "bird", ex);
        text.Should().Be("ClickHouse at db.invalid:8123 can't be reached: check the host name and port, that the server is running, and that this network is allowed to connect to it.");
        text.Should().NotContain("   at ").And.NotContain("Exception");
        ConnectionErrorExplainer.Classify(new TimeoutException("The operation has timed out")).Should().Be(ConnectionErrorExplainer.Cause.Unreachable);
    }

    [Theory]
    [InlineData("Access denied for user 'u'@'172.17.0.1' (using password: YES)")]
    [InlineData("Code: 516. DB::Exception: u: Authentication failed: password is incorrect, or there is no user with such name.")]
    [InlineData("Response status 401 (Unauthorized)")]
    public void Wrong_password_is_a_different_message_from_unreachable(string message)
    {
        var ex = new InvalidOperationException(message);
        ConnectionErrorExplainer.Classify(ex).Should().Be(ConnectionErrorExplainer.Cause.CredentialsRefused);
        ConnectionErrorExplainer.Explain("MariaDB", "h", 3306, "bird", ex).Should().Contain("refused the user name or password").And.NotContain("can't be reached");
    }

    [Fact]
    public void Credentials_text_wins_over_a_socket_word_in_the_same_error()
        => ConnectionErrorExplainer.Classify(new InvalidOperationException("Access denied; connection reset")).Should().Be(ConnectionErrorExplainer.Cause.CredentialsRefused);

    [Theory]
    [InlineData("Unknown database 'nope'")]
    [InlineData("Code: 81. DB::Exception: Database nope does not exist")]
    public void Unknown_database_is_named(string message)
        => ConnectionErrorExplainer.Explain("MariaDB", "h", 3306, "nope", new InvalidOperationException(message)).Should().Contain("no database named 'nope'");

    [Fact]
    public void Other_errors_keep_only_the_first_line()
    {
        var text = ConnectionErrorExplainer.Explain("ClickHouse", "h", 1, "d", new InvalidOperationException("boom\n   at Foo.Bar()\n   at Baz()"));
        text.Should().EndWith("boom").And.NotContain("Foo.Bar");
    }

    // ---- read-only plans and the read-only guard (A11) ----

    [Fact]
    public void Read_only_plans_exist_for_both_engines()
    {
        ReadOnlyExecution.PlanFor("mariadb")!.Mode.Should().Be(ReadOnlyEnforcement.ReadOnlyTransaction);
        ReadOnlyExecution.PlanFor("mariadb")!.BeginStatements.Should().Equal("START TRANSACTION READ ONLY");
        ReadOnlyExecution.PlanFor("mariadb")!.Dialect.Should().Be("mysql");
        ReadOnlyExecution.PlanFor("clickhouse")!.Mode.Should().Be(ReadOnlyEnforcement.QuerySetting);
        ReadOnlyExecution.PlanFor("clickhouse")!.Note.Should().Contain("readonly=2");
        ReadOnlyExecution.RefusalFor("mariadb").Should().BeNull();
        ReadOnlyExecution.RefusalFor("clickhouse").Should().BeNull();
    }

    [Theory]
    [InlineData("DROP TABLE drivers")]
    [InlineData("INSERT INTO drivers VALUES (1)")]
    [InlineData("UPDATE drivers SET a = 1")]
    [InlineData("DELETE FROM drivers")]
    [InlineData("ALTER TABLE drivers ADD COLUMN x INT")]
    [InlineData("CREATE TABLE x (a INT)")]
    [InlineData("TRUNCATE TABLE drivers")]
    [InlineData("SELECT 1; DROP TABLE drivers")]
    [InlineData("SELECT a FROM t; SELECT b FROM t")]
    [InlineData("SELECT * FROM t INTO OUTFILE '/tmp/x'")]
    public void Writes_ddl_and_multiple_statements_are_refused_on_both_engines(string sql)
    {
        foreach (var platform in new[] { "mariadb", "clickhouse" })
            ReadOnlySqlGuard.Check(sql, platform).Should().NotBeNull($"{sql} on {platform}");
    }

    [Theory]
    [InlineData("SELECT * FROM url('http://x', CSV)")]
    [InlineData("SELECT * FROM file('/etc/passwd')")]
    [InlineData("SELECT * FROM s3('http://x/b', 'k', 's')")]
    [InlineData("SELECT * FROM remote('other', db.t)")]
    [InlineData("SELECT * FROM mysql('h:3306', 'd', 't', 'u', 'p')")]
    [InlineData("SELECT a FROM t SETTINGS max_threads = 1")]
    [InlineData("SELECT a FROM t FORMAT JSON")]
    public void Clickhouse_refuses_table_functions_and_settings(string sql)
    {
        ReadOnlySqlGuard.Check(sql, "clickhouse").Should().NotBeNull();
        ReadOnlySqlGuard.Check("SELECT a FROM t", "clickhouse").Should().BeNull();
    }

    [Theory]
    [InlineData("SELECT a, count(*) FROM `drivers` GROUP BY a LIMIT 10")]
    [InlineData("WITH x AS (SELECT 1 AS a) SELECT a FROM x")]
    [InlineData("SELECT `order`, `my col` FROM `bird`.`lap times` WHERE `a` > 1")]
    public void Plain_reads_pass_on_both_engines(string sql)
    {
        ReadOnlySqlGuard.Check(sql, "mariadb").Should().BeNull();
        ReadOnlySqlGuard.Check(sql, "clickhouse").Should().BeNull();
    }

    [Fact]
    public void Repository_refusal_says_the_connection_is_read_only()
    {
        var saved = ReadOnlyQueryCheck.Guard;
        try
        {
            ReadOnlyQueryCheck.Guard = null;
            ReadOnlyQueryCheck.Refusal("clickhouse", "SELECT 1").Should().Contain("read-only").And.Contain("wasn't run");
            ReadOnlyQueryCheck.Guard = (sql, platform) => ReadOnlySqlGuard.Check(sql, platform);
            var drop = ReadOnlyQueryCheck.Refusal("mariadb", "DROP TABLE drivers");
            drop.Should().StartWith("This MariaDB connection is read-only: only a single SELECT query can run, nothing was changed.");
            ReadOnlyQueryCheck.Refusal("clickhouse", "INSERT INTO t VALUES (1)").Should().StartWith("This ClickHouse connection is read-only");
            ReadOnlyQueryCheck.Refusal("clickhouse", "SELECT 1").Should().BeNull();
            ReadOnlyQueryCheck.Refusal("mysql", "DROP TABLE x").Should().BeNull("only MariaDB and ClickHouse are covered by this check");
        }
        finally { ReadOnlyQueryCheck.Guard = saved; }
    }

    // ---- masking policy that cannot be enforced (A12, A13) ----

    private static readonly RestrictedColumn Email = new() { Table = "customers", Schema = "bird", Column = "email", Label = "Email addresses" };

    [Theory]
    [InlineData("mariadb")]
    [InlineData("clickhouse")]
    public void A_restricted_column_is_refused_and_the_message_names_policy_column_and_reason(string platform)
    {
        var why = MaskingPolicyGuard.Check(platform, "SELECT email FROM customers LIMIT 5", new[] { Email });
        why.Should().NotBeNull();
        why.Should().Contain("customers.email").And.Contain("masking policy").And.Contain("Email addresses")
            .And.Contain("no column masking").And.Contain("wasn't run");
        why.Should().Contain(platform == "mariadb" ? "MariaDB" : "ClickHouse");
    }

    [Theory]
    [InlineData("SELECT * FROM customers")]
    [InlineData("SELECT DISTINCT * FROM `customers`")]
    [InlineData("SELECT c.* FROM customers c")]
    [InlineData("SELECT id, * FROM customers")]
    [InlineData("SELECT `Email` FROM `bird`.`customers`")]
    [InlineData("SELECT lower(\"email\") FROM customers")]
    public void Reading_the_column_by_name_or_with_a_star_is_refused(string sql)
        => MaskingPolicyGuard.Check("clickhouse", sql, new[] { Email }).Should().NotBeNull();

    [Theory]
    [InlineData("SELECT COLUMNS('.*') FROM customers")]
    [InlineData("SELECT tuple(*) FROM customers")]
    [InlineData("SELECT toJSONString(*) FROM customers")]
    [InlineData("SELECT customers FROM customers")]
    [InlineData("SELECT c FROM customers AS c")]
    [InlineData("SELECT ALL * FROM customers")]
    [InlineData("SELECT SQL_NO_CACHE * FROM customers")]
    [InlineData("SELECT /**/ * FROM customers")]
    [InlineData("SELECT 1--1, email FROM customers")]
    [InlineData("SELECT 1 #x\n, email FROM customers")]
    public void Ways_to_read_columns_without_a_plain_star_are_refused(string sql)
    {
        MaskingPolicyGuard.Check("clickhouse", sql, new[] { Email }).Should().NotBeNull();
        MaskingPolicyGuard.Check("mariadb", sql, new[] { Email }).Should().NotBeNull();
    }

    [Theory]
    [InlineData("SELECT id, name FROM customers")]
    [InlineData("SELECT count(*) FROM customers")]
    [InlineData("SELECT 'email' AS label, id FROM customers")]
    [InlineData("SELECT email FROM other_table")]
    [InlineData("SELECT id FROM customers -- email")]
    public void Queries_that_do_not_read_the_column_run(string sql)
        => MaskingPolicyGuard.Check("clickhouse", sql, new[] { Email }).Should().BeNull();

    [Fact]
    public void Engines_that_can_mask_or_have_no_policy_are_not_affected()
    {
        MaskingPolicyGuard.Check("snowflake", "SELECT email FROM customers", new[] { Email }).Should().BeNull();
        MaskingPolicyGuard.Check("mysql", "SELECT email FROM customers", new[] { Email }).Should().BeNull();
        MaskingPolicyGuard.Check("clickhouse", "SELECT email FROM customers", Array.Empty<RestrictedColumn>()).Should().BeNull();
        MaskingPolicyGuard.CannotEnforceBecause("databricks").Should().BeNull();
    }

    [Fact]
    public async Task Platform_runs_such_as_profiling_are_not_checked()
    {
        var conn = new ValuePulse.Backend.Models.DB.ConnectionDB { Id = 1, PlatformName = "clickhouse" };
        (await MaskingPolicyGuard.CheckAsync(null, conn, "SELECT email FROM customers", systemRun: true)).Should().BeNull();
        (await MaskingPolicyGuard.CheckAsync(null, new ValuePulse.Backend.Models.DB.ConnectionDB { PlatformName = "postgresql" }, "SELECT 1", systemRun: false)).Should().BeNull();
    }

    // ---- quotes and comments can't hide a restricted read; table functions can't name it in a string (A12 review) ----

    private static readonly RestrictedColumn Ssn = new() { Table = "people", Schema = "default", Column = "ssn", Label = "National IDs" };

    [Theory]
    [InlineData("SELECT 1 -- it's\n, ssn FROM people WHERE x='a'")]
    [InlineData("SELECT 1 /* it's */, ssn FROM people WHERE x='a'")]
    [InlineData("SELECT 1 # it's\n, ssn FROM people WHERE x='a'")]
    [InlineData("SELECT 1 AS `a'`, ssn, 2 AS `b'` FROM people")]
    [InlineData("SELECT 1 AS \"a'\", ssn, 2 AS \"b'\" FROM people")]
    [InlineData("SELECT 1 AS `a``'`, ssn, 2 AS `b'` FROM people")]
    [InlineData("SELECT 'it''s', ssn, 'x' FROM people")]
    [InlineData("SELECT 'a\\'b', ssn, 'c' FROM people")]
    [InlineData("SELECT 'a\\', ssn, 'c' FROM people")]
    [InlineData("SELECT '/*', ssn, '*/' FROM people")]
    [InlineData("SELECT '--', ssn FROM people")]
    [InlineData("SELECT 1 /* /* */ , ssn FROM people /* */ */")]
    [InlineData("SELECT `ssn` FROM `default`.`people`")]
    public void Quotes_inside_comments_and_names_do_not_hide_a_restricted_column(string sql)
    {
        foreach (var platform in new[] { "mariadb", "clickhouse" })
            MaskingPolicyGuard.Check(platform, sql, new[] { Ssn }).Should().NotBeNull($"{sql} on {platform}");
    }

    [Theory]
    [InlineData("SELECT * FROM merge('default','^people$')")]
    [InlineData("SELECT * FROM merge(REGEXP('^def'), '^peo')")]
    [InlineData("SELECT * FROM `merge`('default', 'people')")]
    [InlineData("SELECT * FROM remote('localhost', 'default', 'people')")]
    [InlineData("SELECT * FROM remoteSecure('localhost', default.people)")]
    [InlineData("SELECT * FROM cluster('default', 'default', 'people')")]
    [InlineData("SELECT * FROM clusterAllReplicas('default', default, people)")]
    [InlineData("SELECT * FROM view(SELECT 1)")]
    [InlineData("SELECT * FROM input('a String')")]
    [InlineData("SELECT * FROM dictionary('people_dict')")]
    [InlineData("SELECT dictGet('people_dict', 's' || 'sn', toUInt64(1))")]
    [InlineData("SELECT dictGetString('people_dict', 'x', 1)")]
    [InlineData("SELECT dictHas('people_dict', 1)")]
    [InlineData("SELECT joinGet('people_join', 'x', 1)")]
    [InlineData("SELECT * FROM loop('default', 'people') LIMIT 1")]
    [InlineData("SELECT * FROM numbers(1), someNewTableFunction('default', 'people')")]
    [InlineData("SELECT * FROM t1 JOIN someNewTableFunction('people') USING (id)")]
    public void Clickhouse_table_functions_that_name_a_source_are_refused_when_columns_are_restricted(string sql)
    {
        var why = MaskingPolicyGuard.Check("clickhouse", sql, new[] { Ssn });
        why.Should().NotBeNull(sql);
        why.Should().Contain("masking policy").And.Contain("people.ssn").And.Contain("wasn't run");
        MaskingPolicyGuard.Check("clickhouse", sql, Array.Empty<RestrictedColumn>()).Should().BeNull("no restricted column, nothing to refuse");
    }

    [Theory]
    [InlineData("SELECT number FROM numbers(10)")]
    [InlineData("SELECT * FROM zeros(3)")]
    [InlineData("SELECT * FROM generateRandom('a UInt8', 1) LIMIT 5")]
    [InlineData("SELECT id, name FROM people ARRAY JOIN arrayEnumerate(tags) AS i")]
    [InlineData("SELECT id, lower(name), toDate(created) FROM people WHERE id IN (SELECT id FROM numbers(5))")]
    [InlineData("SELECT id FROM people -- it's fine\nWHERE name = 'O''Brien'")]
    public void Safe_clickhouse_reads_still_run(string sql)
        => MaskingPolicyGuard.Check("clickhouse", sql, new[] { Ssn }).Should().BeNull(sql);

    [Theory]
    [InlineData("SELECT id FROM people WHERE name = 'x")]
    [InlineData("SELECT id FROM people /* open")]
    [InlineData("SELECT `id FROM people")]
    [InlineData("SELECT \"id FROM people")]
    [InlineData("SELECT /*! ssn, */ id FROM people")]
    [InlineData("SELECT /*M!100000 ssn, */ id FROM people")]
    [InlineData("SELECT 1 --it's\n, id FROM people")]
    public void Sql_that_cannot_be_read_unambiguously_is_refused_when_columns_are_restricted(string sql)
    {
        foreach (var platform in new[] { "mariadb", "clickhouse" })
        {
            var why = MaskingPolicyGuard.Check(platform, sql, new[] { Ssn });
            why.Should().NotBeNull($"{sql} on {platform}");
            why.Should().Contain("people.ssn").And.Contain("masking policy").And.Contain("wasn't run");
            MaskingPolicyGuard.Check(platform, sql, Array.Empty<RestrictedColumn>()).Should().BeNull();
        }
    }

    [Theory]
    [InlineData("SELECT * FROM merge('default', '^people$')")]
    [InlineData("SELECT * FROM loop(default, people)")]
    [InlineData("SELECT * FROM dictionary('d')")]
    [InlineData("SELECT * FROM icebergS3('http://x/b')")]
    public void Clickhouse_read_only_guard_refuses_functions_that_reach_unnamed_tables(string sql)
        => ReadOnlySqlGuard.Check(sql, "clickhouse").Should().NotBeNull(sql);
}
