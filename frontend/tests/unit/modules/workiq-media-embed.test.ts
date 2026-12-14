import { describe, expect, it, vi } from "vitest";
import { WorkIqMedia } from "@modules/workiq/WorkIqMedia";

const waits = [0, 0, 0];

describe("WorkIqMedia.embed (A13-A15: an embed counts only once the saved document holds it)", () => {
    it("asks the editor to save and waits until the saved document has the link", async () => {
        const order: string[] = [];
        const held = vi.fn().mockResolvedValueOnce(false).mockResolvedValue(true);
        const result = await WorkIqMedia.embed({
            insert: async () => void order.push("insert"),
            save: () => void order.push("save"),
            held,
            waits,
        });
        expect(result).toBe("saved");
        expect(order).toEqual(["insert", "save"]);
        expect(held).toHaveBeenCalledTimes(2);
    });

    it("says unsaved when the saved document never gets the link, even if the save or the read fails", async () => {
        const held = vi.fn().mockRejectedValue(new Error("offline"));
        const result = await WorkIqMedia.embed({
            insert: async () => undefined,
            save: () => Promise.reject(new Error("no editor")),
            held,
            waits,
        });
        expect(result).toBe("unsaved");
        expect(held).toHaveBeenCalledTimes(3);
    });

    it("shows the player only after the saved document holds the link", async () => {
        const order: string[] = [];
        const held = vi.fn(async () => (order.push("check"), order.length > 2));
        const result = await WorkIqMedia.embed({
            insert: async () => void order.push("insert"),
            save: () => undefined,
            held,
            show: async () => void order.push("show"),
            waits,
        });
        expect(result).toBe("saved");
        expect(order).toEqual(["insert", "check", "check", "show"]);
    });

    it("shows no player when the insert is never saved", async () => {
        const show = vi.fn();
        const result = await WorkIqMedia.embed({
            insert: async () => undefined,
            save: () => undefined,
            held: async () => false,
            show,
            waits,
        });
        expect(result).toBe("unsaved");
        expect(show).not.toHaveBeenCalled();
    });

    it("says failed, and neither saves nor checks, when the editor refuses the insert", async () => {
        const save = vi.fn(),
            held = vi.fn();
        const result = await WorkIqMedia.embed({
            insert: () => Promise.reject(new Error("not available right now")),
            save,
            held,
            waits,
        });
        expect(result).toBe("failed");
        expect(save).not.toHaveBeenCalled();
        expect(held).not.toHaveBeenCalled();
    });
});
