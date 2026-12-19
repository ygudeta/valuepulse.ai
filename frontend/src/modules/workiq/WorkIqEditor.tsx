import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { PageWrapper } from "@elements/PageWrapper";
import { FloatingPopper } from "@elements/FloatingPopper";
import { WorkIq } from "@modules/workiq/workiq";
import { WorkIqDialog } from "@modules/workiq/WorkIqDialog";
import { WorkIqComments, type CommentAnchor } from "@modules/workiq/WorkIqComments";
import { CommandBox, flattenMenus, PickDialog } from "@modules/workiq/WorkIqCanvas";
import { googleMenus } from "@modules/workiq/WorkIqMenusGoogle";
import { deckExport } from "@modules/workiq/workiqExport";
import { DocTabs, jumpToHeading, type DocTab } from "@modules/workiq/WorkIqDocTabs";
import { Toolbar, PALETTE, FONTS, ZOOMS, type TbItem } from "@modules/workiq/WorkIqToolbar";
import { WorkIqShare } from "@modules/workiq/WorkIqShare";
import { Modal } from "@modules/access/AccessManagementPage";
import { WorkIqMove } from "@modules/workiq/WorkIqMove";
import { WorkIqTemplatePicker } from "@modules/workiq/WorkIqTemplatePicker";
import { AssistantToggle } from "@elements/AssistantPanel";
import { WorkIqAssistant } from "@modules/workiq/WorkIqAssistant";
import { WorkIqVersions } from "@modules/workiq/WorkIqVersions";
import { WorkIqDrawingView, WorkIqDrawingsPanel } from "@modules/workiq/WorkIqDrawing";
import { WorkIqMenu } from "@modules/workiq/WorkIqMenu";
import { storeFirst } from "@modules/workiq/workiqDrawings";
import {
    DocMediaStrip,
    mediaNotices,
    WorkIqMedia,
    WorkIqMediaViewer,
    type DocMedia,
} from "@modules/workiq/WorkIqMedia";
import { canDecodeGif, followGifs } from "@modules/workiq/WorkIqGif";
import { editorMenus } from "@modules/workiq/WorkIqEditorMenus";
import { loadFromDataSource } from "@modules/workiq/WorkIqDataSource";
import { LinkedBanner, insertLiveData, type LinkCtx } from "@modules/workiq/WorkIqLinked";
import { saveSheetToDatabase } from "@modules/workiq/WorkIqSaveToDatabase";
import { WorkIqChartGallery, WorkIqVisualViewer, visualsHere, type VisualSpec } from "@modules/workiq/WorkIqCharts";

type Panel = "" | "ai" | "versions" | "comments" | "drawings";

/**
 * A WorkIQ file in its editor, with a Google Docs-style header: name (click to rename), star, move and save state;
 * File / Edit / View / Insert / Format / Tools / PulseIQ / Help menus mapped onto the editor's commands; version
 * history, comments, PulseIQ and Share on the right.
 */

export const WorkIqEditor: m.ClosureComponent = () => {
    const stored = (() => {
        try {
            return localStorage.getItem("workiq.ai") == "1";
        } catch {
            return false;
        }
    })();
    const state = {
        file: null as WorkIq.File | null,
        error: "",
        /** not found or not shared: Drive's "You need access" page */
        noAccess: false,
        requested: false,
        askMessage: "",
        askState: "" as "" | "busy" | "sent",
        save: "loading" as WorkIq.SaveState,
        saveError: "",
        renaming: false,
        renameValue: "",
        panel: (m.route.param("comment") ? "comments" : m.route.param("ai") == "1" || stored ? "ai" : "") as Panel,
        /** open comment threads (the header badge) and a counter that starts a new comment in the panel */
        openComments: 0,
        compose: 0,
        /** the editor's own Office ribbon instead of WorkIQ's surface ("All tools") */
        allTools: false,
        /** the selection's formatting, for the toolbar */
        fmt: null as any,
        seed: { text: "", n: 0 },
        frameKey: 0,
        /** the videos and audio the open document links to (read from the saved document, so they survive a reload) */
        media: [] as DocMedia[],
        downloadNext: "" as string,
        /** Docs' modes: Editing, Suggesting (tracked changes) or Viewing (read-only for this person, on this page) */
        mode: "editing" as "editing" | "suggesting" | "viewing",
        /** the open document tab (its own file); null = the first tab, which is the document itself */
        tab: (m.route.param("tab") || null) as string | null,
        tabs: [] as Array<DocTab>,
        /** Docs' "Document tabs" panel on the left (remembered per person) */
        tabsOpen: (() => {
            try {
                return localStorage.getItem("workiq.docTabs") != "0";
            } catch {
                return true;
            }
        })(),
        /** A DeckCraft slideshow WorkIQ started: "full" fills the screen, "presenter" fills the tab beside a presenter window. */
        presenting: "" as "" | "full" | "presenter",
        /** the "Request edit access" button pulses when a viewer tries to change something */
        pulse: false,
        /** request edit access dialog */
        requesting: false,
        requestRole: "editor",
        requestMessage: "",
        requestBusy: false,
        /** viewers see a PDF in the browser's own reader (truly read-only) */
        pdfUrl: "",
        canTemplate: false,
        /** PulseBI pictures (maps, Sankey…) on the sheet that's open: they get an "Interactive" button */
        visuals: [] as Array<VisualSpec>,
        visualsAll: [] as Array<VisualSpec>,
    };
    WorkIq.api
        .templates()
        .then((t) => ((state.canTemplate = t.canManage), m.redraw()))
        .catch(() => undefined);
    let link: ReturnType<typeof WorkIq.connect> | undefined, frame: HTMLIFrameElement | undefined;
    /** the editor draws a GIF's first frame only: WorkIQ plays it inside the page */
    const gifs = followGifs({
        editor: () =>
            WorkIq.editorFor(state.file?.name ?? "") == "wordcraft"
                ? (frame?.contentWindow as any)?.wordcraft
                : undefined,
        doc: () => state.tab ?? state.file?.id,
        content: (id) => WorkIq.api.content(id),
        changed: () => m.redraw(),
    });
    const notices = mediaNotices($V.toasts.list, (t) => $U.toast.open(t));
    const setPanel = (p: Panel) => {
        state.panel = state.panel == p ? "" : p;
        try {
            localStorage.setItem("workiq.ai", state.panel == "ai" ? "1" : "0");
        } catch {}
    };
    const id = () => m.route.param("id");
    const reload = () =>
        WorkIq.api
            .get(id())
            .then((f) => {
                // a tab's own link (a comment email, search) opens its document on that tab
                if ((f as any).tabOfId) {
                    const params: Record<string, string> = { id: (f as any).tabOfId, tab: f.id };
                    const c = m.route.param("comment");
                    if (c) params.comment = c;
                    m.route.set($V.routes.list.workiqfile, params, { replace: true });
                    return;
                }
                state.file = f;
                document.title = `${f.name} - ${$L.l1947}`;
            })
            .catch((e) =>
                e?.code == 404 || e?.code == 403
                    ? (state.noAccess = true)
                    : (state.error = e?.response?.message ?? $L.l104),
            )
            .finally(() => m.redraw());
    /** The players come from the links in the saved document. */
    const loadMedia = () => {
        const f = state.file;
        if (!f || !/\.docx$/i.test(f.name)) return Promise.resolve();
        const doc = state.tab ?? f.id;
        return WorkIq.api
            .media(doc)
            .then((list) => {
                // an answer for a tab that is no longer open is dropped
                if (doc == (state.tab ?? f.id)) state.media = list;
            })
            .catch(() => undefined)
            .finally(() => m.redraw());
    };
    reload().then(() => {
        const f = state.file;
        if (!f) return;
        void loadMedia();
        // a citation in a PulseIQ answer opens a deck at its slide (?slide=<0-based index>) once the editor is ready
        const slide = m.route.param("slide");
        if (slide != null && /^\d+$/.test(String(slide)) && /\.pptx?$/i.test(f.name)) {
            let tries = 0;
            const go = () => {
                if (editor() && state.save != "loading") void exec("slide.go", { index: Number(slide) });
                else if (tries++ < 40) setTimeout(go, 500);
            };
            go();
        }
        // a link from an access-request email: the owner lands in sharing with the person ready to add
        const who = Number(m.route.param("share"));
        if (who && WorkIq.rank(f.role) >= 4)
            $U.dialog.open(WorkIqShare, {
                entity: f,
                callback: reload,
                prefill: { userId: who, role: m.route.param("role") },
            });
        // the Comments badge (open threads), for anyone who can comment
        if (WorkIq.rank(f.role) >= 2)
            $U.http
                .query<Array<{ resolved: boolean }>>({
                    method: "GET",
                    url: "/workiq/files/:id/threads",
                    params: { id: f.id },
                    background: true,
                })
                .then((t) => ((state.openComments = t.filter((x) => !x.resolved).length), m.redraw()))
                .catch(() => undefined);
        // PDFs for viewers: the browser's reader, not the editor
        if (WorkIq.rank(f.role) < 2 && /\.pdf$/i.test(f.name))
            WorkIq.api
                .content(f.id)
                .then(
                    (buf) => (
                        (state.pdfUrl = URL.createObjectURL(new Blob([buf], { type: "application/pdf" }))),
                        m.redraw()
                    ),
                )
                .catch(() => undefined);
    });
    /** like Docs: a role change reaches an open file within seconds (the editor reopens in the new mode) */
    const roleWatch = window.setInterval(() => {
        const f = state.file;
        if (document.hidden || !f) return;
        WorkIq.api
            .get(f.id)
            .then((x) => {
                if (!state.file || x.role == state.file.role) return;
                const up = WorkIq.rank(x.role) > WorkIq.rank(state.file.role);
                state.file = { ...state.file, ...x };
                state.requested = false;
                state.frameKey++;
                $U.toast.open({
                    type: up ? "success" : "info",
                    message: $L.l4494.replace(
                        "%role%",
                        ({ viewer: $L.l1997, commenter: $L.l1998, editor: $L.l1999, owner: $L.l2040 } as any)[x.role] ??
                            x.role,
                    ),
                });
                m.redraw();
            })
            .catch((e) => {
                if (e?.code == 404) ((state.noAccess = true), m.redraw());
            });
    }, 20000);
    /** where the selection is, for a comment: Word text (quote + exact range), sheet + cell, slide */
    const commentAnchor = async (): Promise<CommentAnchor | null> => {
        const app = WorkIq.editorFor(state.file?.name ?? "");
        const ed = (frame?.contentWindow as any)?.[app ?? ""];
        const doc: any = await ed?.docInspect?.({}).catch(() => null);
        if (!doc) return { kind: "file", label: "" };
        if (app == "wordcraft") {
            const sel = doc.selection;
            const block = sel?.anchor?.story == "body" ? sel?.anchor?.path?.[0] : undefined;
            const text: string = (sel?.text || doc.blocks?.find((b: any) => b.index == block)?.text || "").trim();
            const quote = text.length > 160 ? text.slice(0, 160) + "…" : text;
            return {
                kind: "word",
                label: quote ? `"${quote}"` : "",
                quote: text.slice(0, 1000),
                sel: { anchor: sel?.anchor, focus: sel?.focus },
            };
        }
        if (app == "gridcraft") {
            const sheets: Array<any> = doc.sheets ?? [];
            const sh =
                sheets[doc.activeSheet]?.name ??
                sheets.find((x: any) => x.name == doc.activeSheet)?.name ??
                String(doc.activeSheet ?? "");
            const range = String(doc.selection ?? doc.activeCell ?? "A1");
            return { kind: "cell", label: `${sh ? sh + "!" : ""}${range}`, sheet: sh, range };
        }
        if (app == "deckcraft") {
            const n = Number(doc.selection?.slide ?? 0);
            const title = doc.slides?.[n]?.title;
            return {
                kind: "slide",
                label: $L.l4536.replace("%n%", String(n + 1)) + (title ? ` · ${title}` : ""),
                slide: n,
            };
        }
        if (app == "pdfcraft") {
            const n = Number(doc.active?.page ?? 1);
            return { kind: "page", label: $L.l4543.replace("%n%", String(n)), page: n };
        }
        return { kind: "file", label: "" };
    };
    /** select what a comment points at */
    const commentJump = (a: CommentAnchor) => {
        if (a.kind == "word" && (a.sel as any)?.anchor) exec("select.range", a.sel);
        else if (a.kind == "word" && a.block != null) {
            const at = { off: 0, path: [a.block], story: "body" };
            exec("select.range", { anchor: at, focus: at }).then(() => exec("select.paragraph"));
        } else if (a.kind == "cell" && a.range) exec("selection.set", { range: a.range, sheet: a.sheet || undefined });
        else if (a.kind == "slide" && a.slide != null) exec("slide.go", { index: a.slide });
        else if (a.kind == "page" && a.page != null)
            (
                (frame?.contentWindow as any)?.pdfcraft?.request?.("ui.set", {
                    key: "page",
                    value: a.page,
                }) as Promise<unknown>
            )?.catch?.(() => undefined);
    };
    /**
     * One place for comments: when an editor's own comments pane opens (Word's Comments / New Comment, PowerPoint's
     * Comments pane), it closes and the WorkIQ panel opens instead, with mentions, assignment and emails.
     */
    /** WorkIQ's own surface (command box, rail, selection toolbar) over the editor in Focus: documents for now */
    const canvasOn = () =>
        ["wordcraft", "gridcraft", "deckcraft", "pdfcraft"].includes(WorkIq.editorFor(state.file?.name ?? "") ?? "") &&
        !state.allTools;
    /** presentations: the deck's themes for the rail's Design menu */
    let deckThemes: Array<string> = [];
    /** spreadsheets: the selection's address and totals for the docked bar */
    let gridRibbonFor = "";
    const insertImage = () => {
        const input = document.createElement("input");
        input.type = "file";
        input.accept = "image/png,image/jpeg,image/gif,image/webp";
        input.onchange = async () => {
            const file = input.files?.[0];
            if (!file) return;
            const b64 = await new Promise<string>((ok) => {
                const r = new FileReader();
                r.onload = () => ok(String(r.result).split(",")[1] ?? "");
                r.readAsDataURL(file);
            });
            exec("insert.picture", { data: b64, alt: file.name });
        };
        input.click();
    };
    const askLink = async () => {
        const url = await WorkIqDialog.ask({ title: $L.l2167, value: "https://" });
        if (url && url != "https://") exec("insert.link", { url });
    };
    /** what the toolbar shows: the selection's formatting (font, size, bold…), polled from the editor */
    const selPoll = window.setInterval(async () => {
        const f = state.file;
        if (document.hidden || !f || !canvasOn()) return;
        const app = WorkIq.editorFor(f.name);
        if (WorkIq.rank(f.role) < (app == "pdfcraft" ? 2 : 3)) return;
        const ed = (frame?.contentWindow as any)?.[app ?? ""];
        if (!ed?.execute) return;
        let fmt: any = null;
        if (app == "wordcraft") {
            const st: any = await ed.execute("format.state", {}).catch(() => null);
            const ui: any = await ed.uiInspect({}).catch(() => null);
            fmt = st && { ...st, zoom: Math.round((ui?.view?.zoom ?? 1) * 100) };
        } else if (app == "gridcraft") {
            const d: any = await ed.docInspect({}).catch(() => null);
            const cell = d?.activeCell;
            const c: any = cell ? await ed.request?.("cell.get", { cell }).catch(() => null) : null;
            fmt = { style: c?.style ?? {}, cell, range: d?.selection ?? cell };
        } else if (app == "pdfcraft") {
            const d: any = await ed.docInspect({}).catch(() => null);
            fmt = { page: Number(d?.active?.page ?? 1), tool: d?.quick_tool ?? null };
        } else if (app == "deckcraft") {
            const d: any = await ed.docInspect({}).catch(() => null);
            fmt = { slide: d?.selection?.slide ?? 0, shapes: (d?.selection?.shapes ?? []).length };
            if (!deckThemes.length)
                ed.execute("design.themes", {})
                    .then(
                        (r: any) =>
                            (deckThemes = (r?.themes ?? [])
                                .map((t: any) => t?.name ?? t)
                                .filter(Boolean)
                                .slice(0, 12)),
                    )
                    .catch(() => undefined);
        }
        if (JSON.stringify(fmt) != JSON.stringify(state.fmt)) ((state.fmt = fmt), m.redraw());
    }, 400);

    let markupHiddenFor = -1;
    let modeSyncedFor = -1;
    let zoomSetFor = -1;
    const nativeWatch = window.setInterval(async () => {
        const f = state.file;
        if (document.hidden || !f) return;
        const app = WorkIq.editorFor(f.name);
        const ed = (frame?.contentWindow as any)?.[app ?? ""];
        if (app == "pdfcraft" && ed?.docInspect) {
            const d: any = await ed.docInspect({}).catch(() => null);
            if (d && !!(d.hidden_interface?.toolbar || d.hidden_interface?.menubar) != canvasOn())
                await ed.execute("view.toggle_interface", {}).catch(() => undefined);
            return;
        }
        if (!ed?.uiInspect || (app != "wordcraft" && app != "deckcraft" && app != "gridcraft")) return;
        const ui: any = await ed.uiInspect({}).catch(() => null);
        if ((app == "gridcraft" || app == "deckcraft") && ed?.execute) {
            const want = `${state.frameKey}:${state.allTools}`;
            if (gridRibbonFor != want) {
                gridRibbonFor = want;
                await ed.execute("ui.hostRibbon", { on: state.allTools }).catch(() => undefined);
            }
        }
        // WorkIQ's surface: the editor in Focus (no ribbon); "All tools" brings the ribbon back
        if (app == "wordcraft" && ui?.view && !!ui.view.focusMode != canvasOn())
            await ed.execute("view.focus", {}).catch(() => undefined);
        if (app == "wordcraft" && ui?.view?.focusMode && zoomSetFor != state.frameKey) {
            zoomSetFor = state.frameKey;
            await ed.execute("view.zoom", { value: 100 }).catch(() => undefined);
        }
        // the comments are listed in the WorkIQ panel: the page shows the document without Word's balloons
        if (app == "wordcraft" && ui?.view && markupHiddenFor != state.frameKey) {
            markupHiddenFor = state.frameKey;
            if (ui.view.showMarkup) await ed.execute("review.showMarkup", {}).catch(() => undefined);
        }
        // the mode chip follows the file: a document saved with tracked changes on opens in Suggesting
        if (app == "wordcraft" && modeSyncedFor != state.frameKey && WorkIq.rank(f.role) >= 3) {
            modeSyncedFor = state.frameKey;
            const d: any = await ed.docInspect({}).catch(() => null);
            const tc = d?.trackChanges;
            const on = tc === true || !!(tc && typeof tc == "object" && (tc.on ?? tc.enabled ?? tc.tracking));
            if (on && state.mode == "editing") ((state.mode = "suggesting"), m.redraw());
            else if (!on && state.mode == "suggesting") ((state.mode = "editing"), m.redraw());
        }
        if (WorkIq.rank(f.role) < 2) return;
        if (app == "wordcraft" && ui?.view?.commentsPane) {
            await ed.execute("view.commentsPane", {}).catch(() => undefined);
            addComment();
        } else if (app == "deckcraft" && ui?.ui?.pane == "comments") {
            await ed.execute("view.pane", { pane: null }).catch(() => undefined);
            addComment();
        }
    }, 800);
    /** commenters (and everyone else who can comment): the Comments panel with a new comment started */
    const addComment = () => {
        state.panel = "comments";
        state.compose++;
        m.redraw();
    };
    const blockedNudge = () => {
        state.pulse = true;
        m.redraw();
        setTimeout(() => ((state.pulse = false), m.redraw()), 1600);
    };
    const sendRequest = () => {
        state.requestBusy = true;
        WorkIq.api
            .requestAccess(state.file!.id, state.requestRole, state.requestMessage)
            .then((r) => {
                $U.toast.open({
                    type: r.sent ? "success" : "warning",
                    message: r.sent ? $L.l4477 : r.reason || $L.l104,
                });
                if (r.sent) ((state.requesting = false), (state.requestMessage = ""), (state.requested = true));
            })
            .catch(() => undefined)
            .finally(() => ((state.requestBusy = false), m.redraw()));
    };

    const editor = () =>
        (frame?.contentWindow as any)?.[WorkIq.editorFor(state.file?.name ?? "") ?? ""] as
            undefined | { execute: (c: string, p?: unknown) => Promise<any> };
    /** the open spreadsheet, for its linked ranges (live data) */
    const linkCtx = (file: WorkIq.File, rank: number): LinkCtx => ({
        file,
        rank,
        editor: () => editor() as any,
        ready: () => !!editor() && state.save != "loading",
        win: () => frame?.contentWindow,
    });
    const exec = async (command: string, params?: unknown) => {
        try {
            const r = await editor()?.execute(command, params ?? {});
            if (command == "review.wordCount" && r)
                $U.toast.open({
                    type: "info",
                    message: `${$L.l2213}: ${r.words ?? r.wordCount ?? JSON.stringify(r).slice(0, 80)}`,
                });
        } catch (e: any) {
            const raw = String(e?.message ?? e);
            // the deck's emoji/symbol needs a text cursor: with none, the emoji goes in a new text box
            if (command == "insert.symbol" && /insertion point/i.test(raw) && (params as any)?.text)
                return exec("insert.textBox", { text: (params as any).text });
            $U.toast.open({ type: "info", message: friendlyError(raw) });
        }
    };
    /** the editors' own messages are written for scripts: say what to do instead */
    const friendlyError = (raw: string) =>
        /nothing selected|no selection|select (a|an|some)/i.test(raw)
            ? $L.l5008
            : /insertion point|cursor|caret/i.test(raw)
              ? $L.l5009
              : /not available right now/i.test(raw)
                ? $L.l5010
                : /invalid parameters/i.test(raw)
                  ? $L.l5011
                  : raw
                        .replace(/`[a-z]+\.[A-Za-z.]+`/g, "")
                        .replace(/\s+/g, " ")
                        .slice(0, 160);
    /**
     * A file still called "Untitled …" gets a real name once it has content (typed, or written by PulseIQ): a title
     * PulseIQ suggests from it (its own heading when that's a good one). Once per visit, and never over a name the
     * person chose.
     */
    let named = false;
    const autoName = async () => {
        const f = state.file;
        if (named || !f || WorkIq.rank(f.role) < 3 || !/^Untitled\b/i.test(f.name)) return;
        const ed = editor() as any;
        if (!ed?.docInspect) return;
        let text = "";
        try {
            const d = await ed.docInspect({});
            text = Array.isArray(d?.blocks)
                ? d.blocks.map((b: any) => b?.text ?? "").join("\n")
                : JSON.stringify(d ?? {});
        } catch {
            return;
        }
        // enough words to name it (a structure dump of an empty sheet or deck doesn't count)
        if (text.replace(/[{}\[\]":,0-9.\s_-]|null|true|false/gi, "").length < 40) return;
        named = true;
        try {
            const r: any = await $U.http.query({
                method: "POST",
                url: "/workiq/files/:id/title",
                params: { id: f.id },
                body: { text: text.slice(0, 6000) },
                background: true,
            } as any);
            const title = String(r?.title ?? r?.data?.title ?? "").trim();
            // a suggestion that is itself "Untitled …" keeps the default name (Untitled document / spreadsheet / presentation)
            if (!title || /^Untitled\b/i.test(title) || !/^Untitled\b/i.test(state.file?.name ?? "")) return;
            await WorkIq.api.patch(f.id, { name: title });
            await reload();
            $U.toast.open({ type: "success", message: `${$L.l3031} “${title}” · ${$L.l3032}` });
        } catch {
            named = false;
        }
    };
    const startRename = () => {
        const f = state.file;
        if (!f || WorkIq.rank(f.role) < 3) return;
        state.renameValue = f.name.replace(/\.[^.]+$/, "");
        state.renaming = true;
    };
    const saveBlob = (bytes: ArrayBuffer, name: string) => {
        const a = document.createElement("a");
        a.href = URL.createObjectURL(new Blob([bytes]));
        a.download = name;
        a.click();
        setTimeout(() => URL.revokeObjectURL(a.href), 2000);
    };
    const download = async (format: "original" | "pdf"): Promise<unknown> => {
        const f = state.file!;
        if (WorkIq.rank(f.role) < 2) return blockedNudge();
        if (format == "original") return saveBlob(await WorkIq.api.content(f.id), f.name);
        const which = WorkIq.editorFor(f.name);
        if ((which == "deckcraft" || which == "gridcraft") && state.downloadNext != "pdf") return downloadAs("pdf");
        // the editor exports a PDF; the next copy it hands over goes to the browser instead of WorkIQ
        state.downloadNext = "pdf";
        const base = f.name.replace(/\.[^.]+$/, "");
        const app = WorkIq.editorFor(f.name);
        await exec(
            app == "deckcraft" ? "file.export" : "file.exportPdf",
            app == "deckcraft" ? { path: `${base}.pdf`, format: "pdf" } : { path: `${base}.pdf` },
        );
    };
    /** File › Download in every format the editor can write */
    const downloadAs = async (ext: string): Promise<unknown> => {
        const f = state.file!;
        if (WorkIq.rank(f.role) < 2) return blockedNudge();
        const app = WorkIq.editorFor(f.name);
        const base = f.name.replace(/\.[^.]+$/, "");
        const own = (f.name.split(".").pop() ?? "").toLowerCase();
        if (ext == "tab-docx") {
            const name = state.tabs.find((t) => t.id == (state.tab ?? f.id))?.name ?? "Tab";
            return saveBlob(await WorkIq.api.content(state.tab ?? f.id), `${base} - ${name}.docx`);
        }
        if (ext == own && app == "wordcraft" && state.tabs.length > 1) {
            if (link && link.isDirty()) await link.saveNow();
            const bytes = await WorkIq.api.combined(f.id);
            return saveBlob(bytes, f.name);
        }
        if (ext == own) return saveBlob(await WorkIq.api.content(f.id), f.name);
        const ed: any = editor();
        try {
            if (app == "deckcraft") {
                const out = await deckExport(ed, ext, state.fmt?.slide ?? 0);
                if (out) return saveBlob(out.bytes.buffer as ArrayBuffer, `${base}.${out.ext}`);
            }
            if (app == "gridcraft" && ext == "pdf") {
                const r: any = await ed.execute("file.exportPdf", { sheets: "active", fitToPage: true });
                const bin = Uint8Array.from(atob(r?.base64 ?? ""), (c) => c.charCodeAt(0));
                return saveBlob(bin.buffer as ArrayBuffer, `${base}.pdf`);
            }
            if (app == "gridcraft" && ["csv", "tsv", "html", "json", "xlsx"].includes(ext)) {
                const r: any = await ed.execute("file.saveBytes", { format: ext });
                const bin = Uint8Array.from(atob(r?.base64 ?? r?.data ?? ""), (c) => c.charCodeAt(0));
                return saveBlob(bin.buffer as ArrayBuffer, `${base}.${ext}`);
            }
            state.downloadNext = ext;
            if (ext == "pdf") return await download("pdf");
            if (app == "deckcraft")
                return await exec("file.export", { path: `${base}.${ext == "jpeg" ? "jpg" : ext}`, format: ext });
            await exec("file.saveAs", { path: `${base}.${ext}` });
        } catch (e: any) {
            state.downloadNext = "";
            $U.toast.open({ type: "warning", message: String(e?.message ?? e).slice(0, 160) });
        }
    };
    const pickFile = (accept: string, then: (file: globalThis.File, b64: string) => unknown) => {
        const input = document.createElement("input");
        input.type = "file";
        input.accept = accept;
        input.onchange = async () => {
            const file = input.files?.[0];
            if (!file) return;
            const b64 = await new Promise<string>((ok) => {
                const r = new FileReader();
                r.onload = () => ok(String(r.result).split(",")[1] ?? "");
                r.readAsDataURL(file);
            });
            then(file, b64);
        };
        input.click();
    };
    const imageFor = (b64: string, name: string, mime: string) => {
        const app = WorkIq.editorFor(state.file?.name ?? "");
        if (app == "gridcraft") return exec("insert.picture", { base64: b64, mime, alt: name });
        if (app == "deckcraft") return exec("insert.picture", { data: b64, name });
        // the next insert must not replace this picture (an animated GIF, a video's still picture)
        return exec("insert.picture", { data: b64, alt: name }).then(() => {
            // say why it stands still, so it does not look broken
            if (mime == "image/gif" && !canDecodeGif())
                ($U.toast.open({ type: "info", message: $L.l12833 }), m.redraw());
            return WorkIqMedia.collapse(editor());
        });
    };
    const imageUrl = async () => {
        const url = await WorkIqDialog.ask({ title: $L.l4983, value: "https://" });
        if (!url || url == "https://") return;
        try {
            const res = await fetch(url);
            const blob = await res.blob();
            const b64 = await new Promise<string>((ok) => {
                const r = new FileReader();
                r.onload = () => ok(String(r.result).split(",")[1] ?? "");
                r.readAsDataURL(blob);
            });
            imageFor(b64, url.split("/").pop() ?? "image", blob.type || "image/png");
        } catch {
            $U.toast.open({ type: "warning", message: $L.l4984 });
        }
    };
    const importFile = () =>
        pickFile(".docx,.xlsx,.pptx,.pdf,.csv,.txt,.md,.odt,.rtf", async (file) => {
            const made: any = await WorkIq.api.upload([file], state.file?.parentId ?? null);
            const id = (Array.isArray(made) ? made[0] : made)?.id;
            if (id) m.route.set($V.routes.list.workiqfile, { id });
        });
    const emailCollaborators = async () => {
        const message = await WorkIqDialog.ask({
            title: $L.l4985,
            message: $L.l4986,
            value: "",
            multiline: true,
            ok: $L.l4470,
        });
        if (!message) return;
        const r: any = await $U.http
            .query({
                method: "POST",
                url: "/workiq/files/:id/email",
                params: { id: state.file!.id },
                body: { message },
            })
            .catch(() => null);
        if (r) $U.toast.open({ type: "success", message: $L.l4987.replace("%n%", String(r.sent ?? 0)) });
    };
    const nameVersion = async () => {
        const list: any = await $U.http
            .query<any>({ method: "GET", url: "/workiq/files/:id/versions", params: { id: tabFile()!.id } })
            .catch(() => null);
        const current = (list ?? []).find((v: any) => v.current) ?? (list ?? [])[0];
        if (!current) return;
        const note = await WorkIqDialog.ask({
            title: $L.l4988,
            value: current.note && current.note != "saved" ? current.note : "",
            ok: $L.l047,
        });
        if (note == null) return;
        await $U.http.query({
            method: "PATCH",
            url: "/workiq/files/:id/versions/:v",
            params: { id: tabFile()!.id, v: current.version },
            body: { note },
        });
        $U.toast.open({ type: "success", message: $L.l4989.replace("%n%", String(current.version)) });
    };
    const setMode = (mode: "editing" | "suggesting" | "viewing") => {
        const was = state.mode;
        if (was == mode) return;
        state.mode = mode;
        if (WorkIq.editorFor(state.file?.name ?? "") == "wordcraft" && (mode == "suggesting" || was == "suggesting"))
            exec("review.trackChanges", { value: mode == "suggesting" });
        // into or out of Viewing: the editor reopens read-only (or editable again)
        if (mode == "viewing" || was == "viewing")
            Promise.resolve(link && link.isDirty() ? link.saveNow() : undefined).then(
                () => (state.frameKey++, m.redraw()),
            );
        m.redraw();
    };
    /** Insert › Smart chips: a person (who gets an email), a WorkIQ file or a data product, as a link */
    const insertLink = (url: string, text: string) => {
        const app = WorkIq.editorFor(state.file?.name ?? "");
        if (app == "gridcraft") return exec("insert.link", { target: url, text });
        if (app == "deckcraft") return exec("insert.textBox", { text });
        // a space after the chip, so the next one (or typing) doesn't run into it
        return exec("insert.link", { url, text }).then(() => exec("text.insert", { text: " " }));
    };
    const mention = () =>
        $U.dialog.open(PickDialog, {
            title: $L.l4990,
            load: async (q: string) =>
                (await WorkIq.api.people(q)).map((p) => ({
                    label: p.name,
                    sub: p.email,
                    icon: "vp:i-[solar--user-linear]",
                    value: p,
                })),
            pick: async (p: any) => {
                await insertLink(`mailto:${p.email}`, `@${p.name}`);
                const r: any = await $U.http
                    .query({
                        method: "POST",
                        url: "/workiq/files/:id/mention",
                        params: { id: state.file!.id },
                        body: { userId: p.id },
                    })
                    .catch(() => null);
                if (r?.noAccess && WorkIq.rank(state.file?.role) >= 4) {
                    if (
                        await WorkIqDialog.confirm({
                            title: $L.l4991.replace("%name%", p.name),
                            message: $L.l4992,
                            ok: $L.l4532,
                        })
                    ) {
                        await WorkIq.api.share(state.file!.id, p.id, "commenter");
                        await $U.http
                            .query({
                                method: "POST",
                                url: "/workiq/files/:id/mention",
                                params: { id: state.file!.id },
                                body: { userId: p.id },
                            })
                            .catch(() => null);
                    }
                } else if (r?.noAccess) $U.toast.open({ type: "info", message: $L.l5012.replace("%name%", p.name) });
                else if (r?.emailed) $U.toast.open({ type: "success", message: $L.l4993.replace("%name%", p.name) });
            },
        } as any);
    /**
     * Insert › Video or audio in a Word document: a "Watch: name" link to the file in WorkIQ, and that link is the embed:
     * it is saved in the document, so the player shows again after a reload. A video also gets a still picture of its first
     * moment, so a Word export shows a poster next to the link. The video's bytes are never copied into the document, so
     * what plays follows the file's access. A file picked from WorkIQ adds no second copy to the file list.
     */
    const insertMedia = async (kind: "video" | "audio", file: { id: string; name: string }, caption: string) => {
        const f = state.file;
        if (!f) return "failed" as const;
        const doc = state.tab ?? f.id;
        const here = () => doc == (state.tab ?? f.id);
        // the still picture and the save check take seconds: say so, or people insert the same file twice
        notices.say({ type: "info", message: $L.l12830 }, true);
        m.redraw();
        // only a Word file keeps a link the players can be read back from
        const docx = /\.docx$/i.test(f.name);
        const still =
            kind == "video" && docx ? await WorkIqMedia.posterOf(`${WorkIqMedia.url(file.id)}?thumb=true`) : "";
        let pictured = false;
        const result = await WorkIqMedia.embed({
            insert: async () => {
                // the editor is called directly: a refusal must stop here, not become a toast and a player
                const ed = editor();
                if (!ed || !here()) throw new Error("The editor is not ready.");
                // selected text or a selected picture stays as it is: the embed goes after it
                await WorkIqMedia.collapse(ed);
                const done = await WorkIqMedia.insertInto(ed, {
                    kind,
                    name: file.name,
                    fileId: file.id,
                    poster: still,
                    caption,
                    origin: location.origin,
                    label: $L.l12818,
                });
                pictured = done.poster;
                await WorkIqMedia.collapse(ed);
            },
            save: () => link?.saveNow(),
            held: async () => !docx || (await WorkIq.api.media(doc)).some((x) => x.id == file.id),
            // the list comes from the saved document only: no player for a link that may not survive a reload
            show: () => (here() ? loadMedia() : undefined),
        });
        notices.done();
        // the caller says so: what became of the file differs between an upload and a file picked from WorkIQ
        if (result == "failed") return result;
        if (kind == "video" && docx && !pictured) notices.say({ type: "warning", message: $L.l12827 });
        if (result == "unsaved") notices.say({ type: "warning", message: $L.l12826 });
        m.redraw();
        return result;
    };
    // a toast alone doesn't redraw, and these come from a file input's own event: redraw, or nothing shows
    const notAdded = (message: string = $L.l12825) => {
        notices.done();
        notices.say({ type: "error", message });
        m.redraw();
    };
    /** An optional caption, saved in the link's own text. Null when cancelled: nothing is uploaded or inserted. */
    const askCaption = async (kind: "video" | "audio") => {
        const answer = await WorkIqDialog.ask({
            title: $L.l12824,
            message: kind == "video" ? $L.l12828 : $L.l12832,
            value: "",
            optional: true,
        });
        return answer == null ? null : answer.slice(0, 300);
    };
    /**
     * Insert › Video or audio › Upload. In a document the file goes into WorkIQ next to it, then is inserted like any
     * WorkIQ file; other apps (presentations) embed the media with the editor's own command.
     */
    const mediaUpload = (kind: "video" | "audio") => {
        const native = WorkIqMedia.nativeCommand(WorkIq.editorFor(state.file?.name ?? ""), kind);
        if (native) return pickFile(`${kind}/*`, (file, b64) => exec(native, { data: b64, name: file.name }));
        const input = document.createElement("input");
        input.type = "file";
        input.accept = WorkIqMedia.accept(kind);
        input.onchange = async () => {
            const file = input.files?.[0];
            if (!file) return;
            notices.clear();
            // a picker can be switched to "all files": nothing is uploaded that would never get a player
            if (!WorkIqMedia.insertable(file.name, kind)) return notAdded($L.l12831);
            const caption = await askCaption(kind);
            if (caption == null) return;
            try {
                const result = await WorkIqMedia.upload({
                    ready: () => !!editor(),
                    store: async () => {
                        const folder = await WorkIqMedia.uploadFolder(
                            state.file?.parentId,
                            async (id) => WorkIq.rank((await WorkIq.api.get(id)).role) >= 3,
                        );
                        // a large recording takes a while: say what is happening, and where it goes if not here
                        const elsewhere = !!state.file?.parentId && folder != state.file.parentId;
                        // where it goes stays readable; "adding" goes when the work ends
                        notices.say({ type: "info", message: elsewhere ? $L.l12837 : $L.l12830 }, !elsewhere);
                        m.redraw();
                        return (await WorkIq.api.upload([file], folder))[0];
                    },
                    insert: (f) => insertMedia(kind, f, caption),
                    // to the trash, not deleted for good: it can still be restored
                    discard: (f) => WorkIq.api.patch(f.id, { trashed: true }),
                });
                if (result == "not-ready" || result == "failed") notAdded();
                if (result == "left") notAdded($L.l12829);
            } catch (e: any) {
                notAdded(e?.message ?? $L.l104);
            }
        };
        input.click();
    };
    const mediaFromFiles = () =>
        $U.dialog.open(PickDialog, {
            title: $L.l12817,
            load: async (q: string) =>
                ((await WorkIq.api.list(q ? { q } : { view: "recent" }))?.items ?? [])
                    .filter(
                        (x: any) =>
                            x.kind != "folder" &&
                            (WorkIqMedia.insertable(x.name, "video") || WorkIqMedia.insertable(x.name, "audio")),
                    )
                    .map((x: any) => ({
                        label: x.name,
                        sub: x.location,
                        icon: "vp:i-[solar--videocamera-record-linear]",
                        value: x,
                    })),
            pick: async (x: any) => {
                notices.clear();
                const kind = WorkIqMedia.kind(x.name) as "video" | "audio";
                const caption = await askCaption(kind);
                if (caption != null && (await insertMedia(kind, x, caption)) == "failed") notAdded();
            },
        } as any);
    const fileChip = () =>
        $U.dialog.open(PickDialog, {
            title: $L.l4994,
            load: async (q: string) =>
                ((await WorkIq.api.list(q ? { q } : { view: "recent" }))?.items ?? [])
                    .filter((x: any) => x.kind != "folder" && x.id != state.file?.id)
                    .map((x: any) => ({
                        label: x.name,
                        sub: x.location,
                        icon: WorkIq.kindIcon[x.kind as keyof typeof WorkIq.kindIcon],
                        value: x,
                    })),
            pick: (x: any) => insertLink(`${location.origin}/workiq/file/${x.id}`, x.name),
        } as any);
    const dataChip = () =>
        $U.dialog.open(PickDialog, {
            title: $L.l4995,
            load: async (q: string) =>
                (
                    (await $U.http
                        .query<any>({
                            method: "GET",
                            url: `/workiq/data/products?q=${encodeURIComponent(q)}`,
                            background: true,
                        })
                        .catch(() => [])) ?? []
                ).map((p: any) => ({
                    label: p.name,
                    sub: p.department ?? p.kind ?? "",
                    icon: "vp:i-[solar--database-linear]",
                    value: p,
                })),
            pick: (p: any) => insertLink(`${location.origin}/products/${p.id}`, p.name),
        } as any);
    const label = () =>
        ({
            loading: $L.l1993,
            saved: $L.l1989,
            dirty: $L.l1991,
            saving: $L.l1990,
            error: `${$L.l1992}${state.saveError ? ": " + state.saveError : ""}`,
        })[state.save];
    const pulse = (text = "") => {
        state.panel = "ai";
        state.seed = { text, n: state.seed.n + 1 };
    };

    // ---- Slideshow (DeckCraft): WorkIQ owns full screen, DeckCraft runs the show and its presenter window ----
    let showPoll = 0;
    const deck = () => (frame?.contentWindow as any)?.deckcraft;
    const stopPresenting = () => {
        clearInterval(showPoll);
        if (!state.presenting) return;
        state.presenting = "";
        if (document.fullscreenElement) document.exitFullscreen().catch(() => undefined);
        m.redraw();
    };
    const present = async (mode: "current" | "start" | "presenter") => {
        const api = deck(),
            wrap = frame?.closest("[data-frame-wrap]") as HTMLElement | null;
        if (!api || !wrap) return;
        // Full screen must be asked for inside the click. Presenter view with a second screen: the show goes full
        // screen on the other screen (the projector) and the presenter window opens on this one. With one screen the
        // tab stays windowed, so the presenter window can sit beside it (a full-screen tab on its own desktop would
        // be hidden while the presenter looks at the notes, and a hidden show stops).
        if (mode != "presenter")
            wrap.requestFullscreen?.().catch(() => undefined); // refused: the deck still covers the page
        else
            try {
                const screens = await (window as any).getScreenDetails?.(),
                    here = screens?.currentScreen,
                    other =
                        screens?.screens?.find((s: any) => s !== here && !s.isPrimary) ??
                        screens?.screens?.find((s: any) => s !== here);
                if (other && here) {
                    // the presenter window goes on this screen, whichever screen the show is on
                    (frame?.contentWindow as any).__presenterScreen = {
                        left: here.availLeft,
                        top: here.availTop,
                        width: here.availWidth,
                        height: here.availHeight,
                    };
                    await wrap.requestFullscreen?.({ screen: other } as any);
                }
            } catch {
                /* no permission, or one screen: the tab stays windowed */
            }
        state.presenting = mode == "presenter" ? "presenter" : "full";
        let from = 0;
        if (mode != "start")
            try {
                from = (await api.docInspect())?.selection?.slide ?? 0;
            } catch {}
        await api.execute("show.presenter", { on: mode == "presenter" });
        await api.execute("show.start", { from });
        // keys (arrows, space, Esc) go to the show
        frame?.focus();
        frame?.contentWindow?.focus();
        (frame?.contentDocument?.querySelector("canvas") as HTMLElement | null)?.focus();
        if (mode == "presenter") $U.toast.open({ type: "info", message: $L.l2390 });
        clearInterval(showPoll);
        showPoll = window.setInterval(async () => {
            try {
                if (!(await deck()?.uiInspect())?.showing) stopPresenting();
            } catch {
                stopPresenting();
            }
        }, 800);
    };
    const onFullscreen = () => {
        // Leaving full screen (Esc) ends the show too.
        if (!document.fullscreenElement && state.presenting == "full") {
            deck()
                ?.execute("show.end", {})
                .catch(() => undefined);
            stopPresenting();
        }
    };
    document.addEventListener("fullscreenchange", onFullscreen);
    // Esc on the WorkIQ page itself (focus outside the deck) ends a show WorkIQ started.
    const onKey = (e: KeyboardEvent) => {
        if (e.key == "Escape" && state.presenting) {
            deck()
                ?.execute("show.end", {})
                .catch(() => undefined);
            stopPresenting();
        }
    };
    document.addEventListener("keydown", onKey);

    // which sheet is open changes inside the editor: a light poll keeps the "Interactive visuals" button in step
    const visualPoll = window.setInterval(async () => {
        if (document.hidden || !state.file || WorkIq.editorFor(state.file.name) != "gridcraft") return;
        const ed = editor();
        if (!ed) return;
        const v = await visualsHere(ed as any).catch(() => null);
        if (!v) return;
        const changed = v.here.length != state.visuals.length || v.all.length != state.visualsAll.length;
        state.visuals = v.here;
        state.visualsAll = v.all;
        if (changed) m.redraw();
    }, 2500);
    const openVisuals = (pick?: VisualSpec) =>
        $U.dialog.open(WorkIqVisualViewer, {
            editor: () => editor() as any,
            visuals: state.visualsAll.length ? state.visualsAll : state.visuals,
            pick: pick ?? state.visuals[0],
        } as any);

    /** the tool rail for the file type (editors and owners) */
    const HL: Record<string, string> = {
        FFFF00: "yellow",
        "00FF00": "brightGreen",
        "00FFFF": "turquoise",
        FF00FF: "pink",
        "0000FF": "blue",
        FF0000: "red",
        "000080": "darkBlue",
        "008080": "teal",
        "008000": "green",
        "800080": "violet",
        "800000": "darkRed",
        "808000": "darkYellow",
        "808080": "darkGray",
        C0C0C0: "lightGray",
        "000000": "black",
    };
    const zoomItem = (app: string | null, value: number | null): TbItem => ({
        kind: "select",
        id: "zoom",
        label: $L.l4619,
        width: "5.4rem",
        value: value ? String(value) : "100",
        options: [
            ...(value && !ZOOMS.includes(String(value)) ? [{ label: `${value}%`, value: String(value) }] : []),
            ...ZOOMS.map((z) => ({ label: `${z}%`, value: z })),
            { label: $L.l4620, value: "fit" },
        ],
        pick: (v) =>
            app == "wordcraft"
                ? exec("view.zoom", { value: v == "fit" ? "pageWidth" : Number(v) })
                : app == "deckcraft" && v == "fit"
                  ? exec("view.fit")
                  : exec("view.zoom", { percent: v == "fit" ? 100 : Number(v) }),
    });
    const printItem: TbItem = {
        kind: "button",
        id: "print",
        label: $L.l2143,
        icon: "vp:i-[solar--printer-linear]",
        run: () => exec("file.print"),
    };
    const undoRedo: Array<TbItem> = [
        {
            kind: "button",
            id: "undo",
            label: $L.l4621,
            icon: "vp:i-[solar--undo-left-linear]",
            run: () => exec("edit.undo"),
        },
        {
            kind: "button",
            id: "redo",
            label: $L.l4622,
            icon: "vp:i-[solar--undo-right-linear]",
            run: () => exec("edit.redo"),
        },
    ];
    const commentItem: TbItem = {
        kind: "button",
        id: "comment",
        label: $L.l4497,
        icon: "vp:i-[solar--chat-square-like-linear]",
        run: addComment,
    };
    const fontOptions = (current?: string | null) =>
        [...new Set([...(current ? [current] : []), ...FONTS])].map((n) => ({
            label: n,
            value: n,
            style: `font-family:'${n}'`,
        }));
    const pickImage = (then: (b64: string, name: string) => unknown) => {
        const input = document.createElement("input");
        input.type = "file";
        input.accept = "image/png,image/jpeg,image/gif,image/webp";
        input.onchange = async () => {
            const file = input.files?.[0];
            if (!file) return;
            const b64 = await new Promise<string>((ok) => {
                const r = new FileReader();
                r.onload = () => ok(String(r.result).split(",")[1] ?? "");
                r.readAsDataURL(file);
            });
            then(b64, file.name);
        };
        input.click();
    };
    /** Google Docs' toolbar */
    const docToolbar = (fmt: any): Array<TbItem> => [
        ...undoRedo,
        printItem,
        {
            kind: "button",
            id: "spell",
            label: $L.l5000,
            icon: "vp:i-[solar--text-field-focus-linear]",
            run: () => exec("review.spelling"),
        },
        {
            kind: "button",
            id: "paint",
            label: $L.l4623,
            icon: "vp:i-[solar--paint-roller-linear]",
            run: () => exec("edit.formatPainter"),
        },
        zoomItem("wordcraft", fmt?.zoom ?? null),
        "|",
        {
            kind: "select",
            id: "style",
            label: $L.l4549,
            width: "7.5rem",
            value: ((st: string) =>
                ["Title", "Subtitle", "Heading1", "Heading2", "Heading3"].includes(st) ? st : "Normal")(
                String(fmt?.style ?? "").replace(/\s+/g, ""),
            ),
            options: [
                { label: $L.l4554, value: "Normal" },
                { label: $L.l4550, value: "Title", style: "font-size:1.35rem" },
                { label: $L.l4624, value: "Subtitle", style: "font-size:1.05rem;color:#666" },
                { label: $L.l4551, value: "Heading1", style: "font-size:1.25rem" },
                { label: $L.l4552, value: "Heading2", style: "font-size:1.1rem" },
                { label: $L.l4553, value: "Heading3", style: "font-size:1rem;font-weight:600" },
            ],
            pick: (v) =>
                v == "Normal"
                    ? exec("para.normal")
                    : v.startsWith("Heading")
                      ? exec(`para.heading${v.slice(-1)}`)
                      : exec("para.style", { style: v }),
        },
        "|",
        {
            kind: "select",
            id: "font",
            label: $L.l4625,
            width: "7.5rem",
            value: fmt?.font ?? "Calibri",
            options: fontOptions(fmt?.font),
            pick: (v) => exec("format.font", { name: v }),
        },
        "|",
        {
            kind: "size",
            id: "size",
            label: $L.l4626,
            value: fmt?.size ?? null,
            set: (n) => exec("format.size", { size: n }),
        },
        "|",
        {
            kind: "button",
            id: "b",
            label: $L.l4564,
            text: "B",
            cls: "vp:font-bold",
            active: !!fmt?.bold,
            run: () => exec("format.bold"),
        },
        {
            kind: "button",
            id: "i",
            label: $L.l4565,
            text: "I",
            cls: "vp:italic vp:font-serif",
            active: !!fmt?.italic,
            run: () => exec("format.italic"),
        },
        {
            kind: "button",
            id: "u",
            label: $L.l4566,
            text: "U",
            cls: "vp:underline",
            active: !!fmt?.underline && fmt.underline != "none",
            run: () => exec("format.underline"),
        },
        {
            kind: "color",
            id: "color",
            label: $L.l4627,
            text: "A",
            swatch: fmt?.color && fmt.color != "auto" ? fmt.color : "000000",
            colors: PALETTE,
            pick: (c) => exec("format.color", { color: c ?? "auto" }),
        },
        {
            kind: "color",
            id: "hl",
            label: $L.l4567,
            icon: "vp:i-[solar--pen-2-linear]",
            swatch: Object.entries(HL).find(([, n]) => n == fmt?.highlight)?.[0] ?? null,
            colors: Object.keys(HL),
            pick: (c) => exec("format.highlight", { color: c ? HL[c] : "none" }),
        },
        "|",
        { kind: "button", id: "link", label: $L.l2167, icon: "vp:i-[solar--link-linear]", run: askLink },
        commentItem,
        { kind: "button", id: "image", label: $L.l4558, icon: "vp:i-[solar--gallery-linear]", run: insertImage },
        "|",
        {
            kind: "menu",
            id: "align",
            label: $L.l4628,
            icon: "vp:i-[solar--align-left-linear]",
            items: [
                { label: $L.l4629, icon: "vp:i-[solar--align-left-linear]", run: () => exec("para.alignLeft") },
                {
                    label: $L.l4611,
                    icon: "vp:i-[solar--align-horizontal-center-linear]",
                    run: () => exec("para.alignCenter"),
                },
                { label: $L.l4630, icon: "vp:i-[solar--align-right-linear]", run: () => exec("para.alignRight") },
                { label: $L.l4631, icon: "vp:i-[solar--hamburger-menu-linear]", run: () => exec("para.justify") },
            ],
        },
        {
            kind: "menu",
            id: "spacing",
            label: $L.l4632,
            icon: "vp:i-[solar--sort-vertical-linear]",
            items: [
                { label: $L.l4633, run: () => exec("para.single") },
                { label: "1.15", run: () => exec("para.lineSpacing", { value: 1.15 }) },
                { label: "1.5", run: () => exec("para.oneAndHalf") },
                { label: $L.l4634, run: () => exec("para.double") },
            ],
        },
        {
            kind: "button",
            id: "checklist",
            label: $L.l5001,
            icon: "vp:i-[solar--checklist-minimalistic-linear]",
            run: () => exec("para.bullets", { kind: "☐" }),
        },
        {
            kind: "button",
            id: "bullets",
            label: $L.l4555,
            icon: "vp:i-[solar--list-linear]",
            run: () => exec("para.bullets"),
        },
        {
            kind: "menu",
            id: "bulletStyles",
            label: $L.l5002,
            text: "",
            items: ["•", "○", "■", "➢", "✓", "–"].map((c) => ({
                label: `${c}  ${c}  ${c}`,
                run: () => exec("para.bullets", { kind: c == "•" ? "bullet" : c }),
            })),
        },
        {
            kind: "button",
            id: "numbers",
            label: $L.l4556,
            icon: "vp:i-[solar--list-arrow-down-linear]",
            run: () => exec("para.numbering"),
        },
        {
            kind: "menu",
            id: "numberStyles",
            label: $L.l5003,
            text: "",
            items: (
                [
                    ["1. 2. 3.", "numbered"],
                    ["1) 2) 3)", "numberedParen"],
                    ["A. B. C.", "upperLetter"],
                    ["a. b. c.", "lowerLetter"],
                    ["i. ii. iii.", "lowerRoman"],
                ] as Array<[string, string]>
            ).map(([label, kind]) => ({ label, run: () => exec("para.numbering", { kind }) })),
        },
        {
            kind: "button",
            id: "outdent",
            label: $L.l4635,
            icon: "vp:i-[solar--alt-arrow-left-linear]",
            run: () => exec("para.outdent"),
        },
        {
            kind: "button",
            id: "indent",
            label: $L.l4636,
            icon: "vp:i-[solar--alt-arrow-right-linear]",
            run: () => exec("para.indent"),
        },
        {
            kind: "button",
            id: "clear",
            label: $L.l4637,
            icon: "vp:i-[solar--eraser-linear]",
            run: () => exec("format.clear"),
        },
    ];
    /** Google Sheets' toolbar */
    const sheetToolbar = (fmt: any): Array<TbItem> => {
        const st = fmt?.style ?? {};
        const font = st.font ?? st.fontName;
        const fontName: string | undefined = typeof font == "object" ? font?.name : font;
        const size: number | null = (typeof font == "object" ? font?.size : null) ?? st.size ?? st.fontSize ?? null;
        const bold = !!(st.bold ?? (typeof font == "object" && font?.bold));
        const italic = !!(st.italic ?? (typeof font == "object" && font?.italic));
        const strike = !!(typeof font == "object" && font?.strike);
        const rgb = (c: any) =>
            typeof c?.Rgb == "number"
                ? (c.Rgb & 0xffffff).toString(16).padStart(6, "0").toUpperCase()
                : typeof c == "string" && /^[0-9a-f]{6,8}$/i.test(c)
                  ? c.slice(-6)
                  : null;
        const textColor = rgb(typeof font == "object" ? font?.color : null) ?? "000000";
        const fillColor = st.fill?.pattern && st.fill.pattern != "None" ? rgb(st.fill?.fg) : null;
        return [
            ...undoRedo,
            printItem,
            {
                kind: "button",
                id: "paint",
                label: $L.l4623,
                icon: "vp:i-[solar--paint-roller-linear]",
                run: () => exec("edit.formatPainter"),
            },
            zoomItem("gridcraft", null),
            "|",
            {
                kind: "button",
                id: "cur",
                label: $L.l4587,
                text: "$",
                run: () => exec("home.numberFormat", { format: "Currency" }),
            },
            {
                kind: "button",
                id: "pct",
                label: $L.l4588,
                text: "%",
                run: () => exec("home.numberFormat", { format: "Percentage" }),
            },
            { kind: "button", id: "dec", label: $L.l4589, text: ".0", run: () => exec("home.decreaseDecimal") },
            { kind: "button", id: "inc", label: $L.l4590, text: ".00", run: () => exec("home.increaseDecimal") },
            {
                kind: "menu",
                id: "numfmt",
                label: $L.l4638,
                text: "123",
                items: [
                    "General",
                    "Number",
                    "Currency",
                    "Accounting",
                    "Percentage",
                    "Scientific",
                    "Short Date",
                    "Long Date",
                    "Time",
                    "Text",
                ].map((x) => ({
                    label: x,
                    run: () => exec("home.numberFormat", { format: x }),
                })),
            },
            "|",
            {
                kind: "select",
                id: "font",
                label: $L.l4625,
                width: "7rem",
                value: fontName ?? "Calibri",
                options: fontOptions(fontName),
                pick: (v) => exec("home.fontName", { name: v }),
            },
            "|",
            {
                kind: "size",
                id: "size",
                label: $L.l4626,
                value: size ?? 11,
                set: (n) => exec("home.fontSize", { size: n }),
            },
            "|",
            {
                kind: "button",
                id: "b",
                label: $L.l4564,
                text: "B",
                cls: "vp:font-bold",
                active: bold,
                run: () => exec("home.bold"),
            },
            {
                kind: "button",
                id: "i",
                label: $L.l4565,
                text: "I",
                cls: "vp:italic vp:font-serif",
                active: italic,
                run: () => exec("home.italic"),
            },
            {
                kind: "button",
                id: "s",
                label: $L.l4639,
                text: "S",
                cls: "vp:line-through",
                active: strike,
                run: () => exec("home.strikethrough"),
            },
            {
                kind: "color",
                id: "color",
                label: $L.l4627,
                text: "A",
                swatch: textColor,
                colors: PALETTE,
                pick: (c) => exec("home.fontColor", { color: c ? `#${c}` : "auto" }),
            },
            "|",
            {
                kind: "color",
                id: "fill",
                label: $L.l4591,
                icon: "vp:i-[solar--paint-roller-linear]",
                swatch: fillColor,
                colors: PALETTE,
                pick: (c) => exec("home.fillColor", { color: c ? `#${c}` : "none" }),
            },
            {
                kind: "menu",
                id: "borders",
                label: $L.l4640,
                icon: "vp:i-[solar--widget-4-linear]",
                items: [
                    { label: $L.l4641, run: () => exec("home.borders", { preset: "all" }) },
                    { label: $L.l4642, run: () => exec("home.borders", { preset: "outside" }) },
                    { label: $L.l4643, run: () => exec("home.borders", { preset: "bottom" }) },
                    { label: $L.l4644, run: () => exec("home.borders", { preset: "none" }) },
                ],
            },
            {
                kind: "button",
                id: "merge",
                label: $L.l4645,
                icon: "vp:i-[solar--maximize-square-minimalistic-linear]",
                run: () => exec("home.mergeCenter"),
            },
            "|",
            {
                kind: "menu",
                id: "halign",
                label: $L.l4628,
                icon: "vp:i-[solar--align-left-linear]",
                items: [
                    { label: $L.l4629, icon: "vp:i-[solar--align-left-linear]", run: () => exec("home.alignLeft") },
                    {
                        label: $L.l4611,
                        icon: "vp:i-[solar--align-horizontal-center-linear]",
                        run: () => exec("home.alignCenter"),
                    },
                    { label: $L.l4630, icon: "vp:i-[solar--align-right-linear]", run: () => exec("home.alignRight") },
                ],
            },
            {
                kind: "menu",
                id: "valign",
                label: $L.l4646,
                icon: "vp:i-[solar--align-vertical-center-linear]",
                items: [
                    { label: $L.l4647, run: () => exec("home.alignTop") },
                    { label: $L.l4648, run: () => exec("home.alignMiddle") },
                    { label: $L.l4649, run: () => exec("home.alignBottom") },
                ],
            },
            {
                kind: "button",
                id: "wrap",
                label: $L.l4650,
                icon: "vp:i-[solar--text-field-linear]",
                run: () => exec("home.wrapText"),
            },
            {
                kind: "menu",
                id: "rotate",
                label: $L.l4651,
                icon: "vp:i-[solar--restart-linear]",
                items: [
                    { label: $L.l4652, run: () => exec("home.orientation", { angle: 0 }) },
                    { label: $L.l4653, run: () => exec("home.orientation", { angle: 45 }) },
                    { label: $L.l4654, run: () => exec("home.orientation", { angle: -45 }) },
                    { label: $L.l4655, run: () => exec("home.orientation", { angle: "vertical" }) },
                ],
            },
            "|",
            {
                kind: "button",
                id: "link",
                label: $L.l2167,
                icon: "vp:i-[solar--link-linear]",
                run: async () => {
                    const url = await WorkIqDialog.ask({ title: $L.l2167, value: "https://" });
                    if (url && url != "https://") exec("insert.link", { target: url });
                },
            },
            commentItem,
            {
                kind: "button",
                id: "chart",
                label: $L.l4584,
                icon: "vp:i-[solar--chart-2-linear]",
                run: () => $U.dialog.open(WorkIqChartGallery, { editor: () => editor() as any } as any),
            },
            {
                kind: "button",
                id: "filter",
                label: $L.l4579,
                icon: "vp:i-[solar--filter-linear]",
                run: () => exec("data.filter"),
            },
            {
                kind: "menu",
                id: "fx",
                label: $L.l4577,
                text: "Σ",
                items: [
                    ...["SUM", "AVERAGE", "COUNT", "MAX", "MIN"].map((fn) => ({
                        label: fn,
                        run: () => exec("formulas.autoSum", { function: fn }),
                    })),
                    { label: $L.l4578, run: () => exec("formulas.insertFunction") },
                ],
            },
        ];
    };
    /** Google Slides' toolbar: object tools, then text tools when something is selected, else slide tools */
    const slideToolbar = (fmt: any): Array<TbItem> => [
        {
            kind: "menu",
            id: "new",
            label: $L.l4596,
            icon: "vp:i-[solar--add-square-linear]",
            items: [
                { label: $L.l4597, run: () => exec("slide.new", { layout: "titleAndContent" }) },
                { label: $L.l4598, run: () => exec("slide.new", { layout: "title" }) },
                { label: $L.l4599, run: () => exec("slide.new", { layout: "sectionHeader" }) },
                { label: $L.l4600, run: () => exec("slide.new", { layout: "twoContent" }) },
                { label: $L.l4601, run: () => exec("slide.duplicate") },
            ],
        },
        ...undoRedo,
        printItem,
        {
            kind: "button",
            id: "paint",
            label: $L.l4623,
            icon: "vp:i-[solar--paint-roller-linear]",
            run: () => exec("format.painter"),
        },
        zoomItem("deckcraft", null),
        "|",
        {
            kind: "button",
            id: "text",
            label: $L.l4602,
            icon: "vp:i-[solar--text-square-linear]",
            run: () => exec("insert.textBox", { text: $L.l4603 }),
        },
        {
            kind: "button",
            id: "image",
            label: $L.l4558,
            icon: "vp:i-[solar--gallery-linear]",
            run: () => pickImage((data, name) => exec("insert.picture", { data, name })),
        },
        {
            kind: "button",
            id: "table",
            label: $L.l4557,
            icon: "vp:i-[solar--widget-4-linear]",
            run: () => exec("insert.table", { rows: 3, cols: 3 }),
        },
        {
            kind: "menu",
            id: "shape",
            label: $L.l4669,
            icon: "vp:i-[solar--figma-linear]",
            items: (
                [
                    [$L.l4670, "rect", "vp:i-[solar--stop-linear]"],
                    [$L.l4671, "roundRect", "vp:i-[solar--widget-linear]"],
                    [$L.l4672, "ellipse", "vp:i-[solar--record-linear]"],
                    [$L.l4673, "triangle", "vp:i-[solar--play-linear]"],
                    [$L.l4674, "rightArrow", "vp:i-[solar--arrow-right-linear]"],
                    [$L.l4675, "star5", "vp:i-[solar--star-linear]"],
                ] as Array<[string, string, string]>
            ).map(([label, preset, icon]) => ({ label, icon, run: () => exec("shape.insert", { preset }) })),
        },
        {
            kind: "menu",
            id: "line",
            label: $L.l5004,
            icon: "vp:i-[solar--pen-linear]",
            items: (
                [
                    [$L.l5004, "line"],
                    [$L.l4674, "straightConnector1"],
                    [$L.l5005, "bentConnector3"],
                    [$L.l5006, "curvedConnector3"],
                ] as Array<[string, string]>
            ).map(([label, preset]) => ({ label, run: () => exec("shape.insert", { preset }) })),
        },
        {
            kind: "color",
            id: "background",
            label: $L.l5007,
            icon: "vp:i-[solar--palette-linear]",
            swatch: null,
            colors: PALETTE,
            pick: (c) => exec("design.background", c ? { color: `#${c}` } : { reset: true }),
        },
        commentItem,
        "|",
        ...(fmt?.shapes
            ? ([
                  {
                      kind: "select",
                      id: "font",
                      label: $L.l4625,
                      width: "7rem",
                      value: "Calibri",
                      options: fontOptions(null),
                      pick: (v) => exec("format.font", { family: v }),
                  },
                  {
                      kind: "button",
                      id: "shrink",
                      label: $L.l4610,
                      icon: "vp:i-[solar--minus-square-linear]",
                      run: () => exec("format.shrink"),
                  },
                  {
                      kind: "button",
                      id: "grow",
                      label: $L.l4609,
                      icon: "vp:i-[solar--add-square-linear]",
                      run: () => exec("format.grow"),
                  },
                  "|",
                  {
                      kind: "button",
                      id: "b",
                      label: $L.l4564,
                      text: "B",
                      cls: "vp:font-bold",
                      run: () => exec("format.bold"),
                  },
                  {
                      kind: "button",
                      id: "i",
                      label: $L.l4565,
                      text: "I",
                      cls: "vp:italic vp:font-serif",
                      run: () => exec("format.italic"),
                  },
                  {
                      kind: "button",
                      id: "u",
                      label: $L.l4566,
                      text: "U",
                      cls: "vp:underline",
                      run: () => exec("format.underline"),
                  },
                  {
                      kind: "color",
                      id: "color",
                      label: $L.l4627,
                      text: "A",
                      swatch: "000000",
                      colors: PALETTE,
                      pick: (c) => exec("format.color", { color: c ? `#${c}` : "tx1" }),
                  },
                  "|",
                  {
                      kind: "menu",
                      id: "align",
                      label: $L.l4628,
                      icon: "vp:i-[solar--align-left-linear]",
                      items: [
                          { label: $L.l4629, run: () => exec("format.alignLeft") },
                          { label: $L.l4611, run: () => exec("format.alignCenter") },
                          { label: $L.l4630, run: () => exec("format.alignRight") },
                      ],
                  },
              ] as Array<TbItem>)
            : ([
                  {
                      kind: "menu",
                      id: "layout",
                      label: $L.l4656,
                      text: $L.l4656,
                      items: [
                          { label: $L.l4597, run: () => exec("slide.layout", { layout: "titleAndContent" }) },
                          { label: $L.l4598, run: () => exec("slide.layout", { layout: "title" }) },
                          { label: $L.l4599, run: () => exec("slide.layout", { layout: "sectionHeader" }) },
                          { label: $L.l4600, run: () => exec("slide.layout", { layout: "twoContent" }) },
                      ],
                  },
                  {
                      kind: "menu",
                      id: "theme",
                      label: $L.l4606,
                      text: $L.l4606,
                      items: [
                          ...[0, 1, 2, 3].map((i) => ({
                              label: $L.l4605.replace("%n%", String(i + 1)),
                              run: () => exec("design.variant", { index: i }),
                          })),
                          ...deckThemes.map((name) => ({ label: name, run: () => exec("design.theme", { name }) })),
                      ],
                  },
                  {
                      kind: "menu",
                      id: "transition",
                      label: $L.l4657,
                      text: $L.l4657,
                      items: ["none", "fade", "push", "wipe", "split", "reveal", "morph"].map((k) => ({
                          label: k == "none" ? $L.l4618 : k[0]!.toUpperCase() + k.slice(1),
                          run: () => exec("transition.set", { kind: k }),
                      })),
                  },
              ] as Array<TbItem>)),
    ];
    /** PDFs: Drive-like reading controls plus the annotation tools (how a PDF is commented on) */
    const pdfToolbar = (fmt: any): Array<TbItem> => {
        const page = Number(fmt?.page ?? 1);
        const go = (n: number) =>
            (
                (frame?.contentWindow as any)?.pdfcraft?.request?.("ui.set", {
                    key: "page",
                    value: Math.max(1, n),
                }) as Promise<unknown>
            )?.catch?.(() => undefined);
        const tool = (id: string, label: string, icon: string): TbItem => ({
            kind: "button",
            id,
            label,
            icon,
            active: fmt?.tool == id,
            run: () => exec(`comment.${id}`),
        });
        return [
            ...undoRedo,
            {
                kind: "select",
                id: "zoom",
                label: $L.l4619,
                width: "7rem",
                value: "width",
                options: [
                    { label: $L.l4693, value: "width" },
                    { label: $L.l4694, value: "page" },
                ],
                pick: (v) => exec(v == "page" ? "view.fit_one_page" : "view.fit_width_scrolling"),
            },
            "|",
            {
                kind: "button",
                id: "prev",
                label: $L.l4695,
                icon: "vp:i-[solar--alt-arrow-up-linear]",
                disabled: page <= 1,
                run: () => go(page - 1),
            },
            {
                kind: "button",
                id: "page",
                label: $L.l4543.replace("%n%", String(page)),
                text: String(page),
                run: () => undefined,
            },
            {
                kind: "button",
                id: "next",
                label: $L.l4696,
                icon: "vp:i-[solar--alt-arrow-down-linear]",
                run: () => go(page + 1),
            },
            "|",
            tool("highlight", $L.l4567, "vp:i-[solar--pen-2-linear]"),
            tool("underline", $L.l4566, "vp:i-[solar--text-underline-linear]"),
            tool("strikeout", $L.l4639, "vp:i-[solar--text-cross-linear]"),
            tool("freetext", $L.l4602, "vp:i-[solar--text-square-linear]"),
            tool("ink", $L.l4697, "vp:i-[solar--pen-linear]"),
            tool("note", $L.l4698, "vp:i-[solar--notes-linear]"),
            tool("eraser", $L.l4699, "vp:i-[solar--eraser-linear]"),
            "|",
            commentItem,
        ];
    };
    const toolbarFor = (app: string | null, rank: number, fmt: any): Array<TbItem> =>
        app == "pdfcraft" && rank >= 2
            ? pdfToolbar(fmt)
            : rank < 3
              ? rank >= 2
                  ? [printItem, zoomItem(app, null), "|", commentItem]
                  : [zoomItem(app, null)]
              : app == "gridcraft"
                ? sheetToolbar(fmt)
                : app == "deckcraft"
                  ? slideToolbar(fmt)
                  : docToolbar(fmt);
    /** the file the editor shows: the open tab's, else the document's */
    const tabFile = () =>
        state.file && state.tab && state.tab != state.file.id ? { ...state.file, id: state.tab } : state.file;
    const openTab = async (tabId: string, heading?: string) => {
        const f = state.file;
        if (!f) return;
        const next = tabId == f.id ? null : tabId;
        if (next != state.tab) {
            if (link && link.isDirty()) await link.saveNow();
            state.tab = next;
            // the address follows the tab (a reload or a shared link opens it), without reopening the page
            const url = new URL(location.href);
            next ? url.searchParams.set("tab", next) : url.searchParams.delete("tab");
            url.searchParams.delete("comment");
            history.replaceState(history.state, "", url);
            state.frameKey++;
            state.media = [];
            void loadMedia();
            m.redraw();
        }
        if (heading) jumpToHeading(() => (frame?.contentWindow as any)?.wordcraft, heading);
    };
    const toggleTabs = () => {
        state.tabsOpen = !state.tabsOpen;
        try {
            localStorage.setItem("workiq.docTabs", state.tabsOpen ? "1" : "0");
        } catch {
            /* private window */
        }
    };
    const googleActions = (rank: number, canSwitch: boolean) => ({
        toggleTabs,
        tabsOpen: state.tabsOpen,
        tabCount: state.tabs.length,
        canSwitch,
        run: exec,
        ask: (title: string, value?: string, multiline?: boolean) =>
            WorkIqDialog.ask({ title, value: value ?? "", multiline, ok: "OK" }),
        rank,
        canDownload: rank >= 2,
        canCreate: WorkIq.can("workiqFileCreate"),
        download: downloadAs,
        importFile,
        emailCollaborators,
        nameVersion,
        versions: () => setPanel("versions"),
        share: () => $U.dialog.open(WorkIqShare, { entity: state.file!, callback: reload }),
        searchMenus: () => (document.querySelector("[data-cmdbox] input") as HTMLInputElement | null)?.focus(),
        mode: state.mode,
        setMode,
        image: () =>
            pickFile("image/png,image/jpeg,image/gif,image/webp", (file, b64) => imageFor(b64, file.name, file.type)),
        imageUrl,
        media: mediaUpload,
        mediaFromFiles,
        mention,
        fileChip,
        dataChip,
        activeCell: () => state.fmt?.cell ?? null,
        pulse,
        pulseBar: () => setPanel("ai"),
        present: () => present("start"),
        themes: () => deckThemes,
        shortcuts: () => $U.toast.open({ type: "info", message: $L.l2233 }),
        comments: () => setPanel("comments"),
    });
    /** Insert › Drawing asks the drawings panel to open its picker, once */
    let insertAsked = false;
    const takeInsert = () => {
        const asked = insertAsked;
        insertAsked = false;
        return asked;
    };
    /** what's typed is stored before the server changes the document */
    const saveFirst = async () => (link ? storeFirst(link, () => state.save) : true);
    return {
        onremove: () => {
            gifs.stop();
            link?.disconnect();
            clearInterval(showPoll);
            clearInterval(visualPoll);
            clearInterval(roleWatch);
            clearInterval(nativeWatch);
            clearInterval(selPoll);
            document.removeEventListener("fullscreenchange", onFullscreen);
            document.removeEventListener("keydown", onKey);
        },
        view: () => {
            const f = state.file,
                app = f ? WorkIq.editorFor(f.name) : null,
                rank = WorkIq.rank(f?.role),
                // Viewing mode: an editor sees the reader's menus (View › Mode still switches back)
                menuRank = state.mode == "viewing" ? Math.min(rank, 2) : rank;
            const menus =
                f && app
                    ? googleMenus(
                          app,
                          googleActions(menuRank, rank >= 3),
                          editorMenus(app, {
                              run: exec,
                              ask: (q, d, multiline) =>
                                  WorkIqDialog.ask({ title: q, value: d ?? "", multiline, ok: "OK" }),
                              newFile: async (kind, template) => {
                                  if (template)
                                      return $U.dialog.open(WorkIqTemplatePicker, {
                                          kind,
                                          pick: async (t: string | null) =>
                                              m.route.set($V.routes.list.workiqfile, {
                                                  id: (await WorkIq.api.newFile(kind, null, t)).id,
                                              }),
                                      });
                                  const x = await WorkIq.api.newFile(kind, null);
                                  window.open(`/workiq/file/${x.id}`, "_blank");
                              },
                              openDrive: () =>
                                  m.route.set($V.routes.list.workiq, f.parentId ? { folder: f.parentId } : {}),
                              copy: async () => {
                                  const x = await WorkIq.api.duplicate(f.id);
                                  $U.toast.open({ type: "success", message: `${$L.l2037}: ${x.name}` });
                              },
                              share: () => $U.dialog.open(WorkIqShare, { entity: f, callback: reload }),
                              copyLink: async () => {
                                  await navigator.clipboard
                                      .writeText(
                                          f.publicToken
                                              ? WorkIq.publicUrl(f.publicToken)
                                              : location.href.split("?")[0]!,
                                      )
                                      .catch(() => undefined);
                                  $U.toast.open({ type: "success", message: $L.l2001 });
                              },
                              download,
                              rename: startRename,
                              move: () => $U.dialog.open(WorkIqMove, { files: [f], callback: reload }),
                              trash: async () => {
                                  await WorkIq.api.patch(f.id, { trashed: true });
                                  m.route.set($V.routes.list.workiq, f.parentId ? { folder: f.parentId } : {});
                              },
                              saveToDatabase: () =>
                                  saveSheetToDatabase(
                                      f.id,
                                      () => editor() as any,
                                      async () => {
                                          // the server reads the stored file: the latest edits first
                                          if (link?.isDirty()) {
                                              await link.saveNow();
                                              for (let i = 0; i < 40 && state.save != "saved"; i++)
                                                  await new Promise((r) => setTimeout(r, 250));
                                          }
                                      },
                                  ),
                              canTemplate: state.canTemplate && app != "pdfcraft",
                              saveAsTemplate: async () => {
                                  const name = await WorkIqDialog.ask({
                                      title: $L.l2409,
                                      message: $L.l2434,
                                      value: f.name.replace(/\.[^.]+$/, ""),
                                      placeholder: $L.l2410,
                                      ok: $L.l047,
                                  });
                                  if (!name) return;
                                  // the latest edits first, so the template matches what's on screen
                                  if (link?.isDirty()) {
                                      await link.saveNow();
                                      for (let i = 0; i < 40 && state.save != "saved"; i++)
                                          await new Promise((r) => setTimeout(r, 250));
                                  }
                                  await WorkIq.api
                                      .templateFromFile(f.id, name)
                                      .then(() => $U.toast.open({ type: "success", message: $L.l2411 }))
                                      .catch((e: any) =>
                                          $U.toast.open({ type: "error", message: e?.response?.message ?? $L.l104 }),
                                      );
                              },
                              charts: () =>
                                  $U.dialog.open(WorkIqChartGallery, { editor: () => editor() as any } as any),
                              visuals: state.visualsAll.length ? () => openVisuals() : undefined,
                              loadData: () => loadFromDataSource(() => editor() as any, f.id),
                              linkData: () => insertLiveData(linkCtx(f, rank)),
                              versions: () => setPanel("versions"),
                              details: () =>
                                  m.route.set($V.routes.list.workiq, { ...(f.parentId ? { folder: f.parentId } : {}) }),
                              pulse,
                              pulseBar: () => setPanel("ai"),
                              shortcuts: () => $U.toast.open({ type: "info", message: $L.l2233 }),
                              canEdit: menuRank >= 3,
                              canManage: rank >= 4,
                              canDownload: rank >= 2,
                              canCreate: WorkIq.can("workiqFileCreate"),
                          }),
                      )
                    : [];
            const takesDrawings = !!f && /\.docx$/i.test(f.name);
            if (takesDrawings && menuRank >= 3) {
                const insert = (menus as Array<[string, Array<any>]>).find(([t]) => t == $L.l2229);
                const open = () => ((state.panel = "drawings"), (insertAsked = true));
                // Insert › Drawing already lists shapes: the WorkIQ drawing goes in that submenu, not beside it
                const shapes = insert?.[1].find((i: any) => i?.label == $L.l4781 && i.items);
                if (shapes) shapes.items.push("divider", { label: $L.workiqDrawingFromWorkIq, run: open });
                else insert?.[1].push("divider", { label: $L.workiqDrawing, run: open });
            }
            // a drawing has its own screen: there is no office editor behind it
            if (f?.kind == "drawing")
                return m(
                    PageWrapper,
                    { className: "WorkIqEditor", scroll: false },
                    m(WorkIqDrawingView, { key: f.id, file: f, reload } as any),
                );
            // the editor's full Office-style toolbar, for anything the WorkIQ toolbar leaves out (View menu)
            if (app && ["wordcraft", "gridcraft", "deckcraft", "pdfcraft"].includes(app)) {
                const view = (menus as Array<[string, Array<any>]>).find(([t]) => t == $L.l2228);
                view?.[1].push("divider", {
                    label: state.allTools ? $L.l4562 : $L.l4563,
                    icon: "vp:i-[solar--widget-6-linear]",
                    run: () => (state.allTools = !state.allTools),
                });
            }
            return m(
                PageWrapper,
                { className: "WorkIqEditor", scroll: false },
                <section data-workiq-editor>
                    <header data-docs-header>
                        <a
                            data-doc-icon
                            title={$L.l2031}
                            href={$V.routes.list.workiq}
                            onclick={(e: Event) => (
                                e.preventDefault(),
                                m.route.set($V.routes.list.workiq, f?.parentId ? { folder: f.parentId } : {})
                            )}
                        >
                            {f ? <i class={WorkIq.kindIcon[f.kind]} /> : <i class="vp:i-[solar--arrow-left-linear]" />}
                        </a>
                        <div data-doc-titles>
                            <div data-doc-title title={f && !f.isOwner ? `${$L.l2040}: ${f.owner}` : undefined}>
                                {/** Name: click to rename (editors and owners) */}
                                {f && state.renaming ? (
                                    <input
                                        class="vp:input vp:w-72 vp:input-sm"
                                        value={state.renameValue}
                                        oncreate={({ dom }) => (
                                            (dom as HTMLInputElement).focus(),
                                            (dom as HTMLInputElement).select()
                                        )}
                                        oninput={(e: Event) =>
                                            (state.renameValue = (e.target as HTMLInputElement).value)
                                        }
                                        onkeydown={(e: KeyboardEvent) => {
                                            if (e.key == "Enter") (e.target as HTMLInputElement).blur();
                                            if (e.key == "Escape") state.renaming = false;
                                        }}
                                        onblur={async () => {
                                            if (!state.renaming) return;
                                            state.renaming = false;
                                            const v = state.renameValue.trim();
                                            if (!v || v == f.name.replace(/\.[^.]+$/, "")) return;
                                            await WorkIq.api.patch(f.id, { name: v });
                                            named = true;
                                            reload();
                                        }}
                                    />
                                ) : (
                                    <b
                                        data-can-rename={rank >= 3}
                                        title={rank >= 3 ? $L.l1969 : undefined}
                                        onclick={startRename}
                                    >
                                        {f?.name.replace(/\.[^.]+$/, "") ?? ""}
                                    </b>
                                )}
                                {f && (
                                    <button
                                        type="button"
                                        title={f.starred ? $L.l1975 : $L.l1974}
                                        onclick={async () => (
                                            await WorkIq.api.patch(f.id, { starred: !f.starred }),
                                            reload()
                                        )}
                                    >
                                        <i
                                            class={
                                                f.starred
                                                    ? "vp:i-[solar--star-bold] vp:text-warning"
                                                    : "vp:i-[solar--star-linear]"
                                            }
                                        />
                                    </button>
                                )}
                                {f && rank >= 4 && (
                                    <button
                                        type="button"
                                        title={$L.l2076}
                                        onclick={() => $U.dialog.open(WorkIqMove, { files: [f], callback: reload })}
                                    >
                                        <i class="vp:i-[solar--move-to-folder-linear]" />
                                    </button>
                                )}
                                {f && rank >= 3 && (app || !WorkIqMedia.kind(f.name)) && (
                                    <span data-save-state={state.save} title={label()}>
                                        <i
                                            class={
                                                state.save == "saving"
                                                    ? "vp:i-[svg-spinners--ring-resize]"
                                                    : state.save == "error"
                                                      ? "vp:i-[solar--cloud-cross-linear]"
                                                      : state.save == "dirty"
                                                        ? "vp:i-[solar--cloud-upload-linear]"
                                                        : "vp:i-[solar--cloud-check-linear]"
                                            }
                                        />
                                        <small>{label()}</small>
                                    </span>
                                )}
                                {f && rank < 2 && (
                                    <span data-access-chip title={$L.l4480}>
                                        <i class="vp:i-[solar--eye-linear]" /> {$L.l4478}
                                    </span>
                                )}
                                {f && rank == 2 && (
                                    <span data-access-chip title={$L.l2421}>
                                        <i class="vp:i-[solar--chat-line-linear]" /> {$L.l4479}
                                    </span>
                                )}
                                {f && !f.isOwner && (
                                    <small class="vp:opacity-60">
                                        · {$L.l2040}: {f.owner}
                                    </small>
                                )}
                            </div>
                            {/** Menu bar (the editor's own surface: All tools) */}
                            <nav data-doc-menubar>
                                {menus.map(([title, items]) =>
                                    m(FloatingPopper, {
                                        options: { placement: "bottom-start" },
                                        anchor: <button type="button">{title}</button>,
                                        content: (close: () => void) =>
                                            m(WorkIqMenu, { items, close, className: "vp:min-w-72" }),
                                    }),
                                )}
                            </nav>
                        </div>

                        <div data-doc-actions>
                            {f && app == "deckcraft" && (
                                <div data-slideshow>
                                    <button type="button" title={$L.l2391} onclick={() => present("current")}>
                                        <i class="vp:i-[solar--play-circle-linear]" />
                                        <span>{$L.l2392}</span>
                                    </button>
                                    {m(FloatingPopper, {
                                        options: { placement: "bottom-end" },
                                        anchor: (
                                            <button type="button" data-caret title={$L.l2393}>
                                                <i class="vp:i-[solar--alt-arrow-down-linear]" />
                                            </button>
                                        ),
                                        content: (close: () => void) =>
                                            m(WorkIqMenu, {
                                                close,
                                                className: "vp:min-w-72",
                                                items: [
                                                    {
                                                        label: $L.l2391,
                                                        icon: "vp:i-[solar--play-linear]",
                                                        run: () => present("current"),
                                                    },
                                                    {
                                                        label: $L.l2394,
                                                        icon: "vp:i-[solar--rewind-back-linear]",
                                                        run: () => present("start"),
                                                    },
                                                    "divider",
                                                    {
                                                        label: $L.l2395,
                                                        icon: "vp:i-[solar--monitor-smartphone-linear]",
                                                        badge: $L.l2396,
                                                        run: () => present("presenter"),
                                                    },
                                                ],
                                            }),
                                    })}
                                </div>
                            )}
                            {f && rank >= 3 && (
                                <button
                                    type="button"
                                    data-active={state.panel == "versions"}
                                    title={$L.l2140}
                                    onclick={() => setPanel("versions")}
                                >
                                    <i class="vp:i-[solar--history-linear]" />
                                </button>
                            )}
                            {takesDrawings && (
                                <button
                                    type="button"
                                    data-drawings-toggle
                                    data-active={state.panel == "drawings"}
                                    title={$L.workiqDrawingsInDocument}
                                    aria-label={$L.workiqDrawingsInDocument}
                                    onclick={() => setPanel("drawings")}
                                >
                                    <i class={WorkIq.kindIcon.drawing} />
                                </button>
                            )}
                            {f && app && rank >= 2 && (
                                <button
                                    type="button"
                                    data-comments-toggle
                                    data-active={state.panel == "comments"}
                                    title={$L.l4507}
                                    onclick={() => setPanel("comments")}
                                >
                                    <i class="vp:i-[solar--chat-round-line-linear]" />
                                    {state.openComments > 0 && <b data-count>{state.openComments}</b>}
                                </button>
                            )}
                            {f &&
                                app &&
                                WorkIq.can("workiqAIAssist") &&
                                m(AssistantToggle, {
                                    open: state.panel == "ai",
                                    marks: { "data-ask-pulseiq": "" },
                                    onclick: () => setPanel("ai"),
                                })}
                            {f && rank == 2 && app && (
                                <button
                                    type="button"
                                    data-add-comment
                                    data-pulse={state.pulse ? "" : undefined}
                                    onclick={addComment}
                                >
                                    <i class="vp:i-[solar--chat-square-like-linear]" /> {$L.l4497}
                                </button>
                            )}
                            {f && rank < 3 && (
                                <button
                                    type="button"
                                    data-request-access
                                    data-pulse={state.pulse && rank < 2 ? "" : undefined}
                                    disabled={state.requested}
                                    onclick={() => ((state.requesting = true), (state.requestRole = "editor"))}
                                >
                                    {state.requested ? (
                                        <>
                                            <i class="vp:i-[solar--check-circle-linear]" /> {$L.l4485}
                                        </>
                                    ) : (
                                        $L.l4471
                                    )}
                                </button>
                            )}
                            {f &&
                                state.requesting &&
                                m(
                                    Modal,
                                    {
                                        title: $L.l4472,
                                        subtitle: f.name,
                                        icon: "vp:i-[solar--key-linear]",
                                        onclose: () => (state.requesting = false),
                                        footer: [
                                            <button
                                                type="button"
                                                class="vp:btn vp:btn-ghost vp:btn-sm"
                                                onclick={() => (state.requesting = false)}
                                            >
                                                {$L.l4312}
                                            </button>,
                                            <button
                                                type="button"
                                                class="vp:btn vp:btn-primary vp:btn-sm"
                                                disabled={state.requestBusy}
                                                onclick={sendRequest}
                                            >
                                                {state.requestBusy && <i class="vp:i-[svg-spinners--ring-resize]" />}{" "}
                                                {$L.l4476}
                                            </button>,
                                        ],
                                    },
                                    <div data-form>
                                        {rank < 2 && (
                                            <div data-segment role="radiogroup">
                                                {(["editor", "commenter"] as const).map((r) => (
                                                    <button
                                                        type="button"
                                                        role="radio"
                                                        aria-checked={state.requestRole == r ? "true" : "false"}
                                                        onclick={() => (state.requestRole = r)}
                                                    >
                                                        <b>{r == "editor" ? $L.l4473 : $L.l4474}</b>
                                                    </button>
                                                ))}
                                            </div>
                                        )}
                                        <label>
                                            <span>{$L.l4475}</span>
                                            <textarea
                                                class="vp:textarea vp:w-full"
                                                rows={3}
                                                value={state.requestMessage}
                                                oninput={(e: Event) =>
                                                    (state.requestMessage = (e.target as HTMLTextAreaElement).value)
                                                }
                                            />
                                        </label>
                                    </div>,
                                )}
                            {f && (
                                <button
                                    type="button"
                                    data-share
                                    onclick={() => $U.dialog.open(WorkIqShare, { entity: f, callback: reload })}
                                >
                                    <i
                                        class={
                                            f.publicToken
                                                ? "vp:i-[solar--global-linear]"
                                                : f.shared
                                                  ? "vp:i-[solar--users-group-rounded-linear]"
                                                  : "vp:i-[solar--lock-keyhole-linear]"
                                        }
                                    />
                                    {$L.l1976}
                                </button>
                            )}
                        </div>
                    </header>
                    {f && app == "gridcraft" && m(LinkedBanner, { ctx: linkCtx(f, rank) })}
                    {f &&
                        app &&
                        canvasOn() &&
                        m(Toolbar, {
                            items: toolbarFor(app, state.mode == "viewing" ? Math.min(rank, 2) : rank, state.fmt),
                            mode:
                                rank >= 3
                                    ? {
                                          label:
                                              state.mode == "viewing"
                                                  ? $L.l4662
                                                  : state.mode == "suggesting"
                                                    ? $L.l4996
                                                    : $L.l4660,
                                          icon:
                                              state.mode == "viewing"
                                                  ? "vp:i-[solar--eye-linear]"
                                                  : state.mode == "suggesting"
                                                    ? "vp:i-[solar--chat-square-like-linear]"
                                                    : "vp:i-[solar--pen-linear]",
                                          options: [
                                              { label: $L.l4660, sub: $L.l4997, value: "editing" },
                                              ...(app == "wordcraft"
                                                  ? [{ label: $L.l4996, sub: $L.l4998, value: "suggesting" }]
                                                  : []),
                                              { label: $L.l4662, sub: $L.l4999, value: "viewing" },
                                          ],
                                          value: state.mode,
                                          pick: (v: string) => setMode(v as any),
                                      }
                                    : rank == 2
                                      ? { label: $L.l4661, icon: "vp:i-[solar--chat-line-linear]" }
                                      : { label: $L.l4662, icon: "vp:i-[solar--eye-linear]" },
                            search: m(CommandBox, {
                                actions: () => flattenMenus(menus as any),
                                ask: (q: string) => pulse(q),
                                placeholder: $L.l4659,
                            }),
                        })}
                    {state.noAccess ? (
                        <div data-need-access>
                            <div data-need-access-card>
                                <i data-need-access-icon class="vp:i-[solar--lock-keyhole-minimalistic-bold-duotone]" />
                                <h2>{$L.l4482}</h2>
                                {state.askState == "sent" ? (
                                    <div data-need-access-sent>
                                        <i class="vp:i-[solar--check-circle-bold] vp:text-success" />
                                        <div>
                                            <b>{$L.l4485}</b>
                                            <p>{$L.l4486}</p>
                                        </div>
                                    </div>
                                ) : (
                                    <>
                                        <p>{$L.l4483}</p>
                                        <textarea
                                            class="vp:textarea vp:w-full"
                                            rows={3}
                                            maxlength={1000}
                                            placeholder={$L.l4475}
                                            value={state.askMessage}
                                            oninput={(e: Event) =>
                                                (state.askMessage = (e.target as HTMLTextAreaElement).value)
                                            }
                                        />
                                        <button
                                            type="button"
                                            class="vp:btn vp:btn-primary"
                                            disabled={state.askState == "busy"}
                                            onclick={() => {
                                                state.askState = "busy";
                                                WorkIq.api
                                                    .requestAccess(id(), "viewer", state.askMessage)
                                                    .then(() => (state.askState = "sent"))
                                                    .catch(() => (state.askState = ""))
                                                    .finally(() => m.redraw());
                                            }}
                                        >
                                            {state.askState == "busy" && <i class="vp:i-[svg-spinners--ring-resize]" />}
                                            {$L.l4484}
                                        </button>
                                    </>
                                )}
                                <footer>
                                    <span>
                                        {$L.l4487} <b>{$V.user.me?.email}</b>
                                    </span>
                                    <a
                                        href={$V.routes.list.workiq}
                                        onclick={(e: Event) => (e.preventDefault(), m.route.set($V.routes.list.workiq))}
                                    >
                                        {$L.l4488}
                                    </a>
                                </footer>
                            </div>
                        </div>
                    ) : state.error ? (
                        <div data-workiq-empty>
                            <i class="vp:i-[solar--danger-triangle-bold-duotone]" />
                            <b>{state.error}</b>
                        </div>
                    ) : f && !app && WorkIqMedia.kind(f.name) ? (
                        m(WorkIqMediaViewer, { file: f })
                    ) : f && !app ? (
                        <div data-workiq-empty>
                            <i class={WorkIq.kindIcon[f.kind]} />
                            <b>{$L.l2035}</b>
                        </div>
                    ) : f && app && rank < 2 && /\.pdf$/i.test(f.name) ? (
                        <div data-editor-body>
                            {state.pdfUrl ? (
                                <iframe
                                    data-pdf-reader
                                    title={f.name}
                                    src={`${state.pdfUrl}#toolbar=0&navpanes=0`}
                                    oncontextmenu={(e: Event) => e.preventDefault()}
                                />
                            ) : (
                                <p class="vp:m-6 vp:h-96 vp:skeleton" />
                            )}
                        </div>
                    ) : f && app ? (
                        <div data-editor-body>
                            {app == "wordcraft" && m(DocMediaStrip, { items: state.media })}
                            {app == "wordcraft" &&
                                canvasOn() &&
                                (state.tabsOpen
                                    ? m(DocTabs, {
                                          docId: f.id,
                                          current: state.tab ?? f.id,
                                          editor: () => (frame?.contentWindow as any)?.wordcraft,
                                          canEdit: rank >= 3 && state.mode != "viewing",
                                          open: openTab,
                                          ask: (title: string, value?: string) =>
                                              WorkIqDialog.ask({ title, value: value ?? "", ok: "OK" }),
                                          confirm: (title: string, message: string, ok: string) =>
                                              WorkIqDialog.confirm({ title, message, ok }),
                                          close: toggleTabs,
                                          changed: (tabs: Array<DocTab>) => {
                                              state.tabs = tabs;
                                              // the open tab was deleted elsewhere: back to the first
                                              if (state.tab && !tabs.some((t) => t.id == state.tab)) openTab(f.id);
                                          },
                                      })
                                    : m(
                                          "button[type=button][data-tabs-open]",
                                          { title: $L.l5026, "aria-label": $L.l5026, onclick: toggleTabs },
                                          m("i.vp:i-[solar--list-linear]"),
                                      ))}
                            <div data-frame-wrap data-presenting={state.presenting || undefined}>
                                {[
                                    <iframe
                                        key={`${state.frameKey}:${state.tab ?? ""}`}
                                        title={f.name}
                                        onload={(e: Event) => {
                                            const loaded = e.target as HTMLIFrameElement;
                                            // before the document is drawn, so GIFs inside it can play
                                            if (app == "wordcraft" && loaded.contentWindow)
                                                gifs.attach(loaded.contentWindow);
                                            // viewers: read-only, no download; commenters (not PDFs, which annotate with the mouse): read-only + Add comment
                                            if (rank < 2 || (rank == 2 && app != "pdfcraft") || state.mode == "viewing")
                                                WorkIq.guardViewOnly(loaded, blockedNudge, rank < 2);
                                        }}
                                        src={WorkIq.editorSrc(app, $V.user.me?.name)}
                                        allow="fullscreen; clipboard-read; clipboard-write"
                                        oncreate={({ dom }) => {
                                            frame = dom as HTMLIFrameElement;
                                            link?.disconnect();
                                            link = WorkIq.connect({
                                                frame: dom as HTMLIFrameElement,
                                                app,
                                                name: f.name,
                                                load: () => WorkIq.api.content(state.tab ?? f.id),
                                                // viewers and commenters open a read-only session: nothing is saved back (commenters add comments through the server)
                                                save:
                                                    rank >= 3
                                                        ? (
                                                              (cid: string) => (bytes: ArrayBuffer) =>
                                                                  WorkIq.api.saveContent(cid, bytes).then(
                                                                      (x) =>
                                                                          // a tab's save: the document's own record is unchanged
                                                                          cid != f.id ||
                                                                          (state.file = {
                                                                              ...state.file!,
                                                                              ...x,
                                                                              role: state.file!.role,
                                                                              owner: x.owner || state.file!.owner,
                                                                          }),
                                                                  )
                                                          )(state.tab ?? f.id)
                                                        : null,
                                                saveCopy: async (name, bytes) => {
                                                    // viewers: no copies and no downloads (Save as, Export, Download in the editor)
                                                    if (rank < 2) return blockedNudge();
                                                    // a copy in WorkIQ needs "create files": say so calmly instead of a role error
                                                    if (!state.downloadNext && !WorkIq.can("workiqFileCreate"))
                                                        return $U.toast.open({ type: "info", message: $L.l4481 });
                                                    if (state.downloadNext) {
                                                        state.downloadNext = "";
                                                        return saveBlob(bytes, name);
                                                    }
                                                    await WorkIq.api.upload([new File([bytes], name)], f.parentId);
                                                    $U.toast.open({ type: "success", message: `${$L.l2037}: ${name}` });
                                                },
                                                onState: (s, err) => {
                                                    state.save = s;
                                                    state.saveError = err ?? "";
                                                    // saved with content: an "Untitled …" file gets a real name
                                                    if (s == "saved") autoName();
                                                    m.redraw();
                                                },
                                                autosaveMs: 4000,
                                            });
                                        }}
                                    />,
                                ]}
                                {app == "wordcraft" && gifs.animated() && (
                                    <button type="button" data-gif-toggle onclick={gifs.toggle}>
                                        <i
                                            class={
                                                gifs.paused() ? "vp:i-[solar--play-bold]" : "vp:i-[solar--pause-bold]"
                                            }
                                        />
                                        {gifs.paused() ? $L.l12838 : $L.l6839}
                                    </button>
                                )}
                                {app == "gridcraft" && state.visuals.length > 0 && (
                                    <button
                                        type="button"
                                        data-visual-chip
                                        title={$L.l3047}
                                        onclick={() => openVisuals()}
                                    >
                                        <i class="vp:i-[solar--cursor-square-bold-duotone]" />
                                        {$L.l3046} <small>{state.visuals.length}</small>
                                    </button>
                                )}
                            </div>
                            {state.panel && f && (
                                <div data-side>
                                    <nav
                                        data-side-tabs
                                        role="tablist"
                                        hidden={
                                            [rank >= 2, WorkIq.can("workiqAIAssist"), rank >= 3, takesDrawings].filter(
                                                Boolean,
                                            ).length < 2
                                        }
                                    >
                                        {takesDrawings && (
                                            <button
                                                type="button"
                                                role="tab"
                                                aria-selected={state.panel == "drawings"}
                                                onclick={() => (state.panel = "drawings")}
                                            >
                                                {$L.workiqDrawing}
                                            </button>
                                        )}
                                        {rank >= 2 && (
                                            <button
                                                type="button"
                                                role="tab"
                                                aria-selected={state.panel == "comments"}
                                                onclick={() => (state.panel = "comments")}
                                            >
                                                {$L.l4507}
                                                {state.openComments > 0 && <small>{state.openComments}</small>}
                                            </button>
                                        )}
                                        {WorkIq.can("workiqAIAssist") && (
                                            <button
                                                type="button"
                                                role="tab"
                                                aria-selected={state.panel == "ai"}
                                                data-ai
                                                onclick={() => (state.panel = "ai")}
                                            >
                                                PulseIQ
                                            </button>
                                        )}
                                        {rank >= 3 && (
                                            <button
                                                type="button"
                                                role="tab"
                                                aria-selected={state.panel == "versions"}
                                                onclick={() => (state.panel = "versions")}
                                            >
                                                {$L.l4573}
                                            </button>
                                        )}
                                    </nav>
                                    {state.panel == "ai" &&
                                        m(WorkIqAssistant, {
                                            file: f,
                                            app,
                                            frame: () => frame,
                                            close: () => setPanel("ai"),
                                            reopen: async () => {
                                                await reload();
                                                state.frameKey++;
                                                m.redraw();
                                            },
                                            seed: state.seed,
                                        })}
                                    {state.panel == "comments" &&
                                        f &&
                                        rank >= 2 &&
                                        m(WorkIqComments, {
                                            file: tabFile()!,
                                            anchor: commentAnchor,
                                            jump: commentJump,
                                            focus: m.route.param("comment"),
                                            compose: state.compose,
                                            close: () => setPanel("comments"),
                                            count: (n) => ((state.openComments = n), m.redraw()),
                                        })}
                                    {state.panel == "drawings" &&
                                        takesDrawings &&
                                        m(WorkIqDrawingsPanel, {
                                            file: tabFile()!,
                                            canEdit: menuRank >= 3,
                                            save: saveFirst,
                                            changed: async () => {
                                                await reload();
                                                state.frameKey++;
                                            },
                                            close: () => setPanel("drawings"),
                                            takeInsert,
                                        })}
                                    {state.panel == "versions" &&
                                        m(WorkIqVersions, {
                                            file: tabFile()!,
                                            close: () => setPanel("versions"),
                                            restored: async () => {
                                                // the editor reopens on the restored version
                                                await reload();
                                                state.frameKey++;
                                                m.redraw();
                                            },
                                        })}
                                </div>
                            )}
                        </div>
                    ) : (
                        <div class="vp:m-4 vp:grow vp:skeleton vp:rounded-xl" />
                    )}
                </section>,
            );
        },
    };
};
