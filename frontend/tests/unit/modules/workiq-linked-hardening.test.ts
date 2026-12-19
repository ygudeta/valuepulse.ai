import { describe, expect, it } from "vitest";
import { $L } from "@core/locales";
import { PROTECT_OPTIONS, POLL_TICKS, apply, fillPlan, type Link } from "@modules/workiq/WorkIqLinked";

type Call = { cmd: string; params: any };

/** A stand-in for the spreadsheet editor: records every command and answers the few reads the linked range makes. */
const fakeEditor = (opts: {
    table?: { name: string; range: string };
    /** what the cells beside the range hold: column letter → [header, row 2] */
    beside?: Record<string, [unknown, unknown]>;
    failProtect?: "strict" | "all";
}) => {
    const calls: Array<Call> = [];
    const execute = async (cmd: string, params: any = {}) => {
        calls.push({ cmd, params });
        if (cmd == "document.inspect")
            return { activeSheet: "Data", sheets: [{ name: "S", tables: opts.table ? [opts.table] : [], charts: [] }] };
        if (cmd == "sheet.read") {
            const col = /!([A-Z]+)1:/.exec(params.range)![1]!;
            const v = opts.beside?.[col];
            return { values: v ? [[v[0]], [v[1]]] : [[null], [null]] };
        }
        if (cmd == "review.protectSheet") {
            if (opts.failProtect == "all") throw new Error("no");
            if (opts.failProtect == "strict" && Object.keys(params).length) throw new Error("unknown option");
        }
        return {};
    };
    return { calls, ed: { execute } };
};

const link = (key = "k1"): Link => ({
    key,
    sheet: "S",
    sourceKind: "table",
    sourceName: "factory-test Recent Sales",
    tableId: "1",
    ownerId: 1,
    rowCap: 100,
    rows: 0,
    totalRows: 0,
    capped: false,
    version: 1,
    appliedVersion: 0,
    schedule: "off",
});

const data = (rows: number) => ({
    columns: ["day", "region", "revenue"],
    rows: Array.from({ length: rows }, (_, i) => [`2026-12-${i + 1}`, "North", 100 + i]),
});

const where = (calls: Array<Call>, cmd: string) => calls.filter((c) => c.cmd == cmd);

describe("linked range: read-only protection (A9)", () => {
    it("denies every edit option, so typing, inserting, deleting, clearing and formatting inside the range are refused", () => {
        for (const k of ["formatCells", "formatColumns", "formatRows", "insertColumns", "insertRows", "insertHyperlinks", "deleteColumns", "deleteRows", "sort", "autoFilter"])
            expect((PROTECT_OPTIONS as any)[k], k).toBe(false);
    });

    it("locks the linked cells, unlocks the rest, then protects the sheet with the strict options", async () => {
        const { ed, calls } = fakeEditor({});
        await apply(ed, link(), data(3), true);
        const locks = where(calls, "home.lockCell").map((c) => [c.params.range, c.params.on]);
        expect(locks).toEqual([
            ["A1:XFD1048576", false],
            ["A1:C4", true],
        ]);
        const protects = where(calls, "review.protectSheet");
        expect(protects).toHaveLength(1);
        expect(protects[0]!.params).toEqual(PROTECT_OPTIONS);
        // protection is the last thing done to the sheet's cells
        expect(calls.findIndex((c) => c.cmd == "review.protectSheet")).toBeGreaterThan(calls.findIndex((c) => c.cmd == "home.lockCell" && c.params.on));
    });

    it("unprotects only to write, and protects again even when the write fails", async () => {
        const { ed, calls } = fakeEditor({ table: { name: "vpl_k1", range: "A1:C4" }, beside: { D: ["double", "=C2*2"] } });
        await expect(apply(ed, link(), { columns: ["a", "b"], rows: [] }, false)).rejects.toThrow(); // 3 columns became 2 with a formula column beside
        expect(where(calls, "review.unprotectSheet")).toHaveLength(1);
        expect(where(calls, "review.protectSheet")).toHaveLength(1);
    });

    it("falls back to the engine's closed defaults when it does not know the options", async () => {
        const { ed, calls } = fakeEditor({ failProtect: "strict" });
        await apply(ed, link(), data(2), true);
        expect(where(calls, "review.protectSheet").map((c) => Object.keys(c.params).length > 0)).toEqual([true, false]);
    });

    it("says so when the sheet could not be protected at all", async () => {
        const { ed } = fakeEditor({ failProtect: "all" });
        await expect(apply(ed, link(), data(2), true)).rejects.toThrow($L.linkedNotLocked);
    });
});

describe("linked range: formula columns and row extent (A10, A11)", () => {
    it("fills a formula column down from the first data row when the range had no rows", () => {
        expect(fillPlan(0, 5)).toEqual({ from: 2, to: 6 });
        expect(fillPlan(0, 1)).toBeNull(); // one row: the formula is already in it
        expect(fillPlan(0, 0)).toBeNull();
    });

    it("fills down from the last old row when rows were added", () => {
        expect(fillPlan(3, 8)).toEqual({ from: 4, to: 9 });
        expect(fillPlan(3, 3)).toBeNull();
    });

    it("zero rows, then rows arrive: the formula beside the range fills down to every row", async () => {
        // the range was linked with no rows: a header only, no Excel table; the analyst typed =C2*2 under their own header
        const { ed, calls } = fakeEditor({ beside: { D: ["double", "=C2*2"] } });
        await apply(ed, link(), data(5), false);
        expect(where(calls, "edit.fillDown").map((c) => c.params.range)).toEqual(["D2:D6"]);
        expect(where(calls, "insert.table")).toHaveLength(1);
    });

    it("more rows: the formula of the last old row is carried down to the new ones", async () => {
        const { ed, calls } = fakeEditor({ table: { name: "vpl_k1", range: "A1:C4" }, beside: { D: ["double", "=C2*2"] } });
        await apply(ed, link(), data(6), false);
        expect(where(calls, "edit.fillDown").map((c) => c.params.range)).toEqual(["D4:D7"]);
        expect(where(calls, "table.resize")).toHaveLength(1);
    });

    it("fewer rows: the tail is cleared, formula cells beside it too", async () => {
        const { ed, calls } = fakeEditor({ table: { name: "vpl_k1", range: "A1:C11" }, beside: { D: ["double", "=C2*2"] } });
        await apply(ed, link(), data(4), false);
        expect(where(calls, "edit.clearContents").map((c) => c.params.range)).toEqual(["'S'!A6:C11", "'S'!D6:D11"]);
        expect(where(calls, "edit.fillDown")).toHaveLength(0);
    });

    it("no rows left: the first data row's formulas stay as the template for the next refresh", async () => {
        const { ed, calls } = fakeEditor({ table: { name: "vpl_k1", range: "A1:C11" }, beside: { D: ["double", "=C2*2"] } });
        await apply(ed, link(), data(0), false);
        expect(where(calls, "edit.clearContents").map((c) => c.params.range)).toEqual(["'S'!A2:C11", "'S'!D3:D11"]);
    });
});

describe("linked banner (A12)", () => {
    it("polls the link list about every six seconds, so a stopped schedule shows without a reload", () => {
        expect(POLL_TICKS * 1500).toBeLessThanOrEqual(6000);
    });
});
