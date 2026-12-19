using FluentAssertions;
using Valuepulse.Backend.Agents.Pipeline;
using Xunit;

namespace Valuepulse.Backend.Agents.Tests;

/// <summary>"Certified sources only": the SQL allow-list parses the whole query and fails closed.</summary>
public class CertifiedSqlCheckTests
{
    private static readonly string[] Certified = { "SUM(revenue)", "SUM(cost)", "SUM(seats)" };

    private static bool Check(string sql) => CertifiedSqlCheck.ComputesOnlyCertified(sql, Certified);

    // ---- certified metrics over plain columns still pass ----
    [Theory]
    [InlineData("SELECT segment, SUM(revenue) AS revenue FROM t GROUP BY segment")]
    [InlineData("SELECT segment AS \"Group\", SUM(revenue) AS revenue FROM t GROUP BY 1")]
    [InlineData("SELECT `order`, SUM(revenue) FROM t GROUP BY `order` ORDER BY 2 DESC LIMIT 10")]
    [InlineData("SELECT t.segment, SUM(t.revenue) FROM sales.t AS t WHERE t.region = 'EU' AND t.year >= 2024 GROUP BY 1")]
    [InlineData("SELECT segment, SUM(revenue) FROM t WHERE segment IN ('a', 'b') AND flag IS NOT NULL AND d BETWEEN '2024-01-01' AND '2024-12-31' GROUP BY 1")]
    [InlineData("SELECT SUM(revenue) FROM t WHERE segment IN (SELECT segment FROM t2 WHERE active = true)")]
    [InlineData("SELECT a.segment, SUM(revenue) FROM t a JOIN s b ON a.id = b.id LEFT OUTER JOIN u c USING (id) GROUP BY 1")]
    [InlineData("SELECT segment, SUM(revenue) FROM t GROUP BY segment HAVING SUM(revenue) > 100")]
    [InlineData("SELECT segment, SUM(revenue) FROM t GROUP BY 1 UNION ALL SELECT segment, SUM(cost) FROM t GROUP BY 1")]
    [InlineData("SELECT * EXCEPT (secret) FROM t")]
    [InlineData("SELECT segment, SUM(revenue) FROM t GROUP BY 1;")]
    public void Certified_metrics_and_plain_filters_pass(string sql) => Check(sql).Should().BeTrue();

    // ---- finding: a quoted alias that spells a clause word ended the SELECT list, so what followed was never checked ----
    [Theory]
    [InlineData("SELECT segment AS \"Group\", SUM(revenue)/SUM(cost) AS ratio FROM t GROUP BY 1")]
    [InlineData("SELECT segment AS \"Order\", SUM(revenue)/SUM(cost) AS ratio FROM t GROUP BY 1")]
    [InlineData("SELECT segment AS \"From\", SUM(revenue)/SUM(cost) AS ratio FROM t GROUP BY 1")]
    [InlineData("SELECT segment AS \"Limit\", SUM(revenue)/SUM(cost) AS ratio FROM t GROUP BY 1")]
    [InlineData("SELECT segment AS \"Where\", SUM(revenue)/SUM(cost) AS ratio FROM t GROUP BY 1")]
    [InlineData("SELECT segment AS \"Window\", SUM(revenue)/SUM(cost) AS ratio FROM t GROUP BY 1")]
    [InlineData("SELECT segment AS \"Offset\", SUM(revenue)/SUM(cost) AS ratio FROM t GROUP BY 1")]
    [InlineData("SELECT segment AS `Group`, SUM(revenue)/SUM(cost) AS ratio FROM t GROUP BY 1")]
    [InlineData("SELECT segment `Having`, SUM(revenue)/SUM(cost) AS ratio FROM t GROUP BY 1")]
    [InlineData("SELECT segment AS \"Select\", SUM(revenue)/SUM(cost) AS ratio FROM t GROUP BY 1")]
    [InlineData("SELECT segment AS 'Group', SUM(revenue)/SUM(cost) AS ratio FROM t GROUP BY 1")]
    [InlineData("SELECT segment AS \"Gr\"\"oup\", SUM(revenue)/SUM(cost) AS ratio FROM t GROUP BY 1")]
    public void A_quoted_alias_spelling_a_clause_word_never_hides_a_calculation(string sql) => Check(sql).Should().BeFalse();

    [Fact]
    public void A_select_item_ending_in_a_dangling_AS_is_refused() =>
        Check("SELECT segment AS, SUM(revenue) FROM t").Should().BeFalse();

    // ---- finding: WHERE (and every other filter) was not checked ----
    [Theory]
    [InlineData("SELECT SUM(revenue) FROM t WHERE revenue / seats > 1")]
    [InlineData("SELECT SUM(revenue) FROM t WHERE revenue - cost > 0 AND region = 'EU'")]
    [InlineData("SELECT SUM(revenue) FROM t WHERE CASE WHEN a > 1 THEN 1 ELSE 0 END = 1")]
    [InlineData("SELECT SUM(revenue) FROM t a JOIN s b ON a.revenue * 2 = b.cost")]
    [InlineData("SELECT SUM(revenue) FROM t QUALIFY ROW_NUMBER() OVER (ORDER BY revenue) = 1")]
    [InlineData("SELECT segment, SUM(revenue) FROM t GROUP BY segment HAVING SUM(revenue) / SUM(cost) > 1")]
    [InlineData("SELECT segment, SUM(revenue) FROM t GROUP BY revenue / seats")]
    public void A_calculation_in_a_filter_or_grouping_is_refused(string sql) => Check(sql).Should().BeFalse();

    // ---- finding: subqueries were accepted unchecked ----
    [Theory]
    [InlineData("SELECT SUM(revenue) FROM t WHERE segment IN (SELECT segment FROM t2 GROUP BY 1 HAVING SUM(revenue) / SUM(cost) > 1)")]
    [InlineData("SELECT SUM(revenue) FROM t WHERE revenue > (SELECT AVG(revenue) FROM t)")]
    [InlineData("SELECT SUM(revenue) FROM t WHERE EXISTS (SELECT 1 FROM t2 WHERE t2.revenue / t2.seats > 1)")]
    [InlineData("SELECT SUM(revenue) FROM (SELECT revenue * 2 AS revenue FROM t) x")]
    [InlineData("SELECT (SELECT SUM(revenue) / SUM(cost) FROM t) AS ratio")]
    [InlineData("WITH x AS (SELECT revenue / seats AS revenue FROM t) SELECT SUM(revenue) FROM x")]
    public void A_subquery_anywhere_is_checked_as_a_query(string sql) => Check(sql).Should().BeFalse();

    // ---- fail closed when the query can't be read for certain ----
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("SELECT SUM(revenue) FROM t WHERE a = 'unclosed")]
    [InlineData("SELECT SUM(revenue) FROM t WHERE a = 'x\\' OR revenue / cost > 1 --'")]
    [InlineData("SELECT SUM(revenue) /*! / SUM(cost) */ FROM t")]
    [InlineData("SELECT SUM(revenue) /* /* */ FROM t */ FROM t")]
    [InlineData("SELECT SUM(revenue) --1\nFROM t")]
    [InlineData("SELECT SUM(revenue) FROM t; SELECT SUM(revenue) / SUM(cost) FROM t")]
    [InlineData("SELECT SUM(revenue) FROM t WHERE a = $$x$$")]
    [InlineData("SELECT SUM(revenue) FROM t TABLESAMPLE BERNOULLI (10)")]
    [InlineData("SELECT SUM(revenue) FROM UNNEST(x)")]
    [InlineData("SELECT SUM(revenue) FROM t, LATERAL (SELECT 1) y")]
    [InlineData("SELECT SUM(revenue) FROM t WINDOW w AS (ORDER BY revenue)")]
    [InlineData("VALUES (1)")]
    [InlineData("SELECT SUM(revenue) FROM t WHERE (a = 1")]
    public void Unreadable_or_unknown_syntax_fails_closed(string? sql) => Check(sql!).Should().BeFalse();
}
