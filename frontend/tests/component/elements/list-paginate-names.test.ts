import m from "mithril";
import { describe, test, expect, afterEach } from "vitest";
import { cleanupComponent, flushRedraw, renderComponent } from "../../helpers/render";
import { ListPaginate } from "@elements/ListPaginate";

describe("Pager is readable without sight", () => {
    let root: HTMLElement | undefined;
    afterEach(() => {
        root && (m.mount(root, null), cleanupComponent(root));
    });

    test("every page link has a name, the current page is marked, and the group is a labelled navigation", async () => {
        const state: any = { params: { skip: 20, limit: 10 }, meta: { count: 10, total: 95 }, data: [], loading: false };
        root = renderComponent(ListPaginate, { state });
        await flushRedraw();
        const nav = root.querySelector("[data-listpaginate-navigate]")!;
        expect(nav.getAttribute("role")).toBe("navigation");
        expect(nav.getAttribute("aria-label")).toBeTruthy();
        const links = Array.from(nav.querySelectorAll("a, button"));
        expect(links.length).toBeGreaterThan(2);
        for (const a of links) expect(a.getAttribute("aria-label")).toBeTruthy();
        const current = links.filter((a) => a.getAttribute("aria-current") == "page");
        expect(current).toHaveLength(1);
        expect(current[0].getAttribute("aria-label")).toBe("Page 3");
    });

    test("a page that can't be followed is a disabled button, never a link without an address that carries a name", async () => {
        const state: any = { params: { skip: 0, limit: 10 }, meta: { count: 10, total: 95 }, data: [], loading: false };
        root = renderComponent(ListPaginate, { state });
        await flushRedraw();
        const nav = root.querySelector("[data-listpaginate-navigate]")!;
        // aria-label / aria-current are only allowed on an <a> that has an href (axe aria-prohibited-attr)
        for (const a of Array.from(nav.querySelectorAll("a[aria-label], a[aria-current]"))) expect(a.hasAttribute("href")).toBe(true);
        const current = nav.querySelector("[aria-current=page]") as HTMLButtonElement;
        expect(current.tagName).toBe("BUTTON");
        expect(current.disabled).toBe(true);
        expect(current.getAttribute("aria-label")).toBe("Page 1");
        // on the first page "Start" can't be followed either
        expect(nav.querySelector('[aria-label="Start"]')?.tagName).toBe("BUTTON");
    });

    test("while a page loads every pager control is a disabled button", async () => {
        const state: any = { params: { skip: 20, limit: 10 }, meta: { count: 10, total: 95 }, data: [], loading: true };
        root = renderComponent(ListPaginate, { state });
        await flushRedraw();
        const nav = root.querySelector("[data-listpaginate-navigate]")!;
        expect(nav.querySelectorAll("a")).toHaveLength(0);
        for (const b of Array.from(nav.querySelectorAll("button"))) expect((b as HTMLButtonElement).disabled).toBe(true);
    });
});
