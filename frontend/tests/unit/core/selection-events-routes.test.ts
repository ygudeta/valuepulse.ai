import { describe, test, expect, vi } from "vitest";
import { $U } from "@core/utilities";
import { $V } from "@core/values";

describe("$U.selection", () => {
    test("tracks all, any, and odd selection states", () => {
        const items = [
            { id: "a", name: "A" },
            { id: "b", name: "B" },
            { id: "c", name: "C" },
        ];
        const selection = $U.selection(items);

        selection.set.add("a");
        expect(selection.get().any).toBe(true);
        expect(selection.get().all).toBe(false);
        expect(selection.get().odd).toBe(true);
        expect(selection.get().list).toHaveLength(1);

        selection.all();
        expect(selection.get().all).toBe(true);
        expect(selection.get().odd).toBe(false);

        selection.reset();
        expect(selection.get().any).toBe(false);
    });

    test("update refreshes underlying entity list", () => {
        let items = [{ id: "1" }];
        const selection = $U.selection(items);
        selection.set.add("1");

        selection.update([{ id: "2" }]);
        expect(selection.get().list).toHaveLength(0);
        expect(selection.get().any).toBe(true);
    });
});

describe("$U.events", () => {
    test("registers and invokes delegated listeners", () => {
        const store = { element: document.createElement("div"), types: {} } as VPTypeApp.EventsStore;
        const handler = vi.fn();
        $U.events.set(["click"], store, handler, "test-id").attach();

        const event = new MouseEvent("click", { bubbles: true });
        store.types.click.listener(event);
        expect(handler).toHaveBeenCalledWith(event);
    });

    test("remove drops delegate without deleting shared listener", () => {
        const store = { element: document.createElement("div"), types: {} } as VPTypeApp.EventsStore;
        const handler = vi.fn();
        $U.events.set(["click"], store, handler, "test-id");
        $U.events.remove(["click"], store, "test-id");

        const event = new MouseEvent("click", { bubbles: true });
        store.types.click.listener(event);
        expect(handler).not.toHaveBeenCalled();
    });

    test("nobubble stops immediate propagation", () => {
        const event = new Event("click");
        const stop = vi.spyOn(event, "stopImmediatePropagation");
        $U.events.nobubble(event);
        expect(stop).toHaveBeenCalled();
    });
});

describe("$U.dom.parseDuration", () => {
    test("parses seconds and milliseconds", () => {
        expect($U.dom.parseDuration("300ms, 0.5s")).toEqual([300, 500]);
    });
});

describe("$U.routes", () => {
    test("patch merges route args with overrides", () => {
        $V.routes.resolved.route = "/users";
        $V.routes.resolved.args = { skip: 0, limit: 12 };

        const path = $U.routes.patch({ skip: 12 });
        expect(path).toContain("skip=12");
    });

    test("filter initializes array params and exposes helpers", () => {
        $V.routes.resolved.args = {};
        const params = { status: "active" };
        const options = [{ field: "status", selected: [] as string[], entities: [] as string[], target: params }];
        const filter = $U.routes.filter(params, options);

        expect(params.status).toEqual(["active"]);
        expect(filter.isFiltered()).toBe(false);

        $V.routes.resolved.args.status = ["active"];
        expect(filter.isFiltered()).toBe(true);
    });
});
