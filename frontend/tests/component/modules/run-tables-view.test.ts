import m from "mithril";
import { describe, test, expect, afterEach } from "vitest";
import { cleanupComponent, renderComponent } from "../../helpers/render";
import { RunTablesView } from "@modules/jobs/RunTablesView";

const STEPS = [
    { key: "profile", label: "Prepare data profiling", short: "Profile", order: 1 },
    { key: "columns", label: "Understand columns", short: "Columns", order: 2 },
    { key: "describe", label: "Describe table", short: "Describe", order: 3 },
    { key: "kpis", label: "Suggest KPIs", short: "KPIs", order: 5 },
];

let nextId = 1;
const task = (catalog: string, schema: string, table: string, step: (typeof STEPS)[number], status: string, extra: any = {}) => ({
    id: String(nextId++),
    job: "1",
    run: "run-1",
    name: `${step.label} · ${table}`,
    note: `${step.label} note`,
    status,
    created: "2026-11-09T05:09:00Z",
    started: status == "queued" ? undefined : "2026-11-09T05:10:00Z",
    finished: status == "succeeded" || status == "failed" ? "2026-11-09T05:10:30Z" : undefined,
    duration: status == "succeeded" || status == "failed" ? 30000 : undefined,
    target: { catalog, schema, table, label: table.replace(/_/g, " ").replace(/\b\w/g, (c) => c.toUpperCase()) },
    step,
    ...extra,
});

/** airlines: aircraft (all done) + disruption (fails at "Understand columns"); banking: accounts (in progress). */
const run = (catalogB = "industry") =>
    ({
        id: "run-1",
        name: "Catalog scan & AI enrichment",
        status: "running",
        tasks: [
            { id: "0", name: "Read catalog · Databricks", status: "succeeded", duration: 120000, target: null, step: { key: "catalog", label: "Read catalog", order: 0 } },
            ...STEPS.map((s) => task("industry", "airlines", "aircraft", s, "succeeded")),
            task("industry", "airlines", "disruption", STEPS[0], "succeeded"),
            task("industry", "airlines", "disruption", STEPS[1], "failed", {
                reason: "The AI service was busy. Run the job again in a few minutes.",
                logs: [{ time: "2026-11-09T05:10:30Z", event: "ERROR", message: "Anthropic request failed: 429 rate_limit_error" }],
            }),
            task("industry", "airlines", "disruption", STEPS[2], "queued"),
            task("industry", "airlines", "disruption", STEPS[3], "queued"),
            task(catalogB, "banking", "accounts", STEPS[0], "succeeded"),
            task(catalogB, "banking", "accounts", STEPS[1], "running"),
            task(catalogB, "banking", "accounts", STEPS[2], "queued"),
            task(catalogB, "banking", "accounts", STEPS[3], "queued"),
        ],
    }) as any;

describe("RunTablesView", () => {
    let root: HTMLElement | undefined;
    afterEach(() => root && cleanupComponent(root));

    const rerender = () => m.render(root!, m(RunTablesView, { run: currentRun }));
    let currentRun: any;

    test("groups tables by schema, shows problems first, and explains the failure in plain words", () => {
        currentRun = run();
        root = renderComponent(RunTablesView, { run: currentRun });

        const groups = [...root.querySelectorAll("[data-group]")];
        expect(groups).toHaveLength(2);
        // airlines has a failure, so it sorts first and is open
        expect(groups[0].querySelector("[data-group-title] b")?.textContent).toBe("Airlines");
        expect(groups[0].getAttribute("data-open")).toBe("true");
        expect(groups[0].textContent).toContain("1 need attention");

        // failing table is listed before the finished one
        const rows = [...groups[0].querySelectorAll("[data-row]")];
        expect(rows[0].textContent).toContain("Disruption");
        expect(rows[0].getAttribute("data-status")).toBe("failed");
        expect(rows[0].textContent).toContain("The AI service was busy");
        expect(rows[1].textContent).toContain("Aircraft");
        expect(rows[1].getAttribute("data-status")).toBe("done");

        // steps after the failed one are marked as not run (blocked), not as waiting
        const cells = [...rows[0].querySelectorAll("td[data-step-col] i")].map((i) => i.getAttribute("aria-label"));
        expect(cells[1]).toMatch(/^Understand columns: Needs attention/);
        expect(cells[2]).toMatch(/^Describe table: Not run/);

        // in-progress table says what it is working on
        expect(groups[1].textContent).toContain("Working on: Understand columns");

        // step columns are named in words (full name on hover), in pipeline order
        const heads = [...groups[0].querySelectorAll("thead th[data-step-col]")];
        expect(heads.map((h) => h.textContent)).toEqual(["Profile", "Columns", "Describe", "KPIs"]);
        expect(heads[0].getAttribute("title")).toBe("Prepare data profiling");
        // work time = sum of step run times (4 × 30s), not wall-clock incl. queueing
        expect(rows[1].querySelector("td[data-num]")?.textContent?.trim()).toBe("2m");
        // friendly name only; the raw name "aircraft" adds nothing so it isn't repeated
        expect(rows[1].querySelector("th small")).toBeNull();
        // run-level step is shown separately, not as a table
        expect(root.querySelector("[data-run-level]")?.textContent).toContain("Read catalog · Databricks");
    });

    test("filters to tables that need attention and searches by name", () => {
        currentRun = run();
        root = renderComponent(RunTablesView, { run: currentRun });

        const tab = [...root.querySelectorAll("[data-filters] button")].find((b) => b.textContent?.includes("Needs attention")) as HTMLButtonElement;
        expect(tab.textContent).toContain("1");
        tab.click();
        rerender();
        let rows = [...root.querySelectorAll("[data-row]")];
        expect(rows).toHaveLength(1);
        expect(rows[0].textContent).toContain("Disruption");

        (root.querySelector("[data-filters] button") as HTMLButtonElement).click(); // All
        const input = root.querySelector("[data-search] input") as HTMLInputElement;
        input.value = "acc";
        input.dispatchEvent(new Event("input"));
        rerender();
        rows = [...root.querySelectorAll("[data-row]")];
        expect(rows).toHaveLength(1);
        expect(rows[0].textContent).toContain("Accounts");
    });

    test("expands a table into its steps with technical details on demand", () => {
        currentRun = run();
        root = renderComponent(RunTablesView, { run: currentRun });

        (root.querySelector('[data-row][data-status="failed"]') as HTMLElement).click();
        rerender();
        const detail = root.querySelector("[data-row-detail]")!;
        expect(detail.textContent).toContain("Steps for Disruption");
        expect(detail.querySelectorAll("[data-timeline] li")).toHaveLength(4);
        expect(detail.querySelector("pre")).toBeNull();

        (detail.querySelector('li[data-status="failed"] button') as HTMLButtonElement).click();
        rerender();
        expect(root.querySelector("[data-row-detail] pre")?.textContent).toContain("429 rate_limit_error");
    });

    test("labels groups with the catalog when a run spans several catalogs", () => {
        currentRun = run("finance");
        root = renderComponent(RunTablesView, { run: currentRun });
        const titles = [...root.querySelectorAll("[data-group-title] b")].map((b) => b.textContent);
        expect(titles).toContain("Industry › Airlines");
        expect(titles).toContain("Finance › Banking");
    });
});
