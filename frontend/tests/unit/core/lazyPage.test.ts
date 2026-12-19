import m from "mithril";
import { describe, test, expect, vi } from "vitest";
import { lazyPage } from "@core/lazyPage";

const flush = () => new Promise((r) => setTimeout(r, 0));

describe("lazyPage", () => {
    test("shows a labelled loading status, then the screen once its script has arrived", async () => {
        let arrive!: (c: m.ComponentTypes<any, any>) => void;
        const load = vi.fn(() => new Promise<m.ComponentTypes<any, any>>((r) => (arrive = r)));
        const Page = lazyPage(load);
        const root = document.createElement("div");
        vi.spyOn(m, "redraw").mockImplementation((() => m.render(root, m(Page as any, { who: "Ada" }))) as any);

        m.render(root, m(Page as any, { who: "Ada" }));
        const status = root.querySelector("[role=status]")!;
        expect(status.getAttribute("aria-busy")).toBe("true");
        expect(status.textContent).toBe("Loading…");
        expect(status.getAttribute("aria-live")).toBe("polite");
        expect(status.hasAttribute("data-lazy-loading")).toBe(true);
        expect(load).toHaveBeenCalledTimes(1);

        arrive({ view: (v: any) => m("h1", `Hello ${v.attrs.who}`) });
        await flush();
        expect(root.querySelector("[role=status]")).toBeNull();
        expect(root.querySelector("h1")?.textContent).toBe("Hello Ada");

        m.render(root, m(Page as any, { who: "Bob" })); // visited again: no second download
        expect(load).toHaveBeenCalledTimes(1);
        vi.restoreAllMocks();
    });

    test("says so when the script cannot be downloaded, and tries again on the next visit", async () => {
        const load = vi
            .fn<() => Promise<m.ComponentTypes<any, any>>>()
            .mockRejectedValueOnce(new Error("offline"))
            .mockResolvedValueOnce({ view: () => m("p", "ok") });
        const Page = lazyPage(load);
        const root = document.createElement("div");
        vi.spyOn(m, "redraw").mockImplementation((() => m.render(root, m(Page as any))) as any);

        m.render(root, m(Page as any));
        await flush();
        expect(root.querySelector("[role=alert]")).not.toBeNull();

        m.render(root, null); // leave and come back
        m.render(root, m(Page as any));
        await flush();
        expect(root.querySelector("p")?.textContent).toBe("ok");
        expect(load).toHaveBeenCalledTimes(2);
        vi.restoreAllMocks();
    });
});
