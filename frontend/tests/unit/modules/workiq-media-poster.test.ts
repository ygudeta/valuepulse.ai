import { afterEach, describe, expect, it, vi } from "vitest";
import { WorkIqMedia } from "@modules/workiq/WorkIqMedia";

afterEach(() => vi.unstubAllGlobals());

describe("video poster", () => {
    it("asks for the video with CORS and the sign-in cookie, before the address is set, so the frame can be read", async () => {
        let atLoad: string | undefined;
        const video = {
            crossOrigin: undefined as string | undefined,
            removeAttribute: () => undefined,
            load: () => undefined,
            onerror: null as null | (() => void),
            set src(_url: string) {
                atLoad = this.crossOrigin;
                queueMicrotask(() => this.onerror?.());
            },
        };
        vi.stubGlobal("document", { createElement: () => video });

        await expect(WorkIqMedia.posterOf("https://api.example/workiq/files/1/content")).resolves.toBe("");
        expect(atLoad).toBe("use-credentials");
    });
});
