import m from "mithril";
import { afterEach, describe, expect, test, vi } from "vitest";
import { WorkIqMenu, type WorkIqMenuItem } from "@modules/workiq/WorkIqMenu";
import { cleanupComponent, flushRedraw } from "../../helpers/render";

const frame = () => new Promise((r) => setTimeout(r, 40));
const press = async (key: string) => {
    (document.activeElement as HTMLElement).dispatchEvent(new KeyboardEvent("keydown", { key, bubbles: true }));
    await flushRedraw();
    await frame();
};
const focused = () => (document.activeElement as HTMLElement).textContent?.trim();

describe("WorkIQ menu with the keyboard", () => {
    let root: HTMLElement, opener: HTMLButtonElement;
    const blank = vi.fn(),
        close = vi.fn();
    const items: Array<WorkIqMenuItem> = [
        { label: "Folder", run: () => undefined },
        { label: "Off", disabled: true },
        "divider",
        { label: "Drawing", items: [{ label: "Blank drawing", run: blank }, { label: "From Mermaid text" }] },
    ];

    /** Opens the menu the way a person does: from a button, by key press or by pointer. */
    const openWith = async (event: Event) => {
        opener = document.body.appendChild(document.createElement("button"));
        opener.focus();
        opener.dispatchEvent(event);
        root = document.body.appendChild(document.createElement("div"));
        m.mount(root, { view: () => m(WorkIqMenu, { items, close }) });
        await frame();
    };
    const byKey = () => openWith(new KeyboardEvent("keydown", { key: "Enter", bubbles: true }));

    afterEach(() => {
        m.mount(root, null);
        cleanupComponent(root);
        opener.remove();
        vi.clearAllMocks();
    });

    test("opened by keyboard it takes the focus, and arrows walk the items, skipping disabled ones", async () => {
        await byKey();
        expect(focused()).toBe("Folder");
        await press("ArrowDown");
        expect(focused()).toBe("Drawing");
        await press("ArrowDown");
        expect(focused()).toBe("Folder");
        await press("ArrowUp");
        expect(focused()).toBe("Drawing");
    });

    test("New > Drawing > Blank drawing can be completed with the keyboard", async () => {
        await byKey();
        await press("End");
        await press("ArrowRight");
        expect(focused()).toBe("Blank drawing");
        await press("Enter");
        expect(blank).toHaveBeenCalledOnce();
        expect(close).toHaveBeenCalledOnce();
        expect(document.activeElement).toBe(opener);
    });

    test("Left and Escape step back: out of the submenu first, then out of the menu to its button", async () => {
        await byKey();
        await press("End");
        await press("Enter");
        expect(focused()).toBe("Blank drawing");
        await press("ArrowLeft");
        expect(focused()).toBe("Drawing");
        expect(root.querySelector("[data-sub]")).toBeNull();
        expect(close).not.toHaveBeenCalled();
        await press("Escape");
        expect(close).toHaveBeenCalledOnce();
        expect(document.activeElement).toBe(opener);
    });

    test("opened with the pointer it leaves the focus where it was", async () => {
        await openWith(new Event("pointerdown", { bubbles: true }));
        expect(document.activeElement).toBe(opener);
    });
});
