import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { WorkIq } from "@modules/workiq/workiq";
import { BuildSteps, BuildPage, workPanel, parseDoc, type WorkDoc, type WorkProgress } from "@modules/home/WorkPreview";
import { marked } from "marked";
import { WorkIqSourcesButton, WorkIqSourcesPill, type SourcesState } from "@modules/workiq/WorkIqSources";
import {
    voice,
    canVoice,
    start as voiceStart,
    finish as voiceFinish,
    stop as voiceStop,
    speak,
    speakStop,
} from "@modules/aichats/voice";

/** something the person pointed PulseIQ at with "@": a data product, asset, dashboard, KPI, table or WorkIQ file */
export type Ref = { kind: string; id: string; name: string; subtitle?: string; route?: string };
export const REF_ICON: Record<string, string> = {
    product: "vp:i-[solar--widget-6-bold-duotone] vp:text-primary",
    asset: "vp:i-[solar--database-bold-duotone] vp:text-info",
    dashboard: "vp:i-[solar--chart-square-bold-duotone] vp:text-secondary",
    kpi: "vp:i-[solar--graph-up-bold-duotone] vp:text-success",
    table: "vp:i-[solar--server-square-bold-duotone] vp:text-warning",
    file: "vp:i-[solar--file-text-bold-duotone] vp:text-base-content/60",
};
export const REF_LABEL: Record<string, string> = {
    product: $L.l2825,
    asset: $L.l3012,
    dashboard: $L.l3013,
    kpi: $L.l3014,
    table: $L.l2165,
    file: $L.l3015,
};

type Created = { id: string; name: string; kind: "deck" | "document" | "workbook" };
type Msg = {
    role: "user" | "assistant";
    text?: string;
    html?: string;
    sources?: Array<{ route: string; name: string; ns: Array<number> }>;
    /** a deck, report or workbook PulseIQ made and saved into the folder */
    created?: Created;
    building?: boolean;
    /** the build's steps (the thinking), kept after it's done */
    build?: WorkProgress;
    /** the thinking is expanded */
    open?: boolean;
    /** PulseIQ's reasoning steps for a question (live, then collapsed) */
    steps?: Array<string>;
    /** where this question's steps start in the shared conversation, and when it began */
    from?: number;
    started?: number;
    seconds?: number;
    error?: string;
};
type Format = "auto" | "document" | "slides" | "sheet";

/**
 * The panel's state survives navigating between folders. `building`: what's being made right now (the page in the middle
 * shows it). `handoff`: what PulseIQ just made, so the editor's PulseIQ panel carries on the conversation.
 */
export const workiqAsk = {
    open: false,
    seed: "",
    n: 0,
    building: null as WorkProgress | null,
    handoff: null as null | {
        fileId: string;
        prompt: string;
        title: string;
        seconds: number;
        questions: number;
        sources: Array<{ site: string; url: string }>;
    },
};

/** "create / make / write / build … a deck / report / sheet": a file to make, not a question */
const CREATE = /^(please\s+)?(create|make|write|draft|build|generate|prepare|produce|put together|turn|convert)\b/i;
const CREATE_ANYWHERE =
    /\b(create|make|write|draft|build|generate|prepare|produce|put together)\b[\s\S]{0,80}\b(report|deck|slides?|presentation|document|doc|brief|memo|excel|sheet|spreadsheet|workbook|pdf|one-pager|summary report|analysis|proposal)\b/i;
/** "provide / give / do deep research … executive summary / report / memo …": something to make, in any order */
const DELIVERABLE =
    /\b(executive summary|exec summary|summary report|report|brief(ing)?|memo|one-pager|white ?paper|proposal|analysis|deck|presentation|slides|workbook|spreadsheet|excel|document)\b/i;
const ASKS_FOR =
    /\b(create|make|write|draft|build|generate|prepare|produce|provide|give|compile|put together|turn|need|want|deliver|do)\b/i;
const wantsFile = (text: string) =>
    CREATE.test(text) ||
    CREATE_ANYWHERE.test(text) ||
    /\bdeep research\b/i.test(text) ||
    (DELIVERABLE.test(text) &&
        ASKS_FOR.test(text) &&
        !/^\s*(what|which|who|when|where|why|how|is|are|was|were|does|did)\b[^.?!]*\?\s*$/i.test(text));
const formatOf = (text: string, chosen: Format): Format =>
    chosen != "auto"
        ? chosen
        : /\b(deck|slides?|presentation|pptx|powerpoint)\b/i.test(text)
          ? "slides"
          : /\b(sheet|spreadsheet|workbook|excel|xlsx)\b/i.test(text)
            ? "sheet"
            : "document";
const nativeOf = (d: WorkDoc) => (d.kind == "deck" ? "pptx" : d.kind == "workbook" ? "xlsx" : "docx");
const iconOfKind = (kind?: string) =>
    kind == "deck"
        ? "vp:i-[vscode-icons--file-type-powerpoint]"
        : kind == "workbook"
          ? "vp:i-[vscode-icons--file-type-excel]"
          : "vp:i-[vscode-icons--file-type-word]";
const phaseText = (p?: string) =>
    (({ plan: $L.l2927, research: $L.l2928, write: $L.l2929, build: $L.l3008 }) as Record<string, string>)[p ?? ""] ??
    $L.l3009;

const STARTERS: Array<{ icon: string; text: string; create?: boolean }> = [
    { icon: "vp:i-[solar--document-text-linear]", text: "Summarize the files I worked on this week" },
    { icon: "vp:i-[solar--magnifer-linear]", text: "What do my files say about fuel costs?" },
    { icon: "vp:i-[vscode-icons--file-type-word]", text: "Write a 2-page brief on airline AI trends", create: true },
    {
        icon: "vp:i-[vscode-icons--file-type-powerpoint]",
        text: "Create a 6-slide deck on our Q1 priorities",
        create: true,
    },
    {
        icon: "vp:i-[vscode-icons--file-type-excel]",
        text: "Build an Excel workbook of airline profit by region",
        create: true,
    },
];

/**
 * The page in the middle while PulseIQ makes a file (like Gemini writing in a new Doc): the title, what it's doing, and
 * the document taking shape. The thinking stays in the Ask PulseIQ (in WorkIQ) panel on the right.
 */
export const WorkIqBuildPage: m.Component = {
    view: () => {
        const b = workiqAsk.building;
        if (!b) return null;
        return (
            <section data-workiq-buildpage>
                <header>
                    <i class={iconOfKind(b.kind)} />
                    <span>
                        <b>{b.title || $L.l3010}</b>
                        <small>
                            <i class="vp:i-[svg-spinners--ring-resize]" />
                            {phaseText(b.phase)}
                        </small>
                    </span>
                </header>
                <div data-workiq-buildpage-body>{m(BuildPage, { b })}</div>
            </section>
        );
    },
};

/**
 * Ask PulseIQ (in WorkIQ) (like Gemini in Google Drive): a panel beside the files. Questions are answered from the files the person can
 * open, with the files cited. "Create / write / make …" runs PulseIQ Work: the document takes shape in the middle while
 * the thinking (plan, research, sources) shows here; then it's saved into the open folder and opens in the editor with
 * PulseIQ beside it.
 */
export const WorkIqAsk: m.ClosureComponent<{
    folder: () => string | null;
    folderName: () => string;
    saved: () => void;
}> = ({ attrs }) => {
    const state = {
        messages: [] as Array<Msg>,
        input: "",
        format: "auto" as Format,
        busy: false,
        /** what "@" pointed at, sent with the next request */
        refs: [] as Array<Ref>,
        /** where PulseIQ looks: Auto, Enterprise or Web Search (the + menu, as in PulseIQ) */
        scope: { mode: "auto" } as SourcesState,
        /** the "@" being typed: where it starts, and what matches */
        mention: null as null | { at: number; q: string; hits: Array<Ref>; index: number; loading: boolean },
    };
    let mentionTimer: number | undefined;
    const hub = { url: $V.api.hub.endpoints.search } as VPTypeApp.HubInstance,
        conversations = [] as VPTypeAIChats.Conversations,
        transient = {} as VPTypeAIChats.Transient;
    let session = $U.random.id(),
        scroller: HTMLElement | undefined,
        input: HTMLTextAreaElement | undefined,
        seen = workiqAsk.n;
    const scroll = () =>
        requestAnimationFrame(() => scroller?.scrollTo({ top: scroller.scrollHeight, behavior: "smooth" }));

    const listen = () => {
        $U.socket.connect(hub)?.listen({ wrapper: null, transient, conversations } as any);
        const base = hub.listen;
        hub.listen = () => {
            base?.();
            hub.connection?.off("ReceiveWorkProgress");
            hub.connection?.on("ReceiveWorkProgress", (raw: any) => {
                try {
                    const p = typeof raw == "string" ? JSON.parse(raw) : raw;
                    if (p?.session != session || !transient.asking || !workiqAsk.building) return;
                    Object.assign(workiqAsk.building, p, { started: workiqAsk.building.started });
                    m.redraw();
                } catch {
                    /* ignore */
                }
            });
        };
        hub.listen?.();
    };

    /** a question about the files: answered from what the person can open, with the files cited */
    const question = async (text: string, answer: Msg) => {
        const r: any = await WorkIq.api.ask(text);
        answer.html = r?.html ?? "";
        // one link per file, with the citation numbers that point to it
        const byRoute: Record<string, { route: string; name: string; ns: Array<number> }> = {};
        for (const src of r?.sources ?? [])
            (byRoute[src.route] ??= { route: src.route, name: src.name, ns: [] }).ns.push(src.n);
        answer.sources = Object.values(byRoute).slice(0, 6);
    };

    /** a file to make: PulseIQ Work builds it (page in the middle, thinking here), then it's saved and opened */
    const create = (text: string, answer: Msg, product?: Ref) =>
        new Promise<void>((done) => {
            const format = formatOf(text, state.format);
            session = $U.random.id();
            workPanel.close();
            answer.building = true;
            answer.build = workiqAsk.building = {
                phase: "plan",
                researched: [],
                questions: [],
                sources: [],
                tables: [],
                outline: [],
                started: Date.now(),
                session,
                kind: format == "slides" ? "deck" : format == "sheet" ? "workbook" : "document",
                format: format == "slides" ? "pptx" : format == "sheet" ? "xlsx" : "docx",
            } as WorkProgress;
            transient.html = text;
            $U.socket.chat({
                hub,
                transient,
                conversations,
                wrapper: null,
                session,
                method: $V.api.hub.methods.search,
                payload: ({ session }: any) => [
                    {
                        sessionId: session,
                        query: text,
                        mode: 3,
                        // a product named with "@" is the one researched
                        source: product ? { from: "product", entity: product.id } : null,
                        parentContextId: null,
                        research: false,
                        threadId: null,
                        keep: true,
                        connectors: [],
                        work: format,
                    },
                ],
                onResponse: async (response: any) => {
                    try {
                        const made = (response?.chunks ?? response?.data?.chunks ?? []).find(
                            (c: any) => c?.type == "document",
                        );
                        const doc = made && parseDoc(made.data);
                        if (!doc) {
                            const said = (response?.chunks ?? [])
                                .map((c: any) => (typeof c?.data == "string" ? c.data : ""))
                                .join(" ");
                            throw new Error(
                                said
                                    .replace(/<[^>]+>/g, " ")
                                    .trim()
                                    .slice(0, 300) || $L.l2971,
                            );
                        }
                        if (answer.build) answer.build.title = doc.title;
                        // saved into the folder that's open, in its own format
                        const res: any = await $U.http.query({
                            method: "POST",
                            url: "/pulseiq/work/save",
                            body: { doc, format: nativeOf(doc), parentId: attrs.folder() },
                            background: true,
                        } as any);
                        const up = res?.data ?? res;
                        if (!up?.id) throw new Error($L.l2906);
                        answer.created = { id: String(up.id), name: up.name, kind: doc.kind as Created["kind"] };
                        answer.html = `<p>${$L.l2956} <strong>${attrs.folderName()}</strong>.</p>`;
                        attrs.saved();
                        // the file opens in the middle, and PulseIQ carries on beside it (like Gemini in Docs)
                        const b = answer.build;
                        workiqAsk.handoff = {
                            fileId: String(up.id),
                            // as the person wrote it (without the "(Use: …)" note for PulseIQ)
                            prompt: text.replace(/\n\n\([^()]*\)$/, ""),
                            title: up.name,
                            seconds: b?.started ? Math.round((Date.now() - b.started) / 1000) : 0,
                            questions: b?.questions?.length ?? 0,
                            sources: (b?.sources ?? [])
                                .filter((x, i, all) => all.findIndex((y) => y.site == x.site) == i)
                                .slice(0, 12)
                                .map((x) => ({ site: x.site ?? "", url: x.url ?? "" })),
                        };
                        workiqAsk.building = null;
                        m.route.set($V.routes.list.workiqfile, { id: String(up.id), ai: "1" });
                    } catch (e: any) {
                        answer.error = e?.response?.message ?? e?.message ?? $L.l104;
                        workiqAsk.building = null;
                    } finally {
                        answer.building = false;
                        done();
                        m.redraw();
                    }
                },
            } as any);
        });

    /** "@" typed: what's after it, up to the caret, is the name being looked up */
    const onType = (el: HTMLTextAreaElement) => {
        state.input = el.value;
        const before = el.value.slice(0, el.selectionStart ?? el.value.length);
        const mt = before.match(/(^|\s)@([^@\n]{0,40})$/);
        if (!mt) return void (state.mention = null);
        const q = mt[2],
            at = before.length - q.length - 1;
        state.mention = {
            at,
            q,
            hits: state.mention?.q == q ? state.mention.hits : (state.mention?.hits ?? []),
            index: 0,
            loading: true,
        };
        clearTimeout(mentionTimer);
        mentionTimer = window.setTimeout(async () => {
            const hits = q.trim().length
                ? await $U.http
                      .query<Array<Ref>>({
                          method: "GET",
                          url: "/workiq/mentions",
                          params: { q: q.trim() },
                          background: true,
                      } as any)
                      .catch(() => [])
                : [];
            if (state.mention?.q != q) return;
            state.mention.hits = (Array.isArray(hits) ? hits : ((hits as any)?.data ?? [])).filter(
                (h: Ref) => h?.name && h?.id,
            );
            state.mention.loading = false;
            m.redraw();
        }, 180);
    };
    const pick = (hit: Ref) => {
        const mn = state.mention;
        if (!mn || !input) return;
        const after = state.input.slice(mn.at + 1 + mn.q.length);
        state.input = `${state.input.slice(0, mn.at)}@${hit.name} ${after.replace(/^\s+/, "")}`;
        if (!state.refs.some((r) => r.kind == hit.kind && r.id == hit.id)) state.refs.push(hit);
        state.mention = null;
        input.value = state.input;
        requestAnimationFrame(() => {
            input!.focus();
            const caret = mn.at + hit.name.length + 2;
            input!.setSelectionRange(caret, caret);
        });
    };
    const onKey = (e: KeyboardEvent) => {
        const mn = state.mention;
        if (mn && mn.hits.length) {
            if (e.key == "ArrowDown" || e.key == "ArrowUp") {
                e.preventDefault();
                mn.index = (mn.index + (e.key == "ArrowDown" ? 1 : mn.hits.length - 1)) % mn.hits.length;
                return;
            }
            if (e.key == "Enter" || e.key == "Tab") {
                e.preventDefault();
                return pick(mn.hits[mn.index]);
            }
        }
        if (e.key == "Escape" && mn) return void (state.mention = null);
        if (e.key == "Enter" && !e.shiftKey) {
            e.preventDefault();
            ask(state.input);
        }
    };

    /** a question about a data product: PulseIQ asks that product (its data), the answer comes back here */
    const askPulse = (text: string, answer: Msg, how: { mode: number; product?: Ref }) =>
        new Promise<void>((done) => {
            session = $U.random.id();
            transient.html = text;
            answer.from = conversations.length;
            answer.started = Date.now();
            $U.socket.chat({
                hub,
                transient,
                conversations,
                wrapper: null,
                session,
                method: $V.api.hub.methods.search,
                payload: ({ session }: any) => [
                    {
                        sessionId: session,
                        query: text,
                        mode: how.mode,
                        source: how.product ? { from: "product", entity: how.product.id } : null,
                        parentContextId: null,
                        research: false,
                        threadId: null,
                        keep: true,
                        connectors: [],
                        work: null,
                    },
                ],
                onResponse: (response: any) => {
                    // the reasoning, kept (collapsed) under the answer
                    answer.steps = stepsOf(answer);
                    answer.seconds = Math.round((Date.now() - (answer.started ?? Date.now())) / 1000);
                    const chunks: Array<any> = response?.chunks ?? response?.data?.chunks ?? [];
                    const parts = chunks
                        .map((c) =>
                            c?.type == "markdown" && typeof c.data == "string"
                                ? (marked.parse(c.data, { async: false }) as string)
                                : c?.type == "html" && typeof c.data == "string"
                                  ? c.data
                                  : "",
                        )
                        .filter(Boolean);
                    answer.html = parts.join("") || `<p>${$L.l104}</p>`;
                    if (response?.thread)
                        answer.html += `<p><a href="/?thread=${encodeURIComponent(response.thread)}">${$L.l3016} →</a></p>`;
                    done();
                    m.redraw();
                },
            } as any);
        });

    /** PulseIQ's reasoning steps for this question so far (from the hub's thought stream) */
    const stepsOf = (msg: Msg): Array<string> => {
        const thought: any = conversations.slice(msg.from ?? 0).find((c: any) => c?.type == "thought");
        return (thought?.steps ?? [])
            .map((st: any) => (typeof st == "string" ? st : (st?.title ?? st?.message ?? st?.text ?? "")))
            .map((t: string) =>
                String(t)
                    .replace(/<[^>]+>/g, "")
                    .trim(),
            )
            .filter(Boolean);
    };

    /** a voice chat: the answer is read aloud, then it listens again */
    const talkTurn = () =>
        voiceStart("talk", (text) => {
            ask(text).then(() => {
                const last = state.messages[state.messages.length - 1];
                const said =
                    last?.error ??
                    (last?.html
                        ? new DOMParser().parseFromString(last.html, "text/html").body.innerText
                        : last?.created
                          ? `${$L.l2995} ${last.created.name}.`
                          : "");
                if (voice.talking && said) speak(said.slice(0, 1200), () => voice.talking && talkTurn());
            });
        });
    const dictate = () =>
        voice.phase == "listening"
            ? voiceFinish()
            : voiceStart("dictate", (text) => {
                  state.input = [state.input.trim(), text].filter(Boolean).join(" ");
                  if (input) ((input.value = state.input), input.focus());
                  m.redraw();
              });

    const ask = async (raw: string, forceCreate = false) => {
        const text = raw.trim();
        if (!text || state.busy) return;
        state.input = "";
        if (input) input.value = "";
        state.mention = null;
        state.busy = true;
        // what "@" pointed at goes with the request (only the ones still named in it)
        const refs = state.refs.filter((r) => text.includes(`@${r.name}`));
        state.refs = [];
        state.messages.push({ role: "user", text });
        const answer: Msg = { role: "assistant" };
        state.messages.push(answer);
        scroll();
        const product = refs.find((r) => r.kind == "product" || r.kind == "asset");
        const told = refs.length
            ? `${text}\n\n(${$L.l3017}: ${refs.map((r) => `${r.name} — ${REF_LABEL[r.kind] ?? r.kind}`).join("; ")})`
            : text;
        try {
            if (forceCreate || state.format != "auto" || wantsFile(text)) await create(told, answer, product);
            // a named product: that product's data; Web Search: the web; Enterprise: your files (cited);
            // Auto: your files first, and PulseIQ (company, web, your apps) when they don't answer it
            else if (product) await askPulse(told, answer, { mode: 0, product });
            else if (state.scope.mode == "websearch") await askPulse(told, answer, { mode: 2 });
            else {
                await question(told, answer);
                if (state.scope.mode == "auto" && !answer.sources?.length) {
                    answer.html = "";
                    await askPulse(told, answer, { mode: 3 });
                }
            }
        } catch (e: any) {
            answer.error = e?.response?.message ?? e?.message ?? $L.l104;
        } finally {
            state.busy = false;
            m.redraw();
            scroll();
        }
    };

    const openFile = (c: Created) => m.route.set($V.routes.list.workiqfile, { id: c.id, ai: "1" });

    return {
        oncreate: () => {
            listen();
            if (workiqAsk.seed) ask(workiqAsk.seed);
            workiqAsk.seed = "";
            input?.focus();
        },
        onbeforeupdate: () => {
            if (workiqAsk.n != seen) {
                seen = workiqAsk.n;
                if (workiqAsk.seed) ask(workiqAsk.seed);
                workiqAsk.seed = "";
                input?.focus();
            }
        },
        onremove: () => {
            voice.phase != "idle" && voiceStop(true);
            speakStop();
            workiqAsk.building = null;
            $U.socket.disconnect(hub);
        },
        view: () => (
            <aside data-workiq-askpanel onclick={(e: Event) => e.stopPropagation()}>
                <header>
                    <i class="vp:i-[octicon--sparkle-fill-24] vp:text-primary" />
                    {/** one assistant everywhere: PulseIQ, here in WorkIQ */}
                    <span data-ask-title>
                        <b>PulseIQ</b>
                        <small>{$L.l3026}</small>
                    </span>
                    <span class="vp:grow" />
                    {state.messages.length > 0 && !state.busy && (
                        <button
                            type="button"
                            class="vp:btn vp:btn-ghost vp:btn-xs"
                            title={$L.l2098}
                            onclick={() => (state.messages = [])}
                        >
                            <i class="vp:i-[solar--pen-new-square-linear]" />
                        </button>
                    )}
                    <button
                        type="button"
                        class="vp:btn vp:btn-square vp:btn-ghost vp:btn-sm"
                        onclick={() => ((workiqAsk.open = false), m.redraw())}
                    >
                        <i class="vp:i-[hugeicons--cancel-01]" />
                    </button>
                </header>
                <div data-ask-body oncreate={({ dom }) => (scroller = dom as HTMLElement)}>
                    {!state.messages.length ? (
                        <div data-ask-intro>
                            <b class="vp:sh-text-gradient-linear">{$L.l2972}</b>
                            <p>{$L.l2973}</p>
                            {STARTERS.map((s) => (
                                <button type="button" onclick={() => ask(s.text, s.create)}>
                                    <i class={s.icon} />
                                    <span>{s.text}</span>
                                </button>
                            ))}
                        </div>
                    ) : (
                        state.messages.map((msg) =>
                            msg.role == "user" ? (
                                <p data-msg-user>{msg.text}</p>
                            ) : (
                                <div data-msg-assistant>
                                    {msg.build && (
                                        // the thinking, Gemini-style: what it's doing now, the plan and research underneath
                                        <div data-ask-think data-open={!!(msg.building || msg.open)}>
                                            <button type="button" onclick={() => (msg.open = !msg.open)}>
                                                <i
                                                    class={
                                                        msg.building
                                                            ? "vp:i-[svg-spinners--ring-resize]"
                                                            : "vp:i-[octicon--sparkle-fill-24]"
                                                    }
                                                />
                                                <b>
                                                    {msg.building
                                                        ? phaseText(msg.build.phase)
                                                        : `${$L.l3011} “${msg.build.title || msg.created?.name || ""}”`}
                                                </b>
                                                <i
                                                    class={
                                                        msg.building || msg.open
                                                            ? "vp:i-[hugeicons--arrow-up-01]"
                                                            : "vp:i-[hugeicons--arrow-down-01]"
                                                    }
                                                />
                                            </button>
                                            {(msg.building || msg.open) && m(BuildSteps, { b: msg.build })}
                                        </div>
                                    )}
                                    {msg.error ? (
                                        <p class="vp:text-sm vp:text-error">{msg.error}</p>
                                    ) : !msg.build && !msg.html ? (
                                        // thinking, as on the PulseIQ page: each step as it happens
                                        (() => {
                                            const live = msg.from != null ? stepsOf(msg) : [];
                                            return (
                                                <div data-ask-think data-open>
                                                    <button type="button">
                                                        <i class="vp:i-[svg-spinners--ring-resize]" />
                                                        <b>{live.at(-1) ?? $L.l2285}</b>
                                                    </button>
                                                    {live.length > 1 && (
                                                        <ol data-ask-steps>
                                                            {live.slice(0, -1).map((t) => (
                                                                <li data-done>
                                                                    <i class="vp:i-[hugeicons--checkmark-circle-02]" />
                                                                    <span>{t}</span>
                                                                </li>
                                                            ))}
                                                            <li>
                                                                <i class="vp:i-[svg-spinners--ring-resize]" />
                                                                <span>{live.at(-1)}</span>
                                                            </li>
                                                        </ol>
                                                    )}
                                                </div>
                                            );
                                        })()
                                    ) : null}
                                    {!msg.build && !!msg.steps?.length && msg.html && (
                                        <div data-ask-think data-open={!!msg.open}>
                                            <button type="button" onclick={() => (msg.open = !msg.open)}>
                                                <i class="vp:i-[octicon--sparkle-fill-24]" />
                                                <b>
                                                    {$L.l3033} {msg.seconds ?? 0}s · {msg.steps.length} {$L.l2542}
                                                </b>
                                                <i
                                                    class={
                                                        msg.open
                                                            ? "vp:i-[hugeicons--arrow-up-01]"
                                                            : "vp:i-[hugeicons--arrow-down-01]"
                                                    }
                                                />
                                            </button>
                                            {msg.open && (
                                                <ol data-ask-steps>
                                                    {msg.steps.map((t) => (
                                                        <li data-done>
                                                            <i class="vp:i-[hugeicons--checkmark-circle-02]" />
                                                            <span>{t}</span>
                                                        </li>
                                                    ))}
                                                </ol>
                                            )}
                                        </div>
                                    )}
                                    {msg.created && (
                                        <button type="button" data-created onclick={() => openFile(msg.created!)}>
                                            <i class={iconOfKind(msg.created.kind)} />
                                            <span>
                                                <b>{msg.created.name}</b>
                                                <small>{$L.l2975}</small>
                                            </span>
                                            <i class="vp:i-[hugeicons--arrow-right-01]" />
                                        </button>
                                    )}
                                    {msg.html && !msg.build && <article data-answer>{m.trust(msg.html)}</article>}
                                    {!!msg.sources?.length && (
                                        <footer data-ask-sources>
                                            <small>{$L.l2286}</small>
                                            {msg.sources.map((src) => (
                                                <a
                                                    href={src.route}
                                                    onclick={(e: Event) => (
                                                        e.preventDefault(),
                                                        WorkIq.openRoute(src.route)
                                                    )}
                                                >
                                                    <b>[{src.ns.join(", ")}]</b>
                                                    <span>{src.name}</span>
                                                </a>
                                            ))}
                                        </footer>
                                    )}
                                </div>
                            ),
                        )
                    )}
                </div>
                <footer data-ask-input>
                    {state.mention && (
                        <div data-mention-list>
                            {state.mention.loading && !state.mention.hits.length ? (
                                <small>{state.mention.q.trim() ? $L.l3018 : $L.l3019}</small>
                            ) : !state.mention.hits.length ? (
                                <small>
                                    {$L.l3020} “{state.mention.q}”
                                </small>
                            ) : (
                                state.mention.hits.map((h, i) => (
                                    <button
                                        type="button"
                                        data-active={i == state.mention!.index}
                                        onmousedown={(e: Event) => (e.preventDefault(), pick(h))}
                                    >
                                        <i class={REF_ICON[h.kind] ?? REF_ICON.file} />
                                        <span>
                                            <b>{h.name}</b>
                                            <small>
                                                {REF_LABEL[h.kind] ?? h.kind}
                                                {h.subtitle && h.subtitle != h.name ? ` · ${h.subtitle}` : ""}
                                            </small>
                                        </span>
                                    </button>
                                ))
                            )}
                        </div>
                    )}
                    {state.refs.length > 0 && (
                        <div data-ask-refs>
                            {state.refs.map((r) => (
                                <span title={REF_LABEL[r.kind]}>
                                    <i class={REF_ICON[r.kind] ?? REF_ICON.file} />
                                    {r.name}
                                    <button type="button" onclick={() => state.refs.splice(state.refs.indexOf(r), 1)}>
                                        <i class="vp:i-[hugeicons--cancel-01]" />
                                    </button>
                                </span>
                            ))}
                        </div>
                    )}
                    {voice.phase != "idle" && (
                        <div data-ask-voice data-phase={voice.phase}>
                            <span data-voice-meter aria-hidden="true">
                                {[0.55, 0.85, 1, 0.75, 0.5].map((k) => (
                                    <i style={`--h:${Math.max(0.14, Math.min(1, voice.level * k * 1.6)).toFixed(2)}`} />
                                ))}
                            </span>
                            <span>
                                {voice.phase == "transcribing"
                                    ? $L.l2814
                                    : voice.phase == "speaking"
                                      ? $L.l3021
                                      : voice.interim || (voice.mode == "talk" ? $L.l3022 : $L.l3023)}
                            </span>
                            {voice.phase == "listening" && voice.mode == "dictate" && (
                                <button
                                    type="button"
                                    class="vp:btn vp:btn-circle vp:btn-primary vp:btn-xs"
                                    title={$L.l2049}
                                    onclick={() => voiceFinish()}
                                >
                                    <i class="vp:i-[solar--check-read-linear]" />
                                </button>
                            )}
                            <button
                                type="button"
                                class="vp:btn vp:btn-circle vp:btn-ghost vp:btn-xs"
                                title={$L.l2776}
                                onclick={() => (voiceStop(), speakStop())}
                            >
                                <i class="vp:i-[hugeicons--cancel-01]" />
                            </button>
                        </div>
                    )}
                    <div data-ask-create>
                        <small>{$L.l2431}</small>
                        {(
                            [
                                ["document", $L.l2977, "vp:i-[vscode-icons--file-type-word]"],
                                ["slides", $L.l1902, "vp:i-[vscode-icons--file-type-powerpoint]"],
                                ["sheet", $L.l2530, "vp:i-[vscode-icons--file-type-excel]"],
                            ] as Array<[Format, string, string]>
                        ).map(([f, label, icon]) => (
                            // picked: the next request makes that file; picked again: back to asking
                            <button
                                type="button"
                                data-active={state.format == f}
                                onclick={() => (state.format = state.format == f ? "auto" : f)}
                            >
                                <i class={icon} />
                                {label}
                            </button>
                        ))}
                    </div>
                    <textarea
                        rows={2}
                        placeholder={$L.l2976}
                        value={state.input}
                        disabled={state.busy}
                        oncreate={({ dom }) => (input = dom as HTMLTextAreaElement)}
                        oninput={(e: Event) => onType(e.target as HTMLTextAreaElement)}
                        onclick={(e: Event) => onType(e.target as HTMLTextAreaElement)}
                        onkeydown={onKey}
                        onblur={() => setTimeout(() => ((state.mention = null), m.redraw()), 150)}
                    />
                    <div data-ask-actions>
                        {m(WorkIqSourcesButton, {
                            state: state.scope,
                            disabled: state.busy,
                            // Product ›: the "@" list, to pick it by name
                            product: () => {
                                state.input = `${state.input.trimEnd()}${state.input.trim() ? " " : ""}@`;
                                if (input) {
                                    input.value = state.input;
                                    input.focus();
                                    input.setSelectionRange(state.input.length, state.input.length);
                                    onType(input);
                                }
                            },
                        })}
                        {m(WorkIqSourcesPill, { state: state.scope })}
                        <span class="vp:grow" />
                        {canVoice() && (
                            <>
                                <button
                                    type="button"
                                    data-ask-mic
                                    data-active={voice.phase == "listening" && voice.mode == "dictate"}
                                    disabled={state.busy || voice.talking}
                                    class="vp:btn vp:btn-circle vp:btn-ghost vp:btn-sm"
                                    title={$L.l3024}
                                    onclick={dictate}
                                >
                                    <i class="vp:i-[solar--microphone-3-linear] vp:text-base" />
                                </button>
                                <button
                                    type="button"
                                    data-ask-talk
                                    data-active={voice.talking}
                                    disabled={state.busy && !voice.talking}
                                    class="vp:btn vp:btn-circle vp:btn-sm"
                                    title={voice.talking ? $L.l2818 : $L.l3025}
                                    onclick={() => (voice.talking ? (voiceStop(), speakStop()) : talkTurn())}
                                >
                                    <i
                                        class={
                                            voice.talking
                                                ? "vp:i-[solar--stop-circle-linear] vp:text-base"
                                                : "vp:i-[solar--soundwave-linear] vp:text-base"
                                        }
                                    />
                                </button>
                            </>
                        )}
                        <button
                            type="button"
                            class="vp:btn vp:btn-circle vp:btn-primary vp:btn-sm"
                            disabled={state.busy || !state.input.trim()}
                            onclick={() => ask(state.input)}
                        >
                            <i
                                class={
                                    state.busy ? "vp:i-[svg-spinners--ring-resize]" : "vp:i-[solar--arrow-up-linear]"
                                }
                            />
                        </button>
                    </div>
                    <small data-ask-note>
                        {state.format == "auto" ? $L.l2978 : `${$L.l2979} ${attrs.folderName()}`}
                    </small>
                </footer>
            </aside>
        ),
    };
};
