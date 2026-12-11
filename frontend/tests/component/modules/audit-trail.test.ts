import m from "mithril";
import { describe, test, expect, afterEach, vi } from "vitest";
import { cleanupComponent, flushRedraw, renderComponent } from "../../helpers/render";
import { $U } from "@core/utilities";
import { AuditTrail } from "@elements/AuditTrail";

const now = Date.now();
const trail = {
    days: 30,
    summary: { events: 3, people: 1, denied: 1, changes: 1 },
    events: [
        { at: new Date(now - 60000).toISOString(), user: { id: "2", name: "Yared Gudeta", email: "y@example.test" }, action: "grant.create", allowed: true, via: "change", detail: "Analyst · Data Analysts → Data Analysts: 10 permission(s) (read), until 2026-12-09" },
        { at: new Date(now - 120000).toISOString(), user: { id: "2", name: "Yared Gudeta" }, action: "productQuery", allowed: false, via: "no-role-permission", ip: "173.66.54.51", client: "Chrome on macOS" },
        { at: new Date(now - 180000).toISOString(), user: { id: "2", name: "Yared Gudeta" }, action: "productDetailsRead", allowed: true, via: "owner" },
    ],
};
const source = {
    available: true, platform: "databricks", connection: "Databricks", scope: ["industry.airlines.flight"], days: 30,
    events: [
        { at: new Date(now - 3600000).toISOString(), who: "4747fe40-b68c-48af-9da7-eff4957fa46a", whoName: "RFA Service Principal", service: "unityCatalog", action: "getTable", target: "industry.airlines.flight", ip: "173.66.54.51", client: "Chrome on macOS", status: "200",
          eventId: "e1", requestId: "r-123", sessionId: "s-9", auditLevel: "WORKSPACE_LEVEL", params: JSON.stringify({ full_name_arg: "industry.airlines.flight", omit_columns: "true" }) },
        { at: new Date(now - 7200000).toISOString(), who: "analyst@example.test", service: "unityCatalog", action: "generateTemporaryTableCredential", target: "industry.airlines.flight", status: "200" },
    ],
};

describe("Audit tab", () => {
    let root: HTMLElement | undefined;
    afterEach(() => {
        root && cleanupComponent(root);
        vi.restoreAllMocks();
    });

    test("ValuePulse view: plain actions, results and how access was decided; denied filter", async () => {
        const query = vi.spyOn($U.http, "query").mockImplementation(((o: any) => Promise.resolve(o.url.endsWith("/source") ? source : trail)) as any);
        root = renderComponent(AuditTrail, { kind: "product", id: 18 });
        await flushRedraw();
        const rerender = () => m.render(root!, m(AuditTrail, { kind: "product", id: 18 }));
        rerender();
        expect(query).toHaveBeenCalledWith(expect.objectContaining({ params: { kind: "product", id: 18, days: 30 } }));
        const rows = [...root!.querySelectorAll("tbody tr")].map((r) => r.textContent ?? "");
        expect(rows[0]).toContain("Granted access");
        expect(rows[1]).toContain("Query data");
        expect(rows[1]).toContain("Denied");
        expect(rows[1]).toContain("Role lacks permission");
        expect(rows[1]).toContain("173.66.54.51 · Chrome on macOS");
        expect(rows[2]).toContain("View details");
        expect(rows[2]).toContain("Owner");

        (root!.querySelector('[data-stat="denied"]') as HTMLButtonElement).click();
        rerender();
        expect(root!.querySelectorAll("tbody tr")).toHaveLength(1);

        // source view
        ([...root!.querySelectorAll("[data-views] button")][1] as HTMLButtonElement).click();
        await flushRedraw();
        rerender();
        const src = [...root!.querySelectorAll("tbody tr")].map((r) => r.textContent ?? "");
        expect(src[0]).toContain("RFA Service Principal"); // run_by display name, not the bare id
        expect(src[0]).toContain("Opened table");
        expect(src[1]).toContain("Read data");
        expect(root!.textContent).toContain("In Databricks");

        // expand a row: request details from system.access.audit
        (root!.querySelector("tbody tr[data-expandable]") as HTMLElement).click();
        rerender();
        const details = root!.querySelector("tr[data-details]")?.textContent ?? "";
        expect(details).toContain("r-123");
        expect(details).toContain("full_name_arg");
        expect(details).toContain("WORKSPACE_LEVEL");

        // people only: hides service principals
        ([...root!.querySelectorAll("[data-who-filter] button")][1] as HTMLButtonElement).click();
        rerender();
        const people = [...root!.querySelectorAll("tbody tr[data-expandable]")].map((r) => r.textContent ?? "");
        expect(people).toHaveLength(1);
        expect(people[0]).toContain("analyst@example.test");
    });
});
