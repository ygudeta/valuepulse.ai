import m from "mithril";
import { describe, test, expect, afterEach, beforeEach, vi } from "vitest";
import { cleanupComponent, flushRedraw, renderComponent } from "../../helpers/render";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import {
    OntologyEntityEditor,
    OntologyReviewBar,
    OntologyReviewChip,
    remainingColumns,
    type OntologyReviewContext,
} from "@modules/products/OntologyReview";

const graph = (over: any = {}): VPTypeProducts.OntologyEntitiesGraph => ({
    description: "Airline",
    version: 4,
    certification: { status: "draft" },
    history: [],
    entities: [
        { key: "crew", name: "Crew Member", type: "Person", attributes: [{ name: "Crew ID", type: "string" }], review: { status: "reviewed", by: "Ann" } },
        { key: "flight", name: "Flight", type: "Event", attributes: [], review: { status: "ai" } },
        { key: "airport", name: "Airport", type: "Place", attributes: [], review: { status: "ai" } },
    ],
    edges: [
        { source: "crew", target: "flight", label: "ASSIGNED_TO" },
        { source: "flight", target: "airport", label: "DEPARTS_FROM" },
    ],
    ...over,
});

let calls: Array<{ url: string; method: string; body: any }>;
let respond: (o: any) => Promise<any>;

const ctxFor = (data: VPTypeProducts.OntologyEntitiesGraph, over: Partial<OntologyReviewContext> = {}): OntologyReviewContext => ({
    data,
    productId: () => 18,
    assets: () => [],
    canEdit: () => true,
    canCertify: () => true,
    editing: null,
    apply: vi.fn(),
    reload: vi.fn(),
    ...over,
});

describe("Ontology review", () => {
    let root: HTMLElement | undefined;
    afterEach(() => root && cleanupComponent(root));
    beforeEach(() => {
        calls = [];
        respond = () => Promise.resolve(graph({ version: 5 }));
        vi.spyOn($U.http, "query").mockImplementation(((o: any) => (calls.push({ url: o.url, method: o.method, body: o.body }), respond(o))) as any);
        vi.spyOn($U.toast, "open").mockImplementation((() => undefined) as any);
    });

    test("review bar shows AI-draft progress and only allows certifying once everything is reviewed", async () => {
        root = renderComponent(OntologyReviewBar, { ctx: ctxFor(graph()) });
        expect(root.textContent).toContain("AI draft");
        expect(root.textContent).toContain("1 of 3 entities reviewed");
        const certify = [...root.querySelectorAll("button")].find((b) => b.textContent?.includes("Certify ontology")) as HTMLButtonElement;
        expect(certify.disabled).toBe(true);

        cleanupComponent(root);
        const all = graph();
        all.entities.forEach((e) => (e.review = { status: "reviewed" }));
        const allCtx = ctxFor(all);
        root = renderComponent(OntologyReviewBar, { ctx: allCtx });
        const enabled = [...root.querySelectorAll("button")].find((b) => b.textContent?.includes("Certify ontology")) as HTMLButtonElement;
        expect(enabled.disabled).toBe(false);
        enabled.click();
        // certifying asks first (what it means, four-eyes), then certifies on "Yes, certify"
        renderComponent(OntologyReviewBar, { ctx: allCtx }, root as HTMLDivElement); // m.render: draw again by hand
        expect(calls.length).toBe(0);
        expect(root.textContent).toContain("four-eyes review");
        ([...root.querySelectorAll("button")].find((b) => b.textContent?.includes("Yes, certify")) as HTMLButtonElement).click();
        expect(calls[0]).toEqual({ url: $V.api.endpoints.products.ontologyCertify, method: "POST", body: { version: 4 } });
    });

    test("a certified ontology shows who certified it and offers 'Return to draft'", () => {
        root = renderComponent(OntologyReviewBar, {
            ctx: ctxFor(graph({ certification: { status: "certified", by: "Yared Gudeta", at: "2026-11-09T10:00:00Z" } })),
        });
        expect(root.textContent).toContain("Certified by Yared Gudeta");
        expect(root.textContent).toContain("Return to draft");
    });

    test("'Mark reviewed' sends the entity and current version, then applies the server's ontology", async () => {
        const ctx = ctxFor(graph());
        root = renderComponent(OntologyReviewChip, { ctx, entity: ctx.data!.entities[1] });
        expect(root.textContent).toContain("AI suggested");
        ([...root.querySelectorAll("button")].find((b) => b.textContent?.includes("Mark reviewed")) as HTMLButtonElement).click();
        await flushRedraw();
        expect(calls[0]).toEqual({
            url: $V.api.endpoints.products.ontologyReview,
            method: "POST",
            body: { version: 4, keys: ["flight"], reviewed: true },
        });
        expect(ctx.apply).toHaveBeenCalledWith(expect.objectContaining({ version: 5 }), "flight");
    });

    test("editor saves the edited entity with every other entity and relationship untouched", async () => {
        const ctx = ctxFor(graph(), { editing: { key: "flight" } });
        root = renderComponent(OntologyEntityEditor, { ctx });
        const rerender = () => m.render(root!, m(OntologyEntityEditor, { ctx }));
        const name = root.querySelector("input") as HTMLInputElement;
        name.value = "Scheduled Flight";
        name.dispatchEvent(new Event("input"));
        ([...root.querySelectorAll("button")].find((b) => b.textContent?.includes("Add attribute")) as HTMLButtonElement).click();
        rerender();
        const attrName = root.querySelector('input[placeholder="Attribute name"]') as HTMLInputElement;
        attrName.value = "Flight Number";
        attrName.dispatchEvent(new Event("input"));
        (root.querySelector("form") as HTMLFormElement).dispatchEvent(new Event("submit"));
        await flushRedraw();

        expect(calls[0].method).toBe("PUT");
        expect(calls[0].url).toBe($V.api.endpoints.products.ontology);
        const body = calls[0].body;
        expect(body.version).toBe(4);
        expect(body.entities.map((e: any) => e.name).sort()).toEqual(["Airport", "Crew Member", "Scheduled Flight"]);
        expect(body.entities.find((e: any) => e.key == "flight").attributes).toEqual([{ name: "Flight Number", type: "string", description: "" }]);
        // both relationships touching the entity are kept, in the right direction
        expect(body.edges).toEqual(
            expect.arrayContaining([
                // join columns travel with the relationship (none set here)
                { source: "crew", target: "flight", label: "ASSIGNED_TO", description: "", join: [] },
                { source: "flight", target: "airport", label: "DEPARTS_FROM", description: "", join: [] },
            ]),
        );
        expect(ctx.editing).toBeNull();
    });

    test("a relationship's join columns survive an edit, oriented source → target from either end", async () => {
        const g = graph();
        // crew ASSIGNED_TO flight, joined on crew.flight_ref = flight.flight_id; edited from the flight (the target)
        g.edges = g.edges.map((e: any) =>
            e.label == "ASSIGNED_TO" ? { ...e, join: [{ source: "flight_ref", target: "flight_id" }] } : e,
        );
        const ctx = ctxFor(g, { editing: { key: "flight" } });
        root = renderComponent(OntologyEntityEditor, { ctx });
        (root.querySelector("form") as HTMLFormElement).dispatchEvent(new Event("submit"));
        await flushRedraw();
        const saved = calls[0].body.edges.find((e: any) => e.label == "ASSIGNED_TO");
        expect(saved).toMatchObject({ source: "crew", target: "flight", join: [{ source: "flight_ref", target: "flight_id" }] });
    });

    test("deleting needs a second click and removes the entity with its relationships", async () => {
        const ctx = ctxFor(graph(), { editing: { key: "flight" } });
        root = renderComponent(OntologyEntityEditor, { ctx });
        const rerender = () => m.render(root!, m(OntologyEntityEditor, { ctx }));
        const del = () => [...root!.querySelectorAll("button")].find((b) => /Delete entity|Click again/.test(b.textContent ?? "")) as HTMLButtonElement;
        del().click();
        rerender();
        expect(calls).toHaveLength(0);
        expect(del().textContent).toContain("Click again to confirm");
        del().click();
        await flushRedraw();
        expect(calls[0].body.entities.map((e: any) => e.key).sort()).toEqual(["airport", "crew"]);
        expect(calls[0].body.edges).toEqual([]);
    });

    test("a new entity can start from one of the product's assets, taking its columns as attributes", async () => {
        respond = (o) =>
            o.url.includes("/repository")
                ? Promise.resolve({
                      id: "r1",
                      name: "crew_rosters",
                      path: "ops.hr.crew_rosters",
                      note: "Crew assignments per flight",
                      definitions: [
                          { id: "c2", name: "hired_at", type: "timestamp", ordinal: 2 },
                          { id: "c1", name: "crew_id", type: "primarykey", ordinal: 1, note: "Badge" },
                          { id: "c3", name: "hours", type: "decimal", ordinal: 3 },
                      ],
                  })
                : Promise.resolve(graph({ version: 5 }));
        const assets = [{ id: "a1", name: "Crew", kit: "asset", repository: { id: "r1", name: "crew_rosters", type: "table" } }] as any;
        const ctx = ctxFor(graph(), { editing: {}, assets: () => assets });
        root = renderComponent(OntologyEntityEditor, { ctx });
        const rerender = () => m.render(root!, m(OntologyEntityEditor, { ctx }));
        ([...root.querySelectorAll("[data-source] button")].find((b) => b.textContent == "Asset") as HTMLButtonElement).click();
        rerender();
        const select = root.querySelector("[data-source] select") as HTMLSelectElement;
        select.value = "a1";
        select.dispatchEvent(new Event("change"));
        await flushRedraw();
        rerender();
        expect((root.querySelector("input") as HTMLInputElement).value).toBe("Crew Rosters");
        expect(root.querySelector("[data-source]")?.textContent).toContain("Filled from ops.hr.crew_rosters");

        (root.querySelector("form") as HTMLFormElement).dispatchEvent(new Event("submit"));
        await flushRedraw();
        const saved = calls.find((c) => c.method == "PUT")!.body.entities.find((e: any) => e.name == "Crew Rosters");
        expect(saved.description).toBe("Crew assignments per flight");
        // regression (NEW-A): each attribute reads the column it was made from, and the entity is bound to the table;
        // attributes without a column were refused ("Entities[4].Attributes[0].Column required")
        expect(saved.table).toBe("r1");
        expect(saved.attributes).toEqual([
            { name: "crew_id", type: "string", description: "Badge", column: "crew_id" },
            { name: "hired_at", type: "datetime", description: "", column: "hired_at" },
            { name: "hours", type: "decimal", description: "", column: "hours" },
        ]);
        // the picked table's columns drive the column pickers of the new entity
        expect(([...root.querySelectorAll("select[data-attribute-column]")] as HTMLSelectElement[]).map((s) => s.value)).toEqual([
            "crew_id",
            "hired_at",
            "hours",
        ]);
    });

    const groundedGraph = () => {
        const g = graph();
        const flight = g.entities.find((e) => e.key == "flight")!;
        flight.columns = [
            { name: "flight_number", type: "STRING", label: "Flight Number" },
            { name: "delay_reason", type: "STRING", label: "Delay Reason" },
        ];
        flight.attributes = [
            { name: "Flight Number", type: "string", column: "flight_number", grounded: true },
            { name: "Delay Category", type: "string", column: null, grounded: false },
        ];
        return g;
    };

    test("an attribute that matches no source column blocks review and certification", () => {
        const g = groundedGraph();
        g.entities.forEach((e) => (e.review = { status: "reviewed", by: "Ann" }));
        root = renderComponent(OntologyReviewBar, { ctx: ctxFor(g) });
        expect(root.textContent).toContain("1 attribute(s) match no source column");
        const certify = [...root.querySelectorAll("button")].find((b) => b.textContent?.includes("Certify ontology")) as HTMLButtonElement;
        expect(certify.disabled).toBe(true);

        cleanupComponent(root);
        const g2 = groundedGraph();
        root = renderComponent(OntologyReviewChip, { ctx: ctxFor(g2), entity: g2.entities.find((e) => e.key == "flight")! });
        const markReviewed = [...root.querySelectorAll("button")].find((b) => b.textContent?.includes("Mark reviewed")) as HTMLButtonElement;
        expect(markReviewed.disabled).toBe(true);
    });

    test("the editor makes each attribute of a mapped entity point at a real column before saving", async () => {
        const ctx = ctxFor(groundedGraph(), { editing: { key: "flight" } });
        root = renderComponent(OntologyEntityEditor, { ctx });
        const rerender = () => m.render(root!, m(OntologyEntityEditor, { ctx }));
        const selects = () => [...root!.querySelectorAll("select[data-attribute-column]")] as HTMLSelectElement[];
        const save = () => root!.querySelector("button[type=submit]") as HTMLButtonElement;
        expect(selects().map((s) => s.value)).toEqual(["flight_number", ""]);
        expect(save().disabled).toBe(true);

        // Rename the hallucinated attribute onto the real column
        selects()[1].value = "delay_reason";
        selects()[1].dispatchEvent(new Event("change"));
        const nameInputs = [...root.querySelectorAll("input[aria-label='Attribute name'], ol[data-rows] li input:first-child")] as HTMLInputElement[];
        nameInputs[1].value = "Delay Reason";
        nameInputs[1].dispatchEvent(new Event("input"));
        rerender();
        expect(save().disabled).toBe(false);

        (root.querySelector("form") as HTMLFormElement).dispatchEvent(new Event("submit"));
        await flushRedraw();
        const flight = calls[0].body.entities.find((e: any) => e.key == "flight");
        expect(flight.attributes).toEqual([
            // access: who sees the values (null = everyone who can read the product)
            { name: "Flight Number", type: "string", description: "", column: "flight_number", access: null },
            { name: "Delay Reason", type: "string", description: "", column: "delay_reason", access: null },
        ]);
    });

    test("a rejected save shows the server's reason and keeps the editor open", async () => {
        respond = () => Promise.reject({ code: 400, response: { message: 'There are two entities named "Airport".' } });
        const ctx = ctxFor(graph(), { editing: { key: "flight" } });
        root = renderComponent(OntologyEntityEditor, { ctx });
        (root.querySelector("form") as HTMLFormElement).dispatchEvent(new Event("submit"));
        await flushRedraw();
        m.render(root!, m(OntologyEntityEditor, { ctx }));
        expect(root.querySelector("[data-error]")?.textContent).toContain('two entities named "Airport"');
        expect(ctx.editing).toEqual({ key: "flight" });
    });
});

describe("remainingColumns", () => {
    test("returns unused business columns in table order, skipping technical load columns", () => {
        const cols = [
            { name: "flight_id" },
            { name: "origin" },
            { name: "dep_delay", type: "integer" },
            { name: "_ingested_at" },
            { name: "source_file" },
            { name: "batch_id" },
            { name: "Dest" },
        ];
        expect(remainingColumns(cols, [{ column: "FLIGHT_ID" }, { column: "dest" }]).map((c) => c.name)).toEqual([
            "origin",
            "dep_delay",
        ]);
    });
    test("no columns known → nothing to add", () => {
        expect(remainingColumns(null, [])).toEqual([]);
    });
});
