import m from "mithril";
import { describe, test, expect, vi, afterEach } from "vitest";
import { flushRedraw } from "../../helpers/render";

const svg = '<svg xmlns="http://www.w3.org/2000/svg" width="640" height="200"><text>a "quoted" step #1</text></svg>';
const ceremony = {
    id: 1,
    type: "design",
    title: "factory-test design",
    status: "running",
    startsAt: "2026-01-05T09:00:00Z",
    channel: "factory-test-all",
    agents: [],
    people: [],
    owners: [],
    messages: [],
    items: [],
    proposals: [],
    memory: [],
    turn: 0,
    turns: 0,
    drawings: [
        { title: "User flow", outline: ["Ask", "Approve"], svg },
        { title: "Architecture", fileId: "f1", outline: ["Web app -> Report API"], svg },
    ],
};

vi.mock("@core/utilities", () => ({ $U: { http: { query: () => Promise.resolve(ceremony) } } }));

import { CollabCeremonies } from "@modules/collab/CollabCeremonies";

let root: HTMLElement | undefined;
afterEach(() => {
    if (root) {
        m.mount(root, null);
        root.remove();
        root = undefined;
    }
    vi.restoreAllMocks();
});

describe("Ceremony drawings", () => {
    test("each drawing is shown as a diagram with alt text, next to its outline", async () => {
        vi.spyOn(m.route, "param").mockReturnValue("1" as any);
        root = document.createElement("div");
        document.body.appendChild(root);
        m.mount(root, { view: () => m(CollabCeremonies) });
        await flushRedraw();
        await flushRedraw();

        const images = [...root.querySelectorAll("img")];
        expect(images.map((i) => i.alt)).toEqual(["User flow diagram: Ask; Approve", "Architecture diagram: Web app -> Report API"]);
        expect(decodeURIComponent(images[0]!.getAttribute("src")!)).toBe(`data:image/svg+xml;charset=utf-8,${svg}`);
        expect(root.querySelector('ol[aria-label="User flow outline"]')!.textContent).toBe("AskApprove");
        expect(root.textContent).toContain("Open in WorkIQ: Architecture");
    });
});
