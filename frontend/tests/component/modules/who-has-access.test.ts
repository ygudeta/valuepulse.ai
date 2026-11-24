import m from "mithril";
import { describe, test, expect, afterEach, vi } from "vitest";
import { cleanupComponent, flushRedraw, renderComponent } from "../../helpers/render";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { WhoHasAccess } from "@elements/WhoHasAccess";

const owner = { id: "2", name: "Yared Gudeta", email: "yared@example.test" };
const superadmin = { id: "2", name: "Superadmin", members: 1, canView: true, canManage: true };

describe("Who has access", () => {
    let root: HTMLElement | undefined;
    afterEach(() => {
        root && cleanupComponent(root);
        vi.restoreAllMocks();
    });

    const show = async (who: any, scope = "products") => {
        ($V.user as any).me = { ...(($V.user as any).me || {}), id: 2 };
        const query = vi.spyOn($U.http, "query").mockImplementation((() => Promise.resolve(who)) as any);
        root = renderComponent(WhoHasAccess, { scope, resourceId: 18 });
        await flushRedraw();
        m.render(root, m(WhoHasAccess, { scope, resourceId: 18 }));
        return query;
    };

    test("no grants: the owner (you) plus everyone whose role allows the resource type", async () => {
        const query = await show({ kind: "product", restricted: false, owner, custodians: [], grants: [], roles: [superadmin] });
        expect(query).toHaveBeenCalledWith(expect.objectContaining({ params: { kind: "product", id: 18 } }));
        const text = root!.textContent ?? "";
        expect(text).toContain("Open to roles");
        expect(text).toContain("Yared Gudeta (you)");
        expect(text).toContain("Owner · full access");
        expect(text).toContain("Everyone with the Superadmin role");
        expect(text).toContain("Can change who has access:");
    });

    test("with grants: restricted, grantees with expiry, roles no longer open it", async () => {
        await show(
            {
                kind: "connection",
                restricted: true,
                owner,
                custodians: [],
                grants: [
                    { grantId: "g1", grantName: "g", principal: { kind: "role", id: "7", name: "Data Analysts", detail: "Role · 4 members" }, access: "read", permissions: 3, expiry: new Date(Date.now() + 20 * 86400000).toISOString(), lastUsed: null, live: true },
                    { grantId: "g2", grantName: "g", principal: { kind: "user", id: "5", name: "Old Contractor" }, access: "read", permissions: 1, expiry: new Date(Date.now() - 86400000).toISOString(), lastUsed: null, live: false },
                ],
                roles: [superadmin],
            },
            "connections",
        );
        const text = root!.textContent ?? "";
        expect(text).toContain("Restricted");
        expect(text).toContain("Data Analysts");
        expect(text).toContain("Read-only access");
        expect(text).not.toContain("Everyone with the Superadmin role"); // grants close it
        expect(text).toContain("1 expired or paused: Old Contractor");
    });
});
