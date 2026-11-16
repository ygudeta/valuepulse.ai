import { $V } from "@core/values";
import { $U } from "@core/utilities";

/** Work IQ: API calls and the bridge to the embedded editors (WordCraft, GridCraft, DeckCraft, PdfCraft). */
export namespace WorkIq {
    export type Kind = "folder" | "document" | "spreadsheet" | "presentation" | "pdf" | "other";
    export type Role = "viewer" | "commenter" | "editor";
    export type ShareRole = "owner" | Role;
    export interface Person {
        id: number;
        name: string;
        email: string;
        image?: string | null;
    }
    export interface AccessEntry {
        userId: number;
        name: string;
        email: string;
        image?: string | null;
        role: ShareRole;
        /** "owner", "direct", or the name of the folder the access comes through */
        via: string;
    }
    export interface File {
        id: string;
        parentId?: string | null;
        name: string;
        kind: Kind;
        size: number;
        starred: boolean;
        trashed: boolean;
        createdDate: string;
        updatedDate: string;
        lastOpenedAt?: string | null;
        owner: string;
        isOwner: boolean;
        ownerId: number;
        /** Shared with people or by link */
        shared: boolean;
        /** Your role on it: owner | editor | commenter | viewer */
        role: "owner" | Role;
        publicToken?: string | null;
        publicRole?: Role | null;
        version: number;
    }
    export interface Storage {
        provider: "local" | "azure" | "s3";
        settings: Record<string, string | null>;
        secretsSet: Array<string>;
        status: string;
        lastError?: string | null;
        lastTestedAt?: string | null;
    }
    export type SaveState = "loading" | "saved" | "dirty" | "saving" | "error";
}

const root = () => $V.api.endpoints.root;

// eslint-disable-next-line @typescript-eslint/no-redeclare
export const WorkIq = {
    api: {
        list: (params: { view?: string; parentId?: string | null; q?: string }) =>
            $U.http.query<{ items: Array<WorkIq.File>; path: Array<WorkIq.File> }>({
                method: "GET",
                url: "/workiq/files",
                params: Object.fromEntries(Object.entries(params).filter(([, v]) => v != null && v !== "")),
                background: true,
            }),
        get: (id: string) => $U.http.query<WorkIq.File>({ method: "GET", url: "/workiq/files/:id", params: { id } }),
        newFolder: (name: string, parentId?: string | null) =>
            $U.http.query<WorkIq.File>({
                method: "POST",
                url: "/workiq/folders",
                body: { name, parentId: parentId || null },
            }),
        newFile: (kind: WorkIq.Kind, parentId?: string | null, template?: string | null) =>
            $U.http.query<WorkIq.File>({
                method: "POST",
                url: "/workiq/files/new",
                body: { kind, parentId: parentId || null, template: template || null },
            }),
        templates: () =>
            $U.http.query<Array<{ id: string; kind: WorkIq.Kind; name: string; description: string }>>({
                method: "GET",
                url: "/workiq/templates",
            }),
        assist: (id: string, body: { prompt: string; document?: string; selection?: string }) =>
            $U.http.query<{ html: string }>({
                method: "POST",
                url: "/workiq/files/:id/assist",
                params: { id },
                body,
                background: true,
            }),
        patch: (
            id: string,
            body: { name?: string; starred?: boolean; trashed?: boolean; move?: boolean; parentId?: string | null },
        ) => $U.http.query<WorkIq.File>({ method: "PATCH", url: "/workiq/files/:id", params: { id }, body }),
        duplicate: (id: string) =>
            $U.http.query<WorkIq.File>({ method: "POST", url: "/workiq/files/:id/duplicate", params: { id } }),
        remove: (id: string) => $U.http.query({ method: "DELETE", url: "/workiq/files/:id", params: { id } }),
        publicLink: (id: string, role: WorkIq.Role | null) =>
            $U.http.query<WorkIq.File>({
                method: "PUT",
                url: "/workiq/files/:id/public-link",
                params: { id },
                body: { role },
            }),
        people: (q: string) =>
            $U.http.query<Array<WorkIq.Person>>({
                method: "GET",
                url: "/workiq/people",
                params: q ? { q } : {},
                background: true,
            }),
        access: (id: string) =>
            $U.http.query<Array<WorkIq.AccessEntry>>({
                method: "GET",
                url: "/workiq/files/:id/access",
                params: { id },
            }),
        share: (id: string, userId: number, role: WorkIq.ShareRole | null) =>
            $U.http.query<Array<WorkIq.AccessEntry>>({
                method: "PUT",
                url: "/workiq/files/:id/access",
                params: { id },
                body: { userId, role },
            }),
        storage: () => $U.http.query<WorkIq.Storage>({ method: "GET", url: "/workiq/storage" }),
        saveStorage: (provider: string, settings: Record<string, string | null>) =>
            $U.http.query<WorkIq.Storage>({ method: "PUT", url: "/workiq/storage", body: { provider, settings } }),
        testStorage: (provider: string, settings: Record<string, string | null>) =>
            $U.http.query<{ ok: boolean; error?: string }>({
                method: "POST",
                url: "/workiq/storage/test",
                body: { provider, settings },
            }),

        /** Multipart upload (one request, many files). */
        upload: async (files: FileList | Array<globalThis.File>, parentId?: string | null) => {
            const form = new FormData();
            parentId && form.append("parentId", parentId);
            Array.from(files).forEach((f) => form.append("files", f, f.name));
            const res = await fetch(root() + "/workiq/files/upload", {
                method: "POST",
                body: form,
                credentials: "include",
            });
            if (!res.ok) throw new Error((await res.json().catch(() => null))?.message ?? res.statusText);
            return (await res.json()) as Array<WorkIq.File>;
        },
        /** Raw bytes of a file (signed in) or of a public link. */
        content: async (idOrToken: string, isPublic = false) => {
            const url = isPublic ? `/workiq/public/${idOrToken}/content` : `/workiq/files/${idOrToken}/content`;
            const res = await fetch(root() + url, { credentials: isPublic ? "omit" : "include" });
            if (!res.ok) throw new Error((await res.json().catch(() => null))?.message ?? res.statusText);
            return res.arrayBuffer();
        },
        saveContent: async (idOrToken: string, bytes: ArrayBuffer, isPublic = false) => {
            const url = isPublic ? `/workiq/public/${idOrToken}/content` : `/workiq/files/${idOrToken}/content`;
            const res = await fetch(root() + url, {
                method: "PUT",
                body: bytes,
                credentials: isPublic ? "omit" : "include",
                headers: { "Content-Type": "application/octet-stream" },
            });
            if (!res.ok) throw new Error((await res.json().catch(() => null))?.message ?? res.statusText);
            return (await res.json()) as WorkIq.File;
        },
        publicMeta: async (token: string) => {
            const res = await fetch(root() + `/workiq/public/${token}`, { credentials: "omit" });
            if (!res.ok) throw new Error((await res.json().catch(() => null))?.message ?? res.statusText);
            return (await res.json()) as WorkIq.File;
        },
    },

    /** Role order: viewer 1, commenter 2, editor 3, owner 4. */
    rank: (role?: string | null) => ({ viewer: 1, commenter: 2, editor: 3, owner: 4 })[role ?? ""] ?? 0,

    /** Which embedded editor opens a file. */
    editorFor: (name: string): "wordcraft" | "gridcraft" | "deckcraft" | "pdfcraft" | null => {
        const ext = name.toLowerCase().split(".").pop() ?? "";
        if (["docx", "odt", "rtf", "md", "txt", "doc"].includes(ext)) return "wordcraft";
        if (["xlsx", "csv", "tsv", "xls"].includes(ext)) return "gridcraft";
        if (["pptx", "potx", "ppsx"].includes(ext)) return "deckcraft";
        if (ext == "pdf") return "pdfcraft";
        return null;
    },

    kindIcon: {
        folder: "vp:i-[solar--folder-bold-duotone] vp:text-warning",
        document: "vp:i-[solar--document-text-bold-duotone] vp:text-info",
        spreadsheet: "vp:i-[solar--chart-square-bold-duotone] vp:text-success",
        presentation: "vp:i-[solar--presentation-graph-bold-duotone] vp:text-warning",
        pdf: "vp:i-[solar--file-text-bold-duotone] vp:text-error",
        other: "vp:i-[solar--file-bold-duotone] vp:opacity-60",
    } as Record<WorkIq.Kind, string>,

    size: (bytes: number) =>
        bytes < 1024
            ? `${bytes} B`
            : bytes < 1048576
              ? `${(bytes / 1024).toFixed(0)} KB`
              : `${(bytes / 1048576).toFixed(1)} MB`,

    publicUrl: (token: string) => `${location.origin}/w/${token}`,

    /**
     * Connects an editor iframe (same origin, ?host=parent) to a stored file: sends the bytes when the editor is ready,
     * stores every Save, keeps a copy of exports beside the file, and saves automatically a few seconds after edits
     * (editors with a page API). The editor never downloads: Work IQ owns the file.
     */
    connect: (opts: {
        frame: HTMLIFrameElement;
        app: string;
        name: string;
        load: () => Promise<ArrayBuffer>;
        save: ((bytes: ArrayBuffer) => Promise<unknown>) | null;
        saveCopy?: (name: string, bytes: ArrayBuffer) => Promise<unknown>;
        onState: (s: WorkIq.SaveState, error?: string) => void;
        autosaveMs?: number;
    }) => {
        const { frame, app, name, load, save, saveCopy, onState } = opts;
        let timer: number | undefined,
            dirty = false;
        const target = () => frame.contentWindow;
        const editorApi = () =>
            (target() as any)?.[app] as undefined | { execute: (c: string, p?: any) => Promise<any> };
        const onMessage = async (e: MessageEvent) => {
            if (e.origin !== location.origin || e.source !== target()) return;
            const d = e.data || {};
            if (d.type === app + ":ready") {
                try {
                    const bytes = await load();
                    target()?.postMessage({ type: app + ":open", name, bytes }, location.origin, [bytes]);
                    onState("saved");
                } catch (err: any) {
                    onState("error", err?.message);
                }
            } else if (d.type === app + ":dirty") {
                dirty = !!d.dirty;
                if (dirty && save) {
                    onState("dirty");
                    clearTimeout(timer);
                    if (opts.autosaveMs && editorApi())
                        timer = window.setTimeout(
                            () =>
                                editorApi()
                                    ?.execute("file.save", {})
                                    .catch(() => undefined),
                            opts.autosaveMs,
                        );
                }
            } else if (d.type === app + ":save") {
                const same = !d.saveAs && (d.name === name || d.name?.split("/").pop() === name);
                if (same && save) {
                    onState("saving");
                    try {
                        await save(d.bytes);
                        onState(dirty ? "dirty" : "saved");
                    } catch (err: any) {
                        onState("error", err?.message);
                    }
                } else if (saveCopy && d.bytes) {
                    // an export or Save As: keep it as a new file beside this one
                    await saveCopy(d.name, d.bytes).catch((err: any) => onState("error", err?.message));
                }
            } else if (d.type === app + ":failed") onState("error", d.error);
        };
        const onLeave = (e: BeforeUnloadEvent) => {
            if (dirty && save) e.preventDefault();
        };
        window.addEventListener("message", onMessage);
        window.addEventListener("beforeunload", onLeave);
        return {
            isDirty: () => dirty,
            saveNow: () => editorApi()?.execute("file.save", {}),
            disconnect: () => {
                clearTimeout(timer);
                window.removeEventListener("message", onMessage);
                window.removeEventListener("beforeunload", onLeave);
            },
        };
    },

    /** Hide the editors' own community (Discord) button: WordCraft keeps it as a saved preference on this origin. */
    quietEditors: () => {
        try {
            const key = "wordcraft.ui",
                prefs = JSON.parse(localStorage.getItem(key) || "{}");
            if (prefs.showDiscord !== false)
                localStorage.setItem(key, JSON.stringify({ ...prefs, showDiscord: false }));
        } catch {}
    },

    editorSrc: (app: string, author?: string) => {
        WorkIq.quietEditors();
        const q = new URLSearchParams({ host: "parent" });
        author && q.set("author", author);
        // WorkIQ shows the name and owns sharing: the editors leave out their own title bar / Share / community button
        if (app != "deckcraft") q.set("chrome", "none");
        if (app == "pdfcraft") q.set("control", "1"); // PdfCraft's page API (window.pdfcraft) is opt-in
        return `/workiq/${app}/index.html?${q.toString()}`;
    },
};
