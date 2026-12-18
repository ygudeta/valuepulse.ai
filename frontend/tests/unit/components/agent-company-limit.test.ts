import { describe, test, expect, afterEach, vi } from "vitest";
import m from "mithril";
import { $U } from "@core/utilities";
import { AgentsSection } from "@modules/access/AgentsSection";

describe("Agents: the company's monthly agent spend limit", () => {
    let root: HTMLElement;

    afterEach(() => {
        m.mount(root, null);
        root.remove();
        vi.restoreAllMocks();
    });

    const lineAt = async (spentMonthUsd: number) => {
        vi.spyOn($U.http, "query").mockImplementation((async ({ url }: { url: string }) =>
            url == "/access/agents"
                ? { agents: [], canEdit: false, tokenUrl: "", limits: { agentLimit: null, agentsCounted: 0, monthlySpendUsd: 100, spentMonthUsd } }
                : []) as any);
        root = document.body.appendChild(document.createElement("div"));
        m.mount(root, { view: () => m(AgentsSection) });
        await vi.waitFor(() => {
            m.redraw.sync();
            expect(root.querySelector("[data-spend-limit]")).toBeTruthy();
        });
        return root.querySelector("[data-spend-limit]") as HTMLElement;
    };

    test.each([
        [79.99, "ok", false],
        [80, "warning", true],
        [100, "reached", true],
    ])("with $%s of $100 spent the line is %s", async (spent, state, flagged) => {
        const line = await lineAt(spent);
        expect(line.getAttribute("data-budget")).toBe(state);
        // the state is also said in words, not by colour alone
        expect(line.textContent!.includes(" · ")).toBe(flagged);
    });
});
