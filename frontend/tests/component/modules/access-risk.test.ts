import m from "mithril";
import { describe, test, expect, afterEach, vi } from "vitest";
import { cleanupComponent, flushRedraw, renderComponent } from "../../helpers/render";
import { $U } from "@core/utilities";
import { AccessRisk } from "@modules/governance/AccessRisk";
import { AccessDurationPicker, expiryInfo, isElevated } from "@elements/AccessExpiry";

const day = 86_400_000;
const iso = (d: number) => new Date(Date.now() + d * day).toISOString();
const row = (over: any) => ({
    grantId: "g1",
    grantName: "g",
    identity: { kind: "user", id: "1", name: "Zuri Nichols", detail: "zuri@acme.com" },
    resource: { kind: "product", id: "1", name: "Airline 360", kit: "360" },
    access: "read",
    permissions: ["productDetailsRead"],
    expiry: null,
    firstGranted: iso(-40),
    lastUsed: null,
    steward: false,
    risks: ["permanent", "unused"],
    ...over,
});
const summary = () => ({
    generated: new Date().toISOString(),
    policy: { defaultReadDays: 30, maxReadDays: 90, defaultElevatedDays: 7, maxElevatedDays: 14, unusedAfterDays: 30 },
    cards: [
        { key: "permanent", label: "Permanent access", hint: "h", count: 1, series: [0, 1], change: null },
        { key: "unused", label: "Unused access", hint: "h", count: 1 },
    ],
    suggestions: [{ key: "time-bound-read", action: "expire", days: 30, grantIds: ["g1"], title: "Make 1 read-only grant time-bound", detail: "d" }],
    grants: [row({}), row({ grantId: "g2", identity: { kind: "user", id: "2", name: "Tom Becker" }, steward: true, risks: [] })],
});

describe("Time-bound data product access", () => {
    let root: HTMLElement | undefined;
    afterEach(() => {
        root && cleanupComponent(root);
        vi.restoreAllMocks();
    });

    test("read vs elevated, and expiry tones (owners' standing access is not a risk)", () => {
        expect(isElevated(["productDetailsRead", "productAIChat"])).toBe(false);
        expect(isElevated(["productDetailsRead", "productUpdate"])).toBe(true);
        expect(expiryInfo(null).tone).toBe("permanent");
        expect(expiryInfo(null, true).tone).toBe("standing");
        expect(expiryInfo(iso(-1)).tone).toBe("expired");
        expect(expiryInfo(iso(3)).tone).toBe("soon");
        expect(expiryInfo(iso(20)).tone).toBe("ok");
    });

    test("the duration picker always sets a time-bound expiry within policy", () => {
        const payload = { expiry: null as any };
        root = renderComponent(AccessDurationPicker, { payload, keys: ["productUpdate"] });
        const days = (Date.parse(payload.expiry) - Date.now()) / day;
        expect(days).toBeGreaterThan(5); // elevated default: 7 days
        expect(days).toBeLessThanOrEqual(7);
        // no preset beyond the 14-day elevated maximum
        expect([...root.querySelectorAll("[data-presets] button")].map((b) => b.textContent)).toEqual(["1 day", "7 days", "14 days"]);
        cleanupComponent(root);
        const read = { expiry: "2099-01-01" };
        root = renderComponent(AccessDurationPicker, { payload: read, keys: ["productDetailsRead"] });
        expect((Date.parse(read.expiry) - Date.now()) / day).toBeLessThanOrEqual(30); // beyond max -> default
    });

    test("risk page shows cards, suggestions and grants; owners get no 'Expire' nudge", async () => {
        const query = vi.spyOn($U.http, "query").mockImplementation((() => Promise.resolve(summary())) as any);
        root = renderComponent(AccessRisk, {});
        await flushRedraw();
        m.render(root, m(AccessRisk)); // the helper renders once; re-render after the data arrives
        const text = root.textContent ?? "";
        expect(text).toContain("Permanent access");
        expect(text).toContain("Make 1 read-only grant time-bound");
        expect(text).toContain("Zuri Nichols");
        const rows = [...root.querySelectorAll("tbody tr")];
        expect(rows).toHaveLength(2);
        expect(rows[0].textContent).toContain("Expire in 7 days");
        expect(rows[1].textContent).not.toContain("Expire in 7 days"); // steward
        expect(rows[1].querySelector("[data-expiry]")?.getAttribute("data-expiry")).toBe("standing");

        // one-click fix posts a bulk expire for the suggestion's grants
        query.mockImplementation(((o: any) => Promise.resolve(o.method == "POST" ? { done: 1, failed: [] } : summary())) as any);
        vi.spyOn($U.toast, "open").mockImplementation((() => undefined) as any);
        ([...root.querySelectorAll("[data-risk-suggestions] button")][0] as HTMLButtonElement).click();
        expect(query).toHaveBeenCalledWith(expect.objectContaining({ method: "POST", body: { action: "expire", days: 30, grantIds: ["g1"] } }));
    });
});
