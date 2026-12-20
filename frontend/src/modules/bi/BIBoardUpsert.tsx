import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { createCodeEditor } from "@core/monacoEditor";
import { $V } from "@core/values";
import { $A } from "@core/associatives";
import { FormInput } from "@elements/FormInput";
import { ScrollThumb } from "@elements/ScrollThumb";
import { FormTextarea } from "@elements/FormTextarea";
import { FormSchedule } from "@elements/FormSchedule";
import { ChatInput, type ChatAttachment } from "@modules/aichats/ChatInput";
import { speak, canSpeak } from "@modules/aichats/voice";

const tx = (s: string) => s;
import { DialogControls } from "@elements/DialogControls";
import { FloatingPopper } from "@elements/FloatingPopper";
import { BIWidgetsGrid } from "@modules/bi/BIWidgetsGrid";
import { SkeletonBIBoard } from "@modules/bi/BIBoardView";
import { BIWidgetQuery } from "@modules/bi/BIWidgetQuery";
import { BIPalettePicker } from "@modules/bi/BIPalettePicker";
import { analysisOnPage, BIFilterScopes, BIPageTabs, resolvePage, widgetsOnPage } from "@modules/bi/BIBoardPages";
import { BIBoardSources } from "@modules/bi/BIBoardSources";
import { BIBoardAnalysis } from "@modules/bi/BIBoardAnalysis";
import { BIBuildTrace, newBuildTrace, recordTrace, type BuildTrace } from "@modules/bi/BIBuildTrace";
import { BIWidgetModify } from "@modules/bi/BIWidgetModify";
import { applySentence } from "@modules/bi/BIRulesPanel";
import { fillTables as fetchTableRows, storedOption, stripFetchedRows, tablesToFill } from "@modules/bi/biLive";
import { keepKpiLook, needsQuery, rememberApplied } from "@modules/bi/widgetApply";
import { restoreCalcFields } from "@modules/bi/BICalcEditor";
import { flushWidgetHtml } from "@modules/bi/BIWidgetTools";
import { BIBoardSemantics } from "@modules/bi/BIBoardSemantics";
import { ConversationList } from "@modules/aichats/ConversationList";

interface BIBoardUpsert extends VPTypeApp.DialogAttributes {
    entity?: VPTypeBI.BoardLight;
    sources?: VPTypeBI.BoardFull["sources"];
    auto?: boolean;
    prompt?: string;
    callback?: () => void;
}

export const BIBoardUpsert: m.ClosureComponent<BIBoardUpsert> = ({ attrs }) => {
    let gridID = $U.random.id(),
        skeleton = null as null | VPTypeBI.BoardFull,
        widgetsDOM = null as null | HTMLElement,
        conversationsDOM = null as null | HTMLElement,
        generateBoardStateful = () => {},
        /** attached dashboards to rebuild, a voice-chat turn, and the input's "listen again" */
        references = [] as Array<ChatAttachment & { id?: string }>,
        spoken = false,
        talkAgain = undefined as undefined | (() => void),
        board = {
            name: $L.l457 + " " + $U.date.local(new Date()),
            note: "",
            status: "active",
            schedule: null,
            schedules: null,
            widgets: [],
            sources: [],
            ...(attrs.entity || {}),
        } as unknown as VPTypeBI.BoardFull;
    /**
     * Unsaved work: what the board holds that a reload would lose (name, pages, widgets and their queries and
     * options; not grid positions, which GridStack settles on its own). Compared with the last save on tab close.
     */
    const boardPrint = () => {
        try {
            return JSON.stringify([
                board.name,
                (board as any).note,
                (board.pages ?? []).map((p: any) => [p.id, p.name]),
                // rows the editor fetched for a table are not a change (they are never saved)
                (board.widgets ?? []).map((w: any) => [w.id, w.type, w.name, w.page, w.query, storedOption(w), w.display]),
                (board as any).filters,
                board.palette,
            ]);
        } catch {
            return "";
        }
    };
    let savedPrint = "";
    /** the browser asks before a tab with unsaved dashboard work closes or reloads (an AI build is minutes of work) */
    const warnUnsaved = (e: BeforeUnloadEvent) => {
        if (status.save.busy || !(board.widgets ?? []).length || boardPrint() == savedPrint) return;
        e.preventDefault();
        e.returnValue = "";
    };
    window.addEventListener("beforeunload", warnUnsaved);
    const { entity, callback } = attrs,
        { resizeObserver, codeEditorInstance, codeEditorContainer } = createCodeEditor(),
        initializeData = async () => {
            entity && (await biboardState.get().then(setBoard));
            board.sources?.push(...(attrs.sources || []));
            savedPrint = boardPrint();
            entity && fillTables();
            getAndSetSemantics();
            attrs.auto && generateBoard();
        },
        /**
         * The saved board keeps a table's query, not its rows (the viewer streams them): the editor fetches the rows of
         * tables that came without any, so the canvas shows them and the Targets and rules panel sees their columns.
         * The rows are transient: never saved, sent to the server or counted as an unsaved change (see storedOption).
         */
        fillTables = () => {
            const id = board.id ?? entity?.id,
                empty = tablesToFill(board.widgets);
            if (!id || !empty.length) return;
            fetchTableRows(String(id), empty)
                .then(() => reloadWidgetsGrid())
                .catch(() => {});
        },
        status = {
            save: { busy: false },
            apply: { busy: false },
            isSaved: !!entity,
        },
        current = {
            tab: "vibe" as "vibe" | "model",
            widget: undefined as undefined | VPTypeBI.WidgetCompound,
            /** Page (tab) on the canvas; undefined on a single-page board. */
            page: undefined as undefined | string,
        },
        dialog = attrs as Required<VPTypeApp.DialogAttributes>,
        session = $U.random.id(),
        transient = {} as VPTypeAIChats.Transient,
        conversations = [] as VPTypeAIChats.Conversations,
        /** Business-user view of how the current dashboard is being built (see BIBuildTrace). */
        buildTrace = newBuildTrace() as BuildTrace,
        hub = {
            url: $V.api.hub.endpoints.dashboard,
            onconnect: (connection) => {
                guardSession(connection);
                initializeData();
                connection.off($V.api.hub.events.dashboardPreview);
                connection.on($V.api.hub.events.dashboardPreview, (response) => {
                    skeleton = response;
                    reloadWidgetsGrid();
                });
            },
            connected: false,
        } as VPTypeApp.HubInstance,
        biboardState = $U.http.document<VPTypeBI.BoardFull>({
            path: $V.api.endpoints.bi.document,
            params: { sessionId: session, id: entity?.id },
            status: attrs._status,
        }),
        setBoard = (newBoard: VPTypeBI.BoardFull, reload = true) => {
            const before = new Set((board.pages ?? []).map(({ id }) => id)),
                palette = board.palette;
            Object.assign(board, newBoard);
            // an AI turn returns the board without the owner's palette choice: keep it
            board.palette = newBoard.palette || palette;
            skeleton = null;
            // a page the AI just added is where the new widgets are: show it; otherwise stay on the same page
            const added = before.size ? board.pages?.find(({ id }) => !before.has(id)) : undefined;
            current.page = added?.id ?? resolvePage(board, current.page);
            reload && reloadWidgetsGrid();
        },
        /** Show another page; the editor follows to a widget on it. */
        showPage = (id?: string) => {
            current.page = id;
            current.widget = undefined;
            reloadWidgetsGrid();
        },
        fallbackCurrentWidget = () => {
            const onPage = widgetsOnPage(board, current.page);
            onPage.some(({ id }) => id == current.widget?.id) || (current.widget = onPage[0]);
            //undefined return for onbeforeupdate
        },
        upsertWidget = (updateQuery?: boolean) => {
            const currentWidget = current.widget;
            if (!currentWidget) return;
            // only the card's looks changed: asking the server would rewrite the query and lose the value
            if (!needsQuery(currentWidget, updateQuery)) return;
            const instruction = currentWidget.instruction;
            // a widget is dropped at tile size (3×2); as a chart that is too small and the plot spilled out of the
            // card, so a new chart or table gets a chart's room (6×4) where it was dropped
            const grown = !!currentWidget._temp?.new && growDropped(currentWidget);
            const payload = getWidgetPayload(currentWidget);
            updateQuery && (payload.update = { query: true });
            status.apply.busy = currentWidget._temp.updating = true;
            console.log(
                currentWidget._temp.new ? $V.api.hub.methods.widgetCreate : $V.api.hub.methods.widgetUpdate,
                payload,
                session,
            );
            hub.connection
                ?.invoke(
                    currentWidget._temp.new ? $V.api.hub.methods.widgetCreate : $V.api.hub.methods.widgetUpdate,
                    payload,
                    session,
                )
                .then((response) => {
                    // keep the user's display choices if the response omits them; the AI instruction is one-off
                    const display = currentWidget.display,
                        semantic = currentWidget.semantic;
                    Object.assign(currentWidget, keepKpiLook(currentWidget, response, instruction));
                    // the dataset picked in the Model tab stays picked: the response may name the table another way
                    // (or not at all), which left the Semantic field on "Select option"
                    if (semantic && !board.semantics?.some(({ id }) => id == currentWidget.semantic))
                        currentWidget.semantic = semantic;
                    restoreCalcFields(board, currentWidget);
                    currentWidget.display = response.display ?? display;
                    currentWidget.instruction = undefined;
                    rememberApplied(currentWidget, true);
                    currentWidget._temp.type = response.type;
                    // charts draw from their view: an empty option ({}) would wipe the canvas, so redraw from the view instead
                    if ((response.option as any)?.series && !grown) currentWidget._temp.chart?.setOption(response.option, true);
                    else reloadWidgetsGrid();
                    console.log(`response: ${currentWidget._temp.new ? "create" : "update"}: widget`, response);
                })
                .catch((e: any) => {
                    // the server's reason (e.g. a field that isn't on the table), not a silent spinner
                    console.log(e);
                    const why = String(e?.message ?? "").replace(/^.*HubException:\s*/, "").replace(/^Processing failed:\s*/, "");
                    $U.toast.open({ type: "error", message: why || $L.l104 });
                })
                .finally(() => {
                    status.apply.busy = currentWidget._temp.updating = false;
                    m.redraw();
                });
        },
        saveBoard = async () => {
            status.save.busy = true;
            const payload = await getBoardPayload();
            $U.http
                .query({
                    body: payload,
                    method: status.isSaved
                        ? "PUT" //Edit
                        : "POST", //Add
                    url: status.isSaved
                        ? $V.api.endpoints.bi.document //Edit
                        : $V.api.endpoints.bi.collection, //Add
                    params: status.isSaved ? { id: board?.id || entity?.id } : {},
                    status: status.save,
                })
                .then((response) => {
                    setBoard(response.data || response, false);
                    savedPrint = boardPrint();
                    fillTables();
                    $U.toast.open({
                        type: "success",
                        message: board.name + " : " + $L.l106,
                    });
                    document.body.click();
                    callback?.();
                    status.isSaved = true;
                });
        },
        /** dashboards to rebuild (Power BI, Tableau, a screenshot or PDF): read on attach, sent with the prompt */
        attachReferences = (files: Array<File>) => {
            for (const file of files) {
                const item: ChatAttachment & { id?: string } = { name: file.name, status: "reading", detail: tx("Reading the dashboard…") };
                references.push(item);
                const form = new FormData();
                form.append("file", file);
                fetch(`${$V.api.endpoints.root}/bi/reference`, { method: "POST", body: form, credentials: "include" })
                    .then(async (res) => {
                        const out = await res.json().catch(() => null);
                        if (!res.ok) throw new Error(out?.message ?? tx("This file couldn't be read as a dashboard."));
                        item.id = out.id;
                        item.status = "ready";
                        const kind =
                            out.kind == "powerbi" ? "Power BI" : out.kind == "tableau" ? "Tableau" : out.kind == "pdf" ? "PDF" : tx("Screenshot");
                        item.icon =
                            out.kind == "powerbi"
                                ? "vp:i-[solar--chart-square-bold-duotone]"
                                : out.kind == "tableau"
                                  ? "vp:i-[solar--widget-5-bold-duotone]"
                                  : "vp:i-[solar--gallery-bold-duotone]";
                        const pages = out.pages?.length ?? 0;
                        item.detail = [
                            kind,
                            pages > 1 ? `${pages} ${tx("pages")}` : null,
                            `${out.visuals} ${tx("visuals")}`,
                            out.measures ? `${out.measures} ${tx("formulas")}` : null,
                        ]
                            .filter(Boolean)
                            .join(" · ");
                        // a file's caveat (e.g. DAX isn't readable in a .pbix); a picture's style notes stay in the plan
                        if ((out.kind == "powerbi" || out.kind == "tableau") && (out.notes ?? []).length) item.detail += ` — ${out.notes[0]}`;
                    })
                    .catch((e) => {
                        item.status = "error";
                        item.detail = String(e?.message ?? e);
                    })
                    .finally(() => m.redraw());
            }
            m.redraw();
        },
        generateBoard = () => {
            if (references.some((r) => r.status == "reading")) {
                $U.toast.open({ type: "info", message: tx("Still reading the attached dashboard: one moment.") } as any);
                return;
            }
            const ready = references.filter((r) => r.status == "ready" && r.id);
            const message =
                transient.html?.trim() ||
                attrs.prompt ||
                (ready.length ? tx("Rebuild the attached dashboard on this data, page by page.") : undefined);
            // "mark revenue below plan in red" on the selected widget: a visible rule with its explanation and Undo
            // in the widget's Targets and rules panel (no model run, nothing hidden)
            if (
                message &&
                current.widget &&
                applySentence(current.widget, message, (rules) => {
                    (current.widget!.display ??= {}).rules = rules;
                    reloadWidgetsGrid();
                })
            ) {
                transient.html = attrs.prompt = undefined;
                current.tab = "model";
                m.redraw();
                return;
            }
            // no data source: the agent would have nothing to build from; say so before spending a run
            if (message && !board.sources?.length) {
                $U.toast.open({ type: "warning", message: $L.l1270 });
                return;
            }
            if (message) {
                transient.html = attrs.prompt = undefined;
                conversations.length = 0;
                Object.assign(buildTrace, newBuildTrace());
                m.redraw();
                conversations.push(
                    { type: "prompt", html: ready.length ? `${message}\n\n📎 ${ready.map((r) => r.name).join(", ")}` : message },
                    { type: "thought", steps: [] },
                );
                transient.asking = true;
                console.log("generate_dashboard_invoke", $V.api.hub.methods.dashboardCreate, {
                    userPrompt: message,
                    sessionId: session,
                    sources: board.sources?.map(({ from, entity }: any) => ({ from, entity: String(entity?.id) })),
                });
                hub.connection
                    ?.invoke($V.api.hub.methods.dashboardCreate, {
                        userPrompt: message,
                        sessionId: session,
                        sources: board.sources?.map(({ from, entity }: any) => ({ from, entity: String(entity?.id) })),
                        // Lets the server notice a lost session (it would otherwise drop these widgets).
                        widgetPlacements: savedWidgetPlacements(),
                        // pages added or renamed here, and the one the user is on (new widgets go there)
                        pages: board.pages ?? [],
                        activePage: current.page,
                        // filter scope changes and removed filters (so the next turn doesn't bring them back)
                        filters: board.filters,
                        // a Power BI / Tableau dashboard or a screenshot to rebuild
                        references: ready.map((r) => r.id),
                    })
                    .then((response) => {
                        // A failed run throws; only a real board may replace the one on screen.
                        response && Array.isArray(response.widgets) && (setBoard(response), fillTables());
                        // rebuilt: the files are done with
                        if (ready.length) references.splice(0, references.length, ...references.filter((r) => !ready.includes(r)));
                        // a spoken request gets a spoken answer, then listens again (hands-free)
                        if (spoken && canSpeak() && response?.widgets) {
                            const n = response.widgets.filter((w: any) => w.type != "html").length;
                            speak(`${tx("Your dashboard is ready")}: ${response.name ?? ""}, ${n} ${tx("views")}.`, () => talkAgain?.());
                        }
                        console.log("generate board response", response);
                        transient.shadow = undefined;
                    })
                    .catch((error) => {
                        transient.error = error;
                        // SignalR prefixes server messages with "An unexpected error occurred invoking ... HubException: ".
                        const text = String(error?.message ?? error ?? "").replace(/^.*HubException:\s*/s, "");
                        buildTrace.error = text || $L.l104;
                    })
                    .finally(() => {
                        transient.asking = false;
                        spoken = false;
                        m.redraw();
                    });
            }
        },
        getAndSetSemantics = (attempt = 0) => {
            if (!board.sources?.length) return (board.semantics = undefined);
            hub.connected &&
                hub.connection
                    ?.invoke($V.api.hub.methods.semanticsGet, {
                        userPrompt: "",
                        sessionId: session,
                        sources: board.sources?.map(({ from, entity }) => ({ from, entity: entity.id })),
                    })
                    .then((response) => {
                        board.semantics = response;
                        // metric views need a key check on the warehouse; when it was still running (cold warehouse)
                        // the server sent the tables first: ask again so the metric views appear once it is done
                        const hasViews = response?.some((item: { type?: string }) => item?.type == "metric_view");
                        !hasViews && attempt < 3 && setTimeout(() => getAndSetSemantics(attempt + 1), 12000);
                    })
                    .catch(console.log)
                    .finally(() => m.redraw());
        },
        getWidgetPayload = (widget = {} as VPTypeBI.WidgetCompound) =>
            $U.object.deepCleanClone(widget, ["_temp", "owner", "created"], (cloned) => {
                // dataset fields travel as their id (the server looks them up); a calculated field travels whole,
                // because its SQL lives on the board, not in the dataset
                const field = (f: any) =>
                    String(f?.id ?? "").startsWith("calc:")
                        ? { id: f.id, name: f.name, label: f.label, flag: f.flag, type: f.type, expression: f.expression }
                        : f.id;
                cloned.metrics = {
                    x: cloned.metrics?.x?.map(field) || [],
                    y: cloned.metrics?.y?.map(field) || [],
                    single: cloned.metrics?.single?.map(field) || [],
                } as any;
                if (cloned.type == "html") {
                    cloned.option.value = flushWidgetHtml(widget);
                }
                // table rows the editor fetched are never saved or sent: the widget keeps the option it was stored with
                stripFetchedRows(widget, cloned);
            }),
        savedWidgetPlacements = () =>
            board.widgets
                ?.filter((widget) => widget?.id && !widget._temp?.new)
                // "" = the first page (the server clears the widget's page)
                .map(({ id, grid, page }) => ({ id, grid, page: page ?? "" })) ?? [],
        /** Save payload without the thumbnail export; enough to rebuild the server session. */
        getSessionPayload = () =>
            $U.object.deepCleanClone(board, ["_temp", "owner", "created", "widgets", "counts", "images"], (cloned) => {
                cloned.sources = cloned.sources?.map(({ from, entity }: any) => ({
                    from,
                    entity: entity?.id ?? entity,
                })) as any;
                cloned.widgets = board.widgets?.filter((widget) => !widget._temp?.new).map(getWidgetPayload) as any;
            }),
        /**
         * The server keeps the board being edited in an in-memory session (2h idle, lost on restart). When a call
         * finds it gone the server answers SESSION_EXPIRED; rebuild it from the board on screen and retry once,
         * so edits and unsaved widgets survive. Wrapped once per connection; every BI component shares it.
         */
        guardSession = (connection: any) => {
            if (!connection || connection.__vpSessionGuard) return;
            connection.__vpSessionGuard = true;
            const invoke = connection.invoke.bind(connection);
            connection.invoke = async (method: string, ...args: Array<any>) => {
                try {
                    return await invoke(method, ...args);
                } catch (error: any) {
                    if (
                        method == $V.api.hub.methods.sessionRestore ||
                        !String(error?.message ?? error).includes("SESSION_EXPIRED")
                    )
                        throw error;
                    console.warn("dashboard_session_restore", method);
                    await invoke($V.api.hub.methods.sessionRestore, getSessionPayload(), session);
                    return invoke(method, ...args);
                }
            };
        },
        getBoardPayload = async () => {
            const images = await $U.export.image(widgetsDOM, true, 0.25);
            return $U.object.deepCleanClone(board, ["_temp", "owner", "created", "widgets", "counts"], (cloned) => {
                cloned.sources = cloned.sources?.map(({ from, entity }) => ({ from, entity: entity.id })) as any;
                cloned.widgets = board.widgets?.map(getWidgetPayload) as any;
                cloned.images = images;
            });
        },
        /** Grows a dropped widget that became a chart/table to at least 6×4 (inside the 12 columns); true if it changed. */
        growDropped = (widget: VPTypeBI.WidgetCompound) => {
            const type = String(widget.type || (widget as any)._temp?.type || ""),
                grid = widget.grid;
            if (!grid || !type || type == "kpi" || type == "html") return false;
            const w = Math.max(grid.w ?? 0, 6),
                h = Math.max(grid.h ?? 0, 4);
            if (w == grid.w && h == grid.h) return false;
            Object.assign(grid, { w, h, x: Math.min(grid.x ?? 0, 12 - w) });
            return true;
        },
        reloadWidgetsGrid = () => {
            gridID = $U.random.id();
            m.redraw();
        };

    dialog._screen.size = "jumbo";
    // a dashboard is built on the full screen, like any BI canvas (not a pop-out)
    dialog._screen.max = true;
    dialog._screen.className = "BIBoardUpsert";
    $U.socket.connect(hub)?.listen({
        transient,
        conversations,
        transform: (response) => {
            recordTrace(buildTrace, response);
            setTimeout(
                () =>
                    requestAnimationFrame(() => {
                        conversationsDOM
                            ?.querySelector(".BIBuildTrace")
                            ?.scrollIntoView({ behavior: "smooth", block: "end" });
                    }),
                200,
            );
            return {
                title: response.step,
                items: response.data?.map?.((title: any) => ({ title: title?.title || title })),
            };
        },
    });
    //Load for proto only
    // a prompt from the dashboards page without its data: it waits, typed in, until a source is chosen
    if (attrs.prompt && !(attrs.auto && attrs.sources?.length)) {
        transient.html = attrs.prompt;
        attrs.prompt = undefined;
    }
    $V.api.isProto && initializeData();

    /** Starter prompts on an empty board: a click puts the prompt in the composer, ready to edit or send. */
    const starters = (source: string) =>
        [
            {
                icon: "vp:i-[solar--chart-square-bold-duotone]",
                title: $L.l3106,
                text: $L.l3107,
            },
            {
                icon: "vp:i-[solar--graph-up-bold-duotone]",
                title: $L.l3108,
                text: $L.l3109,
            },
            {
                icon: "vp:i-[solar--documents-bold-duotone]",
                title: $L.l3110,
                text: $L.l3111,
            },
            {
                icon: "vp:i-[solar--ranking-bold-duotone]",
                title: $L.l3112,
                text: $L.l3113,
            },
        ].map((s) => ({ ...s, text: s.text.replace("%s", source) }));
    const usePrompt = (text: string) => {
        transient.html = text;
        // the composer reads a handed-over prompt only when it is created: type it in, as if the person had
        const box = document.querySelector<HTMLTextAreaElement>("[data-aside-chat] textarea");
        if (box) {
            box.value = text;
            box.dispatchEvent(new Event("input", { bubbles: true }));
            box.focus();
            box.setSelectionRange(text.length, text.length);
        }
        m.redraw();
    };
    const stageOrder = ["request", "data", "definitions", "model", "plan", "analysis", "results"] as const;
    /** The board's canvas before it has widgets: what to ask (with the sources), or the dashboard taking shape. */
    const canvasEmpty = (asking: boolean): m.Children => {
        const names = (board.sources ?? []).map((s: any) => s?.entity?.name).filter(Boolean) as Array<string>;
        if (asking) {
            const now = stageOrder
                .map((n) => (buildTrace.stages as any)[n]?.title)
                .filter(Boolean)
                .pop();
            return (
                <div data-canvas-building>
                    <p>
                        <i class={$A.icons.ui.spinnerRing} />
                        <span>{now ?? $L.l3114}</span>
                    </p>
                    <div data-ghost-kpis>
                        {[0, 1, 2, 3].map(() => (
                            <span data-ghost />
                        ))}
                    </div>
                    <div data-ghost-charts>
                        <span data-ghost data-ghost-wide />
                        <span data-ghost />
                    </div>
                    <span data-ghost data-ghost-table />
                </div>
            );
        }
        return (
            <div data-canvas-start>
                <i data-start-mark class="vp:i-[solar--widget-5-bold-duotone]" />
                <h2>{$L.l3115}</h2>
                {names.length ? (
                    <p>
                        {$L.l2450}{" "}
                        {names.map((n, i) => (
                            <>
                                {i > 0 && ", "}
                                <b>{n}</b>
                            </>
                        ))}
                        {". "}
                        {$L.l3116}
                    </p>
                ) : (
                    <p>{$L.l3117}</p>
                )}
                {!!names.length && (
                    <div data-starters>
                        {starters(names.join(" and ")).map((s) => (
                            <button type="button" onclick={() => usePrompt(s.text)}>
                                <i class={s.icon} />
                                <b>{s.title}</b>
                                <small>{s.text}</small>
                            </button>
                        ))}
                    </div>
                )}
                {buildTrace.error && (
                    <p data-start-error>
                        <i class="vp:i-[hugeicons--alert-02]" />
                        <span>{buildTrace.error}</span>
                    </p>
                )}
                <small data-start-manual>
                    {$L.l3118} <b>{$L.l280}</b> {$L.l3119}
                </small>
            </div>
        );
    };
    return {
        onremove: () => {
            window.removeEventListener("beforeunload", warnUnsaved);
            $U.socket.disconnect(hub);
            resizeObserver?.disconnect();
            codeEditorInstance.dispose();
        },
        view: ({ attrs: {} }) => {
            const isSaving = status.save.busy,
                isApplying = status.apply.busy,
                isAsking = transient.asking,
                isBusy = attrs._status?.busy || isSaving || isApplying || isAsking,
                isHubConnected = hub.connected,
                isVibe = current.tab == "vibe",
                currentWidget = current.widget;
            return (
                <>
                    {/* Vibe: the conversation is the left column (sources a compact strip above it) */}
                    <aside
                        data-aside-chat={isVibe ? "true" : "false"}
                        data-has-conversation={conversations.length ? "true" : "false"}
                    >
                        <header>
                            <h3 class="vp:sh-text-gradient-linear vp:text-lg vp:font-semibold">{$L.l008}</h3>
                            {/** Tabs Buttons */}
                            <div class="vp:join">
                                {/** Vibe Tab */}
                                {m(FloatingPopper, {
                                    options: { mode: "tooltip" },
                                    anchor: (
                                        <button
                                            class="vp:join-item vp:btn vp:btn-sm"
                                            data-tab-active={isVibe}
                                            onclick={() => (current.tab = "vibe")}
                                        >
                                            <i class={$A.icons.ui.sparkleFill} />
                                            {$L.l615}
                                        </button>
                                    ),
                                    content: $L.l458,
                                })}
                                {/** Model Tab*/}
                                {m(FloatingPopper, {
                                    options: { mode: "tooltip" },
                                    anchor: (
                                        <button
                                            class="vp:join-item vp:btn vp:btn-sm"
                                            data-tab-active={!isVibe}
                                            onclick={() => (current.tab = "model")}
                                        >
                                            <i class={$A.icons.ui.databaseDT} />
                                            {$L.l616}
                                        </button>
                                    ),
                                    content: $L.l617,
                                })}
                            </div>
                        </header>
                        {/** Left side workbench */}
                        <section class="vp:flex">
                            <fieldset
                                disabled={isBusy}
                                data-scroll-content
                                class={`vp:flex vp:min-w-0 vp:grow vp:flex-col vp:px-5 vp:py-4 ${currentWidget ? "vp:self-start" : ""}`.trim()}
                            >
                                {isVibe
                                    ? /** Vibe - Sources */
                                      m(BIBoardSources, {
                                          board,
                                          getAndSetSemantics,
                                          loading: !!entity && !biboardState.touched,
                                      })
                                    : /** Model - Widget config */
                                      m(BIWidgetModify, {
                                          board,
                                          widget: currentWidget,
                                          onPageChange: showPage,
                                          apply: () => upsertWidget(),
                                          busy: isApplying,
                                          oninit: fallbackCurrentWidget,
                                          onbeforeupdate: fallbackCurrentWidget,
                                      })}
                            </fieldset>
                            {m(ScrollThumb, { invisible: true, padding: 5 })}
                        </section>
                        {isVibe ? (
                            /** AI Generate */
                            <footer>
                                <fieldset disabled={!isHubConnected} class="vp:grid vp:w-full vp:gap-4">
                                    {/** Conversations */}
                                    {!!conversations.length && (
                                        <div
                                            class="vp:grid vp:content-start vp:gap-4"
                                            data-chat-thread
                                            oncreate={({ dom }) => (conversationsDOM = dom as HTMLElement)}
                                        >
                                            {m(ConversationList, {
                                                // the build trace replaces the generic "thinking" steps
                                                list: conversations.filter(({ type }) => type != "thought"),
                                                size: "small",
                                                asking: transient.asking,
                                            })}
                                            {m(BIBuildTrace, {
                                                trace: buildTrace,
                                                working: transient.asking,
                                                onRetry: () => {
                                                    const last = [...conversations]
                                                        .reverse()
                                                        .find((c) => c.type == "prompt");
                                                    if (!last?.html) return;
                                                    transient.html = last.html as string;
                                                    generateBoardStateful?.();
                                                },
                                            })}
                                        </div>
                                    )}
                                    {/** Chat Input */}
                                    {m(ChatInput, {
                                        hub,
                                        transient,
                                        size: "small",
                                        // PulseIQ's controls: attach, dictate, voice chat, send
                                        controls: true,
                                        voice: true,
                                        onTalk: () => (spoken = true),
                                        attachments: {
                                            items: references,
                                            accept: ".pbix,.pbit,.zip,.twb,.twbx,.png,.jpg,.jpeg,.webp,.gif,.pdf",
                                            title: tx("Attach a dashboard to rebuild: Power BI (.pbix, .pbit), Tableau (.twb, .twbx), a screenshot or a PDF"),
                                            onAdd: attachReferences,
                                            onRemove: (i: number) => references.splice(i, 1),
                                        },
                                        disabled: isBusy,
                                        action: generateBoard,
                                        className: "vp:bg-secondary/3 vp:[&_textarea]:min-h-16!",
                                        placeholder: hub.waiting
                                            ? $L.l594 //Connecting
                                            : !isHubConnected
                                              ? $L.l596 //Not connected
                                              : transient.asking
                                                ? $L.l595 //Working
                                                : tx("Describe the dashboard, or attach a Power BI, Tableau file or screenshot to rebuild"),
                                        onMount: (ask, talk) => ((generateBoardStateful = ask), (talkAgain = talk)),
                                    })}
                                    {/** Generate button */}
                                    <button
                                        disabled={isBusy}
                                        class="vp:btn vp:sh-action-gradient vp:text-white"
                                        onclick={generateBoardStateful}
                                    >
                                        <i class={isAsking ? $A.icons.ui.spinnerRing : $A.icons.ui.aiLine} />
                                        {$L.l455}
                                    </button>
                                </fieldset>
                            </footer>
                        ) : (
                            /** Model Actions */
                            <footer>
                                <fieldset disabled={isBusy || !currentWidget} class="vp:join vp:w-full vp:*:flex-1">
                                    {/** Query */}
                                    {currentWidget?.type == "html" ||
                                        m(FloatingPopper, {
                                            options: { placement: "bottom-start", arrow: true },
                                            anchor: (
                                                <button class="vp:join-item vp:btn vp:btn-sm">
                                                    <i class={$A.icons.ui.databasePower} />
                                                    {$L.l298}
                                                </button>
                                            ),
                                            content: currentWidget ? (
                                                m(BIWidgetQuery, {
                                                    widget: currentWidget,
                                                    session,
                                                    hub,
                                                    upsertWidget,
                                                    getAndSetSemantics,
                                                    editor: {
                                                        instance: codeEditorInstance,
                                                        container: codeEditorContainer,
                                                    },
                                                })
                                            ) : (
                                                <></> //Use fragment (do not use null)
                                            ),
                                        })}
                                    {/** Apply */}
                                    {/* one Apply: it says "with AI" when the widget's instruction box has text */}
                                    {(() => {
                                        const withAI = !!currentWidget?.instruction?.trim();
                                        return (
                                            <button
                                                class={`vp:join-item vp:btn vp:btn-sm ${withAI ? "vp:sh-action-gradient vp:text-white" : "vp:btn-soft vp:btn-primary"} ${currentWidget ? "vp:border-primary/13" : ""}`.trim()}
                                                onclick={() => upsertWidget()}
                                            >
                                                <i
                                                    class={
                                                        isApplying
                                                            ? $A.icons.ui.spinnerRing
                                                            : withAI
                                                              ? $A.icons.ui.sparkleFill
                                                              : $A.icons.ui.checkSquare
                                                    }
                                                />
                                                {withAI ? $L.l1133 : $L.l419}
                                            </button>
                                        );
                                    })()}
                                </fieldset>
                            </footer>
                        )}
                    </aside>
                    <article>
                        <header>
                            {/* Semantics and the chart palette: one quiet toolbar group */}
                            <div data-canvas-tools>
                                {m(FloatingPopper, {
                                    options: { placement: "bottom-start", arrow: true },
                                    anchor: (
                                        <button class="vp:btn vp:btn-sm">
                                            <i class={$A.icons.repository.schema} />
                                            {$L.l441}
                                            <i class={$A.icons.ui.chevronDown} />
                                        </button>
                                    ),
                                    content: m(BIBoardSemantics, { board }),
                                })}
                                {/** Chart palette */}
                                {m(BIPalettePicker, { board, onChange: reloadWidgetsGrid })}
                            </div>
                            {/** Name (Title) */}
                            <h3 class="vp:m-auto vp:text-lg vp:font-medium vp:font-stretch-ultra-condensed">
                                {board.name}
                            </h3>
                            {/** Add & Save */}
                            <fieldset disabled={!board.sources?.length || isBusy} class="vp:join">
                                {/** Add Widget */}
                                {m(FloatingPopper, {
                                    options: { mode: "tooltip" },
                                    anchor: (
                                        <button
                                            class="new-widget grid-stack-item vp:join-item vp:btn vp:btn-sm"
                                            gs-w={3}
                                            gs-h={2}
                                        >
                                            <i class={`${$A.icons.ui.cursorAdd} vp:text-sm`} />
                                            {$L.l280}
                                        </button>
                                    ),
                                    content: $L.l618,
                                })}
                                {/** Save Board */}
                                {m(FloatingPopper, {
                                    options: { arrow: true },
                                    anchor: (
                                        <button class="vp:join-item vp:btn vp:btn-primary vp:btn-sm">
                                            <i class={isSaving ? $A.icons.ui.spinnerRing : $A.icons.ui.save} />
                                            {$L.l047}
                                        </button>
                                    ),
                                    content: (
                                        <fieldset class="vp:grid vp:w-72 vp:gap-4 vp:p-4" disabled={isBusy}>
                                            {/** Name */}
                                            {m(FormInput, {
                                                title: $L.l064,
                                                target: board,
                                                field: "name",
                                                required: true,
                                                className: "vp:[&_label]:input-sm",
                                            })}
                                            {/** Note */}
                                            {m(FormTextarea, {
                                                title: $L.l069,
                                                target: board,
                                                field: "note",
                                                className: "vp:[&_textarea]:textarea-sm",
                                            })}
                                            {/** Schedule */}
                                            {m(FormSchedule, {
                                                target: board,
                                                field: "schedule",
                                                title: $L.l333,
                                                required: true,
                                            })}
                                            {/** Data: live queries on open, or the data saved at the last refresh (Tableau's extract) */}
                                            <label data-board-datamode>
                                                <span>{$L.l1349}</span>
                                                <select
                                                    class="vp:select vp:select-sm"
                                                    onchange={(e: Event) =>
                                                        ((board as any).dataMode =
                                                            (e.target as HTMLSelectElement).value == "extract"
                                                                ? "extract"
                                                                : null)
                                                    }
                                                >
                                                    <option
                                                        value="live"
                                                        selected={(board as any).dataMode != "extract"}
                                                    >
                                                        {$L.l3089}
                                                    </option>
                                                    <option
                                                        value="extract"
                                                        selected={(board as any).dataMode == "extract"}
                                                    >
                                                        {$L.l3090}
                                                    </option>
                                                </select>
                                            </label>
                                            {/** Save */}
                                            <button class="vp:btn vp:btn-primary vp:btn-sm" onclick={saveBoard}>
                                                <i class={isSaving ? $A.icons.ui.spinnerRing : $A.icons.ui.save} />
                                                {$L.l047}
                                            </button>
                                        </fieldset>
                                    ),
                                })}
                            </fieldset>
                            {/** Remove all & Dialog controls */}
                            {m(DialogControls, {
                                dialog,
                                join: true,
                                arrow: true,
                                statuses: [{ busy: isBusy }],
                                /** Remove all widgets */
                                childBefore: m(FloatingPopper, {
                                    anchor: (
                                        <button
                                            disabled={!board.widgets?.length}
                                            class="vp:join-item vp:btn vp:btn-square vp:btn-sm"
                                        >
                                            <i class={$A.icons.ui.delete} />
                                        </button>
                                    ),
                                    items: [
                                        {
                                            id: "tooltip",
                                            mode: "tooltip",
                                            content: $L.l625,
                                        },
                                        {
                                            id: "confirm",
                                            placement: "bottom-end",
                                            arrow: true,
                                            content: (
                                                <ul class="vp:sh-menu">
                                                    <li data-menu-title>{$L.l625}?</li>
                                                    <li>
                                                        {" "}
                                                        <button
                                                            onclick={() => {
                                                                board._temp?.batchRemove(
                                                                    board.widgets?.map(({ id }) => id),
                                                                );
                                                                board.widgets = [];
                                                                document.body.click();
                                                            }}
                                                            class="vp:btn vp:btn-error vp:btn-sm"
                                                        >
                                                            <i class={$A.icons.ui.delete} />
                                                            {$L.l433}
                                                        </button>
                                                    </li>
                                                </ul>
                                            ),
                                        },
                                    ],
                                }),
                            })}
                        </header>
                        {/** Pages (tabs) */}
                        {m(BIPageTabs, {
                            board,
                            active: current.page,
                            editable: true,
                            onSelect: showPage,
                            onChange: () => m.redraw(),
                            onRemoveWidgets: (ids) =>
                                hub.connected &&
                                hub.connection
                                    ?.invoke($V.api.hub.methods.widgetSync, session, savedWidgetPlacements(), ids)
                                    .catch(console.log),
                        })}
                        {/** Filters on this page and where each applies */}
                        {m(BIFilterScopes, { board, page: current.page, onChange: () => m.redraw() })}
                        <section class="vp:relative">
                            <div data-scroll-content class="vp:grid vp:min-h-full vp:px-5 vp:py-2">
                                {/* the board's analysis belongs to its charts: not on an empty page (it covered the empty state) */}
                                {/* and only the page it was written about (a page added later starts clean) */}
                                {!skeleton &&
                                    m(BIBoardAnalysis, {
                                        analysis: analysisOnPage(board, (board as any).analysis, current.page),
                                    })}
                                {/** keyed by gridID to remount the grid; wrapped so its unkeyed sibling is allowed */}
                                {[
                                    <div class="vp:grid" key={gridID + (current.page ?? "")}>
                                        {skeleton
                                            ? /** Preview Skeleton */
                                              m(BIWidgetsGrid, { hub, session, board: skeleton, skeleton: true })
                                            : entity && !biboardState.touched
                                              ? /** Loading Skeleton */
                                                m(SkeletonBIBoard, { header: false })
                                              : /** Main Widgets */
                                                m(BIWidgetsGrid, {
                                                    board,
                                                    hub,
                                                    session,
                                                    page: current.page,
                                                    empty: canvasEmpty(!!isAsking),
                                                    mode: "edit",
                                                    disabled: isBusy,
                                                    active: isVibe ? $V.separator : current.widget?.id,
                                                    actions: {
                                                        select: (widget) => (current.widget = widget),
                                                        edit: (widget) => {
                                                            current.widget = widget;
                                                            current.tab = "model";
                                                        },
                                                        delete: (widget) =>
                                                            current.widget?.id == widget.id &&
                                                            (current.widget = undefined),
                                                    },
                                                    oncreate: ({ dom }) => (widgetsDOM = dom as HTMLElement),
                                                    onremove: () => (widgetsDOM = null),
                                                })}
                                    </div>,
                                ]}
                            </div>
                            {m(ScrollThumb, { padding: 5 })}
                        </section>
                    </article>
                </>
            );
        },
    };
};
