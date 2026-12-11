import m from "mithril";
import { describe, test, expect, afterEach, beforeAll, beforeEach, vi } from "vitest";
import { cleanupComponent, flushRedraw, renderComponent } from "../../helpers/render";
import { $U } from "@core/utilities";
import { $V } from "@core/values";

const seed = (name: string, short: string) => ({ name, short, symbol: "vp:i-[mdi--domain]", color: "oklch(70% 0.1 200)" });
const CATALOG = {
    core: [seed("Finance", "FIN"), seed("Human Resources", "HR"), seed("Sales", "SLS")],
    industries: [
        { key: "airlines", label: "Airlines", symbol: "vp:i-[mdi--airplane]", domains: [seed("Flight Operations", "FOP"), seed("Cargo", "CGO")] },
        { key: "banking", label: "Banking", symbol: "vp:i-[mdi--bank]", domains: [seed("Treasury", "TRY")] },
    ],
};
const MINING = { industry: "Mining & Metals", key: null, generated: true, domains: [seed("Mine Planning", "MPL"), seed("Ore Logistics", "LOG")] };

let IndustryPicker: any;
let suggest: (body: any) => Promise<any>;
beforeAll(async () => {
    ({ IndustryPicker } = await import("@modules/company/IndustryPicker"));
});
// The shared test setup resets mocks before every test, so the HTTP mock is installed per test.
beforeEach(() => {
    suggest = () => Promise.resolve(MINING);
    vi.spyOn($U.http, "query").mockImplementation(((o: any) =>
        o.url == $V.api.endpoints.enums.industriesSuggest ? suggest(o.body) : Promise.resolve(CATALOG)) as any);
});

describe("IndustryPicker", () => {
    let root: HTMLElement | undefined;
    afterEach(() => root && cleanupComponent(root));

    const setup = async (industry: string | null = null) => {
        // A saved company that already has a (renamed) Finance domain and a custom one.
        const company: any = {
            industry,
            departments: [
                { id: "saved-fin", name: "finance", short: "FN" },
                { id: "saved-custom", name: "Brand Studio", short: "BRD" },
            ],
        };
        const added = new Set<string>();
        const attrs = { target: company, added };
        root = renderComponent(IndustryPicker, attrs);
        await flushRedraw();
        const rerender = () => m.render(root!, m(IndustryPicker, attrs));
        rerender();
        const select = (value: string) => {
            const el = root!.querySelector("select") as HTMLSelectElement;
            el.value = value;
            el.dispatchEvent(new Event("change"));
            rerender();
        };
        const names = () => company.departments.map((d: any) => d.name);
        return { company, added, select, names, rerender };
    };

    test("is a dropdown of industries with domain counts, plus no-industry and Other", async () => {
        await setup();
        const options = [...root!.querySelectorAll("select option")].map((o) => o.textContent);
        expect(options).toContain("Airlines · 5 domains"); // 3 core + 2 airline
        expect(options.some((o) => o?.startsWith("No specific industry"))).toBe(true);
        expect(options.at(-1)).toContain("Other");
    });

    test("adds core + industry domains without duplicating or removing saved ones", async () => {
        const { company, added, select, names } = await setup();
        select("airlines");
        expect(company.industry).toBe("airlines");
        expect(names()).toEqual(["finance", "Brand Studio", "Human Resources", "Sales", "Flight Operations", "Cargo"]);
        expect(added.size).toBe(4);
        expect(root!.querySelector("[data-message]")?.textContent).toContain("Added 4 domains for Airlines");
    });

    test("does not add a suggestion whose acronym an existing domain already uses", async () => {
        const { company, select, names } = await setup();
        company.departments.push({ id: "saved-hr", name: "Human Resource", short: "HR" }); // singular, same acronym
        select("airlines");
        expect(names().filter((n: string) => /human resource/i.test(n))).toEqual(["Human Resource"]);
        expect(names()).toContain("Flight Operations");
    });

    test("switching industry swaps only the unsaved suggestions, and Undo restores", async () => {
        const { company, select, names, rerender } = await setup();
        select("airlines");
        select("banking");
        expect(company.industry).toBe("banking");
        expect(names()).toEqual(["finance", "Brand Studio", "Human Resources", "Sales", "Treasury"]);

        (root!.querySelector("[data-message] button") as HTMLButtonElement).click();
        rerender();
        expect(company.industry).toBe("airlines");
        expect(names()).toContain("Flight Operations");
        expect(names()).not.toContain("Treasury");
    });

    test("Other: typed industry is sent to the AI agent and its domains are added", async () => {
        const calls: any[] = [];
        suggest = (body) => (calls.push(body), Promise.resolve(MINING));
        const { company, select, names, rerender } = await setup();
        select("__other__");
        const input = root!.querySelector("[data-custom] input") as HTMLInputElement;
        input.value = "Mining & Metals";
        input.dispatchEvent(new Event("input"));
        rerender();
        (root!.querySelector("[data-custom]") as HTMLFormElement).dispatchEvent(new Event("submit"));
        await flushRedraw();
        rerender();

        expect(calls).toEqual([{ industry: "Mining & Metals" }]);
        expect(company.industry).toBe("Mining & Metals"); // custom industry is saved by name
        expect(names()).toEqual(expect.arrayContaining(["Mine Planning", "Ore Logistics", "Human Resources"]));
        expect(root!.querySelector("[data-message]")?.textContent).toContain("AI suggested 4 domains for Mining & Metals");
    });

    test("Other: an AI failure shows the reason and changes nothing", async () => {
        suggest = () => Promise.reject({ code: 502, response: { message: "The AI service couldn't create domains right now. Please try again." } });
        const { company, select, names, rerender } = await setup();
        const before = names();
        select("__other__");
        const input = root!.querySelector("[data-custom] input") as HTMLInputElement;
        input.value = "Space Tourism";
        input.dispatchEvent(new Event("input"));
        rerender();
        (root!.querySelector("[data-custom]") as HTMLFormElement).dispatchEvent(new Event("submit"));
        await flushRedraw();
        rerender();

        expect(names()).toEqual(before);
        expect(company.industry).toBeNull();
        const msg = root!.querySelector('[data-message][data-tone="error"]');
        expect(msg?.textContent).toContain("couldn't create domains");
    });

    test("a saved custom industry reopens as Other with its name filled in", async () => {
        await setup("Mining & Metals");
        expect((root!.querySelector("select") as HTMLSelectElement).value).toBe("__other__");
        expect((root!.querySelector("[data-custom] input") as HTMLInputElement).value).toBe("Mining & Metals");
    });
});
