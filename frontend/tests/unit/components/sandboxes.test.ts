import m from "mithril";
import { afterEach, describe, expect, it, vi } from "vitest";
import { $U } from "@core/utilities";
import { SandboxesPage } from "@modules/sandboxes/SandboxesPage";

vi.mock("@elements/PageWrapper", () => ({ PageWrapper: { view: (vnode: any) => vnode.children } }));

const providers = [
    { key: "local-docker", label: "Local Docker", available: true },
    { key: "aws", label: "AWS", available: false },
];

const flush = async () => {
    for (let i = 0; i < 10; i++) await Promise.resolve();
    m.redraw.sync();
};

const mount = async (access: { canManage: boolean; canSee: boolean }) => {
    vi.spyOn($U.http, "query").mockImplementation((async ({ url }: { url: string }) => (url == "/sandboxes/access" ? { ...access, providers } : [])) as any);
    const root = document.createElement("div");
    document.body.appendChild(root);
    m.mount(root, SandboxesPage);
    await flush();
    return root;
};

const press = async (root: HTMLElement, label: string) => {
    [...root.querySelectorAll("button")].find((b) => b.textContent == label)!.click();
    await flush();
};

afterEach(() => {
    document.body.querySelectorAll(":scope > div").forEach((el) => m.mount(el as HTMLElement, null));
    document.body.innerHTML = "";
    vi.restoreAllMocks();
});

describe("SandboxesPage", () => {
    it("tells a person without access, and shows no data", async () => {
        const root = await mount({ canManage: false, canSee: false });
        expect(root.textContent).toContain("You don't have access to sandboxes");
        expect(root.querySelector("nav")).toBeNull();
    });

    it("gives someone who only sees sandboxes no configuration tabs", async () => {
        const root = await mount({ canManage: false, canSee: true });
        expect([...root.querySelectorAll("nav button")].map((b) => b.textContent)).toEqual(["Running", "History"]);
    });

    it("lists providers that are not configured, without an add action for them", async () => {
        const root = await mount({ canManage: true, canSee: true });
        await press(root, "Hosts");
        expect(root.textContent).toContain("Not configured");
        expect(root.textContent).toContain("Containers share the host's kernel");
        expect(root.querySelectorAll('form[aria-label="Add host"]').length).toBe(1);
        const row = [...root.querySelectorAll("tr")].find((r) => r.textContent!.includes("AWS"))!;
        expect(row.querySelector("button")).toBeNull();
    });

    it("shows the template and quota screens", async () => {
        const root = await mount({ canManage: true, canSee: true });
        await press(root, "Templates");
        expect(root.querySelector('form[aria-label="Template"] [name="image"]')).not.toBeNull();
        await press(root, "Quotas");
        await press(root, "History");
        expect(root.textContent).toContain("Nothing has run yet.");
    });
});
