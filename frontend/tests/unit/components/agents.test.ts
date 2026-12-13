import { describe, test, expect, afterEach, vi } from "vitest";
import m from "mithril";
import { $U } from "@core/utilities";
import { AgentsSection } from "@modules/access/AgentsSection";

const agent = {
    id: "7",
    clientId: "factory-test-client",
    name: "factory-test Nova (AI agent)",
    shortName: "factory-test Nova",
    title: "",
    role: { id: "2", name: "Agent · Business", areas: [] },
    needsResponsible: false,
    responsibilities: "",
    status: "active",
    secrets: [],
};

const server = (canEdit: boolean) =>
    vi.spyOn($U.http, "query").mockImplementation((async ({ url }: { url: string }) => {
        if (url == "/access/agents") return { agents: [agent], canEdit, tokenUrl: "https://vp.test/oauth/token" };
        if (url == "/access/agents/7") return { ...agent, activity: [{ at: "2026-12-12T10:00:00Z", event: "signed_in", actor: "factory-test Nova" }] };
        if (url.startsWith("/audit/log")) return { total: 1, events: [{ id: 1, at: "2026-12-12T10:01:00Z", summary: "Posted a message in #factory-test", result: "success" }] };
        return [];
    }) as any);

describe("Agents: an agent's detail", () => {
    let root: HTMLElement;

    afterEach(() => {
        m.mount(root, null);
        root.remove();
        vi.restoreAllMocks();
    });

    const openAgent = async () => {
        // mounted, not rendered once: the section redraws as its requests come back
        root = document.body.appendChild(document.createElement("div"));
        m.mount(root, { view: () => m(AgentsSection) });
        await vi.waitFor(() => {
            m.redraw.sync();
            expect(root.querySelector("tr[data-agent]")).toBeTruthy();
        });
        (root.querySelector("tr[data-agent]") as HTMLElement).click();
        await vi.waitFor(() => {
            m.redraw.sync();
            expect(root.querySelector("[data-agent-history] li")).toBeTruthy();
        });
    };

    test("shows what the agent did, with the audit log link, apart from its account history", async () => {
        server(true);
        await openAgent();
        await vi.waitFor(() => {
            m.redraw.sync();
            expect(root.querySelector("[data-agent-activity] li")?.textContent).toContain("Posted a message in #factory-test");
        });
        expect(root.querySelector("[data-agent-activity] h4")?.textContent).toBe("Work activity");
        expect(root.querySelector("[data-agent-activity] button")?.textContent).toContain("Open in Audit log");
        expect(root.querySelector("[data-agent-history] li")?.textContent).toContain("Signed in");
        expect([...root.querySelectorAll("h4")].map((h) => h.textContent)).toContain("Account activity");
    });

    test("does not ask the audit log for someone who may not read it", async () => {
        const query = server(false);
        vi.spyOn($U.auth, "can").mockReturnValue(false);
        await openAgent();
        expect(root.querySelector("[data-agent-activity]")).toBeNull();
        expect(query.mock.calls.some(([o]: any[]) => o.url.startsWith("/audit/log"))).toBe(false);
    });
});
