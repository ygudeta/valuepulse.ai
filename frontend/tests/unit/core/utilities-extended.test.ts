import { describe, test, expect, vi, beforeEach } from "vitest";
import * as monaco from "monaco-editor";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { PagePlaceholder } from "@elements/PagePlaceholder";

describe("$U.data type helpers", () => {
    test("isFoundation includes files and APIs", () => {
        expect($U.data.isFoundation({ type: "file" } as any)).toBe(true);
        expect($U.data.isFoundation({ type: "api" } as any)).toBe(true);
        expect($U.data.isFoundation({ type: "catalog" } as any)).toBe(false);
    });

    test("isContainer identifies hierarchy nodes", () => {
        expect($U.data.isContainer({ type: "database" } as any)).toBe(true);
        expect($U.data.isContainer({ type: "table" } as any)).toBe(false);
    });

    test("queryType resolves from connection, repository, and product sources", () => {
        expect(
            $U.data.queryType({
                from: "connection",
                entity: { platform: { type: "postgres" } },
            } as any),
        ).toBe("postgres");

        expect(
            $U.data.queryType({
                from: "repository",
                entity: { type: "table" },
            } as any),
        ).toBe("table");

        expect(
            $U.data.queryType({
                from: "product",
                entity: { kit: "asset", repository: { type: "view" } },
            } as any),
        ).toBe("view");

        expect(
            $U.data.queryType({
                from: "product",
                entity: { kit: "360", assets: [{ repository: { type: "file" } }] },
            } as any),
        ).toBe("360");
    });
});

describe("$U.chart", () => {
    const gridView = {
        type: "bar" as const,
        dataset: {
            dimensions: [{ name: "Month" }, { name: "Sales" }],
            source: [
                ["Jan", 100],
                ["Feb", 200],
            ],
        },
        encode: { x: "Month", y: "Sales" },
        tree: [],
        graph: { nodes: [], links: [], categories: [] },
    };

    test("colorGradient builds linear and radial stops", () => {
        const linear = $U.chart.colorGradient([
            [0, "red"],
            [1, "blue"],
        ]);
        expect(linear).toMatchObject({ type: "linear", colorStops: expect.any(Array) });

        const radial = $U.chart.colorGradient([[0, "red"]], "radial");
        expect(radial.type).toBe("radial");
    });

    test("buildOption returns bar chart configuration", () => {
        const option = $U.chart.buildOption({
            view: gridView as unknown as VPTypeData.ChartView,
        }) as Record<string, unknown>;
        expect(option).toHaveProperty("series");
        expect(option).toHaveProperty("xAxis");
        expect(Array.isArray(option.series)).toBe(true);
    });

    test("buildOption returns pie chart configuration", () => {
        const pieView = {
            ...gridView,
            type: "pie" as const,
        };
        const option = $U.chart.buildOption({
            view: pieView as unknown as VPTypeData.ChartView,
        }) as Record<string, unknown>;
        expect((option.series as unknown[])?.[0]).toMatchObject({ type: "pie" });
    });

    test("buildOption returns fallback when view is missing", () => {
        const fallback = { backgroundColor: "test" };
        expect($U.chart.buildOption({ option: fallback as any })).toBe(fallback);
    });
});

describe("$U.dialog", () => {
    beforeEach(() => {
        $V.dialogs.wrapper = {
            show: vi.fn(),
            close: vi.fn(),
        } as unknown as HTMLDialogElement;
    });

    test("open registers dialog and shows wrapper", async () => {
        await $U.dialog.open(PagePlaceholder, { title: "Test" });
        expect($V.dialogs.list.size).toBe(1);
        expect($V.dialogs.wrapper?.show).toHaveBeenCalled();
    });

    test("close removes top dialog and closes wrapper when empty", async () => {
        await $U.dialog.open(PagePlaceholder);
        await $U.dialog.close();
        expect($V.dialogs.list.size).toBe(0);
        expect($V.dialogs.wrapper?.close).toHaveBeenCalled();
    });
});

describe("$U.export.text", () => {
    test("creates a download link for text content", () => {
        const link = { click: vi.fn(), remove: vi.fn(), download: "", href: "" };
        vi.spyOn(document, "createElement").mockReturnValue(link as unknown as HTMLElement);

        $U.export.text("hello world", "sample", "txt");

        expect(link.download).toContain("sample");
        expect(link.download).toContain(".txt");
        expect(link.click).toHaveBeenCalled();
        expect(link.remove).toHaveBeenCalled();
    });
});

describe("$U.dom", () => {
    test("getDuration reads transition timing from computed styles", () => {
        const element = document.createElement("div");
        vi.spyOn(window, "getComputedStyle").mockReturnValue({
            transitionDuration: "300ms",
            transitionDelay: "0ms",
            animationDuration: "0s",
            animationDelay: "0s",
        } as CSSStyleDeclaration);

        expect($U.dom.getDuration(element)).toBe(300);
    });

    test("waitForAnimation resolves immediately when no animation", async () => {
        const element = document.createElement("div");
        vi.spyOn(window, "getComputedStyle").mockReturnValue({
            transitionDuration: "0s",
            transitionDelay: "0s",
            animationDuration: "0s",
            animationDelay: "0s",
        } as CSSStyleDeclaration);

        await expect($U.dom.waitForAnimation(element)).resolves.toBe(element);
    });
});

describe("$U.events attach and detach", () => {
    test("attach adds listeners once per event type", () => {
        const element = document.createElement("div");
        const addSpy = vi.spyOn(element, "addEventListener");
        const store = { element, types: {} } as VPTypeApp.EventsStore;

        $U.events.set(["click"], store, vi.fn(), "id").attach();
        $U.events.attach(store);

        expect(addSpy).toHaveBeenCalledWith("click", expect.any(Function));
        expect(store.types.click.attached).toBe(true);
    });

    test("detach removes all registered listeners", () => {
        const element = document.createElement("div");
        const removeSpy = vi.spyOn(element, "removeEventListener");
        const store = { element, types: {} } as VPTypeApp.EventsStore;
        $U.events.set(["click"], store, vi.fn(), "id").attach();

        $U.events.detach(store);

        expect(removeSpy).toHaveBeenCalled();
        expect(store.types.click).toBeUndefined();
    });
});

describe("$U.routes.resolve state reuse", () => {
    test("reuses collection state when navigating same route", () => {
        const get = vi.fn();
        $V.routes.resolved.state = {
            route: "/products",
            get,
        } as any;

        const resolved = $U.routes.resolve(PagePlaceholder, "Products");
        resolved.onmatch({ skip: 12 }, "/products", "/products");

        expect(get).toHaveBeenCalledWith({ drop: true, page: true });
        expect($V.routes.resolved.args.skip).toBe(12);
    });
});

describe("$U.theme.monaco", () => {
    test("registers light and dark editor themes", () => {
        $U.theme.monaco();
        expect(monaco.editor.defineTheme).toHaveBeenCalledWith("vp-light", expect.any(Object));
        expect(monaco.editor.defineTheme).toHaveBeenCalledWith("vp-dark", expect.any(Object));
    });
});

describe("$U.component helpers", () => {
    test("closure and pojo wrappers expose component factories", () => {
        const closure = $U.component.closure(() => ({ view: () => "x" }));
        const pojo = $U.component.pojo({ view: () => "y" });
        expect(typeof closure).toBe("function");
        expect(pojo).toBeTruthy();
    });
});

describe("$U.auth session flows", () => {
    beforeEach(async () => {
        const m = (await import("mithril")).default;
        vi.mocked(m.request).mockReset();
        $V.api.current = "prototype";
    });

    test("getAndSetUser stores user on $V", async () => {
        const m = (await import("mithril")).default;
        vi.mocked(m.request).mockResolvedValue({ data: { id: "u1", name: "Ada" } });

        const user = await $U.auth.getAndSetUser();
        expect(user).toEqual({ id: "u1", name: "Ada" });
        expect($V.user.me).toEqual({ id: "u1", name: "Ada" });
    });

    test("login sets logged flag after user and role fetch", async () => {
        const m = (await import("mithril")).default;
        vi.mocked(m.request)
            .mockResolvedValueOnce({ data: { id: "u1", role: { id: "r1" } } })
            .mockResolvedValueOnce({ data: { id: "r1", name: "Admin" } });

        await $U.auth.login();
        expect($V.user.logged).toBe(true);
        expect($V.user.role).toEqual({ id: "r1", name: "Admin" });
    });
});

describe("$U.socket.connect", () => {
    test("builds hub connection and marks connected on start", async () => {
        const hub = { url: "/hub/agentHub" } as VPTypeApp.HubInstance;
        $U.socket.connect(hub);
        expect(hub.connection).toBeDefined();
        await hub.connection?.start();
        expect(hub.connection?.start).toHaveBeenCalled();
    });
});

describe("$U.http.collection.get", () => {
    beforeEach(async () => {
        const m = (await import("mithril")).default;
        vi.mocked(m.request).mockReset();
    });

    test("appends fetched rows and marks done when page is short", async () => {
        const m = (await import("mithril")).default;
        vi.mocked(m.request).mockResolvedValue({
            data: [{ id: "1" }, { id: "2" }],
            meta: { count: 2 },
        });

        const state = $U.http.collection<{ id: string }>({
            path: "/users",
            status: {},
            params: { limit: 12 },
        });

        const rows = await state.get({ drop: true });
        expect(rows).toHaveLength(2);
        expect(state.done).toBe(true);
        expect(state.loading).toBe(false);
    });
});
