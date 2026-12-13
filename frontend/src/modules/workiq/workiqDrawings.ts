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
};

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

/** `background`: the caller shows the reason itself, so no toast. */
export const drawingApi = {
    create: (body: { name: string; parentId?: string | null; mermaid?: string }) =>
        $U.http.query<Drawing>({ method: "POST", url: "/workiq/drawings", body, background: true }),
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
