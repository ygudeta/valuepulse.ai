import { describe, test, expect, afterEach, vi } from "vitest";
import m from "mithril";
import { $U } from "@core/utilities";
import { AgentsSection } from "@modules/access/AgentsSection";

const agent = {
    id: "7",
    clientId: "factory-test-client",
    name: "factory-test Nova · Writer (AI agent)",
    shortName: "factory-test Nova",
    title: "Writer",
    role: { id: "2", name: "Agent · Business", areas: [] },
    responsible: { id: "1", name: "factory-test Admin", active: true },
    needsResponsible: false,
    responsibilities: "",
    status: "active",
    secrets: [],
};
const people = [
    { id: "1", name: "factory-test Admin", status: "active" },
    { id: "16", name: "factory-test Tom", status: "active" },
];

const server = (supervisor: { id: string; name: string; active: boolean } | null) =>
    vi.spyOn($U.http, "query").mockImplementation((async ({ url }: { url: string }) => {
        if (url == "/access/agents") return { agents: [{ ...agent, supervisor }], canEdit: true, tokenUrl: "https://vp.test/oauth/token" };
        if (url == "/access/agents/7") return { ...agent, supervisor, activity: [] };
        if (url == "/access/roles") return [{ id: "2", name: "Agent · Business" }];
        if (url == "/access/users") return people;
        if (url.startsWith("/audit/log")) return { total: 0, events: [] };
        return {};
    }) as any);

describe("Agents: the supervisor", () => {
    let root: HTMLElement;

    afterEach(() => {
        m.mount(root, null);
        root.remove();
        vi.restoreAllMocks();
    });

    const until = (check: () => void) =>
        vi.waitFor(() => {
            m.redraw.sync();
            check();
        });
    const click = (selector: string) => (root.querySelector(selector) as HTMLElement).click();
    const edit = async () => {
        root = document.body.appendChild(document.createElement("div"));
        m.mount(root, { view: () => m(AgentsSection) });
        await until(() => expect(root.querySelector("tr[data-agent]")).toBeTruthy());
        click("tr[data-agent]");
        await until(() => expect(root.querySelector("[data-edit]")).toBeTruthy());
    };
    const select = () => root.querySelector('select[name="supervisor"]') as HTMLSelectElement;
    const save = () => root.querySelector("[data-integration-form]")!.dispatchEvent(new Event("submit", { cancelable: true }));
    const patched = (query: ReturnType<typeof server>) => query.mock.calls.map(([o]: any[]) => o).find((o) => o.method == "PATCH");

    test("is shown on the profile and can be chosen on the edit form", async () => {
        const query = server(null);
        await edit();
        expect(root.querySelector("[data-agent-supervisor]")?.textContent).toBe("Nobody");
        click("[data-edit]");
        await until(() => expect(select()).toBeTruthy());
        expect([...select().options].map((o) => o.textContent)).toEqual(["Nobody", "factory-test Admin", "factory-test Tom"]);

        select().value = "16";
        select().dispatchEvent(new Event("change"));
        save();
        await until(() => expect(patched(query)).toBeTruthy());
        expect(patched(query).url).toBe("/access/agents/7");
        expect(patched(query).body.supervisorUserId).toBe(16);
    });

    test("who has been deactivated stays selected when something else is saved", async () => {
        const query = server({ id: "15", name: "factory-test Ana", active: false });
        await edit();
        expect(root.querySelector("[data-agent-supervisor]")?.textContent).toBe("factory-test Ana (Inactive)");
        click("[data-edit]");
        await until(() => expect(select()).toBeTruthy());
        expect(select().value).toBe("15");

        save();
        await until(() => expect(patched(query)).toBeTruthy());
        expect(patched(query).body.supervisorUserId).toBe(15);
    });
});
