import { describe, expect, test, vi } from "vitest";
import { storeFirst } from "@modules/workiq/workiqDrawings";
import type { WorkIq } from "@modules/workiq/workiq";

/** What the document editor reports: whether it has unstored typing, and where the last save is. */
const editor = (dirty: boolean, state: WorkIq.SaveState) => {
    const at = { dirty, state };
    const link = { isDirty: () => at.dirty, saveNow: vi.fn(async () => undefined) };
    return { at, link, run: () => storeFirst(link, () => at.state, 5) };
};
const later = (f: () => void) => setTimeout(f, 30);

describe("Store the document before the server changes it", () => {
    test("nothing typed since the last save: goes straight on", async () => {
        const e = editor(false, "saved");
        expect(await e.run()).toBe(true);
        expect(e.link.saveNow).not.toHaveBeenCalled();
    });

    test("waits for a save still uploading, though the editor already reads as clean", async () => {
        const e = editor(false, "saving");
        let done = false;
        const result = e.run().then((ok) => ((done = true), ok));
        await new Promise((r) => setTimeout(r, 15));
        expect(done).toBe(false);
        e.at.state = "saved";
        expect(await result).toBe(true);
    });

    test("waits when the editor is clean again but its save has not started", async () => {
        const e = editor(false, "dirty");
        later(() => (e.at.state = "saved"));
        expect(await e.run()).toBe(true);
        expect(e.link.saveNow).toHaveBeenCalled();
    });

    test("typing not stored yet is saved first", async () => {
        const e = editor(true, "dirty");
        later(() => Object.assign(e.at, { dirty: false, state: "saved" }));
        expect(await e.run()).toBe(true);
        expect(e.link.saveNow).toHaveBeenCalled();
    });

    test("a save that fails stops what was about to happen", async () => {
        const e = editor(false, "error");
        expect(await e.run()).toBe(false);
    });
});
