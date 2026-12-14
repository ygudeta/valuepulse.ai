import m from "mithril";
import { describe, test, expect, afterEach, vi } from "vitest";
import { $U } from "@core/utilities";
import { AgentHire } from "@modules/access/AgentHire";
import { emptySkills } from "@modules/access/AgentSkills";

const role = { key: "qa-engineer", title: "QA engineer", department: "Quality", team: "Quality", dailyBudgetUsd: 5, builtIn: true, skills: emptySkills(), charter: "", triggers: [] };

describe("Hire an agent: the chosen picture on Review", () => {
    let root: HTMLElement | undefined;
    afterEach(() => {
        if (root) {
            m.mount(root, null);
            root.remove();
        }
        vi.restoreAllMocks();
        vi.unstubAllGlobals();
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

    test("is drawn on a canvas; no address made from the file is put in the page", async () => {
        vi.spyOn($U.http, "query").mockImplementation((() => Promise.resolve({ roles: [role], teams: [], canEdit: false })) as any);
        const drawImage = vi.fn();
        vi.spyOn(HTMLCanvasElement.prototype, "getContext").mockReturnValue({ drawImage } as any);
        const bitmap = { width: 200, height: 100 };
        const decode = vi.fn(() => Promise.resolve(bitmap));
        vi.stubGlobal("createImageBitmap", decode);

        const attrs = { mode: "hire" as const, people: [{ id: "15", name: "Ana Analyst" }], managers: [], departments: [], onhired: () => {}, onhire: () => {}, oncancel: () => {} };
        root = document.body.appendChild(document.createElement("div"));
        m.mount(root, { view: () => m(AgentHire, attrs) });
        await settle();
        await click("[data-pick-role]");
        enter("[name=name]", "factory-test Pim", "input");
        const file = new File(["x"], "factory-test.png", { type: "image/png" });
        const input = root.querySelector<HTMLInputElement>("[name=picture]")!;
        Object.defineProperty(input, "files", { value: [file] });
        input.dispatchEvent(new Event("change", { bubbles: true }));
        await click("[data-hire-next]");
        enter("[name=responsible]", "15", "change");
        await click("[data-hire-next]");
        await click("[data-hire-next]");
        await settle();

        expect(root.querySelector("[data-hire-review] canvas[data-hire-picture]")).not.toBeNull();
        expect(root.querySelector("[data-hire-review] img")).toBeNull();
        expect(decode).toHaveBeenCalledWith(file);
        // the middle square of a wide picture
        expect(drawImage).toHaveBeenCalledWith(bitmap, 50, 0, 100, 100, 0, 0, 96, 96);
    });
});
