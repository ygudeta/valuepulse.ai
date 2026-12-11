import { describe, test, expect } from "vitest";
import { chunksToHtml, forDocument } from "@modules/workiq/WorkIqAssistant";

describe("WorkIQ assistant: PulseIQ report → document", () => {
    test("key figures, citations and emoji become document-friendly text", () => {
        const html = forDocument(
            '<ul data-key-figures><li data-accent="true"><small>Default share</small><b>11.1%</b><span>76 of 682</span></li></ul>' +
                '<ul><li>✅ Counts agree<sup data-cite>1</sup><sup data-cite>3</sup></li><li>⚠️ Totals differ</li></ul>',
        );
        expect(html).toContain("Default share: <strong>11.1%</strong> (76 of 682)");
        expect(html).toContain("Agrees: Counts agree[1][3]");
        expect(html).toContain("Differs: Totals differ");
        expect(html).not.toMatch(/✅|⚠/);
    });

    test("markdown, tables and chart tabs turn into one clean report", () => {
        const r = chunksToHtml({
            chunks: [
                { type: "markdown", data: "## Loans\n\nMost loans are **running**." },
                {
                    type: "tabs",
                    title: "[1] Loans by status",
                    data: [
                        { type: "chart", data: { option: { xAxis: { data: ["A", "B"] }, series: [{ name: "loans", data: [203, 31] }] } } },
                        { type: "table", data: { columns: ["status", "loans"], rows: [["A", "203"], ["B", "31"]] } },
                    ],
                },
                { type: "chart", title: "Trend", data: { option: { xAxis: { data: [1993, 1994] }, series: [{ name: "rate", data: [{ value: 20 }, 13.9] }] } } },
                { type: "html", data: '<p onclick="x()">ok<script>alert(1)</script><img src=x></p>' },
            ],
        });
        expect(r.html).toContain("<h2>Loans</h2>");
        expect(r.html).toContain("<strong>running</strong>");
        expect(r.tables.map((t) => t.title)).toEqual(["[1] Loans by status", "Trend"]);
        expect(r.tables[0]!.rows).toEqual([["A", "203"], ["B", "31"]]);
        expect(r.tables[1]!.rows).toEqual([["1993", "20"], ["1994", "13.9"]]);
        expect(r.html).not.toMatch(/script|onclick|<img/);
    });
});
