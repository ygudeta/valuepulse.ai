import { existsSync, readFileSync } from "fs";
import { resolve } from "path";

const PROTO_ROOT = resolve(process.cwd(), "public/proto/data");

/** Load a proto JSON fixture by filename (e.g. `users.document.json`). */
export function loadProtoFile(filename: string): unknown | null {
    const path = resolve(PROTO_ROOT, filename);
    if (!existsSync(path)) return null;
    return JSON.parse(readFileSync(path, "utf-8"));
}

/** Wrap proto payload the way the API layer expects it. */
export function wrapProtoPayload(payload: unknown) {
    if (Array.isArray(payload)) {
        return { data: payload, meta: { count: payload.length } };
    }
    return { data: payload, meta: {} };
}

/** Resolve `/proto/data/<file>` URLs to on-disk fixtures. */
export function resolveProtoUrl(url: string): unknown | null {
    const match = url.match(/\/proto\/data\/([^?#/]+)/);
    if (!match) return null;
    return loadProtoFile(match[1]);
}

/** Known endpoint aliases when URL does not include the proto filename. */
const ALIASES: Array<{ test: (url: string) => boolean; file: string }> = [
    { test: (url) => url.includes("/users/me"), file: "users.document.json" },
    { test: (url) => url.includes("/bff/logout"), file: "" },
];

export function mockResponseForUrl(url: string) {
    const direct = resolveProtoUrl(url);
    if (direct !== null) return wrapProtoPayload(direct);

    for (const alias of ALIASES) {
        if (alias.test(url)) {
            if (!alias.file) return {};
            const payload = loadProtoFile(alias.file);
            if (payload !== null) return wrapProtoPayload(payload);
        }
    }

    return wrapProtoPayload([]);
}
