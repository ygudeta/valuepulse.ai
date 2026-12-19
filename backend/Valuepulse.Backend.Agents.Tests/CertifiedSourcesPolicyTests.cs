using FluentAssertions;
using Valuepulse.Backend.Agents.Pipeline;
using ValuePulse.Backend.Models.API.Products;
using Xunit;

namespace Valuepulse.Backend.Agents.Tests;

public class CertifiedSourcesPolicyTests
{
    // ---- A1 / A2: the company default and the per-chat toggle ----
    [Theory]
    [InlineData(null, "off")]
    [InlineData("", "off")]
    [InlineData("off", "off")]
    [InlineData("On", "on")]
    [InlineData("choose", "choose")]
    [InlineData("something-odd", "on")] // unknown: fail closed
    public void Mode_is_normalised(string? stored, string expected) =>
        CertifiedSourcesPolicy.NormalizeMode(stored).Should().Be(expected);

    [Theory]
    [InlineData("off", true, false)]   // Off: a toggle can't switch it on
    [InlineData(null, true, false)]
    [InlineData("on", false, true)]    // On: locked, the toggle can't switch it off
    [InlineData("on", null, true)]
    [InlineData("choose", true, true)]
    [InlineData("choose", false, false)]
    [InlineData("choose", null, false)]
    public void Effective_mode_follows_company_setting_and_toggle(string? company, bool? toggle, bool expected) =>
        CertifiedSourcesPolicy.Effective(company, toggle).Should().Be(expected);

    // ---- A10: switching the toggle applies to the next question only ----
    [Fact]
    public void Toggling_off_changes_the_next_question_only()
    {
        var first = CertifiedSourcesPolicy.Effective("choose", true);
        var second = CertifiedSourcesPolicy.Effective("choose", false);
        first.Should().BeTrue();
        second.Should().BeFalse();
    }

    // ---- A7: archived products and stale glossary certification are uncertified ----
    [Theory]
    [InlineData("active", "certified", true)]
    [InlineData(null, "Certified", true)]
    [InlineData("archived", "certified", false)]
    [InlineData("active", "pending", false)]
    [InlineData("active", null, false)] // status unreadable: fail closed (A10)
    public void Product_certification(string? status, string? certification, bool expected) =>
        CertifiedSourcesPolicy.IsCertifiedProduct(status, certification).Should().Be(expected);

    [Theory]
    [InlineData("{\"Status\":\"certified\"}", "certified")]
    [InlineData("{\"status\":\"pending\"}", "pending")]
    [InlineData("not json", null)]
    [InlineData("[]", null)]
    [InlineData(null, null)]
    public void Certification_status_is_read_from_stored_json(string? json, string? expected) =>
        CertifiedSourcesPolicy.CertificationStatusOf(json).Should().Be(expected);

    [Fact]
    public void Glossary_is_certified_only_with_a_current_sign_off()
    {
        CertifiedSourcesPolicy.IsCertifiedGlossary(null).Should().BeFalse();
        CertifiedSourcesPolicy.IsCertifiedGlossary(new GlossaryGovernance()).Should().BeFalse();
        CertifiedSourcesPolicy.IsCertifiedGlossary(new GlossaryGovernance { Certified = new GlossarySignOff { Version = 2 } }).Should().BeTrue();
        CertifiedSourcesPolicy.IsCertifiedGlossary(new GlossaryGovernance { Certified = new GlossarySignOff { Version = 2, Stale = true } }).Should().BeFalse();
    }

    [Theory]
    [InlineData("{\"certified\":{\"version\":1}}", true)]
    [InlineData("{\"certified\":{\"version\":1,\"stale\":true}}", false)]
    [InlineData("{\"version\":3}", false)]
    [InlineData("garbage", false)]
    [InlineData(null, false)]
    public void Glossary_certification_is_read_from_stored_json(string? json, bool expected) =>
        CertifiedSourcesPolicy.IsCertifiedGlossaryJson(json).Should().Be(expected);

    // ---- A6: semantic-layer-only and AI-composed metrics are never certified ----
    [Theory]
    [InlineData("composed", false, null, false)]
    [InlineData("composed", true, null, false)]          // even if the SQL happens to match: composed stays uncertified
    [InlineData("semantic", false, null, false)]          // semantic layer, not certified
    [InlineData("semantic", false, "semantic layer", false)]
    [InlineData("semantic", false, "certified KPI", true)] // marked certified by the session
    [InlineData("business", true, null, true)]            // formula is a certified KPI's
    [InlineData("business", false, null, false)]
    public void Metric_certification(string kind, bool matchesCertifiedKpi, string? businessSource, bool expected) =>
        CertifiedSourcesPolicy.IsCertifiedMetric(kind, matchesCertifiedKpi, businessSource).Should().Be(expected);

    // ---- A3 / A4: the plain refusal ----
    [Fact]
    public void Refusal_says_plainly_why_and_labels_uncertified_products_as_not_used()
    {
        var text = CertifiedSourcesPolicy.RefusalText("No certified data product covers customer churn.", new[] { "Churn Draft", "Churn Draft" });
        text.Should().StartWith("I can't answer this from certified data.");
        text.Should().Contain("No certified data product covers customer churn.");
        text.Should().Contain("Churn Draft (not certified, not used)");
        text.Split("Churn Draft").Length.Should().Be(2, "a product is named once");
    }

    [Fact]
    public void Refusal_without_a_named_product_carries_no_figures_or_labels()
    {
        var text = CertifiedSourcesPolicy.RefusalText("Its certification couldn't be confirmed.");
        text.Should().NotContain("not used");
        text.Should().NotMatchRegex(@"\d");
    }
}
