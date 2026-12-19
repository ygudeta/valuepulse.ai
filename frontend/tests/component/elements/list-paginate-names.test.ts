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
        const links = Array.from(nav.querySelectorAll("a"));
        expect(links.length).toBeGreaterThan(2);
        for (const a of links) expect(a.getAttribute("aria-label")).toBeTruthy();
        const current = links.filter((a) => a.getAttribute("aria-current") == "page");
        expect(current).toHaveLength(1);
        expect(current[0].getAttribute("aria-label")).toBe("Page 3");
    });
});
