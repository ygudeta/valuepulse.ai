import m from "mithril";
import { describe, test, expect, afterEach, vi } from "vitest";
import { cleanupComponent, flushRedraw, renderComponent } from "../../helpers/render";
import { $U } from "@core/utilities";
import { IntegrationsSection } from "@modules/access/IntegrationsSection";

const settle = async () => {
    for (let i = 0; i < 8; i++) await flushRedraw();
};

describe("Integrations form leaves AI agents to Access management → Agents", () => {
    let root: HTMLElement | undefined;
    afterEach(() => {
        root && cleanupComponent(root);
        vi.restoreAllMocks();
    });

    const openForm = async () => {
        vi.spyOn($U.http, "query").mockImplementation(((request: any) =>
            Promise.resolve(
                String(request.url) === "/access/roles"
                    ? [
                          { id: "1", name: "Analyst", permissions: 3 },
                          { id: "2", name: "Agent · Operations", permissions: 2 },
                      ]
                    : { integrations: [], canEdit: true, tokenUrl: "/oauth/token" },
            )) as any);
        root = renderComponent(IntegrationsSection, {});
        await settle();
        m.mount(root, IntegrationsSection);
        await settle();
        root.querySelector<HTMLButtonElement>("[data-section-head] button")!.click();
        await settle();
        return root.querySelector<HTMLFormElement>("[data-integration-form]")!;
    };
    const type = async (form: HTMLFormElement, name: string) => {
        const input = form.querySelector("input")!;
        input.value = name;
        input.dispatchEvent(new Event("input", { bubbles: true }));
        await settle();
    };
    const offered = (form: HTMLFormElement) => Array.from(form.querySelectorAll("select option")).map((o) => o.textContent);

    test.each(["factory-test helper", "factory-test helper (AI agent)"])("offers no agent role for %s", async (name) => {
        const form = await openForm();
        await type(form, name);
        expect(offered(form)).toEqual(["—", "Analyst (3)"]);
        expect(form.querySelector("[data-agents-pointer] a")?.getAttribute("href")).toBe("/access/agents");
        expect(form.textContent).not.toContain("Agent ·");
    });

    test("an AI agent name cannot be submitted here, and the pointer is announced", async () => {
        const form = await openForm();
        const select = form.querySelector("select")!;
        select.value = "1";
        select.dispatchEvent(new Event("change", { bubbles: true }));
        const create = () => form.querySelector<HTMLButtonElement>('button[type="submit"]')!;

        await type(form, "factory-test helper");
        expect(create().disabled).toBe(false);
        expect(form.querySelector('[role="alert"]')).toBeNull();

        await type(form, "factory-test helper (AI agent)");
        expect(create().disabled).toBe(true);
        expect(form.querySelector('[role="alert"]')?.textContent).toContain("AI agents are managed under Access management");
    });
});
