import m from "mithril";
import { describe, expect, test, afterEach, vi } from "vitest";
import { AssistantPanel, AssistantToggle } from "@elements/AssistantPanel";
import { createMentions } from "@elements/Mentions";
import { cleanupComponent } from "../../helpers/render";

describe("AssistantPanel (Ask PulseIQ while you edit)", () => {
    let root: HTMLElement | undefined;
    afterEach(() => root && cleanupComponent(root));

    const mount = (view: () => m.Children) => {
        root = document.createElement("div");
        document.body.appendChild(root);
        m.mount(root, { view });
        return root;
    };

    test("header, suggestions while empty, then the log with status", () => {
        const state = { value: "", log: [] as Array<any> };
        const picked = vi.fn();
        const el = mount(() =>
            m(AssistantPanel, {
                context: "Semantics",
                onClose: () => {},
                intro: "Changes the YAML",
                suggestions: [{ icon: "x", label: "Describe fields", onclick: picked }],
                log: state.log,
                composer: { value: state.value, onInput: (v) => (state.value = v), onSend: () => {} },
            }),
        );
        const aside = el.querySelector("aside[data-assistant]")!;
        expect(aside.getAttribute("role")).toBe("complementary");
        expect(aside.querySelector("[data-assistant-head] b")!.textContent).toContain("PulseIQ");
        expect(aside.querySelector("[data-assistant-head] b")!.textContent).toContain("Semantics");
        (aside.querySelector("[data-assistant-suggestions] button") as HTMLElement).click();
        expect(picked).toHaveBeenCalled();

        state.log.push({ ask: "Add synonyms", status: "busy" }, { ask: "Fix joins", status: "error", summary: "boom" });
        m.redraw.sync();
        const items = el.querySelectorAll("[data-assistant-log] li");
        expect(items).toHaveLength(2);
        expect(items[1]!.getAttribute("data-status")).toBe("error");
        expect(items[1]!.textContent).toContain("boom");
    });

    test("Enter sends, Shift+Enter does not, Esc closes; send is disabled while busy", () => {
        const state = { value: "add a metric", busy: false };
        const send = vi.fn(),
            close = vi.fn();
        const el = mount(() =>
            m(AssistantPanel, {
                context: "SQL",
                onClose: close,
                composer: { value: state.value, onInput: (v) => (state.value = v), onSend: send, busy: state.busy },
            }),
        );
        const box = el.querySelector("textarea")!;
        box.dispatchEvent(new KeyboardEvent("keydown", { key: "Enter", shiftKey: true, bubbles: true }));
        expect(send).not.toHaveBeenCalled();
        box.dispatchEvent(new KeyboardEvent("keydown", { key: "Enter", bubbles: true }));
        expect(send).toHaveBeenCalledTimes(1);
        box.dispatchEvent(new KeyboardEvent("keydown", { key: "Escape", bubbles: true }));
        expect(close).toHaveBeenCalled();
        state.busy = true;
        m.redraw.sync();
        expect((el.querySelector("[data-assistant-send]") as HTMLButtonElement).disabled).toBe(true);
    });

    test("selection chip toggles; the toolbar toggle reports pressed", () => {
        const sel = { on: true };
        const el = mount(() => [
            m(AssistantToggle, { open: true, onclick: () => {} }),
            m(AssistantPanel, {
                context: "Co-author",
                onClose: () => {},
                composer: {
                    value: "",
                    onInput: () => {},
                    onSend: () => {},
                    selection: { label: "Only the selected text", on: sel.on, toggle: () => (sel.on = !sel.on) },
                },
            }),
        ]);
        expect(el.querySelector("[data-assistant-toggle]")!.getAttribute("aria-pressed")).toBe("true");
        const chip = el.querySelector("[data-assistant-scope]") as HTMLElement;
        expect(chip.getAttribute("aria-pressed")).toBe("true");
        chip.click();
        m.redraw.sync();
        expect(sel.on).toBe(false);
        expect(el.querySelector("[data-assistant-scope]")!.getAttribute("aria-pressed")).toBe("false");
    });

    test("typing is never cancelled: a plain letter keydown inside the panel is not default-prevented", () => {
        const el = mount(() =>
            m(AssistantPanel, { context: "Co-author", onClose: () => {}, composer: { value: "", onInput: () => {}, onSend: () => {} } }),
        );
        const ev = new KeyboardEvent("keydown", { key: "a", bubbles: true, cancelable: true });
        el.querySelector("textarea")!.dispatchEvent(ev);
        expect(ev.defaultPrevented).toBe(false);
    });

    test("@ mentions: keys walk Data then People, a pick writes @Name and closes", async () => {
        const mn = createMentions({
            data: async () => [{ group: "data", kind: "product", id: "7", name: "Thrombosis 360" }],
            people: false,
        });
        const box = document.createElement("textarea");
        box.value = "compare @thr";
        box.setSelectionRange(box.value.length, box.value.length);
        mn.find(box);
        expect(mn.state?.q).toBe("thr");
        await new Promise((r) => setTimeout(r, 250));
        expect(mn.state?.hits.map((h) => h.name)).toEqual(["Thrombosis 360"]);
        const picked: Array<string> = [];
        const enter = new KeyboardEvent("keydown", { key: "Enter", cancelable: true });
        expect(mn.key(enter, (h) => picked.push(h.id))).toBe(true);
        expect(picked).toEqual(["7"]);
        const { value } = mn.apply(box.value, { group: "data", kind: "product", id: "7", name: "Thrombosis 360" });
        expect(value).toBe("compare @Thrombosis 360 ");
        expect(mn.state).toBeNull();
    });
});
