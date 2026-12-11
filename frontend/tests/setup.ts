import { afterEach, beforeEach, vi } from "vitest";
import { resetAppState } from "./helpers/resetState";
import { installProtoHttpMock } from "./helpers/mockHttp";

vi.mock("@floating-ui/dom", async (importOriginal) => {
    const actual = await importOriginal<typeof import("@floating-ui/dom")>();
    return {
        ...actual,
        autoUpdate: vi.fn(() => () => undefined),
    };
});

vi.mock("monaco-editor", () => ({
    editor: {
        setTheme: vi.fn(),
        defineTheme: vi.fn(),
        create: vi.fn(() => ({
            layout: vi.fn(),
            getModel: vi.fn(),
            dispose: vi.fn(),
        })),
        setModel: vi.fn(),
    },
    languages: {
        getLanguages: vi.fn(() => []),
        setMonarchTokensProvider: vi.fn(),
        setLanguageConfiguration: vi.fn(),
        registerCompletionItemProvider: vi.fn(() => ({ dispose: vi.fn() })),
        registerHoverProvider: vi.fn(() => ({ dispose: vi.fn() })),
    },
}));

vi.mock("monaco-sql-languages", () => ({
    LanguageIdEnum: {
        FLINK: "flink",
        HIVE: "hive",
        SPARK: "spark",
        PG: "pgsql",
        MYSQL: "mysql",
        TRINO: "trino",
        IMPALA: "impala",
        MySQL: "mysql",
        PostgreSQL: "pgsql",
    },
    TokenClassConsts: {
        COMMENT: "comment",
        DELIMITER: "delimiter",
        IDENTIFIER: "identifier",
        KEYWORD: "keyword",
        OPERATOR_KEYWORD: "operator",
        KEYWORD_SCOPE: "scope",
        PREDEFINED: "predefined",
    },
    postfixTokenClass: (token: string) => token,
    EntityContextType: {},
    setupLanguageFeatures: vi.fn(),
}));

vi.mock("@microsoft/signalr", () => ({
    HubConnectionBuilder: vi.fn(function HubConnectionBuilder(this: Record<string, unknown>) {
        const connection = {
            state: 4,
            start: vi.fn().mockResolvedValue(undefined),
            stop: vi.fn().mockResolvedValue(undefined),
            on: vi.fn(),
            off: vi.fn(),
            invoke: vi.fn().mockResolvedValue({}),
            onreconnected: vi.fn(),
            onclose: vi.fn(),
            onreconnecting: vi.fn(),
        };
        this.withUrl = vi.fn().mockReturnValue(this);
        this.configureLogging = vi.fn().mockReturnValue(this);
        this.withAutomaticReconnect = vi.fn().mockReturnValue(this);
        this.build = vi.fn(() => connection);
    }),
    HubConnectionState: {
        Disconnected: 4,
        Connected: 1,
        Connecting: 0,
        Reconnecting: 2,
    },
    LogLevel: { Information: 2 },
}));

vi.mock("html-to-image", () => ({
    toPng: vi.fn().mockResolvedValue("data:image/png;base64,mock"),
}));

vi.mock("mithril", async (importOriginal) => {
    const imported = await importOriginal<Record<string, unknown>>();
    const m = (imported.default ?? imported) as typeof import("mithril");
    const request = vi.fn();
    const buildPathname = vi.fn((route: string, params: Record<string, unknown> = {}) => {
        const entries = Object.entries(params).filter(([, value]) => value !== undefined && value !== null);
        if (!entries.length) return route;
        const qs = entries.map(([key, value]) => `${key}=${encodeURIComponent(String(value))}`).join("&");
        return `${route}?${qs}`;
    });
    m.request = request;
    m.route.set = vi.fn();
    m.route.get = vi.fn(() => "/");
    Object.assign(m.route, { buildPathname });
    return { default: m };
});

beforeEach(async () => {
    resetAppState();
    vi.spyOn(console, "log").mockImplementation(() => undefined);
    vi.spyOn(console, "warn").mockImplementation(() => undefined);

    const m = (await import("mithril")).default;
    vi.mocked(m.request).mockReset();
    installProtoHttpMock();

    vi.stubGlobal(
        "ResizeObserver",
        class {
            observe = vi.fn();
            unobserve = vi.fn();
            disconnect = vi.fn();
        },
    );

    vi.stubGlobal(
        "IntersectionObserver",
        class {
            observe = vi.fn();
            unobserve = vi.fn();
            disconnect = vi.fn();
            takeRecords = vi.fn(() => []);
        },
    );

    vi.stubGlobal("navigator", {
        ...navigator,
        clipboard: { writeText: vi.fn().mockResolvedValue(undefined) },
    });

    vi.stubGlobal(
        "matchMedia",
        vi.fn().mockImplementation((query: string) => ({
            matches: query.includes("dark"),
            media: query,
            addEventListener: vi.fn(),
            removeEventListener: vi.fn(),
            addListener: vi.fn(),
            removeListener: vi.fn(),
            dispatchEvent: vi.fn(),
        })),
    );

    const store = new Map<string, string>();
    vi.stubGlobal("localStorage", {
        getItem: vi.fn((key: string) => store.get(key) ?? null),
        setItem: vi.fn((key: string, value: string) => store.set(key, value)),
        removeItem: vi.fn((key: string) => store.delete(key)),
        clear: vi.fn(() => store.clear()),
        get length() {
            return store.size;
        },
        key: vi.fn((index: number) => Array.from(store.keys())[index] ?? null),
    });

    vi.stubGlobal(
        "requestAnimationFrame",
        vi.fn((cb: FrameRequestCallback) => {
            cb(0);
            return 1;
        }),
    );

    document.documentElement.dataset.theme = "light";
    document.title = "";

    vi.stubGlobal("location", {
        ...window.location,
        href: "https://valuepulse.ai/app",
    });
});

afterEach(() => {
    vi.restoreAllMocks();
});
