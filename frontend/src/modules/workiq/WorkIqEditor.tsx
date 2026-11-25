import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { PageWrapper } from "@elements/PageWrapper";
import { FloatingPopper } from "@elements/FloatingPopper";
import { WorkIq } from "@modules/workiq/workiq";
import { WorkIqDialog } from "@modules/workiq/WorkIqDialog";
import { WorkIqComments, type CommentAnchor } from "@modules/workiq/WorkIqComments";
import {
    CommandBox,
    Rail,
    SelectionBar,
    flattenMenus,
    type RailItem,
    type SelectionTool,
} from "@modules/workiq/WorkIqCanvas";
import { WorkIqShare } from "@modules/workiq/WorkIqShare";
import { Modal } from "@modules/access/AccessManagementPage";
import { WorkIqMove } from "@modules/workiq/WorkIqMove";
import { WorkIqTemplatePicker } from "@modules/workiq/WorkIqTemplatePicker";
import { WorkIqAssistant } from "@modules/workiq/WorkIqAssistant";
import { WorkIqVersions } from "@modules/workiq/WorkIqVersions";
import { WorkIqMenu } from "@modules/workiq/WorkIqMenu";
import { editorMenus } from "@modules/workiq/WorkIqEditorMenus";
import { loadFromDataSource } from "@modules/workiq/WorkIqDataSource";
import { saveSheetToDatabase } from "@modules/workiq/WorkIqSaveToDatabase";
import { WorkIqChartGallery, WorkIqVisualViewer, visualsHere, type VisualSpec } from "@modules/workiq/WorkIqCharts";

type Panel = "" | "ai" | "versions" | "comments";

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
        /** the selection toolbar: where, and the text's formatting */
        sel: null as null | { x: number; y: number; text: string; fmt: any },
        seed: { text: "", n: 0 },
        frameKey: 0,
        downloadNext: "" as "" | "pdf",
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
            .then((f) => ((state.file = f), (document.title = `${f.name} - ${$L.l1947}`)))
            .catch((e) =>
                e?.code == 404 || e?.code == 403
                    ? (state.noAccess = true)
                    : (state.error = e?.response?.message ?? $L.l104),
            )
            .finally(() => m.redraw());
    reload().then(() => {
        const f = state.file;
        if (!f) return;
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
        ["wordcraft", "gridcraft", "deckcraft"].includes(WorkIq.editorFor(state.file?.name ?? "") ?? "") &&
        !state.allTools;
    /** presentations: the deck's themes for the rail's Design menu */
    let deckThemes: Array<string> = [];
    /** spreadsheets: the selection's address and totals for the docked bar */
    let gridRibbonFor = "";
    const word = () => (frame?.contentWindow as any)?.wordcraft;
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
    const selPoll = window.setInterval(async () => {
        if (document.hidden || !canvasOn() || WorkIq.rank(state.file?.role) < 2) return;
        if (WorkIq.editorFor(state.file?.name ?? "") == "deckcraft") {
            const d = (frame?.contentWindow as any)?.deckcraft;
            if (!d?.docInspect) return;
            const doc: any = await d.docInspect({}).catch(() => null);
            if (!deckThemes.length)
                d.execute("design.themes", {})
                    .then(
                        (r: any) =>
                            (deckThemes = (r?.themes ?? [])
                                .map((t: any) => t?.name ?? t)
                                .filter(Boolean)
                                .slice(0, 12)),
                    )
                    .catch(() => undefined);
            const n = (doc?.selection?.shapes ?? []).length;
            const slide = Number(doc?.selection?.slide ?? 0);
            if (!n) {
                if (state.sel) ((state.sel = null), m.redraw());
                return;
            }
            const text = `${$L.l4536.replace("%n%", String(slide + 1))} · ${n == 1 ? $L.l4594 : $L.l4595.replace("%n%", String(n))}`;
            if (!state.sel || state.sel.text != text) ((state.sel = { x: 0, y: 0, text, fmt: { slide } }), m.redraw());
            return;
        }
        if (WorkIq.editorFor(state.file?.name ?? "") == "gridcraft") {
            const g = (frame?.contentWindow as any)?.gridcraft;
            if (!g?.docInspect) return;
            const d: any = await g.docInspect({}).catch(() => null);
            const stats: any = await g.request?.("selection.stats", {}).catch(() => null);
            const range = String(d?.selection ?? d?.activeCell ?? "");
            if (!range) return;
            const nf = (n: number) => n.toLocaleString(undefined, { maximumFractionDigits: 2 });
            const text =
                range +
                (stats?.numeric > 1
                    ? ` · ${$L.l4574} ${nf(stats.sum)} · ${$L.l4575} ${nf(stats.average)}`
                    : stats?.count > 1
                      ? ` · ${$L.l4576} ${stats.count}`
                      : "");
            if (!state.sel || state.sel.text != text) ((state.sel = { x: 0, y: 0, text, fmt: { range } }), m.redraw());
            return;
        }
        const ed = word();
        if (!ed?.execute) return;
        const s: any = await ed.execute("document.selection", {}).catch(() => null);
        const text = String(s?.text ?? "").trim();
        if (!text) {
            if (state.sel) ((state.sel = null), m.redraw());
            return;
        }
        const ui: any = await ed.uiInspect({}).catch(() => null);
        const fmt = WorkIq.rank(state.file?.role) >= 3 ? await ed.execute("format.state", {}).catch(() => null) : null;
        const caret = ui?.caret;
        if (!caret) return;
        const wrap = frame?.parentElement?.getBoundingClientRect();
        const x = Math.max(8, Math.min((wrap?.width ?? 1200) - 440, caret.x - 180));
        const y = Math.max(8, caret.y - 56);
        if (
            !state.sel ||
            state.sel.x != x ||
            state.sel.y != y ||
            state.sel.text != text ||
            JSON.stringify(state.sel.fmt) != JSON.stringify(fmt)
        )
            ((state.sel = { x, y, text, fmt }), m.redraw());
    }, 350);
    let markupHiddenFor = -1;
    const nativeWatch = window.setInterval(async () => {
        const f = state.file;
        if (document.hidden || !f) return;
        const app = WorkIq.editorFor(f.name);
        const ed = (frame?.contentWindow as any)?.[app ?? ""];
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
        // the comments are listed in the WorkIQ panel: the page shows the document without Word's balloons
        if (app == "wordcraft" && ui?.view && markupHiddenFor != state.frameKey) {
            markupHiddenFor = state.frameKey;
            if (ui.view.showMarkup) await ed.execute("review.showMarkup", {}).catch(() => undefined);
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
    const exec = async (command: string, params?: unknown) => {
        try {
            const r = await editor()?.execute(command, params ?? {});
            if (command == "review.wordCount" && r)
                $U.toast.open({
                    type: "info",
                    message: `${$L.l2213}: ${r.words ?? r.wordCount ?? JSON.stringify(r).slice(0, 80)}`,
                });
        } catch (e: any) {
            $U.toast.open({ type: "warning", message: String(e?.message ?? e).slice(0, 160) });
        }
    };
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
            if (!title || !/^Untitled\b/i.test(state.file?.name ?? "")) return;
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
    const download = async (format: "original" | "pdf") => {
        const f = state.file!;
        if (WorkIq.rank(f.role) < 2) return blockedNudge();
        if (format == "original") return saveBlob(await WorkIq.api.content(f.id), f.name);
        // the editor exports a PDF; the next copy it hands over goes to the browser instead of WorkIQ
        state.downloadNext = "pdf";
        const base = f.name.replace(/\.[^.]+$/, "");
        const app = WorkIq.editorFor(f.name);
        await exec(
            app == "deckcraft" ? "file.export" : "file.exportPdf",
            app == "deckcraft" ? { path: `${base}.pdf`, format: "pdf" } : { path: `${base}.pdf` },
        );
    };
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
    const deckRail = (): Array<RailItem> => [
        {
            id: "slide",
            label: $L.l4596,
            icon: "vp:i-[solar--add-square-linear]",
            menu: [
                { label: $L.l4597, run: () => exec("slide.new", { layout: "titleAndContent" }) },
                { label: $L.l4598, run: () => exec("slide.new", { layout: "title" }) },
                { label: $L.l4599, run: () => exec("slide.new", { layout: "sectionHeader" }) },
                { label: $L.l4600, run: () => exec("slide.new", { layout: "twoContent" }) },
                { label: $L.l4601, run: () => exec("slide.duplicate") },
            ],
        },
        { id: "text", label: $L.l4602, text: "T", run: () => exec("insert.textBox", { text: $L.l4603 }) },
        {
            id: "image",
            label: $L.l4558,
            icon: "vp:i-[solar--gallery-linear]",
            run: () => {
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
                    exec("insert.picture", { data: b64, name: file.name });
                };
                input.click();
            },
        },
        {
            id: "table",
            label: $L.l4557,
            icon: "vp:i-[solar--widget-4-linear]",
            run: () => exec("insert.table", { rows: 3, cols: 3 }),
        },
        {
            id: "design",
            label: $L.l4604,
            icon: "vp:i-[solar--pallete-2-linear]",
            menu: [
                ...[0, 1, 2, 3].map((i) => ({
                    label: $L.l4605.replace("%n%", String(i + 1)),
                    run: () => exec("design.variant", { index: i }),
                })),
                ...deckThemes.map((name) => ({
                    label: name,
                    hint: $L.l4606,
                    run: () => exec("design.theme", { name }),
                })),
            ],
        },
        "divider",
        { id: "chart", label: $L.l4559, icon: "vp:i-[solar--chart-2-linear]", data: true, run: () => pulse($L.l4607) },
        { id: "ask", label: $L.l4585, icon: "vp:i-[octicon--sparkle-fill-24]", data: true, run: () => pulse($L.l4608) },
        "spacer",
        {
            id: "all",
            label: state.allTools ? $L.l4562 : $L.l4563,
            icon: state.allTools ? "vp:i-[solar--minimize-square-linear]" : "vp:i-[solar--menu-dots-bold]",
            active: state.allTools,
            run: () => ((state.allTools = !state.allTools), (state.sel = null)),
        },
    ];
    const deckTools = (rank: number): Array<SelectionTool> => [
        ...(rank >= 3
            ? ([
                  { id: "b", label: $L.l4564, text: "B", class: "vp:font-bold", run: () => exec("format.bold") },
                  {
                      id: "i",
                      label: $L.l4565,
                      text: "I",
                      class: "vp:italic vp:font-serif",
                      run: () => exec("format.italic"),
                  },
                  { id: "grow", label: $L.l4609, text: "A+", run: () => exec("format.grow") },
                  { id: "shrink", label: $L.l4610, text: "A−", run: () => exec("format.shrink") },
                  {
                      id: "center",
                      label: $L.l4611,
                      icon: "vp:i-[solar--align-horizontal-center-linear]",
                      run: () => exec("format.alignCenter"),
                  },
                  "divider",
              ] as Array<SelectionTool>)
            : []),
        {
            id: "comment",
            label: $L.l4497,
            icon: "vp:i-[solar--chat-round-line-linear]",
            text: $L.l4496,
            run: addComment,
        },
        {
            id: "ask",
            label: $L.l4568,
            icon: "vp:i-[octicon--sparkle-fill-24]",
            text: rank >= 3 ? $L.l4612 : $L.l4570,
            ai: true,
            run: () =>
                pulse((rank >= 3 ? $L.l4613 : $L.l4614).replace("%n%", String((state.sel?.fmt?.slide ?? 0) + 1))),
        },
    ];
    const railFor = (app: string | null): Array<RailItem> =>
        app == "deckcraft"
            ? deckRail()
            : app == "gridcraft"
              ? [
                    {
                        id: "sum",
                        label: $L.l4577,
                        text: "Σ",
                        menu: [
                            { label: $L.l4574, run: () => exec("formulas.autoSum", { function: "SUM" }) },
                            { label: $L.l4575, run: () => exec("formulas.autoSum", { function: "AVERAGE" }) },
                            { label: $L.l4576, run: () => exec("formulas.autoSum", { function: "COUNT" }) },
                            { label: "Max", run: () => exec("formulas.autoSum", { function: "MAX" }) },
                            { label: "Min", run: () => exec("formulas.autoSum", { function: "MIN" }) },
                            { label: $L.l4578, run: () => exec("formulas.insertFunction") },
                        ],
                    },
                    {
                        id: "filter",
                        label: $L.l4579,
                        icon: "vp:i-[solar--filter-linear]",
                        run: () => exec("data.filter"),
                    },
                    {
                        id: "sort",
                        label: $L.l4580,
                        icon: "vp:i-[solar--sort-vertical-linear]",
                        menu: [
                            { label: $L.l4581, run: () => exec("data.sortAscending") },
                            { label: $L.l4582, run: () => exec("data.sortDescending") },
                        ],
                    },
                    {
                        id: "pivot",
                        label: $L.l4583,
                        icon: "vp:i-[solar--widget-5-linear]",
                        run: () => exec("insert.pivotTable", { destination: "new" }),
                    },
                    {
                        id: "chart",
                        label: $L.l4584,
                        icon: "vp:i-[solar--chart-2-linear]",
                        run: () => $U.dialog.open(WorkIqChartGallery, { editor: () => editor() as any } as any),
                    },
                    "divider",
                    {
                        id: "load",
                        label: $L.l2517,
                        icon: "vp:i-[solar--database-linear]",
                        data: true,
                        run: () => loadFromDataSource(() => editor() as any, state.file!.id),
                    },
                    {
                        id: "save",
                        label: $L.l2527,
                        icon: "vp:i-[solar--upload-square-linear]",
                        data: true,
                        run: () =>
                            saveSheetToDatabase(
                                state.file!.id,
                                () => editor() as any,
                                async () => undefined,
                            ),
                    },
                    {
                        id: "ask",
                        label: $L.l4585,
                        icon: "vp:i-[octicon--sparkle-fill-24]",
                        data: true,
                        run: () => pulse($L.l4586),
                    },
                    "spacer",
                    {
                        id: "all",
                        label: state.allTools ? $L.l4562 : $L.l4563,
                        icon: state.allTools ? "vp:i-[solar--minimize-square-linear]" : "vp:i-[solar--menu-dots-bold]",
                        active: state.allTools,
                        run: () => ((state.allTools = !state.allTools), (state.sel = null)),
                    },
                ]
              : [
                    {
                        id: "styles",
                        label: $L.l4549,
                        text: "Aa",
                        menu: [
                            { label: $L.l4550, run: () => exec("para.style", { style: "Title" }) },
                            { label: $L.l4551, hint: "⌘⌥1", run: () => exec("para.heading1") },
                            { label: $L.l4552, hint: "⌘⌥2", run: () => exec("para.heading2") },
                            { label: $L.l4553, hint: "⌘⌥3", run: () => exec("para.heading3") },
                            { label: $L.l4554, run: () => exec("para.normal") },
                        ],
                    },
                    {
                        id: "bullets",
                        label: $L.l4555,
                        icon: "vp:i-[solar--list-linear]",
                        run: () => exec("para.bullets"),
                    },
                    {
                        id: "numbers",
                        label: $L.l4556,
                        icon: "vp:i-[solar--list-arrow-down-linear]",
                        run: () => exec("para.numbering"),
                    },
                    {
                        id: "table",
                        label: $L.l4557,
                        icon: "vp:i-[solar--widget-4-linear]",
                        run: () => exec("insert.table", { rows: 3, cols: 3 }),
                    },
                    {
                        id: "image",
                        label: $L.l4558,
                        icon: "vp:i-[solar--gallery-linear]",
                        run: insertImage,
                    },
                    {
                        id: "link",
                        label: $L.l2167,
                        icon: "vp:i-[solar--link-linear]",
                        run: askLink,
                    },
                    "divider",
                    {
                        id: "chart",
                        label: $L.l4559,
                        icon: "vp:i-[solar--chart-2-linear]",
                        data: true,
                        run: () => pulse($L.l4560),
                    },
                    { id: "data", label: $L.l4561, text: "@", data: true, run: () => pulse("@") },
                    "spacer",
                    {
                        id: "all",
                        label: state.allTools ? $L.l4562 : $L.l4563,
                        icon: state.allTools ? "vp:i-[solar--minimize-square-linear]" : "vp:i-[solar--menu-dots-bold]",
                        active: state.allTools,
                        run: () => ((state.allTools = !state.allTools), (state.sel = null)),
                    },
                ];
    /** the selection toolbar for the file type */
    const selFor = (app: string | null, rank: number): Array<SelectionTool> =>
        app == "deckcraft"
            ? deckTools(rank)
            : app == "gridcraft"
              ? [
                    ...(rank >= 3
                        ? ([
                              {
                                  id: "b",
                                  label: $L.l4564,
                                  text: "B",
                                  class: "vp:font-bold",
                                  run: () => exec("home.bold"),
                              },
                              {
                                  id: "cur",
                                  label: $L.l4587,
                                  text: "$",
                                  run: () => exec("home.numberFormat", { format: "Currency" }),
                              },
                              {
                                  id: "pct",
                                  label: $L.l4588,
                                  text: "%",
                                  run: () => exec("home.numberFormat", { format: "Percentage" }),
                              },
                              { id: "dec", label: $L.l4589, text: ".0", run: () => exec("home.decreaseDecimal") },
                              { id: "inc", label: $L.l4590, text: ".00", run: () => exec("home.increaseDecimal") },
                              {
                                  id: "fill",
                                  label: $L.l4591,
                                  icon: "vp:i-[solar--paint-roller-linear]",
                                  run: () => exec("home.fillColor", { color: "#FFF2CC" }),
                              },
                              "divider",
                          ] as Array<SelectionTool>)
                        : []),
                    {
                        id: "comment",
                        label: $L.l4497,
                        icon: "vp:i-[solar--chat-round-line-linear]",
                        text: $L.l4496,
                        run: addComment,
                    },
                    rank >= 3
                        ? {
                              id: "chart",
                              label: $L.l4592,
                              icon: "vp:i-[solar--chart-2-linear]",
                              text: $L.l4592,
                              ai: true,
                              run: () => exec("insert.chart", { type: "column" }),
                          }
                        : {
                              id: "ask",
                              label: $L.l4568,
                              icon: "vp:i-[octicon--sparkle-fill-24]",
                              text: $L.l4570,
                              ai: true,
                              run: () => pulse($L.l4593.replace("%range%", String(state.sel?.fmt?.range ?? ""))),
                          },
                ]
              : [
                    ...(rank >= 3
                        ? ([
                              {
                                  id: "b",
                                  label: $L.l4564,
                                  text: "B",
                                  class: "vp:font-bold",
                                  active: !!state.sel?.fmt?.bold,
                                  run: () => exec("format.bold"),
                              },
                              {
                                  id: "i",
                                  label: $L.l4565,
                                  text: "I",
                                  class: "vp:italic vp:font-serif",
                                  active: !!state.sel?.fmt?.italic,
                                  run: () => exec("format.italic"),
                              },
                              {
                                  id: "u",
                                  label: $L.l4566,
                                  text: "U",
                                  class: "vp:underline",
                                  active: !!state.sel?.fmt?.underline,
                                  run: () => exec("format.underline"),
                              },
                              {
                                  id: "hl",
                                  label: $L.l4567,
                                  icon: "vp:i-[solar--pen-2-linear]",
                                  active: !!state.sel?.fmt?.highlight,
                                  run: () =>
                                      exec(
                                          "format.highlight",
                                          state.sel?.fmt?.highlight ? { color: "none" } : { color: "yellow" },
                                      ),
                              },
                              {
                                  id: "link",
                                  label: $L.l2167,
                                  icon: "vp:i-[solar--link-linear]",
                                  run: askLink,
                              },
                              "divider",
                          ] as Array<SelectionTool>)
                        : []),
                    {
                        id: "comment",
                        label: $L.l4497,
                        icon: "vp:i-[solar--chat-round-line-linear]",
                        text: $L.l4496,
                        run: addComment,
                    },
                    {
                        id: "ask",
                        label: $L.l4568,
                        icon: "vp:i-[octicon--sparkle-fill-24]",
                        text: rank >= 3 ? $L.l4569 : $L.l4570,
                        ai: true,
                        run: () =>
                            pulse((rank >= 3 ? $L.l4571 : $L.l4572).replace("%text%", state.sel!.text.slice(0, 600))),
                    },
                ];
    return {
        onremove: () => {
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
                rank = WorkIq.rank(f?.role);
            const menus =
                f && app
                    ? editorMenus(app, {
                          run: exec,
                          ask: (q, d, multiline) => WorkIqDialog.ask({ title: q, value: d ?? "", multiline, ok: "OK" }),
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
                          openDrive: () => m.route.set($V.routes.list.workiq, f.parentId ? { folder: f.parentId } : {}),
                          copy: async () => {
                              const x = await WorkIq.api.duplicate(f.id);
                              $U.toast.open({ type: "success", message: `${$L.l2037}: ${x.name}` });
                          },
                          share: () => $U.dialog.open(WorkIqShare, { entity: f, callback: reload }),
                          copyLink: async () => {
                              await navigator.clipboard
                                  .writeText(
                                      f.publicToken ? WorkIq.publicUrl(f.publicToken) : location.href.split("?")[0]!,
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
                          charts: () => $U.dialog.open(WorkIqChartGallery, { editor: () => editor() as any } as any),
                          visuals: state.visualsAll.length ? () => openVisuals() : undefined,
                          loadData: () => loadFromDataSource(() => editor() as any, f.id),
                          versions: () => setPanel("versions"),
                          details: () =>
                              m.route.set($V.routes.list.workiq, { ...(f.parentId ? { folder: f.parentId } : {}) }),
                          pulse,
                          pulseBar: () => setPanel("ai"),
                          shortcuts: () => $U.toast.open({ type: "info", message: $L.l2233 }),
                          canEdit: rank >= 3,
                          canManage: rank >= 4,
                          canDownload: rank >= 2,
                          canCreate: WorkIq.can("workiqFileCreate"),
                      })
                    : [];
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
                                {f && rank >= 3 && (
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
                            <nav data-doc-menubar hidden={!!app && canvasOn()}>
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
                        {f &&
                            app &&
                            canvasOn() &&
                            m(CommandBox, {
                                actions: () => flattenMenus(menus as any),
                                ask: (q: string) => pulse(q),
                                placeholder: $L.l4546,
                            })}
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
                            {f && app && WorkIq.can("workiqAIAssist") && (
                                <button
                                    type="button"
                                    data-active={state.panel == "ai"}
                                    data-ask-pulseiq
                                    title={$L.l2118}
                                    onclick={() => setPanel("ai")}
                                >
                                    <i class="vp:i-[octicon--sparkle-fill-24] vp:text-primary" />
                                    <span>{$L.l2118}</span>
                                </button>
                            )}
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
                            {(app == "wordcraft" || app == "gridcraft" || app == "deckcraft") &&
                                rank >= 3 &&
                                m(Rail, { items: railFor(app) })}
                            <div data-frame-wrap data-presenting={state.presenting || undefined}>
                                {state.sel &&
                                    canvasOn() &&
                                    m(SelectionBar, {
                                        x: state.sel.x,
                                        y: state.sel.y,
                                        dock: app == "gridcraft" || app == "deckcraft",
                                        summary: app == "gridcraft" || app == "deckcraft" ? state.sel.text : undefined,
                                        tools: selFor(app, rank),
                                    })}
                                {[
                                    <iframe
                                        key={state.frameKey}
                                        title={f.name}
                                        onload={(e: Event) =>
                                            // viewers: read-only, no download; commenters (not PDFs, which annotate with the mouse): read-only + Add comment
                                            (rank < 2 || (rank == 2 && app != "pdfcraft")) &&
                                            WorkIq.guardViewOnly(e.target as HTMLIFrameElement, blockedNudge, rank < 2)
                                        }
                                        src={WorkIq.editorSrc(app, $V.user.me?.name)}
                                        allow="fullscreen; clipboard-read; clipboard-write"
                                        oncreate={({ dom }) => {
                                            frame = dom as HTMLIFrameElement;
                                            link?.disconnect();
                                            link = WorkIq.connect({
                                                frame: dom as HTMLIFrameElement,
                                                app,
                                                name: f.name,
                                                load: () => WorkIq.api.content(f.id),
                                                // viewers and commenters open a read-only session: nothing is saved back (commenters add comments through the server)
                                                save:
                                                    rank >= 3
                                                        ? (bytes) =>
                                                              WorkIq.api.saveContent(f.id, bytes).then(
                                                                  (x) =>
                                                                      (state.file = {
                                                                          ...state.file!,
                                                                          ...x,
                                                                          role: state.file!.role,
                                                                          owner: x.owner || state.file!.owner,
                                                                      }),
                                                              )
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
                                            [rank >= 2, WorkIq.can("workiqAIAssist"), rank >= 3].filter(Boolean)
                                                .length < 2
                                        }
                                    >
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
                                            file: f,
                                            anchor: commentAnchor,
                                            jump: commentJump,
                                            focus: m.route.param("comment"),
                                            compose: state.compose,
                                            close: () => setPanel("comments"),
                                            count: (n) => ((state.openComments = n), m.redraw()),
                                        })}
                                    {state.panel == "versions" &&
                                        m(WorkIqVersions, {
                                            file: f,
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
