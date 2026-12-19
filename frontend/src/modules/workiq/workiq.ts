import m from "mithril";
import { $V } from "@core/values";
import { $U } from "@core/utilities";
import { $L } from "@core/locales";

/** Work IQ: API calls and the bridge to the embedded editors (WordCraft, GridCraft, DeckCraft, PdfCraft). */
export namespace WorkIq {
    export type Kind = "folder" | "document" | "spreadsheet" | "presentation" | "pdf" | "drawing" | "other";
    export type Role = "viewer" | "commenter" | "editor";
    export type ShareRole = "owner" | Role;
    export interface Person {
        id: number;
        name: string;
        email: string;
        image?: string | null;
        /** a team (Access Management) to share with instead of a person (id 0) */
        teamKey?: string;
        members?: number;
    }
    export interface Team {
        key: string;
        name: string;
        members: number;
        everyone: boolean;
    }
    export interface AccessRequest {
        id: string;
        fileId: string;
        fileName: string;
        fileKind: string;
        requesterId: number;
        name: string;
        email: string;
        role: ShareRole;
        /** what they have now ("" = nothing) */
        current: string;
        message?: string | null;
        createdDate: string;
    }
    export interface AccessEntry {
        userId: number;
        name: string;
        email: string;
        image?: string | null;
        role: ShareRole;
        /** "owner", "direct", or the name of the folder the access comes through */
        via: string;
        /** a team share (userId 0) and its head count */
        teamKey?: string | null;
        members?: number;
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
        /** Shared with you and not opened yet */
        isNew?: boolean;
        location?: string | null;
        labels?: Array<Label>;
        myOpenedAt?: string | null;
        myEditedAt?: string | null;
        /** Your role on it: owner | editor | commenter | viewer */
        role: "owner" | Role;
        publicToken?: string | null;
        publicRole?: Role | null;
        version: number;
        /** Answer to a restore that moved the file to My files (its folder is still in the trash) */
        notice?: string | null;
    }
    export interface Label {
        id: number;
        name: string;
        color: string;
        count?: number;
    }
    export interface Counts {
        sharedNew: number;
        newByKind: Record<string, number>;
        starred: number;
        trash: number;
        storageUsed: number;
        companyStorageUsed: number;
        labels: Array<Label>;
    }
    export interface Home {
        folders: Array<File>;
        files: Array<{ file: File; reason: "shared" | "edited" | "opened" | "changed"; at?: string | null }>;
    }
    export interface Answer {
        html: string;
        sources: Array<{
            n: number;
            name: string;
            type: string;
            route: string;
            snippet: string;
            owner?: string | null;
        }>;
    }
    export interface Storage {
        provider: "local" | "connection";
        connectionId?: number | null;
        syncConnectionId?: number | null;
        syncMinutes: number;
        lastSyncAt?: string | null;
        lastSyncError?: string | null;
        pendingSync: number;
        status: string;
        lastError?: string | null;
        connections: Array<{ id: number; name: string; platform: "s3" | "adls" | "gcs"; status?: string | null }>;
    }
    export type Template = {
        id: string;
        kind: Kind;
        name: string;
        description: string;
        /** "organization" (the company's own) or "builtin" */
        source: "organization" | "builtin";
        by?: string | null;
        updated?: string | null;
        size?: number | null;
    };
    /** Lineage: something built on a product / table (a WorkIQ file, wiki page or PulseBI dashboard). */
    export type UsageItem = {
        kind: string;
        id: string;
        name: string;
        route: string;
        how: string;
        via?: string | null;
        owner?: string | null;
        updated?: string | null;
    };
    /** Lineage: a data product / asset a file or page was built from. */
    export type SourceItem = {
        kind: "360" | "asset" | "table";
        id: string;
        name: string;
        route: string;
        how: string;
        /** tables: the warehouse (databricks, bigquery, snowflake, …), its logo, and the table's full name there */
        platform?: string | null;
        platformLabel?: string | null;
        platformImage?: string | null;
        path?: string | null;
    };
    /** where a file's current version is stored (File information) */
    export type StorageLocation = {
        kind: "gcs" | "s3" | "adls" | "local" | "unknown";
        label: string;
        connection?: string | null;
        path: string;
        url?: string | null;
        version: number;
        cloudCopy?: StorageLocation | null;
    };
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
        /** No toast: the editor shows its own "not found or not shared with you" page. */
        get: (id: string) =>
            $U.http.query<WorkIq.File>({ method: "GET", url: "/workiq/files/:id", params: { id }, background: true }),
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
        /** where a file's current version is stored: bucket / container path and a console link */
        fileStorage: (id: string) =>
            $U.http.query<WorkIq.StorageLocation>({ method: "GET", url: `/workiq/files/${id}/storage` }),
        templates: () =>
            $U.http.query<{ canManage: boolean; items: Array<WorkIq.Template> }>({
                method: "GET",
                url: "/workiq/templates",
                background: true,
            }),
        /** What a file was built from (data products / assets). */
        sources: (id: string) =>
            $U.http.query<Array<WorkIq.SourceItem>>({
                method: "GET",
                url: "/workiq/files/:id/sources",
                params: { id },
                background: true,
            }),
        /** Record that PulseIQ built this file from these data products. */
        addSources: (id: string, products: Array<number>, how: "research" | "dataset" | "written") =>
            $U.http.query<Array<WorkIq.SourceItem>>({
                method: "POST",
                url: "/workiq/files/:id/sources",
                params: { id },
                body: { products, how },
                background: true,
            }),
        /** A PulseBI dashboard's source data products. */
        dashboardSources: (key: string) =>
            $U.http.query<Array<WorkIq.SourceItem>>({
                method: "GET",
                url: "/lineage/usage/dashboard/:key/sources",
                params: { key },
                background: true,
            }),
        /** What a wiki page was built from (its links to data products). */
        pageSources: (id: number | string) =>
            $U.http.query<Array<WorkIq.SourceItem>>({
                method: "GET",
                url: "/wiki/pages/:id/sources",
                params: { id },
                background: true,
            }),
        /** What was built on a data product or table (only what the viewer can open). */
        usage: (kind: "product" | "table", id: string) =>
            $U.http.query<Array<WorkIq.UsageItem>>({
                method: "GET",
                url: "/lineage/usage",
                params: { kind, id },
                background: true,
            }),
        /** Company admins: upload an organization template (.pptx/.potx/.docx/.dotx/.xlsx/.xltx/.pdf). */
        uploadTemplate: async (file: globalThis.File, name?: string, description?: string) => {
            const form = new FormData();
            form.append("file", file, file.name);
            name && form.append("name", name);
            description && form.append("description", description);
            const res = await fetch(root() + "/workiq/templates", {
                method: "POST",
                body: form,
                credentials: "include",
            });
            if (!res.ok) throw new Error((await res.json().catch(() => null))?.message ?? res.statusText);
            return (await res.json()) as WorkIq.Template;
        },
        templateFromFile: (fileId: string, name?: string, description?: string) =>
            $U.http.query<WorkIq.Template>({
                method: "POST",
                url: "/workiq/templates/from-file",
                body: { fileId, name, description },
            }),
        updateTemplate: (id: string, body: { name?: string; description?: string }) =>
            $U.http.query<WorkIq.Template>({
                method: "PUT",
                url: "/workiq/templates/:id",
                params: { id: id.replace(/^org:/, "") },
                body,
            }),
        deleteTemplate: (id: string) =>
            $U.http.query({ method: "DELETE", url: "/workiq/templates/:id", params: { id: id.replace(/^org:/, "") } }),
        assist: (
            id: string,
            body: { prompt: string; document?: string; selection?: string; mode?: "replace"; research?: string },
        ) =>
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
        /** email the person through CollabIQ after sharing ("X shared a document with you") */
        notify: (id: string, userId: number, role: string, message?: string) =>
            $U.http.query<{ sent: boolean; reason?: string }>({
                method: "POST",
                url: "/workiq/files/:id/notify",
                params: { id },
                body: { userId, role, message: message || null },
                background: true,
            }),
        /** a comment written into the file by the server (commenters and up) */
        addComment: (
            id: string,
            body: { text: string; block?: number; sheet?: string; cell?: string; slide?: number },
        ) => $U.http.query<WorkIq.File>({ method: "POST", url: "/workiq/files/:id/comments", params: { id }, body }),
        teams: () => $U.http.query<Array<WorkIq.Team>>({ method: "GET", url: "/workiq/teams", background: true }),
        shareTeam: (id: string, teamKey: string, role: WorkIq.ShareRole | null) =>
            $U.http.query<Array<WorkIq.AccessEntry>>({
                method: "PUT",
                url: "/workiq/files/:id/access",
                params: { id },
                body: { userId: 0, teamKey, role },
            }),
        /** access requests waiting on me (all my files, or one) */
        requests: (fileId?: string) =>
            $U.http.query<Array<WorkIq.AccessRequest>>({
                method: "GET",
                url: fileId ? "/workiq/files/:id/requests" : "/workiq/requests",
                params: fileId ? { id: fileId } : {},
                background: true,
            }),
        decide: (requestId: string, approve: boolean, role?: string, message?: string) =>
            $U.http.query<{ status: string; role: string; emailed: boolean; reason?: string }>({
                method: "POST",
                url: "/workiq/requests/:rid/decide",
                params: { rid: requestId },
                body: { approve, role, message },
            }),
        /** ask the owner for more access (email through CollabIQ with a link to the sharing dialog) */
        requestAccess: (id: string, role: string, message?: string) =>
            $U.http.query<{ sent: boolean; reason?: string }>({
                method: "POST",
                url: "/workiq/files/:id/request-access",
                params: { id },
                body: { role, message: message || null },
            }),
        home: () => $U.http.query<WorkIq.Home>({ method: "GET", url: "/workiq/home", background: true }),
        counts: () => $U.http.query<WorkIq.Counts>({ method: "GET", url: "/workiq/counts", background: true }),
        newLabel: (name: string, color?: string) =>
            $U.http.query<WorkIq.Label>({ method: "POST", url: "/workiq/labels", body: { name, color } }),
        editLabel: (id: number, name: string, color?: string) =>
            $U.http.query<WorkIq.Label>({
                method: "PUT",
                url: "/workiq/labels/:id",
                params: { id },
                body: { name, color },
            }),
        deleteLabel: (id: number) => $U.http.query({ method: "DELETE", url: "/workiq/labels/:id", params: { id } }),
        setLabel: (id: string, labelId: number, on: boolean) =>
            $U.http.query<WorkIq.File>({
                method: "PUT",
                url: "/workiq/files/:id/labels",
                params: { id },
                body: { labelId, on },
            }),
        ask: (question: string) =>
            $U.http.query<WorkIq.Answer>({ method: "POST", url: "/workiq/ask", body: { question }, background: true }),
        storage: () => $U.http.query<WorkIq.Storage>({ method: "GET", url: "/workiq/storage" }),
        saveStorage: (body: {
            provider: string;
            connectionId?: number | null;
            syncConnectionId?: number | null;
            syncMinutes?: number;
        }) => $U.http.query<WorkIq.Storage>({ method: "PUT", url: "/workiq/storage", body }),
        syncNow: () =>
            $U.http.query<{ files: number; versions: number; error?: string }>({
                method: "POST",
                url: "/workiq/storage/sync",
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
        /** Videos and audio the document links to; each says whether this person may play it (a placeholder when not). */
        media: async (id: string) => {
            const res = await fetch(root() + `/workiq/files/${id}/media`, { credentials: "include" });
            if (!res.ok) throw new Error((await res.json().catch(() => null))?.message ?? res.statusText);
            return (await res.json()) as Array<{ id: string; kind: "video" | "audio"; access: boolean; name?: string | null; caption?: string | null }>;
        },
        /** a document with tabs as one Word file: every tab, each from a new page */
        combined: async (id: string) => {
            const res = await fetch(root() + `/workiq/files/${id}/combined`, { credentials: "include" });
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
    /**
     * Opens a search / lineage route: data products and tables open in their dialog (they have no page), boards and
     * WorkIQ items navigate. Index routes are /products/{id}, /repository/{key} and /bi/board/{key}.
     */
    openRoute: async (route: string) => {
        const product = route.match(/^\/products\/(\d+)/),
            table = route.match(/^\/repository\/([^?#]+)/),
            board = route.match(/^\/bi\/(?:board\/)?([^/?#]+)/);
        if (product) {
            const [{ ProductRecords }, r] = await Promise.all([
                import("@modules/products/ProductRecords"),
                $U.http.query<any>({ method: "GET", url: "/products/:id", params: { id: product[1] } }),
            ]);
            return $U.dialog.open(ProductRecords, { entity: r?.data ?? r, tab: "details" } as any);
        }
        if (table) {
            const [{ RepositoryRecords }, r] = await Promise.all([
                import("@modules/repositories/RepositoryRecords"),
                $U.http.query<any>({
                    method: "GET",
                    url: "/repository/:id",
                    params: { id: decodeURIComponent(table[1]) },
                }),
            ]);
            return $U.dialog.open(RepositoryRecords, { entity: r?.data ?? r, tab: "details" } as any);
        }
        if (board) return m.route.set("/bi/:id", { id: board[1] });
        m.route.set(route);
    },
    /**
     * Lineage of a file, page or dashboard: opens the lineage view of the data product / asset it was built from (the
     * item is drawn there with everything else built on it). Several sources: the person picks which one to trace.
     */
    openLineage: async (sources: Array<WorkIq.SourceItem>) => {
        const { LineageSourcePicker, openSourceLineage } = await import("@modules/workiq/LineageUsage");
        if (!sources.length) return $U.toast.open({ type: "info", message: $L.l2470 });
        if (sources.length == 1) return openSourceLineage(sources[0]!);
        $U.dialog.open(LineageSourcePicker, { sources } as any);
    },
    /** A WorkIQ permission from the person's role (Roles page › WorkIQ). */
    can: (permission: string) => $U.auth.can(permission, "workiq"),
    rank: (role?: string | null) => ({ viewer: 1, commenter: 2, editor: 3, owner: 4 })[role ?? ""] ?? 0,
    /**
     * View-only: the Craft editors have no read-only mode, so the host stops edits reaching them (the frame is on our
     * origin): typing, paste, cut, drop and text input are blocked before the app sees them; moving around, selecting,
     * copying and finding still work. Nothing a viewer does is saved anyway (the server refuses it).
     */
    guardViewOnly: (frame: HTMLIFrameElement, onBlocked: () => void, noDownload = false) => {
        const win = frame.contentWindow;
        if (!win || (win as any).__vpViewOnly) return;
        (win as any).__vpViewOnly = true;
        let last = 0;
        const blocked = (e: Event) => {
            e.preventDefault();
            e.stopImmediatePropagation();
            if (Date.now() - last > 4000) ((last = Date.now()), onBlocked());
        };
        const NAV = new Set([
            "ArrowUp",
            "ArrowDown",
            "ArrowLeft",
            "ArrowRight",
            "PageUp",
            "PageDown",
            "Home",
            "End",
            "Tab",
            "Escape",
            "Shift",
            "Control",
            "Alt",
            "Meta",
            "CapsLock",
            "F1",
            "F5",
            "F11",
            "F12",
        ]);
        // copy, select all, find, zoom (and print unless downloads are locked)
        const SAFE_COMBOS = new Set(["c", "a", "f", "+", "-", "=", "0", ...(noDownload ? [] : ["p"])]);
        win.addEventListener(
            "keydown",
            (e: KeyboardEvent) => {
                if (NAV.has(e.key)) return;
                if ((e.ctrlKey || e.metaKey) && SAFE_COMBOS.has(e.key.toLowerCase())) return;
                blocked(e);
            },
            true,
        );
        for (const type of ["paste", "cut", "drop", "beforeinput", "keypress", "contextmenu", "compositionstart"])
            win.addEventListener(type, blocked, true);
        win.addEventListener("dragover", (e) => e.preventDefault(), true);
        if (noDownload) {
            // the editor's own Download / Save as / Print: no file leaves through it
            try {
                (win as any).print = () => onBlocked();
                (win as any).showSaveFilePicker = undefined;
            } catch {}
            win.addEventListener(
                "click",
                (e) => {
                    const a = (e.target as Element | null)?.closest?.("a[download]");
                    if (a) blocked(e);
                },
                true,
            );
        }
    },

    /** Which embedded editor opens a file. */
    editorFor: (name: string): "wordcraft" | "gridcraft" | "deckcraft" | "pdfcraft" | null => {
        const ext = name.toLowerCase().split(".").pop() ?? "";
        if (["docx", "odt", "rtf", "md", "txt", "doc"].includes(ext)) return "wordcraft";
        if (["xlsx", "csv", "tsv", "xls"].includes(ext)) return "gridcraft";
        if (["pptx", "potx", "ppsx"].includes(ext)) return "deckcraft";
        if (ext == "pdf") return "pdfcraft";
        return null;
    },

    /** the cloud's logo for a storage platform */
    storageIcon: (kind: string) =>
        kind == "s3"
            ? "/images/platforms/amazon_s3.png"
            : kind == "gcs"
              ? "/images/platforms/google_cloud_storage.png"
              : "/images/platforms/azure_storage.png",
    kindIcon: {
        folder: "vp:i-[solar--folder-bold-duotone] vp:text-warning",
        document: "vp:i-[solar--document-text-bold-duotone] vp:text-info",
        spreadsheet: "vp:i-[solar--chart-square-bold-duotone] vp:text-success",
        presentation: "vp:i-[solar--presentation-graph-bold-duotone] vp:text-warning",
        pdf: "vp:i-[solar--file-text-bold-duotone] vp:text-error",
        drawing: "vp:i-[solar--pen-new-square-bold-duotone] vp:text-secondary",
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
        // spreadsheets: WorkIQ's own toolbar (the ribbon comes back with ui.hostRibbon, "All tools")
        q.set("chrome", app == "gridcraft" || app == "deckcraft" ? "workiq" : "none");
        if (app == "pdfcraft") q.set("control", "1"); // PdfCraft's page API (window.pdfcraft) is opt-in
        return `/workiq/${app}/index.html?${q.toString()}`;
    },
};
