import m from "mithril";
import { modelHtml } from "@core/html";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { $A } from "@core/associatives";
import { PageWrapper } from "@elements/PageWrapper";
import { FloatingPopper } from "@elements/FloatingPopper";
import { WorkIq } from "@modules/workiq/workiq";
import { WorkHits } from "@modules/work/WorkHits";
import { workQuestion } from "@modules/work/cards";
import { WorkIqRequests } from "@modules/workiq/WorkIqRequests";
import { WorkIqNewDrawing } from "@modules/workiq/WorkIqDrawing";
import { drawingApi } from "@modules/workiq/workiqDrawings";
import { WorkIqAsk, WorkIqBuildPage, workiqAsk } from "@modules/workiq/WorkIqAsk";
import { WorkIqDialog } from "@modules/workiq/WorkIqDialog";
import { WorkIqShare } from "@modules/workiq/WorkIqShare";
import { WorkIqMove } from "@modules/workiq/WorkIqMove";
import { WorkIqComputers } from "@modules/workiq/WorkIqComputers";
import { WorkIqTemplatePicker } from "@modules/workiq/WorkIqTemplatePicker";
import { WorkIqMenu, chord, isMac, type WorkIqMenuItem } from "@modules/workiq/WorkIqMenu";
import { VideoPoster, WorkIqMedia } from "@modules/workiq/WorkIqMedia";

/** a file's icon, or for a video its first frame as a thumbnail */
const glyph = (f: WorkIq.File) =>
    f.kind == "other" && WorkIqMedia.kind(f.name) == "video" && !f.trashed
        ? m(VideoPoster, { file: f, icon: "vp:i-[solar--videocamera-record-bold-duotone] vp:opacity-60" })
        : m("i", { class: WorkIq.kindIcon[f.kind] });

type View = string; // home | files | recent | starred | shared | trash | label:<id>
type SortBy = "name" | "modified" | "size";

const initials = (name: string) =>
    name
        .split(/\s+/)
        .filter(Boolean)
        .slice(0, 2)
        .map((w) => w[0]!.toUpperCase())
        .join("") || "?";

/**
 * WorkIQ drive (Google Drive style): New menu with templates, folders, upload (files and folders), list or grid,
 * click to select (⌘/Shift for more), double-click to open, selection toolbar, hover actions, right-click menus with
 * submenus, sortable columns, details panel and keyboard shortcuts (Ctrl+C then F/U/I/T/S/P, Delete, Enter, F2).
 */

export const WorkIqPage: m.ClosureComponent = () => {
    const state = {
        items: [] as Array<WorkIq.File>,
        path: [] as Array<WorkIq.File>,
        loading: true,
        layout: "list" as "list" | "grid",
        sort: { by: "name" as SortBy, desc: false },
        type: "" as "" | WorkIq.Kind,
        modified: 0,
        dragging: false,
        /** Files being dragged inside WorkIQ, and the folder (or crumb / rail item) under the pointer. */
        moving: [] as Array<string>,
        dropOn: "",
        renaming: "",
        renameValue: "",
        key: "",
        selected: new Set<string>(),
        anchor: "",
        details: false,
        access: { id: "", list: [] as Array<WorkIq.AccessEntry> },
        /** Lineage of the selected file: the data products / assets it was built from */
        builtFrom: { id: "", list: [] as Array<WorkIq.SourceItem> },
        /** where the selected file's current version is stored (bucket path), for File information */
        storage: { id: "", loc: null as WorkIq.StorageLocation | null },
        chordAt: 0,
        home: null as WorkIq.Home | null,
        counts: null as WorkIq.Counts | null,
        /** access requests waiting on me (owners) */
        requests: [] as Array<WorkIq.AccessRequest>,
        page: 0,
        answer: null as WorkIq.Answer | null,
        asking: "",
    };
    const PAGE = 50;
    try {
        state.layout = (localStorage.getItem("workiq.layout") as any) || "list";
        Object.assign(state.sort, JSON.parse(localStorage.getItem("workiq.sort") || "{}"));
        state.details = localStorage.getItem("workiq.details") == "1";
    } catch {}
    const remember = () => {
        try {
            localStorage.setItem("workiq.layout", state.layout);
            localStorage.setItem("workiq.sort", JSON.stringify(state.sort));
            localStorage.setItem("workiq.details", state.details ? "1" : "0");
        } catch {}
    };
    let fileInput: HTMLInputElement | undefined, folderInput: HTMLInputElement | undefined;

    const args = () => {
        const p = m.route.param() as Record<string, string>;
        // Home is the landing page; a folder or a search shows files
        return {
            view: (p.view as View) || (p.folder || p.q ? "files" : "home"),
            folder: p.folder || null,
            q: p.q || "",
        };
    };
    const go = (params: Record<string, string | null | undefined>) =>
        m.route.set($V.routes.list.workiq, Object.fromEntries(Object.entries(params).filter(([, v]) => v)));
    const loadCounts = () => (
        WorkIq.api
            .requests()
            .then((r) => ((state.requests = r), m.redraw()))
            .catch(() => undefined),
        WorkIq.api
            .counts()
            .then((c) => (state.counts = c))
            .catch(() => undefined)
            .finally(() => m.redraw())
    );
    const load = () => {
        const { view, folder, q } = args();
        const key = `${view}|${folder}|${q}`;
        if (key != state.key) (state.selected.clear(), (state.page = 0));
        state.key = key;
        state.loading = true;
        loadCounts();
        if (view == "home" && !q)
            return WorkIq.api
                .home()
                .then((h) => ((state.home = h), (state.items = h.files.map((x) => x.file)), (state.path = [])))
                .catch(() => (state.home = { folders: [], files: [] }))
                .finally(() => ((state.loading = false), m.redraw()));
        return WorkIq.api
            .list({ view, parentId: view == "files" ? folder : null, q })
            .then((r) => {
                state.items = r.items;
                state.path = r.path;
                const ids = new Set(r.items.map((x) => x.id));
                [...state.selected].forEach((id) => ids.has(id) || state.selected.delete(id));
            })
            .catch(() => (state.items = []))
            .finally(() => {
                state.loading = false;
                m.redraw();
            });
    };
    const currentFolder = () => (args().view == "files" ? args().folder : null);
    const folderRole = () => (currentFolder() ? WorkIq.rank(state.path[state.path.length - 1]?.role) : 4);
    const canCreate = () => (args().view == "files" || args().view == "home") && !args().q && folderRole() >= 3;
    const isQuestion = (q: string) =>
        /\?$|^(what|how|which|who|why|when|where|is|are|does|do|can|summari[sz]e|list|compare|explain)\b/i.test(
            q.trim(),
        );
    const askFiles = async (q: string) => {
        state.asking = q;
        state.answer = null;
        m.redraw();
        // "what is blocked?" and the like are answered from the work tracker, shown as cards above the files
        if (await workQuestion(q)) {
            state.asking = "";
            return m.redraw();
        }
        try {
            state.answer = await WorkIq.api.ask(q);
        } catch (e: any) {
            state.answer = { html: `<p>${(e?.response?.message ?? $L.l104).replace(/</g, "&lt;")}</p>`, sources: [] };
        } finally {
            state.asking = "";
            m.redraw();
        }
    };
    const toggleLabel = async (f: WorkIq.File, l: WorkIq.Label) => {
        await WorkIq.api.setLabel(f.id, l.id, !(f.labels ?? []).some((x) => x.id == l.id));
        load();
    };
    const newLabel = async (f?: WorkIq.File) => {
        const name = await WorkIqDialog.ask({ title: $L.l2430, value: "", placeholder: $L.l2270, ok: $L.l2431 });
        if (!name) return;
        const colors = ["#5B8DEF", "#22A06B", "#E2B203", "#F87168", "#9F8FEF", "#2898BD"];
        const l = await WorkIq.api.newLabel(name, colors[(state.counts?.labels.length ?? 0) % colors.length]);
        if (f) await WorkIq.api.setLabel(f.id, l.id, true);
        load();
    };
    const selectedFiles = () => state.items.filter((f) => state.selected.has(f.id));

    // ---------- actions ----------
    const open = (f: WorkIq.File, ai = false) => {
        if (f.trashed) return;
        if (f.kind == "folder") return go({ folder: f.id });
        m.route.set($V.routes.list.workiqfile, ai ? { id: f.id, ai: 1 } : { id: f.id });
    };
    const newFolder = async () => {
        const name = await WorkIqDialog.ask({ title: $L.l1950, value: $L.l1979, ok: $L.l2431 });
        if (!name) return;
        await WorkIq.api.newFolder(name, currentFolder());
        load();
    };
    const create = async (kind: WorkIq.Kind, template?: string | null) => {
        const f = await WorkIq.api.newFile(kind, currentFolder(), template);
        // a new file opens with PulseIQ beside it, ready to help write it
        m.route.set($V.routes.list.workiqfile, { id: f.id, ai: "1" });
    };
    const fromTemplate = (kind: WorkIq.Kind) =>
        $U.dialog.open(WorkIqTemplatePicker, { kind, pick: (t: string | null) => create(kind, t) });
    const upload = async (files: FileList | Array<File>, parentId: string | null = currentFolder()) => {
        if (!files?.length) return;
        state.loading = true;
        try {
            await WorkIq.api.upload(files, parentId);
        } catch (e: any) {
            $U.toast.open({ type: "error", message: e?.message ?? $L.l104 });
        }
        load();
    };
    /** Folder upload: recreate the folder tree (webkitRelativePath), then upload each file into its folder. */
    const uploadFolder = async (files: FileList) => {
        if (!files?.length) return;
        state.loading = true;
        m.redraw();
        const made = new Map<string, string | null>([["", currentFolder()]]);
        const ensure = async (dir: string): Promise<string | null> => {
            if (made.has(dir)) return made.get(dir)!;
            const parts = dir.split("/");
            const parent = await ensure(parts.slice(0, -1).join("/"));
            const f = await WorkIq.api.newFolder(parts[parts.length - 1]!, parent);
            made.set(dir, f.id);
            return f.id;
        };
        try {
            const byDir = new Map<string, Array<File>>();
            Array.from(files).forEach((file) => {
                const rel = (file as any).webkitRelativePath || file.name;
                const dir = rel.split("/").slice(0, -1).join("/");
                byDir.set(dir, [...(byDir.get(dir) ?? []), file]);
            });
            for (const [dir, list] of [...byDir].sort(([a], [b]) => a.localeCompare(b)))
                await WorkIq.api.upload(list, await ensure(dir));
        } catch (e: any) {
            $U.toast.open({ type: "error", message: e?.message ?? $L.l104 });
        }
        load();
    };
    const download = async (f: WorkIq.File) => {
        if (f.kind == "folder") return;
        const bytes = await WorkIq.api.content(f.id);
        const a = document.createElement("a");
        a.href = URL.createObjectURL(new Blob([bytes]));
        a.download = f.name;
        a.click();
        setTimeout(() => URL.revokeObjectURL(a.href), 2000);
    };
    const copyLink = async (f: WorkIq.File) => {
        // the public link when it is on, else the WorkIQ address (opens for people with access)
        const url = f.publicToken
            ? WorkIq.publicUrl(f.publicToken)
            : `${location.origin}${f.kind == "folder" ? `/workiq?folder=${f.id}` : `/workiq/file/${f.id}`}`;
        await navigator.clipboard.writeText(url).catch(() => undefined);
        $U.toast.open({ type: "success", message: $L.l2001 });
    };
    const share = (f: WorkIq.File) => $U.dialog.open(WorkIqShare, { entity: f, callback: load });
    const move = (files: Array<WorkIq.File>) => $U.dialog.open(WorkIqMove, { files, callback: load });

    // ---- Drag and drop: rows onto folders, crumbs or My files (move); desktop files onto a folder (upload there) ----
    const DRAG = "application/x-workiq-files";
    const isInternal = (e: DragEvent) => !!e.dataTransfer?.types.includes(DRAG);
    const hasFiles = (e: DragEvent) => !!e.dataTransfer?.types.includes("Files");
    const dragStart = (e: DragEvent, f: WorkIq.File) => {
        const files = (state.selected.has(f.id) ? state.items.filter((x) => state.selected.has(x.id)) : [f]).filter(
            (x) => WorkIq.rank(x.role) >= 4,
        );
        if (!files.length || !e.dataTransfer) return e.preventDefault();
        state.moving = files.map((x) => x.id);
        e.dataTransfer.effectAllowed = "move";
        e.dataTransfer.setData(DRAG, JSON.stringify(state.moving));
        const chip = document.createElement("div");
        chip.setAttribute("data-workiq-drag-chip", "");
        chip.textContent = files.length == 1 ? files[0]!.name : `${files.length} ${$L.l2054}`;
        document.body.append(chip);
        e.dataTransfer.setDragImage(chip, 14, 14);
        setTimeout(() => chip.remove());
    };
    const dragEnd = () => {
        state.moving = [];
        state.dropOn = "";
    };
    const moveTo = async (ids: Array<string>, target: string | null, name: string) => {
        const files = state.items.filter((x) => ids.includes(x.id) && x.id != target && (x.parentId ?? null) != target);
        if (!files.length) return;
        let moved = 0,
            error = "";
        for (const f of files)
            try {
                await WorkIq.api.patch(f.id, { move: true, parentId: target });
                moved++;
            } catch (e: any) {
                error = e?.response?.message ?? $L.l104;
            }
        if (moved)
            $U.toast.open({
                type: "success",
                message: `${$L.l2053} ${name}${moved > 1 ? ` · ${moved} ${$L.l2054}` : ""}`,
            });
        if (error) $U.toast.open({ type: "error", message: error });
        state.selected.clear();
        load();
    };
    /** Drop-target attributes for a folder (target = its id) or My files (target = null). */
    const dropZone = (key: string, target: string | null, name: string, enabled = true) =>
        enabled
            ? {
                  "data-drop-on": state.dropOn == key,
                  ondragover: (e: DragEvent & { redraw?: boolean }) => {
                      const internal = isInternal(e) && !state.moving.includes(target ?? "");
                      if (!internal && !(hasFiles(e) && canCreate())) return;
                      e.preventDefault();
                      e.stopPropagation();
                      e.dataTransfer!.dropEffect = internal ? "move" : "copy";
                      if (state.dropOn == key && !state.dragging) return (e.redraw = false);
                      state.dropOn = key;
                      state.dragging = false;
                  },
                  ondragleave: (e: DragEvent) => {
                      if (!(e.currentTarget as HTMLElement).contains(e.relatedTarget as Node) && state.dropOn == key)
                          state.dropOn = "";
                  },
                  ondrop: (e: DragEvent) => {
                      e.preventDefault();
                      e.stopPropagation();
                      state.dropOn = "";
                      if (isInternal(e)) moveTo(state.moving, target, name);
                      else if (e.dataTransfer?.files?.length) upload(e.dataTransfer.files, target);
                      state.moving = [];
                  },
              }
            : {};
    const dragSource = (f: WorkIq.File) => ({
        draggable: WorkIq.rank(f.role) >= 4,
        "data-moving": state.moving.includes(f.id),
        ondragstart: (e: DragEvent) => dragStart(e, f),
        ondragend: dragEnd,
    });
    const folderDrop = (f: WorkIq.File) => dropZone(f.id, f.id, f.name, f.kind == "folder" && WorkIq.rank(f.role) >= 3);
    const rename = (f: WorkIq.File) => {
        state.renaming = f.id;
        state.renameValue = f.kind == "folder" ? f.name : f.name.replace(/\.[^.]+$/, "");
    };
    const commitRename = async (f: WorkIq.File) => {
        const value = state.renameValue.trim();
        state.renaming = "";
        if (value && value != f.name) await WorkIq.api.patch(f.id, { name: value });
        load();
    };
    const many = async (files: Array<WorkIq.File>, fn: (f: WorkIq.File) => Promise<unknown>) => {
        for (const f of files) await fn(f);
        load();
    };
    const trash = (files: Array<WorkIq.File>) =>
        many(
            files.filter((f) => WorkIq.rank(f.role) >= 4),
            (f) => WorkIq.api.patch(f.id, { trashed: true }),
        );
    const star = (f: WorkIq.File) => many([f], (x) => WorkIq.api.patch(x.id, { starred: !x.starred }));
    const showDetails = (f?: WorkIq.File) => {
        if (f) {
            state.selected = new Set([f.id]);
            state.anchor = f.id;
        }
        state.details = true;
        remember();
    };

    // ---------- menus ----------
    const editorName = (f: WorkIq.File) =>
        (
            ({ wordcraft: $L.l2080, gridcraft: $L.l2081, deckcraft: $L.l2082, pdfcraft: $L.l2083 }) as Record<
                string,
                string
            >
        )[WorkIq.editorFor(f.name) ?? ""] ?? null;
    /** New menu, limited to what the role allows (create / upload). */
    const newItems = (): Array<WorkIqMenuItem> => {
        const make = WorkIq.can("workiqFileCreate"),
            upload = WorkIq.can("workiqFileUpload");
        const kind = (
            label: string,
            k: "document" | "spreadsheet" | "presentation",
            blank: string,
            key: string,
        ): WorkIqMenuItem => ({
            label,
            icon: WorkIq.kindIcon[k],
            items: [
                { label: blank, shortcut: chord(key), run: () => create(k) },
                { label: $L.l2064, run: () => fromTemplate(k) },
            ],
        });
        return [
            make && { label: $L.l1950, icon: "vp:i-[solar--add-folder-linear]", shortcut: chord("F"), run: newFolder },
            "divider",
            upload && {
                label: $L.l1951,
                icon: "vp:i-[solar--file-send-linear]",
                shortcut: chord("U"),
                run: () => fileInput?.click(),
            },
            upload && {
                label: $L.l2050,
                icon: "vp:i-[solar--folder-send-linear]",
                shortcut: chord("I"),
                run: () => folderInput?.click(),
            },
            "divider",
            make && kind($L.l1952, "document", $L.l2063, "T"),
            make && kind($L.l1953, "spreadsheet", $L.l2065, "S"),
            make && kind($L.l1954, "presentation", $L.l2066, "P"),
            make && { label: $L.l1955, icon: WorkIq.kindIcon.pdf, run: () => create("pdf") },
            make && {
                label: $L.workiqDrawing,
                icon: WorkIq.kindIcon.drawing,
                items: [
                    {
                        label: $L.workiqDrawingBlank,
                        run: async () => {
                            const d = await drawingApi.create({ name: "", parentId: currentFolder() }).catch((e) => {
                                $U.toast.open({ type: "error", message: e?.response?.message ?? $L.l104 });
                                return null;
                            });
                            if (d) m.route.set($V.routes.list.workiqfile, { id: d.id });
                        },
                    },
                    {
                        label: $L.workiqDrawingFromMermaid,
                        run: () =>
                            $U.dialog.open(WorkIqNewDrawing, {
                                parentId: currentFolder(),
                                created: (d: { id: string }) => m.route.set($V.routes.list.workiqfile, { id: d.id }),
                            } as any),
                    },
                ],
            },
        ].filter(Boolean) as Array<WorkIqMenuItem>;
    };
    /** A file's menu (Google Drive layout), limited to what the person's role allows. */
    const fileItems = (f: WorkIq.File): Array<WorkIqMenuItem | false> => {
        const rank = WorkIq.rank(f.role),
            isFile = f.kind != "folder",
            editor = isFile ? editorName(f) : null;
        if (f.trashed)
            return [
                {
                    label: $L.l1972,
                    icon: "vp:i-[solar--restart-linear]",
                    run: () =>
                        many([f], async (x) => {
                            const restored = await WorkIq.api.patch(x.id, { trashed: false });
                            // a file whose folder is still in the trash goes to My files: tell the person
                            if (restored?.notice) $U.toast.open({ type: "success", message: restored.notice });
                        }),
                },
                {
                    label: $L.l1973,
                    icon: "vp:i-[solar--trash-bin-trash-linear]",
                    danger: true,
                    run: async () =>
                        (await WorkIqDialog.confirm({
                            title: $L.l2433,
                            message: `"${f.name}" — ${$L.l2033}`,
                            ok: $L.l2433,
                            danger: true,
                        })) && many([f], (x) => WorkIq.api.remove(x.id)),
                },
            ];
        return [
            isFile
                ? {
                      label: $L.l2057,
                      icon: "vp:i-[solar--square-top-down-linear]",
                      items: [
                          !!editor && { label: editor, icon: WorkIq.kindIcon[f.kind], run: () => open(f) },
                          { label: $L.l2036, icon: "vp:i-[solar--download-linear]", run: () => download(f) },
                      ],
                  }
                : { label: $L.l1968, icon: "vp:i-[solar--folder-open-linear]", run: () => open(f) },
            "divider",
            isFile && { label: $L.l2036, icon: "vp:i-[solar--download-linear]", run: () => download(f) },
            rank >= 3 && {
                label: $L.l1969,
                icon: "vp:i-[solar--pen-new-square-linear]",
                shortcut: isMac ? "⌥⌘E" : "F2",
                run: () => rename(f),
            },
            isFile && {
                label: $L.l2058,
                icon: "vp:i-[solar--copy-linear]",
                run: () => many([f], (x) => WorkIq.api.duplicate(x.id)),
            },
            "divider",
            !!editor && {
                label: $L.l2059,
                icon: "vp:i-[octicon--sparkle-fill-24] vp:text-primary",
                badge: $L.l2077,
                run: () => open(f, true),
            },
            "divider",
            {
                label: $L.l1976,
                icon: "vp:i-[solar--user-plus-linear]",
                items: [
                    WorkIq.can("workiqFileShare") && {
                        label: $L.l1976,
                        icon: "vp:i-[solar--user-plus-linear]",
                        run: () => share(f),
                    },
                    { label: $L.l2000, icon: "vp:i-[solar--link-round-linear]", run: () => copyLink(f) },
                ],
            },
            {
                label: $L.l2060,
                icon: "vp:i-[solar--folder-path-connect-linear]",
                items: [
                    rank >= 4 && { label: $L.l2076, icon: "vp:i-[solar--move-to-folder-linear]", run: () => move([f]) },
                    {
                        label: $L.l2268,
                        icon: "vp:i-[solar--tag-linear]",
                        items: [
                            ...(state.counts?.labels ?? []).map((l) => ({
                                label: l.name,
                                icon: (f.labels ?? []).some((x) => x.id == l.id)
                                    ? "vp:i-[solar--check-square-bold] vp:text-primary"
                                    : "vp:i-[solar--square-linear]",
                                run: () => toggleLabel(f, l),
                            })),
                            "divider" as const,
                            { label: $L.l2269, icon: "vp:i-[solar--add-circle-linear]", run: () => newLabel(f) },
                        ],
                    },
                    {
                        label: f.starred ? $L.l1975 : $L.l1974,
                        icon: f.starred ? "vp:i-[solar--star-bold] vp:text-warning" : "vp:i-[solar--star-linear]",
                        run: () => star(f),
                    },
                ],
            },
            {
                label: $L.l2061,
                icon: "vp:i-[solar--info-circle-linear]",
                items: [{ label: $L.l2062, icon: "vp:i-[solar--document-text-linear]", run: () => showDetails(f) }],
            },
            isFile && {
                label: $L.l161,
                icon: "vp:i-[solar--routing-3-linear]",
                run: async () => WorkIq.openLineage(await WorkIq.api.sources(f.id).catch(() => [])),
            },
            "divider",
            rank >= 4 && {
                label: $L.l1971,
                icon: "vp:i-[solar--trash-bin-minimalistic-linear]",
                shortcut: isMac ? "Delete" : "Del",
                run: () => trash([f]),
            },
        ];
    };

    // ---------- right-click ----------
    const ctx = { x: 0, y: 0, file: null as WorkIq.File | null, open: false };
    const openCtx = (e: MouseEvent, file: WorkIq.File | null) => {
        if ((e.target as HTMLElement).closest("input, textarea")) return;
        e.preventDefault();
        e.stopPropagation();
        if (file && !state.selected.has(file.id)) {
            state.selected = new Set([file.id]);
            state.anchor = file.id;
        }
        if (!file && !canCreate()) return;
        Object.assign(ctx, { x: e.clientX, y: e.clientY, file, open: true });
    };
    const closeCtx = () => {
        if (!ctx.open) return;
        ctx.open = false;
        m.redraw();
    };

    // ---------- selection & keyboard ----------
    const click = (e: MouseEvent, f: WorkIq.File, list: Array<WorkIq.File>) => {
        e.stopPropagation();
        if (e.metaKey || e.ctrlKey) {
            if (state.selected.has(f.id)) state.selected.delete(f.id);
            else state.selected.add(f.id);
        } else if (e.shiftKey && state.anchor) {
            const a = list.findIndex((x) => x.id == state.anchor),
                b = list.findIndex((x) => x.id == f.id);
            state.selected = new Set(list.slice(Math.min(a, b), Math.max(a, b) + 1).map((x) => x.id));
            return;
        } else state.selected = new Set([f.id]);
        state.anchor = f.id;
    };
    const typing = () =>
        !!(document.activeElement as HTMLElement)?.closest?.("input, textarea, select, [contenteditable], iframe");
    const onKey = (e: KeyboardEvent) => {
        if (e.key == "Escape") {
            if (ctx.open) closeCtx();
            else (state.selected.clear(), m.redraw());
            return;
        }
        if (typing() || document.querySelector("dialog[open]")) return;
        const k = e.key.toLowerCase();
        // Ctrl+C then a letter (as in Google Drive)
        if (e.ctrlKey && !e.metaKey && k == "c" && !window.getSelection()?.toString()) {
            state.chordAt = Date.now();
            return;
        }
        if (state.chordAt && Date.now() - state.chordAt < 1500 && !e.ctrlKey && !e.metaKey) {
            state.chordAt = 0;
            const actions: Record<string, () => unknown> = {
                f: newFolder,
                u: () => fileInput?.click(),
                i: () => folderInput?.click(),
                t: () => create("document"),
                s: () => create("spreadsheet"),
                p: () => create("presentation"),
            };
            if (canCreate() && actions[k]) {
                e.preventDefault();
                actions[k]!();
                return;
            }
        }
        const sel = selectedFiles();
        if (!sel.length) return;
        if (k == "enter" && sel.length == 1) return open(sel[0]!);
        if ((k == "delete" || k == "backspace") && args().view != "trash") {
            e.preventDefault();
            trash(sel);
            return;
        }
        if (
            (k == "f2" || (isMac && e.metaKey && e.altKey && k == "e")) &&
            sel.length == 1 &&
            WorkIq.rank(sel[0]!.role) >= 3
        ) {
            e.preventDefault();
            rename(sel[0]!);
            m.redraw();
        }
    };

    // ---------- sorting & filters ----------
    const visible = () => {
        const since = state.modified ? Date.now() - state.modified * 86400000 : 0;
        const dir = state.sort.desc ? -1 : 1;
        const val = (f: WorkIq.File) =>
            state.sort.by == "name"
                ? f.name.toLowerCase()
                : state.sort.by == "size"
                  ? f.size
                  : new Date(f.updatedDate).getTime();
        const items = state.items.filter(
            (f) => (!state.type || f.kind == state.type) && (!since || new Date(f.updatedDate).getTime() >= since),
        );
        // Recent (as in Drive): what I opened or edited last comes first, whatever the column sort is
        if (args().view == "recent") {
            const last = (f: WorkIq.File) =>
                Math.max(...[f.myOpenedAt, f.myEditedAt, f.updatedDate].map((d) => (d ? new Date(d).getTime() : 0)));
            return items.sort((a, b) => last(b) - last(a));
        }
        return items
            .sort((a, b) =>
                (a.kind == "folder") != (b.kind == "folder")
                    ? a.kind == "folder"
                        ? -1
                        : 1
                    : val(a) < val(b)
                      ? -dir
                      : val(a) > val(b)
                        ? dir
                        : 0,
            );
    };
    const sortBy = (by: SortBy) => {
        state.sort = { by, desc: state.sort.by == by ? !state.sort.desc : by != "name" };
        remember();
    };
    // Recent is always newest first (see visible()): no column arrow that claims "Name ↑"
    const sortArrow = (by: SortBy) =>
        args().view != "recent" &&
        state.sort.by == by && (
            <i
                class={`${state.sort.desc ? "vp:i-[solar--arrow-down-linear]" : "vp:i-[solar--arrow-up-linear]"} vp:text-primary`}
            />
        );
    const when = (iso: string) => {
        const d = new Date(iso);
        return d.toDateString() == new Date().toDateString()
            ? d.toLocaleTimeString([], { hour: "numeric", minute: "2-digit" })
            : d.toLocaleDateString([], {
                  month: "short",
                  day: "numeric",
                  year: d.getFullYear() == new Date().getFullYear() ? undefined : "numeric",
              });
    };

    // ---------- pieces ----------
    const nameCell = (f: WorkIq.File) =>
        state.renaming == f.id ? (
            <input
                class="vp:input vp:w-full vp:input-sm"
                value={state.renameValue}
                oncreate={({ dom }) => ((dom as HTMLInputElement).focus(), (dom as HTMLInputElement).select())}
                onclick={(e: Event) => e.stopPropagation()}
                oninput={(e: Event) => (state.renameValue = (e.target as HTMLInputElement).value)}
                onkeydown={(e: KeyboardEvent) =>
                    e.key == "Enter" ? commitRename(f) : e.key == "Escape" ? (state.renaming = "") : null
                }
                onblur={() => commitRename(f)}
            />
        ) : (
            <span class="vp:truncate">{f.name}</span>
        );
    const ownerCell = (f: WorkIq.File) => (
        <span data-owner>
            <span data-avatar>{initials(f.isOwner ? ($V.user.me?.name ?? "") : f.owner)}</span>
            {f.isOwner ? $L.l1977 : f.owner}
        </span>
    );
    const quick = (f: WorkIq.File) =>
        !f.trashed && (
            <span data-quick onclick={(e: Event) => e.stopPropagation()} ondblclick={(e: Event) => e.stopPropagation()}>
                <button type="button" title={$L.l1976} onclick={() => share(f)}>
                    <i class="vp:i-[solar--user-plus-linear]" />
                </button>
                {f.kind != "folder" && (
                    <button type="button" title={$L.l2036} onclick={() => download(f)}>
                        <i class="vp:i-[solar--download-linear]" />
                    </button>
                )}
                {WorkIq.rank(f.role) >= 3 && (
                    <button type="button" title={$L.l1969} onclick={() => rename(f)}>
                        <i class="vp:i-[solar--pen-new-square-linear]" />
                    </button>
                )}
                <button type="button" title={f.starred ? $L.l1975 : $L.l1974} onclick={() => star(f)}>
                    <i class={f.starred ? "vp:i-[solar--star-bold] vp:text-warning" : "vp:i-[solar--star-linear]"} />
                </button>
            </span>
        );
    const more = (f: WorkIq.File) =>
        m(FloatingPopper, {
            options: { placement: "bottom-end" },
            anchor: (
                <button
                    type="button"
                    class="vp:btn vp:btn-square vp:btn-ghost vp:btn-xs"
                    onclick={(e: Event) => (e.stopPropagation(), (state.selected = new Set([f.id])))}
                >
                    <i class="vp:i-[solar--menu-dots-bold] vp:rotate-90" />
                </button>
            ),
            content: (close: () => void) => m(WorkIqMenu, { items: fileItems(f), close, flip: true }),
        });
    const badges = (f: WorkIq.File) => [
        f.shared && <i class="vp:i-[solar--users-group-rounded-linear] vp:shrink-0 vp:opacity-60" title={$L.l2085} />,
        f.starred && <i class="vp:i-[solar--star-bold] vp:shrink-0 vp:text-xs vp:text-warning" />,
        ...(f.labels ?? []).map((l) => (
            <span data-label-chip style={{ background: `${l.color}22`, color: l.color }}>
                {l.name}
            </span>
        )),
    ];
    const reason = (x: WorkIq.Home["files"][number]) => {
        const t = x.at ? when(x.at) : "";
        return (
            { shared: $L.l2263, edited: $L.l2264, opened: $L.l2265, changed: $L.l2266 }[x.reason] + (t ? ` • ${t}` : "")
        );
    };
    /** Home: suggested folders as cards, then suggested files with the reason, owner and location. */
    const homeView = () => {
        const h = state.home;
        if (!h) return <div class="vp:h-40 vp:skeleton vp:rounded-xl" />;
        if (!h.folders.length && !h.files.length)
            return (
                <div data-workiq-empty>
                    <i class="vp:i-[solar--home-smile-bold-duotone]" />
                    <b>{$L.l2290}</b>
                </div>
            );
        return (
            <div data-workiq-home>
                {!!h.folders.length && (
                    <section>
                        <h3>
                            <i class="vp:i-[solar--alt-arrow-down-linear]" /> {$L.l2259}
                        </h3>
                        <div data-folder-cards>
                            {h.folders.map((f) => (
                                <article
                                    onclick={(e: Event) => e.stopPropagation()}
                                    ondblclick={() => open(f)}
                                    oncontextmenu={(e: MouseEvent) => openCtx(e, f)}
                                >
                                    <i
                                        class={
                                            f.shared || !f.isOwner
                                                ? "vp:i-[solar--folder-with-files-bold-duotone] vp:text-2xl"
                                                : "vp:i-[solar--folder-bold-duotone] vp:text-2xl"
                                        }
                                    />
                                    <span class="vp:grid vp:min-w-0 vp:grow" onclick={() => open(f)}>
                                        <b class="vp:truncate">{f.name}</b>
                                        <small class="vp:opacity-60">
                                            {$L.l2289} {f.isOwner ? $L.l1956 : $L.l1959}
                                        </small>
                                    </span>
                                    {more(f)}
                                </article>
                            ))}
                        </div>
                    </section>
                )}
                {!!h.files.length && (
                    <section>
                        <h3>
                            <i class="vp:i-[solar--alt-arrow-down-linear]" /> {$L.l2260}
                        </h3>
                        <table class="vp:table vp:table-sm" data-workiq-table>
                            <thead>
                                <tr>
                                    <th>{$L.l1964}</th>
                                    <th>{$L.l2261}</th>
                                    <th>{$L.l1965}</th>
                                    <th>{$L.l2262}</th>
                                    <th />
                                </tr>
                            </thead>
                            <tbody>
                                {h.files.map((x) => {
                                    const f = x.file;
                                    return (
                                        <tr
                                            data-new={!!f.isNew}
                                            data-selected={state.selected.has(f.id)}
                                            onclick={(e: MouseEvent) => click(e, f, state.items)}
                                            ondblclick={() => open(f)}
                                            oncontextmenu={(e: MouseEvent) => openCtx(e, f)}
                                        >
                                            <td>
                                                <span data-workiq-name>
                                                    {glyph(f)}
                                                    <span class="vp:truncate">{f.name}</span>
                                                    {badges(f)}
                                                </span>
                                            </td>
                                            <td class="vp:opacity-80">{reason(x)}</td>
                                            <td>{ownerCell(f)}</td>
                                            <td>
                                                <span class="vp:inline-flex vp:items-center vp:gap-1.5 vp:opacity-80">
                                                    <i
                                                        class={
                                                            f.location == "My files"
                                                                ? "vp:i-[solar--folder-with-files-linear]"
                                                                : "vp:i-[solar--folder-linear]"
                                                        }
                                                    />
                                                    {f.location}
                                                </span>
                                            </td>
                                            <td class="vp:text-right">
                                                <span data-row-actions>
                                                    {quick(f)}
                                                    {more(f)}
                                                </span>
                                            </td>
                                        </tr>
                                    );
                                })}
                            </tbody>
                        </table>
                        <a
                            class="vp:mt-2 vp:inline-block vp:link vp:text-sm vp:link-primary"
                            onclick={() => go({ view: "recent" })}
                        >
                            {$L.l2267}
                        </a>
                    </section>
                )}
            </div>
        );
    };

    /** a file's own folder path for Details › Location (Recent, Starred, search… list files from anywhere) */
    const folderPaths = new Map<string, string>();
    const locationOf = (f: WorkIq.File) => {
        const { view } = args();
        if (view == "files" && state.path.length) return state.path.map((p) => p.name).join(" › ");
        if (!f.parentId) return f.isOwner ? $L.l1956 : f.location || $L.l1956;
        const known = folderPaths.get(f.parentId);
        if (known === undefined) {
            folderPaths.set(f.parentId, f.location || "");
            WorkIq.api
                .list({ view: "files", parentId: f.parentId, q: "" })
                .then((r) => {
                    if (r.path?.length) folderPaths.set(f.parentId!, r.path.map((p) => p.name).join(" › "));
                })
                .catch(() => undefined)
                .finally(() => m.redraw());
        }
        return folderPaths.get(f.parentId) || f.location || $L.l1956;
    };

    const loadSources = (f: WorkIq.File) => {
        if (state.builtFrom.id == f.id || f.kind == "folder") return;
        state.builtFrom = { id: f.id, list: [] };
        WorkIq.api
            .sources(f.id)
            .then((a) => {
                if (state.builtFrom.id == f.id) state.builtFrom.list = a;
            })
            .catch(() => undefined)
            .finally(() => m.redraw());
    };
    const loadStorage = (f: WorkIq.File) => {
        // where it's stored is shown to the file's owners only
        if (state.storage.id == f.id + ":" + f.version || f.kind == "folder" || WorkIq.rank(f.role) < 4) return;
        state.storage = { id: f.id + ":" + f.version, loc: null };
        WorkIq.api
            .fileStorage(f.id)
            .then((loc) => {
                if (state.storage.id == f.id + ":" + f.version) state.storage.loc = loc;
            })
            .catch(() => undefined)
            .finally(() => m.redraw());
    };
    /** a storage location: the cloud, its connection, the full path (copy) and a link to it in the cloud's console */
    const storageBlock = (loc: WorkIq.StorageLocation, title: string) => (
        <div data-storage-loc>
            <span data-storage-head>
                {loc.kind != "local" && loc.kind != "unknown" ? (
                    <img src={WorkIq.storageIcon(loc.kind)} class="vp:size-4" />
                ) : (
                    <i class="vp:i-[solar--server-square-linear]" />
                )}
                <b>{title || loc.label}</b>
                {loc.connection && <small>{loc.connection}</small>}
            </span>
            <code title={loc.path}>{loc.path}</code>
            <span data-storage-actions>
                <button
                    type="button"
                    class="vp:btn vp:btn-ghost vp:btn-xs"
                    onclick={async () => {
                        await navigator.clipboard.writeText(loc.path).catch(() => undefined);
                        $U.toast.open({ type: "success", message: $L.l3100 });
                    }}
                >
                    <i class="vp:i-[solar--copy-linear]" />
                    {$L.l3101}
                </button>
                {loc.url && (
                    <a class="vp:btn vp:btn-ghost vp:btn-xs" href={loc.url} target="_blank" rel="noopener">
                        <i class="vp:i-[solar--square-arrow-right-up-linear]" />
                        {loc.kind == "adls" ? $L.l3102 : $L.l3103}
                    </a>
                )}
            </span>
        </div>
    );
    const loadAccess = (f: WorkIq.File) => {
        if (state.access.id == f.id) return;
        state.access = { id: f.id, list: [] };
        WorkIq.api
            .access(f.id)
            .then((a) => {
                if (state.access.id == f.id) state.access.list = a;
            })
            .catch(() => undefined)
            .finally(() => m.redraw());
    };
    const kindLabel = (k: WorkIq.Kind) =>
        ({
            folder: $L.l1986,
            document: $L.l1952,
            spreadsheet: $L.l1953,
            presentation: $L.l1954,
            pdf: $L.l1955,
            drawing: $L.workiqDrawing,
            other: "—",
        })[k];
    const detailsPanel = () => {
        const sel = selectedFiles();
        const f = sel.length == 1 ? sel[0]! : !sel.length ? state.path[state.path.length - 1] : undefined;
        if (f) (loadAccess(f), loadSources(f), loadStorage(f));
        const row = (label: string, value: m.Children) => (
            <div>
                <dt>{label}</dt>
                <dd>{value}</dd>
            </div>
        );
        return (
            <aside data-workiq-details onclick={(e: Event) => e.stopPropagation()}>
                <header>
                    <i class={`${f ? WorkIq.kindIcon[f.kind] : "vp:i-[solar--info-circle-linear]"} vp:text-2xl`} />
                    <b class="vp:grow vp:truncate">
                        {f?.name ?? (sel.length > 1 ? `${sel.length} ${$L.l2067}` : $L.l1956)}
                    </b>
                    <button
                        type="button"
                        class="vp:btn vp:btn-square vp:btn-ghost vp:btn-sm"
                        onclick={() => ((state.details = false), remember())}
                    >
                        <i class="vp:i-[solar--close-circle-linear]" />
                    </button>
                </header>
                {f ? (
                    <>
                        <section>
                            <h4>{$L.l2073}</h4>
                            <div data-avatars>
                                {state.access.list.slice(0, 8).map((a) => (
                                    <span data-avatar title={`${a.name} · ${a.role}`}>
                                        {initials(a.name)}
                                    </span>
                                ))}
                                {f.publicToken && (
                                    <i
                                        class="vp:i-[solar--global-linear] vp:text-xl vp:text-success"
                                        title={$L.l1996}
                                    />
                                )}
                            </div>
                            <button
                                type="button"
                                class="vp:btn vp:w-fit vp:rounded-full vp:btn-outline vp:btn-sm"
                                onclick={() => share(f)}
                            >
                                {$L.l2074}
                            </button>
                        </section>
                        {state.builtFrom.id == f.id && state.builtFrom.list.length > 0 && (
                            <section data-built-from>
                                <h4>{$L.l2450}</h4>
                                {state.builtFrom.list.map((s) => (
                                    <a
                                        onclick={() => WorkIq.openRoute(s.route)}
                                        title={s.path ? `${s.platformLabel ?? ""} · ${s.path}` : s.name}
                                    >
                                        {s.kind == "table" && s.platformImage ? (
                                            <img src={s.platformImage} class="vp:size-5 vp:object-contain" />
                                        ) : (
                                            <i
                                                class={
                                                    s.kind == "360"
                                                        ? "vp:i-[solar--box-bold-duotone]"
                                                        : "vp:i-[solar--database-bold-duotone]"
                                                }
                                            />
                                        )}
                                        <span class="vp:min-w-0 vp:grow">
                                            <span class="vp:block vp:truncate">{s.name}</span>
                                            {/** a source table: the warehouse and its full name there (catalog.schema.table) */}
                                            {s.kind == "table" && (
                                                <span data-source-path class="vp:block vp:whitespace-normal vp:wrap-break-word">
                                                    {s.platformLabel ? `${s.platformLabel} · ` : ""}
                                                    {/* breaks after each dot (catalog. schema. table), not in the middle of a name */}
                                                    {String(s.path ?? "")
                                                        .split(".")
                                                        .flatMap((part, i, all) => (i < all.length - 1 ? [part + ".", m("wbr")] : [part]))}
                                                </span>
                                            )}
                                        </span>
                                        <small>
                                            {s.how == "research" ? $L.l2451 : s.how == "dataset" ? $L.l2452 : $L.l2453}
                                        </small>
                                    </a>
                                ))}
                            </section>
                        )}
                        <section>
                            <h4>{$L.l2062}</h4>
                            <dl>
                                {row($L.l1980, kindLabel(f.kind))}
                                {f.kind != "folder" && row($L.l2086, WorkIq.size(f.size))}
                                {row(
                                    $L.l2071,
                                    locationOf(f),
                                )}
                                {row($L.l1965, f.isOwner ? $L.l1977 : f.owner)}
                                {row($L.l2070, new Date(f.updatedDate).toLocaleString())}
                                {row($L.l2072, new Date(f.createdDate).toLocaleString())}
                                {f.kind != "folder" && row($L.l2087, String(f.version))}
                            </dl>
                        </section>
                        {/** Storage: the bucket / container path of the current version (S3, ADLS, Google Cloud Storage) */}
                        {f.kind != "folder" && state.storage.id == f.id + ":" + f.version && state.storage.loc && (
                            <section data-storage>
                                <h4>{$L.l2271}</h4>
                                {storageBlock(state.storage.loc, state.storage.loc.label)}
                                {state.storage.loc.cloudCopy &&
                                    storageBlock(
                                        state.storage.loc.cloudCopy,
                                        $L.l3104 + " · " + state.storage.loc.cloudCopy.label,
                                    )}
                            </section>
                        )}
                    </>
                ) : (
                    <p class="vp:p-4 vp:text-sm vp:opacity-60">{$L.l2079}</p>
                )}
            </aside>
        );
    };

    const rail: Array<[View, string, string]> = [
        ["home", "vp:i-[solar--home-2-linear]", $L.l2257],
        ["files", "vp:i-[solar--folder-with-files-linear]", $L.l1956],
        ["computers", "vp:i-[solar--laptop-minimalistic-linear]", $L.l2377],
        ["recent", "vp:i-[solar--clock-circle-linear]", $L.l1957],
        ["starred", "vp:i-[solar--star-linear]", $L.l1958],
        ["shared", "vp:i-[solar--users-group-rounded-linear]", $L.l1959],
        ["trash", "vp:i-[solar--trash-bin-minimalistic-linear]", $L.l1960],
    ];

    return {
        oninit: load,
        oncreate: () => {
            document.addEventListener("click", closeCtx);
            document.addEventListener("keydown", onKey);
            window.addEventListener("scroll", closeCtx, true);
            window.addEventListener("blur", closeCtx);
        },
        onremove: () => {
            document.removeEventListener("click", closeCtx);
            document.removeEventListener("keydown", onKey);
            window.removeEventListener("scroll", closeCtx, true);
            window.removeEventListener("blur", closeCtx);
        },
        onupdate: () => {
            const { view, folder, q } = args();
            if (`${view}|${folder}|${q}` != state.key) load();
        },
        view: () => {
            const { view, q } = args();
            const list = visible(),
                sel = selectedFiles(),
                title = q ? `"${q}"` : rail.find((r) => r[0] == view)?.[2],
                here = state.path[state.path.length - 1],
                ownsAll = sel.length > 0 && sel.every((f) => WorkIq.rank(f.role) >= 4 && !f.trashed);
            return m(
                PageWrapper,
                { className: "WorkIqPage" },
                <section
                    data-workiq
                    data-details={state.details}
                    data-ask={workiqAsk.open}
                    data-dragging={state.dragging}
                    ondragover={(e: DragEvent) => (
                        e.preventDefault(),
                        hasFiles(e) && canCreate() && (state.dragging = true)
                    )}
                    ondragleave={(e: DragEvent) =>
                        (e.currentTarget as HTMLElement).contains(e.relatedTarget as Node) || (state.dragging = false)
                    }
                    ondrop={(e: DragEvent) => {
                        e.preventDefault();
                        state.dragging = false;
                        if (canCreate() && e.dataTransfer?.files?.length) upload(e.dataTransfer.files);
                    }}
                >
                    <input
                        type="file"
                        multiple
                        hidden
                        oncreate={({ dom }) => (fileInput = dom as HTMLInputElement)}
                        onchange={(e: Event) => {
                            const input = e.target as HTMLInputElement;
                            if (input.files) upload(input.files);
                            input.value = "";
                        }}
                    />
                    <input
                        type="file"
                        multiple
                        hidden
                        webkitdirectory=""
                        oncreate={({ dom }) => (folderInput = dom as HTMLInputElement)}
                        onchange={(e: Event) => {
                            const input = e.target as HTMLInputElement;
                            if (input.files) uploadFolder(input.files);
                            input.value = "";
                        }}
                    />
                    {/** Left rail */}
                    <aside data-workiq-rail>
                        {m(FloatingPopper, {
                            options: { placement: "bottom-start" },
                            anchor: (
                                <button
                                    type="button"
                                    class="vp:btn vp:rounded-2xl vp:px-5 vp:shadow-md"
                                    data-workiq-new
                                >
                                    <i class="vp:i-[solar--add-circle-linear] vp:text-xl" />
                                    {$L.l1949}
                                </button>
                            ),
                            content: (close: () => void) =>
                                canCreate() ? (
                                    m(WorkIqMenu, { items: newItems(), close, className: "vp:min-w-72" })
                                ) : (
                                    <p class="vp:max-w-60 vp:p-3 vp:text-sm vp:opacity-70">{$L.l2088}</p>
                                ),
                        })}
                        <nav>
                            {rail.map(([v, icon, label]) => {
                                const c = state.counts;
                                const n = v == "shared" ? c?.sharedNew : v == "starred" ? c?.starred : undefined;
                                return (
                                    <a
                                        data-active={view == v && !q}
                                        data-unread={v == "shared" && !!c?.sharedNew}
                                        {...dropZone(`rail:${v}`, null, label, v == "files")}
                                        onclick={() => go({ view: v == "home" ? null : v })}
                                    >
                                        <i class={icon} />
                                        <span class="vp:grow">{label}</span>
                                        {!!n && <b data-count>{n}</b>}
                                    </a>
                                );
                            })}
                        </nav>
                        {/** Access requests on my files (Drive's "Requests"), only while some are waiting */}
                        {state.requests.length > 0 && (
                            <a
                                data-rail-requests
                                onclick={() =>
                                    $U.dialog.open(WorkIqRequests, {
                                        requests: state.requests,
                                        changed: loadCounts,
                                    } as any)
                                }
                            >
                                <i class="vp:i-[solar--hand-shake-linear]" />
                                <span class="vp:grow">{$L.l4502}</span>
                                <b data-count>{state.requests.length}</b>
                            </a>
                        )}
                        {/** Wiki: the company knowledge base */}
                        <a data-rail-wiki onclick={() => m.route.set($V.routes.list.wiki)}>
                            <i class="vp:i-[solar--book-bookmark-linear]" />
                            <span class="vp:grow">{$L.l2322}</span>
                            <i class="vp:i-[solar--alt-arrow-right-linear] vp:opacity-50" />
                        </a>
                        {/** Work: the work tracker of people and agents (projects, items, who is doing what) */}
                        <a data-rail-wiki data-rail-work onclick={() => m.route.set($V.routes.list.work)}>
                            <i class="vp:i-[solar--checklist-minimalistic-linear]" />
                            <span class="vp:grow">{$L.l2920}</span>
                            <i class="vp:i-[solar--alt-arrow-right-linear] vp:opacity-50" />
                        </a>
                        {/** What agents remember, and maps of connected repositories */}
                        {(
                            [
                                ["memory", $V.routes.list.workiqmemory, "vp:i-[solar--notes-linear]", "Agent memory"],
                                ["codemaps", $V.routes.list.workiqcodemaps, "vp:i-[solar--code-square-linear]", "Code maps"],
                            ] as const
                        ).map(([key, to, icon, label]) => (
                            <a data-rail-knowledge={key} onclick={() => m.route.set(to)}>
                                <i class={icon} />
                                <span class="vp:grow">{label}</span>
                                <i class="vp:i-[solar--alt-arrow-right-linear] vp:opacity-50" />
                            </a>
                        ))}
                        {/** Labels (Gmail style) */}
                        <div data-rail-labels>
                            <header>
                                <b>{$L.l2268}</b>
                                <button type="button" title={$L.l2269} onclick={() => newLabel()}>
                                    <i class="vp:i-[solar--add-circle-linear]" />
                                </button>
                            </header>
                            {(state.counts?.labels ?? []).map((l) => (
                                <a
                                    data-active={view == `label:${l.id}`}
                                    onclick={() => go({ view: `label:${l.id}` })}
                                    oncontextmenu={async (e: MouseEvent) => {
                                        e.preventDefault();
                                        e.stopPropagation();
                                        const name = await WorkIqDialog.ask({
                                            title: $L.l2288,
                                            value: l.name,
                                            ok: $L.l047,
                                            alt: $L.l2287,
                                        });
                                        if (name === null) return;
                                        if (name == WorkIqDialog.ALT) {
                                            if (
                                                !(await WorkIqDialog.confirm({
                                                    title: $L.l2287,
                                                    message: `"${l.name}" — ${$L.l2432}`,
                                                    ok: $L.l2287,
                                                    danger: true,
                                                }))
                                            )
                                                return;
                                            await WorkIq.api.deleteLabel(l.id);
                                        } else await WorkIq.api.editLabel(l.id, name, l.color);
                                        load();
                                    }}
                                >
                                    <i class="vp:i-[solar--tag-bold]" style={{ color: l.color }} />
                                    <span class="vp:grow vp:truncate">{l.name}</span>
                                    {!!l.count && <small>{l.count}</small>}
                                </a>
                            ))}
                        </div>
                        {/** Storage meter */}
                        {state.counts && (
                            <div data-rail-storage>
                                <span>
                                    <i class="vp:i-[solar--cloud-storage-linear]" /> {$L.l2271}
                                </span>
                                <progress
                                    class="vp:progress vp:progress-primary"
                                    value={Math.min(100, (state.counts.storageUsed / (15 * 1024 ** 3)) * 100)}
                                    max="100"
                                />
                                <small>
                                    {WorkIq.size(state.counts.storageUsed)} {$L.l2272}
                                </small>
                                {$U.auth.can($A.permissions.companyUpdate, $A.scopes.company) && (
                                    <a
                                        class="vp:btn vp:rounded-full vp:btn-outline vp:btn-sm"
                                        onclick={() => m.route.set($V.routes.list.connections)}
                                    >
                                        {$L.l2273}
                                    </a>
                                )}
                            </div>
                        )}
                        <p class="vp:px-3 vp:text-xs vp:opacity-60">{$L.l2032}</p>
                    </aside>
                    {/** Main */}
                    <div
                        data-workiq-main
                        oncontextmenu={(e: MouseEvent) => openCtx(e, null)}
                        onclick={() => state.selected.clear()}
                    >
                        {/** while PulseIQ makes a file, the page takes shape here (the thinking is in the Ask panel) */}
                        {workiqAsk.building && m(WorkIqBuildPage)}
                        <div data-workiq-topbar>
                            <label data-workiq-search onclick={(e: Event) => e.stopPropagation()}>
                                <i class="vp:i-[solar--magnifer-linear]" />
                                <input
                                    type="search"
                                    placeholder={$L.l1961}
                                    value={q}
                                    onkeydown={(e: KeyboardEvent) => {
                                        if (e.key != "Enter") return;
                                        const v = (e.target as HTMLInputElement).value.trim();
                                        go({ q: v || null });
                                        if (v && isQuestion(v)) askFiles(v);
                                        else state.answer = null;
                                    }}
                                />
                            </label>
                            <button
                                type="button"
                                data-ask-toggle
                                data-active={workiqAsk.open}
                                title={$L.l2283}
                                onclick={(e: Event) => {
                                    e.stopPropagation();
                                    // the Ask PulseIQ (in WorkIQ) panel opens beside the files, with whatever was typed in the search
                                    const field = (e.currentTarget as HTMLElement).parentElement!.querySelector(
                                        "[data-workiq-search] input",
                                    ) as HTMLInputElement | null;
                                    const typed = field?.value.trim() ?? "";
                                    if (workiqAsk.open && !typed) return ((workiqAsk.open = false), m.redraw());
                                    workiqAsk.seed = typed;
                                    workiqAsk.n++;
                                    workiqAsk.open = true;
                                    state.answer = null;
                                }}
                            >
                                <i class="vp:i-[octicon--sparkle-fill-24]" />
                                {$L.l2283}
                            </button>
                        </div>
                        {/** work in the search: a question gets answer cards, other words the matching work items */}
                        {/* its own array: a keyed component among unkeyed siblings is an error in Mithril */}
                        {q ? [m(WorkHits, { key: q, q })] : null}
                        {/** Ask PulseIQ (in WorkIQ) answer (from files you can open, cited) */}
                        {(state.asking || state.answer) && (
                            <div data-workiq-answer onclick={(e: Event) => e.stopPropagation()}>
                                <header>
                                    <i class="vp:i-[octicon--sparkle-fill-24] vp:text-primary" />
                                    <b>{$L.l2283}</b>
                                    <small class="vp:opacity-60">{$L.l2284}</small>
                                    <span class="vp:grow" />
                                    <button
                                        type="button"
                                        class="vp:btn vp:btn-square vp:btn-ghost vp:btn-xs"
                                        onclick={() => ((state.answer = null), (state.asking = ""))}
                                    >
                                        <i class="vp:i-[solar--close-circle-linear]" />
                                    </button>
                                </header>
                                {state.asking ? (
                                    <p class="vp:text-sm vp:opacity-70">
                                        <span class="vp:loading vp:loading-sm vp:loading-dots" /> {$L.l2285}
                                    </p>
                                ) : (
                                    <>
                                        <article>{m.trust(modelHtml(state.answer!.html))}</article>
                                        {!!state.answer!.sources.length && (
                                            <footer>
                                                <small class="vp:opacity-60">{$L.l2286}</small>
                                                {Object.values(
                                                    state.answer!.sources.reduce(
                                                        (acc, src) => {
                                                            (acc[src.route] ??= {
                                                                ...src,
                                                                ns: [] as Array<number>,
                                                            }).ns.push(src.n);
                                                            return acc;
                                                        },
                                                        {} as Record<
                                                            string,
                                                            WorkIq.Answer["sources"][number] & { ns: Array<number> }
                                                        >,
                                                    ),
                                                ).map((src) => (
                                                    <a
                                                        href={src.route}
                                                        onclick={(e: Event) => (
                                                            e.preventDefault(),
                                                            WorkIq.openRoute(src.route)
                                                        )}
                                                    >
                                                        <b>[{src.ns.join(", ")}]</b> {src.name}
                                                    </a>
                                                ))}
                                            </footer>
                                        )}
                                    </>
                                )}
                            </div>
                        )}
                        <header>
                            <nav data-workiq-crumbs>
                                <a
                                    {...dropZone(
                                        "crumb:root",
                                        null,
                                        title ?? "",
                                        view == "files" && !q && state.path.length > 0,
                                    )}
                                    onclick={() => go({ view: view == "home" ? null : view })}
                                >
                                    {title}
                                </a>
                                {view == "files" &&
                                    !q &&
                                    state.path.map((p, i) => [
                                        <i class="vp:i-[solar--alt-arrow-right-linear] vp:opacity-60" />,
                                        <a
                                            {...dropZone(`crumb:${p.id}`, p.id, p.name, i < state.path.length - 1)}
                                            onclick={() => go({ folder: p.id })}
                                        >
                                            {p.name}
                                        </a>,
                                    ])}
                                {here?.shared && (
                                    <i
                                        class="vp:i-[solar--users-group-rounded-linear] vp:text-xl vp:opacity-70"
                                        title={$L.l2085}
                                    />
                                )}
                            </nav>
                            <div class="vp:join" onclick={(e: Event) => e.stopPropagation()}>
                                {(["list", "grid"] as const).map((l) => (
                                    <button
                                        type="button"
                                        class={`vp:join-item vp:btn vp:btn-sm ${state.layout == l ? "vp:btn-active" : ""}`}
                                        onclick={() => ((state.layout = l), remember())}
                                    >
                                        <i
                                            class={
                                                l == "list"
                                                    ? "vp:i-[solar--list-linear]"
                                                    : "vp:i-[solar--widget-4-linear]"
                                            }
                                        />
                                    </button>
                                ))}
                            </div>
                            <button
                                type="button"
                                class={`vp:btn vp:btn-circle vp:btn-ghost vp:btn-sm ${state.details ? "vp:btn-active" : ""}`}
                                title={$L.l2062}
                                onclick={(e: Event) => (
                                    e.stopPropagation(),
                                    (state.details = !state.details),
                                    remember()
                                )}
                            >
                                <i class="vp:i-[solar--info-circle-linear] vp:text-lg" />
                            </button>
                        </header>
                        {/** Selection toolbar, or filter chips */}
                        {sel.length ? (
                            <div data-workiq-selbar onclick={(e: Event) => e.stopPropagation()}>
                                <button type="button" title={$L.l2084} onclick={() => state.selected.clear()}>
                                    <i class="vp:i-[solar--close-circle-linear]" />
                                </button>
                                <b>
                                    {sel.length} {$L.l2067}
                                </b>
                                {sel.length == 1 && !sel[0]!.trashed && (
                                    <button type="button" title={$L.l1976} onclick={() => share(sel[0]!)}>
                                        <i class="vp:i-[solar--user-plus-linear]" />
                                    </button>
                                )}
                                {sel.some((f) => f.kind != "folder" && !f.trashed) && (
                                    <button
                                        type="button"
                                        title={$L.l2036}
                                        onclick={() => sel.filter((f) => f.kind != "folder").forEach(download)}
                                    >
                                        <i class="vp:i-[solar--download-linear]" />
                                    </button>
                                )}
                                {ownsAll && (
                                    <button type="button" title={$L.l2076} onclick={() => move(sel)}>
                                        <i class="vp:i-[solar--move-to-folder-linear]" />
                                    </button>
                                )}
                                {ownsAll && (
                                    <button type="button" title={$L.l1971} onclick={() => trash(sel)}>
                                        <i class="vp:i-[solar--trash-bin-minimalistic-linear]" />
                                    </button>
                                )}
                                {sel.length == 1 && !sel[0]!.trashed && (
                                    <button type="button" title={$L.l2000} onclick={() => copyLink(sel[0]!)}>
                                        <i class="vp:i-[solar--link-round-linear]" />
                                    </button>
                                )}
                                {sel.length == 1 && more(sel[0]!)}
                            </div>
                        ) : (
                            <div
                                data-workiq-toolbar
                                data-hidden={view == "computers"}
                                onclick={(e: Event) => e.stopPropagation()}
                            >
                                {view != "home" &&
                                    m(FloatingPopper, {
                                        options: { placement: "bottom-start" },
                                        anchor: (
                                            <button type="button" data-selectall title={$L.l2276}>
                                                <input
                                                    type="checkbox"
                                                    class="vp:checkbox vp:checkbox-sm"
                                                    checked={
                                                        !!list.length && list.every((f) => state.selected.has(f.id))
                                                    }
                                                    onclick={(e: Event) => {
                                                        e.stopPropagation();
                                                        const all = list.every((f) => state.selected.has(f.id));
                                                        state.selected = all
                                                            ? new Set()
                                                            : new Set(list.map((f) => f.id));
                                                    }}
                                                />
                                                <i class="vp:i-[solar--alt-arrow-down-linear] vp:text-xs" />
                                            </button>
                                        ),
                                        content: (close: () => void) =>
                                            m(WorkIqMenu, {
                                                close,
                                                items: [
                                                    {
                                                        label: $L.l2274,
                                                        run: () => (state.selected = new Set(list.map((f) => f.id))),
                                                    },
                                                    { label: $L.l2277, run: () => (state.selected = new Set()) },
                                                    {
                                                        label: $L.l2278,
                                                        run: () =>
                                                            (state.selected = new Set(
                                                                list.filter((f) => f.starred).map((f) => f.id),
                                                            )),
                                                    },
                                                    {
                                                        label: $L.l2279,
                                                        run: () =>
                                                            (state.selected = new Set(
                                                                list.filter((f) => !f.starred).map((f) => f.id),
                                                            )),
                                                    },
                                                    {
                                                        label: $L.l2280,
                                                        run: () =>
                                                            (state.selected = new Set(
                                                                list.filter((f) => f.isNew).map((f) => f.id),
                                                            )),
                                                    },
                                                ],
                                            }),
                                    })}
                                <button type="button" title={$L.l2281} onclick={() => load()}>
                                    <i class="vp:i-[solar--refresh-linear]" />
                                </button>
                                {/** type tabs with "N new" (Gmail categories) */}
                                {view != "home" && (
                                    <nav data-type-tabs>
                                        {(
                                            [
                                                ["", $L.l2274, "vp:i-[solar--folder-with-files-linear]"],
                                                ["document", $L.l1952, WorkIq.kindIcon.document],
                                                ["spreadsheet", $L.l1953, WorkIq.kindIcon.spreadsheet],
                                                ["presentation", $L.l1954, WorkIq.kindIcon.presentation],
                                                ["pdf", $L.l1955, WorkIq.kindIcon.pdf],
                                            ] as Array<[string, string, string]>
                                        ).map(([k, label, icon]) => {
                                            const n = k ? state.counts?.newByKind?.[k] : state.counts?.sharedNew;
                                            return (
                                                <button
                                                    type="button"
                                                    data-active={state.type == k}
                                                    onclick={() => ((state.type = k as any), (state.page = 0))}
                                                >
                                                    <i class={icon} />
                                                    {label}
                                                    {!!n && (
                                                        <em>
                                                            {n} {$L.l2275}
                                                        </em>
                                                    )}
                                                </button>
                                            );
                                        })}
                                    </nav>
                                )}
                                <span class="vp:grow" />
                                {view != "home" && (
                                    <select
                                        class="vp:select vp:w-auto vp:rounded-lg vp:select-sm"
                                        onchange={(e: Event) =>
                                            (state.modified = Number((e.target as HTMLSelectElement).value))
                                        }
                                    >
                                        <option value="0">{$L.l1981}</option>
                                        <option value="1">{$L.l1983}</option>
                                        <option value="7">{$L.l1984}</option>
                                        <option value="30">{$L.l1985}</option>
                                    </select>
                                )}
                                {view != "home" && list.length > 0 && (
                                    <span data-paging>
                                        {state.page * PAGE + 1}–{Math.min(list.length, (state.page + 1) * PAGE)}{" "}
                                        {$L.l2282} {list.length}
                                        <button type="button" disabled={state.page == 0} onclick={() => state.page--}>
                                            <i class="vp:i-[solar--alt-arrow-left-linear]" />
                                        </button>
                                        <button
                                            type="button"
                                            disabled={(state.page + 1) * PAGE >= list.length}
                                            onclick={() => state.page++}
                                        >
                                            <i class="vp:i-[solar--alt-arrow-right-linear]" />
                                        </button>
                                    </span>
                                )}
                            </div>
                        )}
                        {/** Home: suggested folders and files (Drive's "Welcome") */}
                        {view == "computers" && !q ? (
                            m(WorkIqComputers, { open: (id: string) => go({ folder: id }) })
                        ) : view == "home" && !q ? (
                            homeView()
                        ) : /** Items */
                        state.loading && !state.items.length ? (
                            <div class="vp:h-40 vp:skeleton vp:rounded-xl" />
                        ) : !list.length && (state.answer || state.asking) ? null : !list.length ? (
                            <div data-workiq-empty>
                                <i
                                    class={
                                        view == "trash"
                                            ? "vp:i-[solar--trash-bin-minimalistic-bold-duotone]"
                                            : view == "shared"
                                              ? "vp:i-[solar--users-group-rounded-bold-duotone]"
                                              : "vp:i-[solar--cloud-upload-bold-duotone]"
                                    }
                                />
                                <b>{view == "shared" ? $L.l1987 : view == "trash" ? $L.l1988 : $L.l1962}</b>
                                {canCreate() && <span>{$L.l1963}</span>}
                            </div>
                        ) : state.layout == "grid" ? (
                            <div data-workiq-grid>
                                {list.slice(state.page * PAGE, (state.page + 1) * PAGE).map((f) => (
                                    <article
                                        data-selected={state.selected.has(f.id)}
                                        {...dragSource(f)}
                                        {...folderDrop(f)}
                                        onclick={(e: MouseEvent) => click(e, f, list)}
                                        ondblclick={() => open(f)}
                                        oncontextmenu={(e: MouseEvent) => openCtx(e, f)}
                                    >
                                        {glyph(f)}
                                        <footer>
                                            {nameCell(f)}
                                            {badges(f)}
                                            {more(f)}
                                        </footer>
                                    </article>
                                ))}
                            </div>
                        ) : (
                            <table class="vp:table vp:table-sm" data-workiq-table>
                                <thead onclick={(e: Event) => e.stopPropagation()}>
                                    <tr>
                                        <th data-check />
                                        <th data-sort onclick={() => sortBy("name")}>
                                            {$L.l1964} {sortArrow("name")}
                                        </th>
                                        <th>{$L.l1965}</th>
                                        <th data-sort onclick={() => sortBy("modified")}>
                                            {$L.l2070} {sortArrow("modified")}
                                        </th>
                                        <th data-sort onclick={() => sortBy("size")}>
                                            {$L.l1967} {sortArrow("size")}
                                        </th>
                                        <th class="vp:text-right">
                                            {m(FloatingPopper, {
                                                options: { placement: "bottom-end" },
                                                anchor: (
                                                    <button type="button" class="vp:btn vp:btn-ghost vp:btn-xs">
                                                        <i class="vp:i-[solar--sort-linear]" />
                                                        {$L.l2069}
                                                    </button>
                                                ),
                                                content: (close: () => void) =>
                                                    m(WorkIqMenu, {
                                                        close,
                                                        items: (
                                                            [
                                                                ["name", $L.l1964],
                                                                ["modified", $L.l2070],
                                                                ["size", $L.l1967],
                                                            ] as Array<[SortBy, string]>
                                                        ).map(([by, label]) => ({
                                                            label,
                                                            icon:
                                                                state.sort.by == by
                                                                    ? "vp:i-[solar--check-read-linear]"
                                                                    : "",
                                                            run: () => sortBy(by),
                                                        })),
                                                    }),
                                            })}
                                        </th>
                                    </tr>
                                </thead>
                                <tbody>
                                    {list.slice(state.page * PAGE, (state.page + 1) * PAGE).map((f) => (
                                        <tr
                                            data-selected={state.selected.has(f.id)}
                                            data-new={!!f.isNew}
                                            {...dragSource(f)}
                                            {...folderDrop(f)}
                                            onclick={(e: MouseEvent) => click(e, f, list)}
                                            ondblclick={() => open(f)}
                                            oncontextmenu={(e: MouseEvent) => openCtx(e, f)}
                                        >
                                            <td data-check onclick={(e: Event) => e.stopPropagation()}>
                                                <input
                                                    type="checkbox"
                                                    class="vp:checkbox vp:checkbox-sm"
                                                    checked={state.selected.has(f.id)}
                                                    onchange={() =>
                                                        state.selected.has(f.id)
                                                            ? state.selected.delete(f.id)
                                                            : state.selected.add(f.id)
                                                    }
                                                />
                                            </td>
                                            <td>
                                                <span data-workiq-name>
                                                    {glyph(f)}
                                                    {nameCell(f)}
                                                    {badges(f)}
                                                </span>
                                            </td>
                                            <td>{ownerCell(f)}</td>
                                            <td>
                                                {when(f.updatedDate)}{" "}
                                                {f.isOwner && <span class="vp:opacity-60">{$L.l1977}</span>}
                                            </td>
                                            <td>{f.kind == "folder" ? "—" : WorkIq.size(f.size)}</td>
                                            <td class="vp:text-right">
                                                <span data-row-actions>
                                                    {quick(f)}
                                                    {more(f)}
                                                </span>
                                            </td>
                                        </tr>
                                    ))}
                                </tbody>
                            </table>
                        )}
                    </div>
                    {workiqAsk.open
                        ? m(WorkIqAsk, {
                              folder: currentFolder,
                              folderName: () =>
                                  currentFolder()
                                      ? (state.path[state.path.length - 1]?.name ?? "this folder")
                                      : "My files",
                              saved: () => load(),
                          })
                        : state.details && detailsPanel()}
                    {/** Right-click menu */}
                    {ctx.open && (
                        <div
                            data-workiq-ctx
                            style={{
                                left: `${Math.min(ctx.x, window.innerWidth - 300)}px`,
                                top: `${Math.min(ctx.y, window.innerHeight - (ctx.file ? 470 : 340))}px`,
                            }}
                            onclick={(e: Event) => e.stopPropagation()}
                            oncontextmenu={(e: Event) => e.preventDefault()}
                        >
                            {m(WorkIqMenu, {
                                items: ctx.file ? fileItems(ctx.file) : newItems(),
                                close: closeCtx,
                                flip: ctx.x > window.innerWidth - 600,
                            })}
                        </div>
                    )}
                </section>,
            );
        },
    };
};
