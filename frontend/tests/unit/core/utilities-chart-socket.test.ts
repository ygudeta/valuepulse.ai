import { describe, test, expect, vi, beforeEach } from "vitest";
import { HubConnectionBuilder, HubConnectionState } from "@microsoft/signalr";
import { $U } from "@core/utilities";
import { $V } from "@core/values";

const graphView = {
    type: "graph" as const,
    dataset: { dimensions: [{ name: "n" }], source: [] },
    tree: [],
    graph: {
        nodes: [{ name: "A", value: 10 }, { name: "B", value: 20 }],
        links: [{ source: "A", target: "B", value: 1 }],
        categories: [{ name: "cat1" }],
    },
};

const treeView = {
    type: "tree" as const,
    dataset: { dimensions: [{ name: "n" }, { name: "v" }], source: [["Root", 1]] },
    tree: [{ name: "Root", value: 100, children: [{ name: "Child", value: 50 }] }],
    graph: { nodes: [], links: [], categories: [] },
};

const heatmapView = {
    type: "heatmap" as const,
    dataset: {
        dimensions: [{ name: "x" }, { name: "y" }, { name: "z" }],
        source: [
            ["a", "b", 1],
            ["c", "d", 5],
        ],
    },
    tree: [],
    graph: { nodes: [], links: [], categories: [] },
};

describe("$U.chart.buildOption advanced types", () => {
    const chartOption = (view: object) =>
        $U.chart.buildOption({ view: view as unknown as VPTypeData.ChartView }) as Record<string, unknown>;

    test("builds graph chart options", () => {
        const option = chartOption(graphView);
        expect((option.series as unknown[])?.[0]).toMatchObject({ type: "graph" });
    });

    test("builds tree chart options", () => {
        const option = chartOption(treeView);
        expect((option.series as unknown[])?.[0]).toMatchObject({ type: "tree" });
    });

    test("builds heatmap chart options", () => {
        const option = chartOption(heatmapView);
        expect(option.visualMap).toBeDefined();
    });

    test("builds gauge chart options", () => {
        const gaugeView = {
            ...treeView,
            type: "gauge" as const,
            dataset: {
                dimensions: [{ name: "Score" }],
                source: [[75]],
            },
        };
        const option = chartOption(gaugeView);
        expect((option.series as unknown[])?.[0]).toMatchObject({ type: "gauge" });
    });
});

describe("$U.socket", () => {
    beforeEach(() => {
        $V.api.current = "prototype";
    });

    test("connect returns early when already connected", () => {
        const on = vi.fn();
        const hub = {
            url: "/hub/agentHub",
            waiting: false,
            connection: { on, off: vi.fn(), state: HubConnectionState.Connected },
        } as unknown as VPTypeApp.HubInstance;
        const transient = {} as VPTypeAIChats.Transient;
        const conversations = [] as VPTypeAIChats.Conversations;

        $U.socket.connect(hub)?.listen({ transient, conversations });
        expect(hub.connection?.state).toBe(HubConnectionState.Connected);
        expect(on).toHaveBeenCalled();
    });

    test("connect returns listen helper while connecting", () => {
        const on = vi.fn();
        const hub = {
            url: "/hub/agentHub",
            waiting: false,
            connection: { on, off: vi.fn(), state: HubConnectionState.Connecting },
        } as unknown as VPTypeApp.HubInstance;
        const transient = {} as VPTypeAIChats.Transient;
        const conversations = [] as VPTypeAIChats.Conversations;

        $U.socket.connect(hub)?.listen({ transient, conversations });
        expect(on).toHaveBeenCalled();
    });

    test("listen registers hub event handlers", () => {
        const on = vi.fn();
        const off = vi.fn();
        const hub = {
            url: "/hub/agentHub",
            connected: true,
            connection: { on, off, state: HubConnectionState.Connected },
        } as unknown as VPTypeApp.HubInstance;
        const transient = {} as VPTypeAIChats.Transient;
        const conversations = [] as VPTypeAIChats.Conversations;

        $U.socket.listen({ hub, transient, conversations });
        expect(off).toHaveBeenCalled();
        expect(on).toHaveBeenCalled();
    });

    test("chat queues retry when hub is disconnected", () => {
        vi.useFakeTimers();
        const hub = {
            url: "/hub/agentHub",
            connected: false,
            waiting: false,
            connection: null,
        } as unknown as VPTypeApp.HubInstance;
        const transient = { html: "hello" } as VPTypeAIChats.Transient;
        const conversations = [] as VPTypeAIChats.Conversations;

        $U.socket.chat({ hub, transient, conversations, retryDelay: 500 });
        expect(transient.error).toBeUndefined();
        vi.advanceTimersByTime(500);
        vi.useRealTimers();
    });

    test("chat keeps retrying while hub is waiting to connect", () => {
        vi.useFakeTimers();
        const hub = {
            url: "/hub/agentHub",
            connected: false,
            waiting: true,
            connection: null,
        } as unknown as VPTypeApp.HubInstance;
        const transient = { html: "hello" } as VPTypeAIChats.Transient;
        const conversations = [] as VPTypeAIChats.Conversations;

        $U.socket.chat({ hub, transient, conversations, retryDelay: 500 });
        vi.advanceTimersByTime(130000);
        expect(transient.error).toBeUndefined();
        vi.useRealTimers();
    });

    test("connect retries start after failure then connects", async () => {
        vi.useFakeTimers();
        const signalR = await import("@microsoft/signalr");
        let attempts = 0;
        vi.mocked(signalR.HubConnectionBuilder).mockImplementationOnce(function (this: HubConnectionBuilder) {
            const self = this as unknown as Record<string, unknown>;
            const connection = {
                state: signalR.HubConnectionState.Disconnected,
                start: vi.fn(async () => {
                    attempts++;
                    if (attempts === 1) throw new Error("Connection closed with an error.");
                    connection.state = signalR.HubConnectionState.Connected;
                }),
                stop: vi.fn().mockResolvedValue(undefined),
                on: vi.fn(),
                off: vi.fn(),
                invoke: vi.fn().mockResolvedValue({}),
                onreconnected: vi.fn(),
                onclose: vi.fn(),
                onreconnecting: vi.fn(),
            };
            self.withUrl = vi.fn().mockReturnValue(this);
            self.configureLogging = vi.fn().mockReturnValue(this);
            self.withAutomaticReconnect = vi.fn().mockReturnValue(this);
            self.build = vi.fn(() => connection);
        });

        const hub = { url: "/hub/agentHub", onconnect: vi.fn() } as unknown as VPTypeApp.HubInstance;
        $U.socket.connect(hub);
        await Promise.resolve();

        expect(attempts).toBe(1);
        expect(hub.waiting).toBe(true);
        expect(hub.connected).toBeFalsy();

        await vi.advanceTimersByTimeAsync(500);
        await Promise.resolve();

        expect(attempts).toBe(2);
        expect(hub.connected).toBe(true);
        expect(hub.waiting).toBe(false);
        expect(hub.onconnect).toHaveBeenCalled();
        vi.useRealTimers();
    });

    test("disconnect stops reconnect loop", async () => {
        vi.useFakeTimers();
        const signalR = await import("@microsoft/signalr");
        vi.mocked(signalR.HubConnectionBuilder).mockImplementationOnce(function (this: HubConnectionBuilder) {
            const self = this as unknown as Record<string, unknown>;
            const connection = {
                state: signalR.HubConnectionState.Disconnected,
                start: vi.fn().mockRejectedValue(new Error("Connection closed with an error.")),
                stop: vi.fn().mockResolvedValue(undefined),
                on: vi.fn(),
                off: vi.fn(),
                invoke: vi.fn().mockResolvedValue({}),
                onreconnected: vi.fn(),
                onclose: vi.fn(),
                onreconnecting: vi.fn(),
            };
            self.withUrl = vi.fn().mockReturnValue(this);
            self.configureLogging = vi.fn().mockReturnValue(this);
            self.withAutomaticReconnect = vi.fn().mockReturnValue(this);
            self.build = vi.fn(() => connection);
        });

        const hub = { url: "/hub/agentHub" } as VPTypeApp.HubInstance;
        $U.socket.connect(hub);
        const connection = hub.connection as unknown as { stop: ReturnType<typeof vi.fn> };
        await Promise.resolve();

        $U.socket.disconnect(hub);
        await vi.advanceTimersByTimeAsync(5000);

        expect(hub.closed).toBe(true);
        expect(hub.connection).toBeUndefined();
        expect(connection.stop).toHaveBeenCalled();
        vi.useRealTimers();
    });
});

describe("$U.auth.logout", () => {
    test("clears session and redirects to auth", async () => {
        const m = (await import("mithril")).default;
        $V.user.logged = true;
        await $U.auth.logout();
        expect($V.user.logged).toBe(false);
        expect(m.route.set).toHaveBeenCalledWith($V.routes.list.auth);
    });
});

describe("$U.http.document.get", () => {
    test("loads document payload into state", async () => {
        const m = (await import("mithril")).default;
        vi.mocked(m.request).mockResolvedValueOnce({ data: { id: "doc-1", name: "Doc" } });

        const state = $U.http.document<{ id: string; name: string }>({
            path: "/proto/data/companies.document.json",
            status: {},
        });

        const data = await state.get({ drop: true });
        expect(data).toEqual({ id: "doc-1", name: "Doc" });
        expect(state.clone).toEqual(data);
    });
});

describe("$U.routes.filter actions", () => {
    test("apply writes selected filters to params and patches route", () => {
        $V.routes.resolved.route = "/products";
        $V.routes.resolved.args = {};
        const params = { status: [] as string[], skip: 12 };
        const options = [
            {
                field: "status",
                selected: ["active"],
                entities: [] as string[],
                target: params,
            },
        ];
        const filter = $U.routes.filter(params, options);
        filter.apply();
        expect(params.status).toEqual(["active"]);
        expect(params.skip).toBe(0);
    });
});

describe("$U.dialog.useEscapeKey", () => {
    test("closes dialog on Escape", async () => {
        $V.dialogs.wrapper = { show: vi.fn(), close: vi.fn() } as unknown as HTMLDialogElement;
        await $U.dialog.open((await import("@elements/PagePlaceholder")).PagePlaceholder);
        $U.dialog.useEscapeKey();
        $V.events.types.keydown.listener(new KeyboardEvent("keydown", { key: "Escape" }));
        expect($V.dialogs.list.size).toBe(0);
    });
});
