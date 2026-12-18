import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { WorkIq } from "@modules/workiq/workiq";

/** API calls for drawings and for the pictures of drawings inside documents. */

export type Drawing = {
    id: string;
    name: string;
    version: number;
    role: WorkIq.ShareRole;
    /** this version has a picture to export or insert */
    drawn: boolean;
    pending: boolean;
    description: string;
    mermaid?: string | null;
    excalidraw?: Record<string, unknown>;
};

type Content = { excalidraw?: unknown; png?: string; svg?: string };

export type DocDrawing = {
    drawingId: string;
    insertedVersion: number;
    /** null when the person can't open the drawing */
    name?: string | null;
    currentVersion?: number | null;
    changedBy?: string | null;
    outOfDate?: boolean | null;
};

export const drawingName = (name: string) => name.replace(/\.excalidraw$/i, "");

/**
 * Stores what's typed before the server changes a document; false when it couldn't. The editor can read as clean while
 * its save is still on the way, and a change made then collides with that save, so this waits for the save itself.
 */
export const storeFirst = async (
    link: { isDirty: () => boolean; saveNow: () => Promise<unknown> | undefined },
    state: () => WorkIq.SaveState,
    pause = 250,
) => {
    const stored = () => state() == "saved" && !link.isDirty();
    for (let i = 0; i < 40 && !stored(); i++) {
        // asks again now and then: the editor's own save may have finished without the newest typing
        if (i % 8 == 0 && state() != "saving") await link.saveNow();
        await new Promise((r) => setTimeout(r, pause));
    }
    return stored();
};

/** `background`: the caller shows the reason itself, so no toast. */
export const drawingApi = {
    create: (body: Content & { name: string; parentId?: string | null; mermaid?: string }) =>
        $U.http.query<Drawing>({ method: "POST", url: "/workiq/drawings", body, background: true }),
    /** A new version from the editor; 409 when the drawing moved on since `baseVersion`. */
    save: (id: string, body: Content & { baseVersion: number }) =>
        $U.http.query<Drawing>({ method: "PUT", url: "/workiq/drawings/:id", params: { id }, body, background: true }),
    get: (id: string) =>
        $U.http.query<Drawing>({ method: "GET", url: "/workiq/drawings/:id", params: { id }, background: true }),
    inDocument: (id: string) =>
        $U.http.query<Array<DocDrawing>>({
            method: "GET",
            url: "/workiq/files/:id/drawings",
            params: { id },
            background: true,
        }),
    insert: (id: string, drawingId: string) =>
        $U.http.query({
            method: "POST",
            url: "/workiq/files/:id/drawings",
            params: { id },
            body: { drawingId },
            background: true,
        }),
    refresh: (id: string, drawingId: string) =>
        $U.http.query({
            method: "PUT",
            url: "/workiq/files/:id/drawings/:drawingId",
            params: { id, drawingId },
            background: true,
        }),
    /** A picture as a blob; throws with the server's reason. */
    picture: async (path: string): Promise<Blob> => {
        const res = await fetch($V.api.endpoints.root + path, { credentials: "include" });
        if (!res.ok) throw new Error((await res.json().catch(() => null))?.message ?? res.statusText);
        return res.blob();
    },
    exportPath: (id: string, format: "png" | "svg") => `/workiq/drawings/${id}/export?format=${format}`,
    embeddedPath: (documentId: string, drawingId: string) =>
        `/workiq/files/${documentId}/drawings/${drawingId}/image`,
};
