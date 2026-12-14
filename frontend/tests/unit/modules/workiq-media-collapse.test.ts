import { describe, expect, it, vi } from "vitest";
import { WorkIqMedia } from "@modules/workiq/WorkIqMedia";

describe("WorkIqMedia.collapse (an inserted picture is not left selected for the next insert to replace)", () => {
    it("asks the editor to collapse the selection", async () => {
        const execute = vi.fn().mockResolvedValue(undefined);
        await WorkIqMedia.collapse({ execute });
        expect(execute).toHaveBeenCalledWith("select.collapse");
    });

    it("is not an error when the editor refuses or is gone", async () => {
        await expect(WorkIqMedia.collapse({ execute: vi.fn().mockRejectedValue(new Error("no")) })).resolves.toBeUndefined();
        await expect(WorkIqMedia.collapse(undefined)).resolves.toBeUndefined();
    });
});
