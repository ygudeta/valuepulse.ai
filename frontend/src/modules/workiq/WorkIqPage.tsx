import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { PageWrapper } from "@elements/PageWrapper";
import { FloatingPopper } from "@elements/FloatingPopper";
import { WorkIq } from "@modules/workiq/workiq";
import { WorkIqShare } from "@modules/workiq/WorkIqShare";
import { WorkIqMove } from "@modules/workiq/WorkIqMove";
import { WorkIqTemplatePicker } from "@modules/workiq/WorkIqTemplatePicker";
import { WorkIqMenu, chord, isMac, type WorkIqMenuItem } from "@modules/workiq/WorkIqMenu";

type View = "files" | "recent" | "starred" | "shared" | "trash";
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
        renaming: "",
        renameValue: "",
        key: "",
        selected: new Set<string>(),
        anchor: "",
        details: false,
        access: { id: "", list: [] as Array<WorkIq.AccessEntry> },
        chordAt: 0,
    };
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
        return { view: (p.view as View) || "files", folder: p.folder || null, q: p.q || "" };
    };
    const go = (params: Record<string, string | null | undefined>) =>
        m.route.set($V.routes.list.workiq, Object.fromEntries(Object.entries(params).filter(([, v]) => v)));
    const load = () => {
        const { view, folder, q } = args();
        const key = `${view}|${folder}|${q}`;
        if (key != state.key) state.selected.clear();
        state.key = key;
        state.loading = true;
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
    const canCreate = () => args().view == "files" && !args().q && folderRole() >= 3;
    const selectedFiles = () => state.items.filter((f) => state.selected.has(f.id));

    // ---------- actions ----------
    const open = (f: WorkIq.File, ai = false) => {
        if (f.trashed) return;
        if (f.kind == "folder") return go({ folder: f.id });
        m.route.set($V.routes.list.workiqfile, ai ? { id: f.id, ai: 1 } : { id: f.id });
    };
    const newFolder = async () => {
        const name = prompt($L.l1978, $L.l1979);
        if (!name) return;
        await WorkIq.api.newFolder(name, currentFolder());
        load();
    };
    const create = async (kind: WorkIq.Kind, template?: string | null) => {
        const f = await WorkIq.api.newFile(kind, currentFolder(), template);
        m.route.set($V.routes.list.workiqfile, { id: f.id });
    };
    const fromTemplate = (kind: WorkIq.Kind) =>
        $U.dialog.open(WorkIqTemplatePicker, { kind, pick: (t: string | null) => create(kind, t) });
    const upload = async (files: FileList | Array<File>) => {
        if (!files?.length) return;
        state.loading = true;
        try {
            await WorkIq.api.upload(files, currentFolder());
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
    const newItems = (): Array<WorkIqMenuItem> => [
        { label: $L.l1950, icon: "vp:i-[solar--add-folder-linear]", shortcut: chord("F"), run: newFolder },
        "divider",
        {
            label: $L.l1951,
            icon: "vp:i-[solar--file-send-linear]",
            shortcut: chord("U"),
            run: () => fileInput?.click(),
        },
        {
            label: $L.l2050,
            icon: "vp:i-[solar--folder-send-linear]",
            shortcut: chord("I"),
            run: () => folderInput?.click(),
        },
        "divider",
        {
            label: $L.l1952,
            icon: WorkIq.kindIcon.document,
            items: [
                { label: $L.l2063, shortcut: chord("T"), run: () => create("document") },
                { label: $L.l2064, run: () => fromTemplate("document") },
            ],
        },
        {
            label: $L.l1953,
            icon: WorkIq.kindIcon.spreadsheet,
            items: [
                { label: $L.l2065, shortcut: chord("S"), run: () => create("spreadsheet") },
                { label: $L.l2064, run: () => fromTemplate("spreadsheet") },
            ],
        },
        {
            label: $L.l1954,
            icon: WorkIq.kindIcon.presentation,
            items: [
                { label: $L.l2066, shortcut: chord("P"), run: () => create("presentation") },
                { label: $L.l2064, run: () => fromTemplate("presentation") },
            ],
        },
        { label: $L.l1955, icon: WorkIq.kindIcon.pdf, run: () => create("pdf") },
    ];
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
                    run: () => many([f], (x) => WorkIq.api.patch(x.id, { trashed: false })),
                },
                {
                    label: $L.l1973,
                    icon: "vp:i-[solar--trash-bin-trash-linear]",
                    danger: true,
                    run: () => confirm($L.l2033) && many([f], (x) => WorkIq.api.remove(x.id)),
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
                    { label: $L.l1976, icon: "vp:i-[solar--user-plus-linear]", run: () => share(f) },
                    { label: $L.l2000, icon: "vp:i-[solar--link-round-linear]", run: () => copyLink(f) },
                ],
            },
            {
                label: $L.l2060,
                icon: "vp:i-[solar--folder-path-connect-linear]",
                items: [
                    rank >= 4 && { label: $L.l2076, icon: "vp:i-[solar--move-to-folder-linear]", run: () => move([f]) },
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
        return state.items
            .filter(
                (f) => (!state.type || f.kind == state.type) && (!since || new Date(f.updatedDate).getTime() >= since),
            )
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
    const sortArrow = (by: SortBy) =>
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
    ];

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
            other: "—",
        })[k];
    const detailsPanel = () => {
        const sel = selectedFiles();
        const f = sel.length == 1 ? sel[0]! : !sel.length ? state.path[state.path.length - 1] : undefined;
        if (f) loadAccess(f);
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
                        <section>
                            <h4>{$L.l2062}</h4>
                            <dl>
                                {row($L.l1980, kindLabel(f.kind))}
                                {f.kind != "folder" && row($L.l2086, WorkIq.size(f.size))}
                                {row(
                                    $L.l2071,
                                    state.path.length ? state.path.map((p) => p.name).join(" › ") : $L.l1956,
                                )}
                                {row($L.l1965, f.isOwner ? $L.l1977 : f.owner)}
                                {row($L.l2070, new Date(f.updatedDate).toLocaleString())}
                                {row($L.l2072, new Date(f.createdDate).toLocaleString())}
                                {f.kind != "folder" && row($L.l2087, String(f.version))}
                            </dl>
                        </section>
                    </>
                ) : (
                    <p class="vp:p-4 vp:text-sm vp:opacity-60">{$L.l2079}</p>
                )}
            </aside>
        );
    };

    const rail: Array<[View, string, string]> = [
        ["files", "vp:i-[solar--folder-with-files-linear]", $L.l1956],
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
                    data-dragging={state.dragging}
                    ondragover={(e: DragEvent) => (e.preventDefault(), canCreate() && (state.dragging = true))}
                    ondragleave={(e: DragEvent) =>
                        (e.currentTarget as HTMLElement).contains(e.relatedTarget as Node) || (state.dragging = false)
                    }
                    ondrop={(e: DragEvent) => {
                        e.preventDefault();
                        state.dragging = false;
                        if (canCreate() && e.dataTransfer?.files) upload(e.dataTransfer.files);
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
                            {rail.map(([v, icon, label]) => (
                                <a data-active={view == v && !q} onclick={() => go({ view: v == "files" ? null : v })}>
                                    <i class={icon} />
                                    {label}
                                </a>
                            ))}
                        </nav>
                        <p class="vp:px-3 vp:text-xs vp:opacity-60">{$L.l2032}</p>
                    </aside>
                    {/** Main */}
                    <div
                        data-workiq-main
                        oncontextmenu={(e: MouseEvent) => openCtx(e, null)}
                        onclick={() => state.selected.clear()}
                    >
                        <label data-workiq-search onclick={(e: Event) => e.stopPropagation()}>
                            <i class="vp:i-[solar--magnifer-linear]" />
                            <input
                                type="search"
                                placeholder={$L.l1961}
                                value={q}
                                onkeydown={(e: KeyboardEvent) =>
                                    e.key == "Enter" && go({ q: (e.target as HTMLInputElement).value.trim() || null })
                                }
                            />
                        </label>
                        <header>
                            <nav data-workiq-crumbs>
                                <a onclick={() => go({ view: view == "files" ? null : view })}>{title}</a>
                                {view == "files" &&
                                    !q &&
                                    state.path.map((p) => [
                                        <i class="vp:i-[solar--alt-arrow-right-linear] vp:opacity-60" />,
                                        <a onclick={() => go({ folder: p.id })}>{p.name}</a>,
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
                            <div data-workiq-chips onclick={(e: Event) => e.stopPropagation()}>
                                <select
                                    class="vp:select vp:w-auto vp:rounded-lg vp:select-sm"
                                    onchange={(e: Event) => (state.type = (e.target as HTMLSelectElement).value as any)}
                                >
                                    <option value="">{$L.l1980}</option>
                                    {(
                                        [
                                            ["folder", $L.l1986],
                                            ["document", $L.l1952],
                                            ["spreadsheet", $L.l1953],
                                            ["presentation", $L.l1954],
                                            ["pdf", $L.l1955],
                                        ] as Array<[string, string]>
                                    ).map(([v, t]) => (
                                        <option value={v} selected={state.type == v}>
                                            {t}
                                        </option>
                                    ))}
                                </select>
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
                            </div>
                        )}
                        {/** Items */}
                        {state.loading && !state.items.length ? (
                            <div class="vp:h-40 vp:skeleton vp:rounded-xl" />
                        ) : !list.length ? (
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
                                {list.map((f) => (
                                    <article
                                        data-selected={state.selected.has(f.id)}
                                        onclick={(e: MouseEvent) => click(e, f, list)}
                                        ondblclick={() => open(f)}
                                        oncontextmenu={(e: MouseEvent) => openCtx(e, f)}
                                    >
                                        <i class={WorkIq.kindIcon[f.kind]} />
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
                                    {list.map((f) => (
                                        <tr
                                            data-selected={state.selected.has(f.id)}
                                            onclick={(e: MouseEvent) => click(e, f, list)}
                                            ondblclick={() => open(f)}
                                            oncontextmenu={(e: MouseEvent) => openCtx(e, f)}
                                        >
                                            <td>
                                                <span data-workiq-name>
                                                    <i class={WorkIq.kindIcon[f.kind]} />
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
                    {state.details && detailsPanel()}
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
