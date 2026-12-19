import m from "mithril";
import { describe, test, expect, vi, afterEach } from "vitest";
import { flushRedraw } from "../../helpers/render";

const line = (key: string, label: string, cost: number | null, unknownCost = 0, tokens = 100) => ({ key, label, requests: 2, tokens, cost, unknownCost });
const report = {
    from: "2026-11-20T00:00:00Z",
    to: "2026-12-19T00:00:00Z",
    total: line("total", "Total", 2.5, 1, 300),
    breakdowns: {
        model: [line("a", "factory-test-model-known", 2.5, 0, 200), line("b", "factory-test-model-unpriced", null, 1, 100)],
        feature: [line("f", "factory-test-feature", 2.5, 1, 300)],
        person: [line("agents", "(AI agents: see By agent)", 2.5, 1, 300)],
        agent: [line("4", "Budgeter", 2.5, 1, 300)],
    },
};
const budget = (state: string, extra = {}) => ({
    daily: { limit: 5, spent: state == "reached" ? 5 : 2.5, unknownCost: 1, state },
    monthly: { limit: null, spent: 7, unknownCost: 0, state: "none" },
    state, heldEvents: state == "reached" ? 2 : 0, fromProfile: false, canEdit: true, canRequest: true, pendingRequestId: null, ...extra,
});

let answer: (url: string, method: string, body?: any) => any = () => ({});
const calls: Array<{ url: string; method: string; body?: any }> = [];
vi.mock("@core/utilities", () => ({
    $U: { http: { query: (o: any) => (calls.push({ url: o.url, method: o.method, body: o.body }), Promise.resolve(answer(o.url, o.method, o.body))) }, export: { text: vi.fn() } },
}));
vi.mock("@elements/PageWrapper", () => ({ PageWrapper: {} }));

import { AiUsage } from "@modules/aimodels/AiUsagePage";
import { AgentBudget } from "@modules/access/AgentBudget";

let root: HTMLElement | undefined;
const mount = async (component: any, attrs: any = {}) => {
    root = document.createElement("div");
    document.body.appendChild(root);
    m.mount(root, { view: () => m(component, attrs) });
    await flushRedraw();
    await flushRedraw();
    return root;
};
afterEach(() => {
    if (root) { m.mount(root, null); root.remove(); root = undefined; }
    calls.length = 0;
    vi.restoreAllMocks();
});

describe("AI usage page", () => {
    test("shows totals with the unknown-cost note, and Unknown (never $0) for an unpriced model", async () => {
        answer = () => report;
        const r = await mount(AiUsage);

        expect(r.querySelector("[data-usage-spend]")!.textContent).toBe("$2.50");
        expect(r.querySelector("[data-usage-unknown-note]")!.textContent).toBe("plus 1 request with unknown cost");
        const model = r.querySelector('[data-usage-group="model"]')!;
        expect(model.textContent).toContain("factory-test-model-unpriced");
        expect([...model.querySelectorAll("[data-usage-cost]")].map((e) => e.textContent)).toEqual(["$2.50", "Unknown"]);
        expect(calls[0]!.url).toMatch(/^\/aimodels\/usage\/report\?from=\d{4}-\d\d-\d\d&to=\d{4}-\d\d-\d\d$/);
    });

    test("every chart has a Table button that shows the same numbers", async () => {
        answer = () => report;
        const r = await mount(AiUsage);
        for (const g of ["model", "feature", "person", "agent"]) {
            const section = r.querySelector(`[data-usage-group="${g}"]`)!;
            const toggle = section.querySelector('[data-usage-view="table"]') as HTMLButtonElement;
            expect(toggle.tagName).toBe("BUTTON");           // reachable by keyboard
            toggle.click();
            await flushRedraw();
            expect(section.querySelector(`[data-usage-table="${g}"]`)).not.toBeNull();
        }
        const table = r.querySelector('[data-usage-table="model"]')!;
        expect([...table.querySelectorAll("tbody [data-usage-cost]")].map((e) => e.textContent)).toEqual(["$2.50", "Unknown"]);
    });

    test("a 403 shows a plain message instead of the page", async () => {
        const e: any = new Error("no");
        e.code = 403;
        answer = () => { throw e; };
        const r = await mount(AiUsage);
        expect(r.querySelector("[data-usage-error]")!.textContent).toContain("don't have access");
        expect(r.querySelector("[data-usage-totals]")).toBeNull();
    });
});

describe("Agent Budget panel", () => {
    test("says Budget reached in words, with held events, and counts unknown cost", async () => {
        answer = () => budget("reached");
        const r = await mount(AgentBudget, { agentId: "4" });

        expect(r.querySelector("[data-budget-overall]")!.textContent).toContain("Budget reached");
        expect(r.querySelector("[data-budget-overall]")!.textContent).toContain("2 waiting");
        expect(r.querySelector('[data-budget-state="reached"]')!.textContent).toBe("Budget reached");
        expect(r.querySelector('[data-budget-unknown="today"]')!.textContent).toContain("1 request with unknown cost");
        expect((r.querySelector('[data-budget-input="daily"]') as HTMLInputElement).value).toBe("5");
        expect((r.querySelector('[data-budget-input="monthly"]') as HTMLInputElement).value).toBe("");
    });

    test("saves empty fields as no limit, and refuses a bad value without calling the server", async () => {
        answer = () => budget("ok");
        const r = await mount(AgentBudget, { agentId: "4" });
        const daily = r.querySelector('[data-budget-input="daily"]') as HTMLInputElement;
        const form = r.querySelector("[data-budget-form]") as HTMLFormElement;

        daily.value = "abc";
        daily.dispatchEvent(new Event("input"));
        form.dispatchEvent(new Event("submit", { cancelable: true }));
        await flushRedraw();
        expect(r.querySelector("[data-budget-error]")!.textContent).toContain("0 to 100,000");
        expect(calls.filter((c) => c.method == "PUT")).toHaveLength(0);

        daily.value = "";
        daily.dispatchEvent(new Event("input"));
        form.dispatchEvent(new Event("submit", { cancelable: true }));
        await flushRedraw();
        await flushRedraw();
        expect(calls.find((c) => c.method == "PUT")!.body).toEqual({ dailyUsd: null, monthlyUsd: null });
    });

    test("a person who may not edit sees read-only fields and no Save button", async () => {
        answer = () => budget("ok", { canEdit: false, canRequest: false });
        const r = await mount(AgentBudget, { agentId: "4" });

        expect((r.querySelector('[data-budget-input="daily"]') as HTMLInputElement).disabled).toBe(true);
        expect(r.querySelector("[data-budget-save]")).toBeNull();
        expect(r.querySelector("[data-budget-ask]")).toBeNull();
        expect(r.querySelector("[data-budget-readonly]")).not.toBeNull();
    });

    test("Ask for more budget sends a spend request with period, amount and reason", async () => {
        answer = (_url, method) => (method == "POST" ? { requestId: 9 } : budget("reached"));
        const r = await mount(AgentBudget, { agentId: "4" });

        (r.querySelector("[data-budget-ask]") as HTMLButtonElement).click();
        await flushRedraw();
        (r.querySelector("[data-budget-ask-amount]") as HTMLInputElement).value = "5";
        r.querySelector("[data-budget-ask-amount]")!.dispatchEvent(new Event("input"));
        (r.querySelector("[data-budget-ask-reason]") as HTMLTextAreaElement).value = "release work";
        r.querySelector("[data-budget-ask-reason]")!.dispatchEvent(new Event("input"));
        r.querySelector("[data-budget-ask-form]")!.dispatchEvent(new Event("submit", { cancelable: true }));
        await flushRedraw();
        await flushRedraw();

        const post = calls.find((c) => c.method == "POST")!;
        expect(post.url).toBe("/access/agents/4/budget/request");
        expect(post.body).toEqual({ period: "daily", amount: 5, reason: "release work" });
    });
});
