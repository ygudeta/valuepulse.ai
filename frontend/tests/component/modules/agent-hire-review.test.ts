import m from "mithril";
import { describe, test, expect, afterEach, vi } from "vitest";
import { $U } from "@core/utilities";
import { AgentHire } from "@modules/access/AgentHire";
import { emptySkills } from "@modules/access/AgentSkills";

const role = { key: "qa-engineer", title: "QA engineer", department: "Quality", team: "Quality", dailyBudgetUsd: 5, builtIn: true, skills: emptySkills(), charter: "", triggers: [] };

describe("Hire an agent: Review", () => {
    let root: HTMLElement | undefined;
    afterEach(() => {
        if (root) {
            m.mount(root, null);
            root.remove();
        }
        vi.restoreAllMocks();
    });

    const settle = async () => {
        await new Promise((resolve) => setTimeout(resolve, 0));
        m.redraw.sync();
    };
    const click = async (selector: string) => {
        root!.querySelector<HTMLElement>(selector)!.click();
        await settle();
    };
    const enter = (selector: string, value: string, event: string) => {
        const field = root!.querySelector<HTMLInputElement>(selector)!;
        field.value = value;
        field.dispatchEvent(new Event(event, { bubbles: true }));
    };
    const review = async (model: string) => {
        vi.spyOn($U.http, "query").mockImplementation((() => Promise.resolve({ roles: [role], teams: [], canEdit: false })) as any);
        const attrs = { mode: "hire" as const, people: [{ id: "15", name: "Ana Analyst" }], managers: [], departments: [], onhired: () => {}, onhire: () => {}, oncancel: () => {} };
        root = document.body.appendChild(document.createElement("div"));
        m.mount(root, { view: () => m(AgentHire, attrs) });
        await settle();
        await click("[data-pick-role]");
        enter("[name=name]", "factory-test Pim", "input");
        await click("[data-hire-next]");
        enter("[name=responsible]", "15", "change");
        await click("[data-hire-next]");
        enter("[name=model]", model, "input");
        await click("[data-hire-next]");
        const terms = [...root.querySelectorAll("[data-hire-review] dt")];
        return terms.find((dt) => dt.textContent == "Model")!.nextElementSibling!.textContent;
    };

    test("an empty model reads as the default model, not as a missing budget", async () => {
        expect(await review("")).toBe("default model");
    });

    test("a chosen model is shown as typed", async () => {
        expect(await review("factory-test-model")).toBe("factory-test-model");
    });
});
