import m from "mithril";
import { describe, test, expect, afterEach, vi } from "vitest";
import { cleanupComponent, flushRedraw, renderComponent } from "../../helpers/render";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { AccessTab } from "@elements/AccessTab";

const who = (restricted: boolean) => ({
    kind: "product",
    restricted,
    owner: { id: "2", name: "Yared Gudeta", email: "yared@example.test" },
    custodians: [],
    grants: restricted
        ? [{ grantId: "g1", grantName: "Analyst · Data Analysts", principal: { kind: "role", id: "7", name: "Data Analysts", detail: "Role · 4 members" }, access: "read",
             permissions: ["productDetailsRead", "productInsightsRead", "productSemanticsRead", "productLineageRead", "productOntologyRead", "productGlossaryRead", "productAIChat", "productQuery", "productRequest", "productAuditRead"],
             expiry: new Date(Date.now() + 20 * 86400000).toISOString(), lastUsed: null, live: true }]
        : [],
    roles: [{ id: "2", name: "Superadmin", members: 1, canView: true, canManage: true, permissions: ["productDetailsRead", "productUpdate"], access: "elevated" }],
    policy: { defaultReadDays: 30, maxReadDays: 90, defaultElevatedDays: 7, maxElevatedDays: 14 },
});

describe("Access tab", () => {
    let root: HTMLElement | undefined;
    afterEach(() => {
        root && cleanupComponent(root);
        vi.restoreAllMocks();
    });

    const open = async (data: any) => {
        ($V.user as any).me = { ...(($V.user as any).me || {}), id: 2 };
        vi.spyOn($U.auth, "can").mockReturnValue(true);
        vi.spyOn($U.toast, "open").mockImplementation((() => undefined) as any);
        const query = vi.spyOn($U.http, "query").mockImplementation(((o: any) => Promise.resolve(o.method == "GET" ? data : {})) as any);
        const attrs: any = {
            state: { path: "/products/:id/permissions", touched: true, data: [], get: vi.fn() },
            entity: { id: 18, name: "Airline 360" },
            extras: { from: "product", scope: "products", create: "c", update: "u", delete: "d" },
        };
        root = renderComponent(AccessTab, attrs);
        await flushRedraw();
        const rerender = () => m.render(root!, m(AccessTab, attrs));
        rerender();
        return { query, rerender };
    };

    test("shows the owner as ownership and what roles inherit while nothing is granted", async () => {
        await open(who(false));
        const rows = [...root!.querySelectorAll("tbody tr")].map((r) => r.textContent ?? "");
        expect(rows[0]).toContain("Yared Gudeta");
        expect(rows[0]).toContain("(you)");
        expect(rows[0]).toContain("Ownership");
        expect(rows[1]).toContain("Superadmin");
        expect(rows[1]).toContain("Inherited from role Superadmin");
        expect(root!.textContent).toContain("Open to roles");
        expect(root!.textContent).toContain("read-only up to 90 days, elevated up to 14 days");
    });

    test("with grants: direct grants show their level and can be filtered and revoked", async () => {
        const { query, rerender } = await open(who(true));
        const text = root!.textContent ?? "";
        expect(text).toContain("Restricted");
        expect(text).toContain("Data Analysts");
        expect(text).toContain("Analyst"); // grant keys match the Analyst level
        expect(text).toContain("Manage access"); // role can manage but no longer opens it

        // source filter: direct grants only
        const source = root!.querySelectorAll("[data-access-toolbar] select")[1] as HTMLSelectElement;
        source.value = "direct";
        source.dispatchEvent(new Event("change"));
        rerender();
        expect(root!.querySelectorAll("tbody tr")).toHaveLength(1);

        // select + revoke (two clicks)
        (root!.querySelector("tbody input[type=checkbox]") as HTMLInputElement).click();
        rerender();
        const revoke = [...root!.querySelectorAll("[data-access-toolbar] button")].find((b) => b.textContent?.includes("Revoke")) as HTMLButtonElement;
        revoke.click();
        rerender();
        ([...root!.querySelectorAll("[data-access-toolbar] button")].find((b) => b.textContent?.includes("Click to revoke")) as HTMLButtonElement).click();
        await flushRedraw();
        expect(query).toHaveBeenCalledWith(expect.objectContaining({ method: "DELETE", url: "/products/:id/permissions/g1", params: { id: 18 } }));
    });

    test("inherited role access is removed by restricting: an owner-only grant, after a confirm click", async () => {
        const { query, rerender } = await open(who(false));
        const roleRow = [...root!.querySelectorAll("tbody tr")].find((r) => r.textContent?.includes("Inherited from role Superadmin"))!;
        const remove = [...roleRow.querySelectorAll("button")].find((b) => b.textContent?.includes("Remove access")) as HTMLButtonElement;
        remove.click();
        rerender();
        const confirm = [...root!.querySelectorAll("tbody button")].find((b) => b.textContent?.includes("Click again to confirm")) as HTMLButtonElement;
        expect(query.mock.calls.some(([o]: any) => o.method == "POST")).toBe(false); // nothing happens on the first click
        confirm.click();
        await flushRedraw();
        const post = query.mock.calls.map(([o]: any) => o).find((o: any) => o.method == "POST");
        expect(post.url).toBe("/products/:id/permissions");
        expect(post.params).toEqual({ id: 18 });
        expect(post.body.permissions).toEqual(["productDetailsRead"]);
        expect(post.body.principals).toEqual([{ from: "user", entity: "2" }]);
        expect(post.body.expiry).toBeNull(); // the owner may hold standing access
    });

    test("Revoke explains itself when there is nothing revocable", async () => {
        await open(who(false));
        expect(root!.querySelector("tbody input[type=checkbox]")).toBeNull(); // owner + inherited rows only
        const revoke = [...root!.querySelectorAll("[data-access-toolbar] button")].find((b) => b.textContent?.trim() == "Revoke") as HTMLButtonElement;
        expect(revoke.disabled).toBe(true);
    });
});
