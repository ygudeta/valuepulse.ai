import m from "mithril";
import { describe, test, expect, afterEach, vi } from "vitest";
import { $U } from "@core/utilities";
import { AgentHire } from "@modules/access/AgentHire";
import { emptySkills } from "@modules/access/AgentSkills";

const role = { key: "qa-engineer", title: "QA engineer", department: "Quality", team: "Quality", dailyBudgetUsd: 5, builtIn: true, skills: emptySkills(), charter: "", triggers: [] };

describe("Hire an agent: supervisor", () => {
    let root: HTMLElement;
    afterEach(() => {
        m.mount(root, null);
        root.remove();
        vi.restoreAllMocks();
    });

    const settle = async () => {
        await new Promise((resolve) => setTimeout(resolve, 0));
        m.redraw.sync();
    };
    const click = async (selector: string) => {
        root.querySelector<HTMLElement>(selector)!.click();
        await settle();
    };
    const enter = (selector: string, value: string, event: string) => {
        const field = root.querySelector<HTMLInputElement>(selector)!;
        field.value = value;
        field.dispatchEvent(new Event(event, { bubbles: true }));
    };

    test("the chosen supervisor is shown on the review and sent with the hire", async () => {
        const query = vi.spyOn($U.http, "query").mockImplementation((async ({ method }: { method: string }) =>
            method == "POST" ? { agent: { id: "7", clientId: "factory-test-client" }, secret: "x" } : { roles: [role], teams: [], canEdit: false }) as any);
        const people = [
            { id: "15", name: "factory-test Ana" },
            { id: "16", name: "factory-test Tom" },
        ];
        const attrs = { mode: "hire" as const, people, managers: [], departments: [], onhired: () => {}, onhire: () => {}, oncancel: () => {} };
        root = document.body.appendChild(document.createElement("div"));
        m.mount(root, { view: () => m(AgentHire, attrs) });
        await settle();
        await click("[data-pick-role]");
        enter("[name=name]", "factory-test Pim", "input");
        await click("[data-hire-next]");
        enter("[name=responsible]", "15", "change");
        enter("[name=supervisor]", "16", "change");
        await click("[data-hire-next]");
        await click("[data-hire-next]");

        const term = [...root.querySelectorAll("[data-hire-review] dt")].find((dt) => dt.textContent == "Supervisor")!;
        expect(term.nextElementSibling!.textContent).toBe("factory-test Tom");
        await click("[data-hire-submit]");
        const post = query.mock.calls.map(([o]: any[]) => o).find((o) => o.method == "POST");
        expect(post.body.supervisorUserId).toBe(16);
    });
});
