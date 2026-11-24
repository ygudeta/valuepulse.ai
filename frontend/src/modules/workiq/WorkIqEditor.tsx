import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { PageWrapper } from "@elements/PageWrapper";
import { FloatingPopper } from "@elements/FloatingPopper";
import { WorkIq } from "@modules/workiq/workiq";
import { WorkIqDialog } from "@modules/workiq/WorkIqDialog";
import { WorkIqShare } from "@modules/workiq/WorkIqShare";
import { WorkIqMove } from "@modules/workiq/WorkIqMove";
import { WorkIqTemplatePicker } from "@modules/workiq/WorkIqTemplatePicker";
import { WorkIqAssistant } from "@modules/workiq/WorkIqAssistant";
import { WorkIqVersions } from "@modules/workiq/WorkIqVersions";
import { WorkIqMenu } from "@modules/workiq/WorkIqMenu";
import { editorMenus } from "@modules/workiq/WorkIqEditorMenus";
import { loadFromDataSource } from "@modules/workiq/WorkIqDataSource";
import { saveSheetToDatabase } from "@modules/workiq/WorkIqSaveToDatabase";
import { WorkIqChartGallery, WorkIqVisualViewer, visualsHere, type VisualSpec } from "@modules/workiq/WorkIqCharts";

type Panel = "" | "ai" | "versions";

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
        save: "loading" as WorkIq.SaveState,
        saveError: "",
        renaming: false,
        renameValue: "",
        panel: (m.route.param("ai") == "1" || stored ? "ai" : "") as Panel,
        seed: { text: "", n: 0 },
        frameKey: 0,
        downloadNext: "" as "" | "pdf",
        /** A DeckCraft slideshow WorkIQ started: "full" fills the screen, "presenter" fills the tab beside a presenter window. */
        presenting: "" as "" | "full" | "presenter",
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
            .catch((e) => (state.error = e?.code == 404 ? $L.l2422 : (e?.response?.message ?? $L.l104)))
            .finally(() => m.redraw());
    reload();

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

    return {
        onremove: () => {
            link?.disconnect();
            clearInterval(showPoll);
            clearInterval(visualPoll);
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
                            <div data-doc-title>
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
                                {f && rank >= 2 && (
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
                                {f && rank < 2 && <span class="vp:badge vp:badge-sm">{$L.l2029}</span>}
                                {f && rank == 2 && (
                                    <span class="vp:badge vp:badge-soft vp:badge-sm vp:badge-info" title={$L.l2421}>
                                        {$L.l2420}
                                    </span>
                                )}
                                {f && !f.isOwner && (
                                    <small class="vp:opacity-60">
                                        · {$L.l2040}: {f.owner}
                                    </small>
                                )}
                            </div>
                            {/** Menu bar */}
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
                            {f && (
                                <button
                                    type="button"
                                    data-active={state.panel == "versions"}
                                    title={$L.l2140}
                                    onclick={() => setPanel("versions")}
                                >
                                    <i class="vp:i-[solar--history-linear]" />
                                </button>
                            )}
                            {f && app == "wordcraft" && (
                                <button type="button" title={$L.l2153} onclick={() => exec("view.commentsPane")}>
                                    <i class="vp:i-[solar--chat-line-linear]" />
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
                    {state.error ? (
                        <div data-workiq-empty>
                            <i class="vp:i-[solar--danger-triangle-bold-duotone]" />
                            <b>{state.error}</b>
                        </div>
                    ) : f && !app ? (
                        <div data-workiq-empty>
                            <i class={WorkIq.kindIcon[f.kind]} />
                            <b>{$L.l2035}</b>
                        </div>
                    ) : f && app ? (
                        <div data-editor-body>
                            {rank < 2 && (
                                <div data-view-only-bar>
                                    <i class="vp:i-[hugeicons--view]" />
                                    <span>
                                        <b>{$L.l4463}</b> {$L.l4464}
                                    </span>
                                </div>
                            )}
                            <div data-frame-wrap data-presenting={state.presenting || undefined}>
                                {[
                                    <iframe
                                        key={state.frameKey}
                                        title={f.name}
                                        onload={(e: Event) => rank < 2 && WorkIq.guardViewOnly(e.target as HTMLIFrameElement, () => $U.toast.open({ type: "warning", message: $L.l4465 }))}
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
                                                // viewers open a read-only session: nothing is saved back
                                                save:
                                                    rank >= 2
                                                        ? (bytes) =>
                                                              WorkIq.api.saveContent(f.id, bytes).then(
                                                                  (x) =>
                                                                      (state.file = {
                                                                          ...state.file!,
                                                                          ...x,
                                                                          role: state.file!.role,
                                                                      }),
                                                              )
                                                        : null,
                                                saveCopy: async (name, bytes) => {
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
                    ) : (
                        <div class="vp:m-4 vp:grow vp:skeleton vp:rounded-xl" />
                    )}
                </section>,
            );
        },
    };
};
