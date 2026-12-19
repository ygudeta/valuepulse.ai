import { describe, expect, it, vi } from "vitest";
import { apply, type Link } from "@modules/workiq/WorkIqLinked";

describe("linked range: a source with no columns", () => {
    it("fails with a plain message before touching the sheet, never a range like A1:1", async () => {
        const execute = vi.fn(async () => ({}));
        const link = { key: "k", sheet: "Linked" } as unknown as Link;
        await expect(apply({ execute } as any, link, { columns: [], rows: [] } as any, true)).rejects.toThrow(/no columns/);
        expect(execute).not.toHaveBeenCalled();
    });
});
