import { describe, test, expect, beforeEach, afterEach, vi } from "vitest";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { cleanupComponent, flushRedraw, renderComponent } from "../../helpers/render";
import { CollabCalendar } from "@modules/collab/CollabCalendar";
import { CollabCeremonies } from "@modules/collab/CollabCeremonies";

describe("Ceremonies: requests go to the API root once", () => {
    let root: HTMLElement | undefined;
    let urls: string[];

    beforeEach(() => {
        urls = [];
        // a non-empty root, so that adding it twice shows
        vi.spyOn($V.api, "endpoints", "get").mockReturnValue({ ...$V.api.endpoints, root: "/local-api" });
        vi.spyOn($U.http, "fetch").mockImplementation((async (o: { url: string }) => {
            urls.push(o.url);
            return o.url.endsWith("/options") ? { channels: [], agents: [], people: [], pages: [] } : [];
        }) as any);
    });
    afterEach(() => {
        root && cleanupComponent(root);
        vi.restoreAllMocks();
    });

    test("the list loads and New ceremony opens the form", async () => {
        root = renderComponent(CollabCeremonies as any, {});
        await flushRedraw();
        const open = [...root.querySelectorAll("button")].find((b) => b.textContent == "New ceremony")!;
        open.click();
        await flushRedraw();

        expect(urls).toEqual(["/local-api/collab/ceremonies", "/local-api/collab/ceremonies/options"]);
    });

    test("the calendar asks for ceremonies at the same address", async () => {
        root = renderComponent(CollabCalendar as any, {});
        await flushRedraw();

        expect(urls.filter((u) => u.includes("/collab/ceremonies"))).toEqual(["/local-api/collab/ceremonies"]);
    });
});
