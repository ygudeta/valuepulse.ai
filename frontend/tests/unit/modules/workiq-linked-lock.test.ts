import { describe, expect, it } from "vitest";
import { PROTECT_OPTIONS, apply, type Link } from "@modules/workiq/WorkIqLinked";

/**
 * A stand-in for the spreadsheet engine's protection, with the rules the real one keeps (checked against GridCraft 0.19.1):
 * a sheet protected with a password refuses Unprotect without that password, refuses being protected again, and refuses any
 * write to a locked cell; unlocked cells stay writable. Unprotect with a password on a sheet locked without one succeeds.
 */
const engine = () => {
    const sheet = {
        protected: false,
        password: undefined as string | undefined,
        locked: [] as Array<string>,
        cells: {} as Record<string, unknown>,
    };
    const calls: Array<{ cmd: string; params: any }> = [];
    const inLocked = (cell: string) =>
        sheet.locked.some((r) => {
            const [a, b] = r.split(":");
            const p = (x: string) => ({ c: x.replace(/\d+/g, ""), r: +x.replace(/[A-Z]+/g, "") });
            const s = p(a!),
                e = p(b ?? a!),
                c = p(cell);
            const col = (x: string) => [...x].reduce((n, ch) => n * 26 + ch.charCodeAt(0) - 64, 0);
            return col(c.c) >= col(s.c) && col(c.c) <= col(e.c) && c.r >= s.r && c.r <= e.r;
        });
    const refuse = () => {
        throw new Error("The cell or chart you're trying to change is on a protected sheet.");
    };
    const execute = async (cmd: string, params: any = {}) => {
        calls.push({ cmd, params });
        switch (cmd) {
            case "document.inspect":
                return {
                    activeSheet: 0,
                    sheets: [
                        {
                            name: "S",
                            protected: sheet.protected,
                            tables: [{ name: "vpl_k1", range: "A1:C3" }],
                            charts: [],
                        },
                    ],
                };
            case "sheet.read":
                return { values: [[null], [null]] };
            case "review.unprotectSheet":
                if (sheet.protected && sheet.password && params.password !== sheet.password)
                    throw new Error("The password you supplied is not correct.");
                sheet.protected = false;
                sheet.password = undefined;
                return null;
            case "review.protectSheet":
                if (sheet.protected && sheet.password)
                    throw new Error(
                        "The sheet is protected with a password. Unprotect it first (Review › Unprotect Sheet).",
                    );
                sheet.protected = true;
                sheet.password = params.password;
                return null;
            case "home.lockCell":
                if (sheet.protected) refuse();
                if (params.on) sheet.locked = [params.range];
                else sheet.locked = [];
                return { on: params.on };
            case "cell.set":
                if (sheet.protected && inLocked(params.cell)) refuse();
                sheet.cells[params.cell] = params.input;
                return { cell: params.cell };
            case "range.setValues":
            case "edit.clearContents":
            case "table.resize":
            case "insert.table":
            case "edit.fillDown":
                if (sheet.protected) refuse();
                return {};
            default:
                return {};
        }
    };
    return { sheet, calls, ed: { execute } };
};

const link: Link = {
    key: "k1",
    sheet: "S",
    sourceKind: "table",
    sourceName: "factory-test Recent Sales",
    tableId: "1",
    ownerId: 1,
    rowCap: 100,
    rows: 2,
    totalRows: 2,
    capped: false,
    version: 2,
    appliedVersion: 1,
    schedule: "off",
};
const data = {
    columns: ["day", "region", "revenue"],
    rows: [
        ["2026-12-01", "North", 100],
        ["2026-12-02", "South", 200],
    ],
};
const KEY = "file-lock-key";

describe("linked range: protected with the file's lock key (Rule 6 / A9)", () => {
    it("protects the sheet with the strict options and the lock key as its password", async () => {
        const { ed, calls } = engine();
        await apply(ed, link, data, false, KEY);
        const protects = calls.filter((c) => c.cmd == "review.protectSheet");
        expect(protects).toHaveLength(1);
        expect(protects[0]!.params).toEqual({ ...PROTECT_OPTIONS, password: KEY });
    });

    it("the sheet's own Unprotect is refused: without the key, and with a wrong one", async () => {
        const { ed, sheet } = engine();
        await apply(ed, link, data, false, KEY);
        await expect(ed.execute("review.unprotectSheet", {})).rejects.toThrow(/password/i);
        await expect(ed.execute("review.unprotectSheet", { password: "guess" })).rejects.toThrow(/password/i);
        // nor can the protection be replaced by a weaker one
        await expect(ed.execute("review.protectSheet", {})).rejects.toThrow(/protected with a password/i);
        expect(sheet.protected).toBe(true);
    });

    it("typing in the linked range is refused before it lands; a cell beside the range takes the edit", async () => {
        const { ed, sheet } = engine();
        await apply(ed, link, data, false, KEY);
        await expect(ed.execute("cell.set", { cell: "B2", input: "999" })).rejects.toThrow(/protected sheet/);
        expect(sheet.cells.B2).toBeUndefined();
        await expect(ed.execute("home.lockCell", { range: "B2", on: false })).rejects.toThrow(/protected sheet/);
        await ed.execute("cell.set", { cell: "E2", input: "mine" });
        expect(sheet.cells.E2).toBe("mine");
    });

    it("a refresh unprotects with the key, writes, and locks again with it", async () => {
        const { ed, calls, sheet } = engine();
        await apply(ed, link, data, false, KEY);
        calls.length = 0;
        await apply(ed, link, { ...data, rows: [...data.rows, ["2026-12-03", "East", 300]] }, false, KEY);
        expect(calls.find((c) => c.cmd == "review.unprotectSheet")!.params).toEqual({ password: KEY });
        expect(calls.some((c) => c.cmd == "range.setValues")).toBe(true);
        expect(sheet).toMatchObject({ protected: true, password: KEY });
    });

    it("a sheet locked before keys existed (no password) is taken over and locked with the key", async () => {
        const { ed, sheet } = engine();
        await apply(ed, link, data, false); // the old lock: no password
        expect(sheet).toMatchObject({ protected: true, password: undefined });
        await apply(ed, link, data, false, KEY);
        expect(sheet).toMatchObject({ protected: true, password: KEY });
    });

    it("without the key a write fails and the range stays locked (a reader's browser cannot refresh it)", async () => {
        const { ed, sheet } = engine();
        await apply(ed, link, data, false, KEY);
        await expect(apply(ed, link, data, false)).rejects.toThrow();
        expect(sheet).toMatchObject({ protected: true, password: KEY });
    });
});
