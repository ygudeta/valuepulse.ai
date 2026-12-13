import m from "mithril";
import { afterEach, describe, expect, it, vi } from "vitest";
import { $U } from "@core/utilities";
import { SandboxesPage } from "@modules/sandboxes/SandboxesPage";

vi.mock("@elements/PageWrapper", () => ({ PageWrapper: { view: (vnode: any) => vnode.children } }));

const flush = async () => {
    for (let i = 0; i < 10; i++) await Promise.resolve();
    m.redraw.sync();
};

const press = async (root: HTMLElement, label: string) => {
    [...root.querySelectorAll("button")].find((b) => b.textContent == label)!.click();
    await flush();
};

const type = (form: Element, name: string, value: string) => {
    const input = form.querySelector<HTMLInputElement>(`[name="${name}"]`)!;
    input.value = value;
    input.dispatchEvent(new Event("input", { bubbles: true }));
};

const valueOf = (form: Element, name: string) => form.querySelector<HTMLInputElement>(`[name="${name}"]`)!.value;

afterEach(() => {
    document.body.querySelectorAll(":scope > div").forEach((el) => m.mount(el as HTMLElement, null));
    document.body.innerHTML = "";
    vi.restoreAllMocks();
});

describe("sandbox forms", () => {
    it("keeps what was typed when a save is refused and the screen redraws", async () => {
        vi.spyOn($U.http, "query").mockImplementation((async ({ url, method }: { url: string; method: string }) => {
            if (url == "/sandboxes/access") return { canManage: true, canSee: true, providers: [] };
            if (method == "POST") throw { response: { field: "image", message: "Pin the image." } };
            return [];
        }) as any);
        const root = document.createElement("div");
        document.body.appendChild(root);
        m.mount(root, SandboxesPage);
        await flush();
        await press(root, "Templates");
        const form = () => root.querySelector('form[aria-label="Template"]')!;

        type(form(), "name", "factory-test web app");
        type(form(), "image", "app:latest");
        type(form(), "memoryMb", "2048");
        form().dispatchEvent(new Event("submit", { bubbles: true, cancelable: true }));
        await flush();

        expect(form().textContent).toContain("Pin the image.");
        expect(valueOf(form(), "name")).toBe("factory-test web app");
        expect(valueOf(form(), "image")).toBe("app:latest");
        expect(valueOf(form(), "memoryMb")).toBe("2048");
    });
});
