import { vi } from "vitest";
import m from "mithril";
import { mockResponseForUrl } from "../fixtures/protoLoader";

/** Wire `m.request` to serve proto JSON fixtures for integration/component tests. */
export function installProtoHttpMock() {
    vi.mocked(m.request).mockImplementation((options) => {
        const url = typeof options === "string" ? options : String((options as { url?: string }).url || "");
        return Promise.resolve(mockResponseForUrl(url) as any);
    });
}

/** Clear and reinstall the proto HTTP mock (call in beforeEach). */
export async function setupMockHttp() {
    vi.mocked(m.request).mockReset();
    installProtoHttpMock();
}
