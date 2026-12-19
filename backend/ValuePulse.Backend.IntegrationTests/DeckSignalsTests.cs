using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;
using ValuePulse.Backend.API.Service;
using FluentAssertions;
using ValuePulse.Backend.API.Services.BoardDelivery;
using ValuePulse.Backend.Models.API.BI;
using Xunit;

namespace ValuePulse.Backend.IntegrationTests
{
    /// <summary>A26: targets and colour rules reach the PDF and PowerPoint deck as icons, texts and labelled lines.</summary>
    public class DeckSignalsTests
    {
        private static WidgetDisplay Display(string json)
        {
            var d = JsonSerializer.Deserialize<WidgetDisplay>(json)!;
            return d;
        }

        [Fact]
        public void Rules_survive_the_typed_display_class_and_read_back()
        {
            var d = Display("{\"goal\":100,\"rules\":[{\"id\":\"a\",\"measure\":\"Revenue\",\"op\":\"below\",\"value\":100,\"of\":\"goal\",\"tone\":\"bad\"}]}");
            var rules = DeckSignals.Rules(d);
            rules.Should().ContainSingle();
            rules[0].Label.Should().Be("Below target");
            rules[0].Signal.Should().Be("✖ Below target");
        }

        [Fact]
        public void Duplicate_rules_and_malformed_cell_styles_do_not_break_the_export()
        {
            var rule = "{\"id\":\"a\",\"measure\":\"R\",\"op\":\"below\",\"value\":1000,\"tone\":\"bad\"}";
            var d = Display("{\"cellStyle\":{\"R\":\"bars\",\"X\":5},\"rules\":[" + rule + "," + rule + "]}");
            DeckSignals.Rules(d).Should().ContainSingle();
            var rows = new List<List<string>> { new() { "10" } };
            var result = DeckSignals.Table(d, new List<string> { "R" }, rows, rows);
            result[0][0].Should().Contain("Below");
        }

        [Fact]
        public void A_fixed_rule_on_a_percent_measure_is_read_in_the_data_units()
        {
            var below = new DeckRule("Rate", "below", 85, null, null, null, "bad", "cross", "Low");
            var units = below.InDataUnits(v => v > 1.5 ? v / 100 : v);
            units.Matches(0.80, null).Should().BeTrue();
            units.Matches(0.90, null).Should().BeFalse();
            var vsMeasure = below with { Of = "goal" };
            vsMeasure.InDataUnits(v => v / 100).Value.Should().Be(85);
            var d = Display("{\"rules\":[{\"id\":\"a\",\"measure\":\"Rate\",\"op\":\"below\",\"value\":85,\"tone\":\"bad\"}]}");
            var cols = new List<string> { "Region", "Rate" };
            var rows = new List<List<string>> { new() { "West", "0.80" }, new() { "East", "0.90" } };
            var result = DeckSignals.Table(d, cols, rows, rows);
            result[0][1].Should().Contain("Below");
            result[1][1].Should().NotContain("Below");
        }

        [Fact]
        public void Matching_handles_missing_values_between_and_percent_of_a_reference()
        {
            var below = new DeckRule("R", "below", 100, null, null, "goal", "bad", "cross", "Below target");
            below.Matches(80, 100).Should().BeTrue();
            below.Matches(120, 100).Should().BeFalse();
            below.Matches(null, 100).Should().BeFalse();
            below.Matches(80, null).Should().BeFalse();
            below.Matches(double.NaN, 100).Should().BeFalse();
            var between = new DeckRule("R", "between", null, 20, 10, null, "warn", "warn", "Near");
            between.Matches(10, null).Should().BeTrue();
            between.Matches(20, null).Should().BeTrue();
            between.Matches(21, null).Should().BeFalse();
        }

        [Fact]
        public void Table_cells_get_the_rule_text_and_data_bars_never_colour_alone()
        {
            var d = Display("{\"cellStyle\":{\"Revenue\":\"bars\"},\"rules\":[{\"id\":\"a\",\"measure\":\"Revenue\",\"op\":\"below\",\"value\":50,\"tone\":\"bad\"}]}");
            var cols = new List<string> { "Region", "Revenue" };
            var raw = new List<List<string>> { new() { "West", "$20" }, new() { "East", "$100" } };
            var shown = new List<List<string>> { new() { "West", "$20" }, new() { "East", "$100" } };
            var result = DeckSignals.Table(d, cols, raw, shown);
            result[0][1].Should().StartWith("$20 ✖ Below");
            result[0][1].Should().Contain("█");
            result[1][1].Should().NotContain("Below");
            result[1][1].Should().Contain("█████");
        }

        [Fact]
        public void Ruled_cells_carry_the_rule_colour_beside_the_icon_and_text()
        {
            var d = Display("{\"rules\":[{\"id\":\"a\",\"measure\":\"Revenue\",\"op\":\"below\",\"value\":50,\"tone\":\"bad\"}]}");
            var cols = new List<string> { "Region", "Revenue" };
            var raw = new List<List<string>> { new() { "West", "$20" }, new() { "East", "$100" } };
            var (rows, colors) = DeckSignals.TableWithColors(d, cols, raw, raw);
            colors.Should().NotBeNull();
            colors![0][1].Should().Be(DeckSignals.ToneColor("bad"));
            colors[1][1].Should().BeNull();
            colors[0][0].Should().BeNull();
            rows[0][1].Should().Contain("Below");
        }

        /// <summary>The chart's XML inside the PowerPoint file (the deck's only chart).</summary>
        private static string ChartXmlOf(WorkChart chart)
        {
            var doc = new WorkDoc { Title = "Board", Slides = new() { new WorkSlide { Layout = "chart", Title = "Points", Chart = chart } } };
            using var zip = new ZipArchive(new MemoryStream(WorkFiles.Pptx(doc)));
            var entry = zip.Entries.First(e => e.FullName.Contains("charts/") && e.FullName.EndsWith(".xml") && !e.FullName.Contains("_rels"));
            using var reader = new StreamReader(entry.Open());
            return reader.ReadToEnd();
        }

        private static WorkChart Ruled(string type) => new()
        {
            Type = type,
            Categories = new() { "Ferrari", "✖ Lotus", "✖ BRM" },
            Series = new()
            {
                new WorkSeries { Name = "Points", Values = new() { 8000, 900, 500 }, PointColors = new() { null, DeckSignals.ToneColor("bad"), DeckSignals.ToneColor("bad") } },
                new WorkSeries { Name = "Wins", Values = new() { 240, 70, 17 } },
                new WorkSeries { Name = "Target (Wins)", Values = new() { 240, 70, 17 }, Reference = true },
                new WorkSeries { Name = "Average 3.1K", Values = new() { 3133, 3133, 3133 }, Reference = true },
                new WorkSeries { Name = "Median 900", Values = new() { 900, 900, 900 }, Reference = true },
            },
        };

        [Fact]
        public void A_chart_with_a_target_and_reference_lines_exports_and_draws_them_as_dashed_lines()
        {
            // five series (two measures + target, average, median): the export used to fail on the fourth series' colour
            var xml = ChartXmlOf(Ruled("column"));
            xml.Should().Contain("<c:barChart>").And.Contain("<c:lineChart>");
            xml.Split("<a:prstDash val=\"dash\"/>").Length.Should().Be(4);
            xml.Should().Contain("Average 3.1K").And.Contain("Median 900").And.Contain("Target (Wins)");
            // the ruled bars keep the rule's colour, the categories keep the icon
            xml.Should().Contain(DeckSignals.ToneColor("bad")).And.Contain("✖ Lotus");
        }

        [Fact]
        public void Line_and_horizontal_bar_charts_with_many_series_export_too()
        {
            ChartXmlOf(Ruled("line")).Split("<a:prstDash val=\"dash\"/>").Length.Should().Be(4);
            // horizontal bars cannot carry a line across them: the reference series stay bars, and the file still builds
            var bars = ChartXmlOf(Ruled("bar"));
            bars.Should().NotContain("<c:lineChart>").And.Contain("Median 900");
            bars.Split("<a:pattFill prst=\"wdDnDiag\">").Length.Should().Be(4);
        }

        [Fact]
        public void A_plain_widget_is_left_untouched()
        {
            var shown = new List<List<string>> { new() { "a", "1" } };
            DeckSignals.Table(new WidgetDisplay(), new() { "x", "y" }, shown, shown).Should().BeSameAs(shown);
        }
    }
}
