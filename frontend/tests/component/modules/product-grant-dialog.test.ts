import m from "mithril";
import { describe, test, expect, afterEach, vi } from "vitest";
import { cleanupComponent, flushRedraw, renderComponent } from "../../helpers/render";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { ConnectionGrantDialog, ProductGrantDialog, connectionAccessLevels, productAccessLevels } from "@elements/ProductGrantDialog";

const users = [{ id: 3, name: "Rita Patel", email: "rita@acme.com" }];
const roles = [{ id: 7, name: "Data Analysts" }];

describe("Grant access dialog (data products)", () => {
    let root: HTMLElement | undefined;
    afterEach(() => {
        root && cleanupComponent(root);
        vi.restoreAllMocks();
    });

    const open = async (entity?: any) => {
        vi.spyOn($U.auth, "can").mockReturnValue(true);
        ($V.user as any).me = { ...(($V.user as any).me || {}), company: { id: 2 } };
        const query = vi.spyOn($U.http, "query").mockImplementation(((o: any) =>
            Promise.resolve(
                o.method == "GET" ? (o.url.includes("users") ? users : o.url.includes("roles") ? roles : { departments: [] }) : {},
            )) as any);
        vi.spyOn($U.toast, "open").mockImplementation((() => undefined) as any);
        vi.spyOn($U.dialog, "close").mockImplementation((() => undefined) as any);
        const attrs: any = { _screen: {}, _status: {}, state: { path: "/products/:id/permissions" }, source: { id: 18, name: "Airline 360", owner: { id: 2 } }, entity };
        root = renderComponent(ProductGrantDialog, attrs);
        await flushRedraw();
        const rerender = () => m.render(root!, m(ProductGrantDialog, attrs));
        rerender();
        return { query, rerender };
    };

    test("picks someone by search, uses a level, previews it and saves a time-bound grant", async () => {
        const { query, rerender } = await open();
        const save = () => [...root!.querySelectorAll("footer button")].at(-1) as HTMLButtonElement;
        expect(save().disabled).toBe(true); // nobody chosen yet

        const input = root!.querySelector("[data-who] input") as HTMLInputElement;
        input.value = "analysts";
        input.dispatchEvent(new Event("input"));
        rerender();
        (root!.querySelector("[data-who-results] button") as HTMLButtonElement).click();
        rerender();
        expect(root!.querySelector("[data-chip]")?.textContent).toContain("Data Analysts");
        expect(root!.querySelector("[data-grant-preview]")?.textContent).toContain("Data Analysts will be able to:");

        save().click();
        const post = query.mock.calls.map(([o]: any) => o).find((o: any) => o.method == "POST");
        expect(post.params).toEqual({ id: 18 });
        expect(post.body.principals).toEqual([{ from: "role", entity: "7" }]);
        expect(new Set(post.body.permissions)).toEqual(new Set(productAccessLevels.find((l) => l.key == "analyst")!.keys));
        expect(post.body.name).toBe("Analyst · Data Analysts");
        const days = (Date.parse(post.body.expiry) - Date.now()) / 86_400_000;
        expect(days).toBeGreaterThan(25); // read-only default: 30 days
        expect(days).toBeLessThanOrEqual(31);
    });

    test("editing an old unnamed grant opens on Custom, flags elevated access and can still be saved", async () => {
        await open({
            id: "g1", name: "", status: "active", expiry: null,
            permissions: [{ key: "productDetailsRead" }, { key: "productCertify" }],
            principals: [{ from: "user", entity: users[0] }],
        });
        expect(root!.querySelector('[data-levels] [data-custom]')?.getAttribute("aria-checked")).toBe("true");
        expect(root!.querySelector('[data-callout="warning"]')).not.toBeNull(); // certify = elevated
        expect(([...root!.querySelectorAll("footer button")].at(-1) as HTMLButtonElement).disabled).toBe(false);
    });
});

describe("Company access levels", () => {
    let root: HTMLElement | undefined;
    afterEach(() => {
        root && cleanupComponent(root);
        vi.restoreAllMocks();
    });

    test("a custom selection can be saved as a company level, which is then selected and reused", async () => {
        vi.spyOn($U.auth, "can").mockReturnValue(true);
        ($V.user as any).me = { ...(($V.user as any).me || {}), company: { id: 2 } };
        const existing = [{ id: "a", name: "Finance Auditor", permissions: ["productDetailsRead", "productAuditRead"], access: "read" }];
        const query = vi.spyOn($U.http, "query").mockImplementation(((o: any) => {
            if (o.method == "POST" && o.url.includes("access-levels"))
                return Promise.resolve({ id: "new1", name: o.body.name, permissions: o.body.permissions, access: "read" });
            return Promise.resolve(o.url.includes("access-levels") ? existing : o.url.includes("users") ? users : []);
        }) as any);
        vi.spyOn($U.toast, "open").mockImplementation((() => undefined) as any);
        const attrs: any = { _screen: {}, _status: {}, state: { path: "/p" }, source: { id: 18, name: "Airline 360", owner: { id: 2 } } };
        root = renderComponent(ProductGrantDialog, attrs);
        await flushRedraw();
        const rerender = () => m.render(root!, m(ProductGrantDialog, attrs));
        rerender();

        // the company's level is offered next to the built-in ones
        const companyCard = root.querySelector("[data-company-level] button[role=radio]") as HTMLButtonElement;
        expect(companyCard.textContent).toContain("Finance Auditor");

        // go custom, then save the selection as a new level
        (root.querySelector("[data-levels] [data-custom]") as HTMLButtonElement).click();
        rerender();
        (root.querySelector("[data-save-level] button") as HTMLButtonElement).click();
        rerender();
        const name = root.querySelector("[data-save-level] input") as HTMLInputElement;
        name.value = "Lineage Reviewer";
        name.dispatchEvent(new Event("input"));
        rerender();
        ([...root.querySelectorAll("[data-save-level] button")].find((b) => b.textContent?.includes("Save level")) as HTMLButtonElement).click();
        await flushRedraw();
        rerender();

        const post = query.mock.calls.map(([o]: any) => o).find((o: any) => o.method == "POST" && o.url.includes("access-levels"));
        expect(post.body.name).toBe("Lineage Reviewer");
        expect(post.body.permissions.length).toBeGreaterThan(0);
        const cards = [...root.querySelectorAll("[data-company-level] button[role=radio]")];
        expect(cards.map((c) => c.querySelector("b")?.textContent)).toContain("Lineage Reviewer");
        expect(cards.find((c) => c.textContent?.includes("Lineage Reviewer"))?.getAttribute("aria-checked")).toBe("true");
    });
});

describe("Who search", () => {
    let root: HTMLElement | undefined;
    afterEach(() => {
        root && cleanupComponent(root);
        vi.restoreAllMocks();
    });

    test("offers people and roles only, even when the company has departments", async () => {
        vi.spyOn($U.auth, "can").mockReturnValue(true);
        ($V.user as any).me = { ...(($V.user as any).me || {}), company: { id: 2 } };
        // like the local tenant: one user, one role, no departments
        vi.spyOn($U.http, "query").mockImplementation(((o: any) =>
            Promise.resolve(o.url.includes("users") ? users : o.url.includes("roles") ? [{ id: 2, name: "Superadmin" }] : o.url.includes("access-levels") ? [] : { departments: [{ id: "vp_x", name: "Finance" }] })) as any);
        const attrs: any = { _screen: {}, _status: {}, state: { path: "/p" }, source: { id: 18, name: "Airline 360", owner: { id: 2 } } };
        root = renderComponent(ProductGrantDialog, attrs);
        await flushRedraw();
        m.render(root, m(ProductGrantDialog, attrs));
        const input = root.querySelector("[data-who] input") as HTMLInputElement;
        expect(input.placeholder).toBe("Search people or roles");
        input.dispatchEvent(new Event("focus"));
        m.render(root, m(ProductGrantDialog, attrs));
        const results = [...root.querySelectorAll("[data-who-results] small")].map((s) => s.textContent);
        expect(results).not.toContain("Department");
    });
});

describe("Grant access dialog (connections)", () => {
    let root: HTMLElement | undefined;
    afterEach(() => {
        root && cleanupComponent(root);
        vi.restoreAllMocks();
    });

    test("uses connection levels and the stricter limits for elevated access", async () => {
        vi.spyOn($U.auth, "can").mockReturnValue(true);
        ($V.user as any).me = { ...(($V.user as any).me || {}), company: { id: 2 } };
        const query = vi.spyOn($U.http, "query").mockImplementation(((o: any) =>
            Promise.resolve(o.method == "GET" ? (o.url.includes("roles") ? roles : o.url.includes("users") ? users : []) : {})) as any);
        vi.spyOn($U.toast, "open").mockImplementation((() => undefined) as any);
        vi.spyOn($U.dialog, "close").mockImplementation((() => undefined) as any);
        const attrs: any = { _screen: {}, _status: {}, state: { path: "/connections/:id/permissions" }, source: { id: 1, name: "Databricks", owner: { id: 2 } } };
        root = renderComponent(ConnectionGrantDialog, attrs);
        await flushRedraw();
        const rerender = () => m.render(root!, m(ConnectionGrantDialog, attrs));
        rerender();

        // levels for connections, Browser by default
        const levels = [...root.querySelectorAll("[data-levels] button[role=radio]:not([data-custom])")];
        expect(levels.map((b) => b.querySelector("b")?.firstChild?.textContent)).toEqual(["Browser", "Analyst", "Maintainer", "Admin"]);
        expect(levels[0].getAttribute("aria-checked")).toBe("true");
        // the level list asks the API for connection levels
        expect(query).toHaveBeenCalledWith(expect.objectContaining({ params: expect.objectContaining({ kind: "connection" }) }));

        // Maintainer can change credentials: elevated, max 7 days
        (levels[2] as HTMLButtonElement).click();
        rerender();
        expect([...root.querySelectorAll("[data-presets] button")].map((b) => b.textContent)).toEqual(["1 day", "3 days", "7 days"]);
        expect(root.querySelector('[data-callout="warning"]')?.textContent).toContain("credentials");

        const input = root.querySelector("[data-who] input") as HTMLInputElement;
        input.value = "analysts";
        input.dispatchEvent(new Event("input"));
        rerender();
        (root.querySelector("[data-who-results] button") as HTMLButtonElement).click();
        rerender();
        ([...root.querySelectorAll("footer button")].at(-1) as HTMLButtonElement).click();
        const post = query.mock.calls.map(([o]: any) => o).find((o: any) => o.method == "POST");
        expect(post.params).toEqual({ id: 1 });
        expect(new Set(post.body.permissions)).toEqual(new Set(connectionAccessLevels.find((l) => l.key == "maintainer")!.keys));
        const days = (Date.parse(post.body.expiry) - Date.now()) / 86_400_000;
        expect(days).toBeLessThanOrEqual(4); // elevated connection default: 3 days
    });
});
