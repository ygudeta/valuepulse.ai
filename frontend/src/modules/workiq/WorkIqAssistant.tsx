import m from "mithril";
import { parseDoc } from "@modules/home/WorkPreview";
import { marked } from "marked";
import { HubConnectionBuilder, LogLevel, type HubConnection } from "@microsoft/signalr";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { WorkIq } from "@modules/workiq/workiq";
import { PALETTES, polishSheet, datasetToSheet, readDeck, buildDeck } from "@modules/workiq/WorkIqPolish";
import { workiqAsk, REF_ICON, REF_LABEL, type Ref } from "@modules/workiq/WorkIqAsk";
import { WorkIqSourcesButton, WorkIqSourcesPill, researchOf, type SourcesState } from "@modules/workiq/WorkIqSources";
import {
    voice,
    canVoice,
    start as voiceStart,
    finish as voiceFinish,
    stop as voiceStop,
    speak,
    speakStop,
} from "@modules/aichats/voice";

type Source = { id: number; name: string; kit: "asset" | "360" };
type Hit = {
    type: string;
    name: string;
    description: string;
    route: string;
    id?: string | null;
    owner?: string | null;
};
type Message = {
    role: "user" | "assistant";
    text?: string;
    html?: string;
    steps?: Array<string>;
    error?: string;
    inserted?: boolean;
    research?: boolean;
    /** What the PulseIQ router chose for this request */
    route?: string;
    hits?: Array<Hit>;
    hitKind?: "files" | "catalog";
    /** after a polish: other palettes to try */
    palettes?: boolean;
    /** written straight into the document as it streamed (shown here as a preview) */
    live?: "writing" | "review" | "accepted" | "rejected";
    /** this file was just made from Ask PulseIQ (in WorkIQ): what PulseIQ did, its sources, Undo and what to do next */
    made?: { seconds: number; questions: number; sources: Array<{ site: string; url: string }>; undone?: boolean };
};

/** Highlighted text: what PulseIQ can do with it (the prompt says what to write in its place). */
const SELECTION_ACTIONS: Array<{ label: string; icon: string; prompt: string; explain?: boolean }> = [
    {
        label: $L.l2980,
        icon: "vp:i-[solar--pen-new-square-linear]",
        prompt: "Rewrite the selected text so it reads better; keep its meaning.",
    },
    {
        label: $L.l2981,
        icon: "vp:i-[solar--minimize-square-linear]",
        prompt: "Make the selected text shorter and tighter; keep every key fact.",
    },
    {
        label: $L.l2982,
        icon: "vp:i-[solar--maximize-square-linear]",
        prompt: "Expand the selected text with more detail and explanation, in the same voice.",
    },
    {
        label: $L.l2983,
        icon: "vp:i-[solar--case-round-linear]",
        prompt: "Rewrite the selected text in a more formal, professional tone.",
    },
    {
        label: $L.l2984,
        icon: "vp:i-[solar--lightbulb-linear]",
        prompt: "Rewrite the selected text in plain, simple language.",
    },
    {
        label: $L.l2985,
        icon: "vp:i-[solar--check-read-linear]",
        prompt: "Fix spelling, grammar and punctuation in the selected text; change nothing else.",
    },
    {
        label: $L.l2986,
        icon: "vp:i-[solar--question-circle-linear]",
        prompt: "Explain the selected text: what it means and anything to check.",
        explain: true,
    },
];

/** a request to write something into the document (not a question about it) */
const WRITES = /^(please\s+)?(write|draft|add|insert|continue|expand|compose|create|generate|make|put|append)\b/i;

/** The finished top-level blocks of a streamed HTML fragment, from position `from` (lists and tables only once closed). */
const finishedBlocks = (html: string, from: number): number => {
    const close = /<\/(p|h[1-6]|ul|ol|table|blockquote)>/gi;
    close.lastIndex = from;
    let end = from;
    for (let mt = close.exec(html); mt; mt = close.exec(html)) {
        const upto = mt.index + mt[0].length,
            part = html.slice(from, upto);
        const open = (t: string) => (part.match(new RegExp(`<${t}[\\s>]`, "gi")) ?? []).length,
            shut = (t: string) => (part.match(new RegExp(`</${t}>`, "gi")) ?? []).length;
        if (["ul", "ol", "table", "blockquote"].every((t) => open(t) == shut(t))) end = upto;
    }
    return end;
};

/** Allow-list HTML for the panel and for pasting into the editors (no scripts, styles, handlers or images). */
const clean = (html: string) => {
    const doc = new DOMParser().parseFromString(`<div>${html}</div>`, "text/html");
    const ok = new Set([
        "H1",
        "H2",
        "H3",
        "H4",
        "P",
        "UL",
        "OL",
        "LI",
        "TABLE",
        "THEAD",
        "TBODY",
        "TR",
        "TH",
        "TD",
        "STRONG",
        "B",
        "EM",
        "I",
        "BR",
        "BLOCKQUOTE",
        "DIV",
        "SPAN",
        "A",
    ]);
    const walk = (el: Element) => {
        [...el.children].forEach((c) => {
            if (!ok.has(c.tagName))
                return c.replaceWith(
                    ...(["SCRIPT", "STYLE", "IFRAME", "IMG", "SVG", "OBJECT"].includes(c.tagName)
                        ? []
                        : [...c.childNodes]),
                );
            [...c.attributes].forEach((a) => a.name != "colspan" && a.name != "rowspan" && c.removeAttribute(a.name));
            walk(c);
        });
    };
    walk(doc.body.firstElementChild!);
    return doc.body.firstElementChild!.innerHTML;
};
const esc = (s: unknown) =>
    String(s ?? "").replace(/[&<>"]/g, (c) => ({ "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;" })[c]!);

/** A PulseIQ answer (markdown sections, tables, charts in tabs) as one HTML report for the document. */
export const chunksToHtml = (
    conv: any,
): { html: string; tables: Array<{ title: string; columns: Array<string>; rows: Array<Array<string>> }> } => {
    const parts: Array<string> = [],
        tables: Array<{ title: string; columns: Array<string>; rows: Array<Array<string>> }> = [];
    const strip = (s: string) => s.replace(/<[^>]+>/g, "").trim();
    const table = (title: string, columns: Array<string>, rows: Array<Array<unknown>>) => {
        if (!columns?.length || !rows?.length) return;
        const r = rows.slice(0, 50).map((row) => row.map((c) => strip(String(c ?? ""))));
        tables.push({ title, columns, rows: r });
        parts.push(
            `${title ? `<p><strong>${esc(title)}</strong></p>` : ""}<table><thead><tr>${columns.map((c) => `<th>${esc(c)}</th>`).join("")}</tr></thead><tbody>${r
                .map((row) => `<tr>${row.map((c) => `<td>${esc(c)}</td>`).join("")}</tr>`)
                .join("")}</tbody></table>`,
        );
    };
    // a chart's data as a table: category axis plus one column per series
    const chartTable = (title: string, option: any) => {
        const cats = option?.xAxis?.data ?? option?.xAxis?.[0]?.data ?? option?.yAxis?.data ?? option?.yAxis?.[0]?.data;
        const series = (option?.series ?? []).filter((s: any) => Array.isArray(s?.data));
        if (Array.isArray(cats) && series.length)
            return table(
                title,
                ["", ...series.map((s: any) => s.name ?? "")],
                cats.map((c: any, i: number) => [
                    c,
                    ...series.map((s: any) => (typeof s.data[i] == "object" ? s.data[i]?.value : s.data[i])),
                ]),
            );
        const pie = series[0]?.data;
        if (Array.isArray(pie) && pie[0]?.name !== undefined)
            table(
                title,
                ["", series[0].name ?? ""],
                pie.map((d: any) => [d.name, d.value]),
            );
    };
    const visit = (c: any, title = "") => {
        if (!c) return;
        switch (c.type) {
            case "markdown":
                parts.push(marked.parse(String(c.data ?? ""), { async: false }) as string);
                break;
            case "html":
                parts.push(String(c.data ?? ""));
                break;
            case "table":
                table(c.title ?? title, c.data?.columns ?? [], c.data?.rows ?? []);
                break;
            case "chart":
                chartTable(c.title ?? title, c.data?.option);
                break;
            case "tabs": {
                // prefer the table in a chart/table pair; else the first chart
                const kids = (c.data ?? []) as Array<any>;
                const pick = kids.find((k) => k?.type == "table") ?? kids.find((k) => k?.type == "chart") ?? kids[0];
                visit(pick, c.title ?? title);
                break;
            }
            default:
                if (typeof c.data == "string") parts.push(marked.parse(c.data, { async: false }) as string);
        }
    };
    (conv?.chunks ?? []).forEach((c: any) => visit(c));
    if (!parts.length && conv?.html) parts.push(String(conv.html));
    (conv?.modalities ?? []).forEach((mo: any) => mo?.type == "html" && parts.push(String(mo.data ?? "")));
    return { html: clean(forDocument(parts.join("\n"))), tables };
};

/**
 * PulseIQ's chat markup made readable in a document: key-figure cards become "Label: Value (note)" bullets, citation
 * superscripts become [n], and status emoji (which document fonts lack) become words.
 */
export const forDocument = (html: string) => {
    const doc = new DOMParser().parseFromString(`<div>${html}</div>`, "text/html");
    doc.querySelectorAll("ul[data-key-figures] > li").forEach((li) => {
        const label = li.querySelector("small")?.textContent?.trim() ?? "",
            value = li.querySelector("b")?.textContent?.trim() ?? "",
            note = li.querySelector("span")?.textContent?.trim() ?? "";
        li.innerHTML = `${esc(label)}: <strong>${esc(value)}</strong>${note ? ` (${esc(note)})` : ""}`;
    });
    doc.querySelectorAll("sup[data-cite], sup").forEach((sup) =>
        sup.replaceWith(doc.createTextNode(`[${sup.textContent?.trim()}]`)),
    );
    return doc.body
        .firstElementChild!.innerHTML.replace(/✅\s*/g, "Agrees: ")
        .replace(/⚠️\s*/g, "Differs: ")
        .replace(/[\u{1F300}-\u{1FAFF}\u{2600}-\u{27BF}]\uFE0F?/gu, "");
};

/** writing starters for a document: these write at the cursor, as suggestions to accept or reject */
const WRITE_STARTERS: Array<[string, string]> = [
    [
        $L.l2987,
        "Continue writing from where the document ends, in the same voice and structure (two or three paragraphs).",
    ],
    [$L.l2988, "Write a short executive summary of this document: a heading and four or five crisp bullets."],
];

const SUGGEST: Record<string, Array<[string, string]>> = {
    document: [
        [$L.l2090, "Summarize this document in a few bullet points."],
        [$L.l2091, "Create an outline for this document with headings and short notes under each."],
        [$L.l2092, "Brainstorm a list of ideas for this document."],
    ],
    spreadsheet: [
        [$L.l2093, "Explain what this spreadsheet contains and the main patterns in the numbers."],
        [$L.l2094, "Suggest formulas, a pivot table and a chart that would make this sheet more useful."],
    ],
    presentation: [
        [$L.l2095, "Summarize this presentation slide by slide."],
        [$L.l2096, "Suggest speaker notes for each slide."],
    ],
    pdf: [[$L.l2090, "Summarize this PDF in a few bullet points."]],
};

/**
 * PulseIQ in WorkIQ (like Gemini in Google Docs): asks about the open file, and with an added data product or asset
 * runs PulseIQ deep research and writes the report into the file (document: at the end; spreadsheet: a new sheet per
 * table; presentation: slides per section).
 */
export const WorkIqAssistant: m.ClosureComponent<{
    file: WorkIq.File;
    app: string;
    frame: () => HTMLIFrameElement | undefined;
    close: () => void;
    /** Starter text from a menu item (PulseIQ › Refine…, Tools › Translate…); n changes on each request. */
    seed?: { text: string; n: number };
    /** reopen the editor on the newest saved version (after a server-side polish or a rebuilt deck) */
    reopen?: () => void;
}> = ({ attrs }) => {
    const state = {
        messages: [] as Array<Message>,
        input: "",
        sources: [] as Array<Source>,
        research: true,
        busy: false,
        picker: null as null | "360" | "asset",
        pickQuery: "",
        pickList: [] as Array<Source>,
        /** a request waiting for a source to be picked */
        pending: "",
        /** what is highlighted in the document right now (Word files) */
        selection: "",
        /** a live write's tracked changes wait for Accept or Reject */
        reviewing: null as Message | null,
        /** where PulseIQ looks for new writing: Auto (company and web), Enterprise, Web Search (the + menu) */
        scope: { mode: "auto" } as SourcesState,
        /** "@": what's being looked up, and the dashboards, KPIs, tables and files named for the next request */
        mention: null as null | { at: number; q: string; hits: Array<Ref>; index: number; loading: boolean },
        refs: [] as Array<Ref>,
    };
    let mentionTimer: number | undefined, box: HTMLTextAreaElement | undefined;
    let selectionTimer: number | undefined;
    let hub: HubConnection | undefined, scroller: HTMLElement | undefined, pickTimer: number | undefined;
    const session = $U.random.id();
    const editor = () =>
        (attrs.frame()?.contentWindow as any)?.[attrs.app] as
            undefined | { execute: (c: string, p?: any) => Promise<any>; docInspect: (p?: any) => Promise<any> };
    const canEdit = () => WorkIq.rank(attrs.file.role) >= 3; // writing into the document is for editors (commenters only comment)
    const scroll = () =>
        requestAnimationFrame(() => scroller?.scrollTo({ top: scroller.scrollHeight, behavior: "smooth" }));

    /** The open file as text for the assistant (what the editor reports about its content). */
    const fileText = async () => {
        try {
            const d = await editor()?.docInspect({});
            if (attrs.app == "wordcraft" && Array.isArray(d?.blocks))
                return d.blocks.map((b: any) => b.text ?? "").join("\n");
            return JSON.stringify(d ?? {}).slice(0, 40000);
        } catch {
            return "";
        }
    };

    const connect = async () => {
        if (hub && hub.state == "Connected") return hub;
        hub = new HubConnectionBuilder()
            .withUrl($V.api.endpoints.root + $V.api.hub.endpoints.search)
            .configureLogging(LogLevel.Warning)
            .withAutomaticReconnect()
            .build();
        hub.on($V.api.hub.events.thoughtStep, (step: any) => {
            const last = state.messages[state.messages.length - 1];
            const text = typeof step == "string" ? step : (step?.title ?? step?.text ?? step?.message ?? "");
            if (last?.role == "assistant" && !last.html && text) {
                last.steps = [...(last.steps ?? []), String(text).slice(0, 160)].slice(-6);
                m.redraw();
            }
        });
        await hub.start();
        return hub;
    };

    /** Writes an answer into the file the way that file type takes it. */
    /**
     * Lineage: the file now holds content built from the added data products. For a 360, the assets whose tables the
     * executed SQL read (after FROM / JOIN) are recorded too, so each asset's lineage shows the file.
     */
    const recordSources = async (how: "research" | "dataset" | "written", sql: Array<string> = []) => {
        if (!state.sources.length || !canEdit()) return;
        const ids = new Set<number>(state.sources.map((s) => s.id));
        const text = sql.join("\n").toLowerCase();
        const escape = (v: string) => v.replace(/[.*+?^${}()|[\]\\]/g, "\\$&");
        if (text)
            for (const s of state.sources.filter((x) => x.kit == "360")) {
                const p = await $U.http
                    .query<any>({ method: "GET", url: "/products/:id", params: { id: s.id }, background: true })
                    .then((r) => r?.data ?? r)
                    .catch(() => null);
                for (const a of p?.assets ?? []) {
                    const names = [a.repository?.path, a.repository?.name]
                        .filter(Boolean)
                        .map((n: string) => escape(n.toLowerCase()));
                    const used = names.some((n: string) =>
                        new RegExp(`\\b(from|join)\\s+[\\w."\`\\[\\]]*?\\b${n}\\b`).test(text),
                    );
                    if (used) ids.add(Number(a.id));
                }
            }
        await WorkIq.api.addSources(attrs.file.id, [...ids], how).catch(() => undefined);
    };
    const insert = async (
        msg: Message,
        tables: Array<{ title: string; columns: Array<string>; rows: Array<Array<string>> }> = [],
    ) => {
        const ed = editor();
        if (!ed || !msg.html) return;
        try {
            if (attrs.app == "wordcraft") {
                await ed.execute("caret.docEnd", {});
                await ed.execute("edit.paste", { html: msg.html });
            } else if (attrs.app == "gridcraft") {
                const list = tables.length ? tables : htmlTables(msg.html);
                const info: any = await ed.docInspect({}).catch(() => null);
                const before: Array<any> = info?.sheets ?? [];
                const names = new Set(before.map((x: any) => String(x.name).toLowerCase()));
                // a sheet name Excel accepts, without the section numbering ("4. Demand…"), unique in the workbook
                const sheetName = (raw: string, fallback: string) => {
                    let n =
                        (raw || fallback)
                            .replace(/[\[\]:*?/\\]/g, " ")
                            .replace(/^\s*\(?\d+[).:]?\s+/, "")
                            .replace(/\s+/g, " ")
                            .trim()
                            .slice(0, 31) || fallback;
                    for (let k = 2; names.has(n.toLowerCase()); k++) n = `${n.slice(0, 27)} (${k})`;
                    names.add(n.toLowerCase());
                    return n;
                };
                // each new sheet goes after the others, in the order PulseIQ wrote them
                let count = before.length;
                const addSheet = async (name: string) => {
                    await ed.execute("home.insertSheet", { name }).catch(() => undefined);
                    await ed.execute("sheet.move", { sheet: name, to: count }).catch(() => undefined);
                    await ed.execute("sheet.activate", { sheet: name }).catch(() => undefined);
                    count++;
                };
                // the summary (headline figures and findings) first, down column A
                const lines = new DOMParser()
                    .parseFromString(msg.html, "text/html")
                    .body.innerText.split("\n")
                    .map((l) => l.trim())
                    .filter(Boolean)
                    .slice(0, 60);
                if (lines.length) {
                    await addSheet(sheetName(list.length ? $L.l5030 : "PulseIQ", "PulseIQ"));
                    await ed.execute("range.setValues", { range: "A1", values: lines.map((l) => [l]), parse: false });
                    await ed.execute("home.bold", {}).catch(() => undefined);
                }
                for (const [i, t] of list.entries()) {
                    await addSheet(sheetName(t.title, `PulseIQ ${i + 1}`));
                    await ed.execute("range.setValues", { range: "A1", values: [t.columns, ...t.rows] });
                    const last = `${String.fromCharCode(64 + Math.min(t.columns.length, 26))}${t.rows.length + 1}`;
                    await ed.execute("insert.table", { range: `A1:${last}` }).catch(() => undefined);
                    // a chart beside a table that has numbers (a line over time, else columns)
                    const numeric = t.columns.some(
                        (_, c) =>
                            t.rows.length > 1 &&
                            t.rows.every((r) => r[c] == "" || !isNaN(Number(String(r[c]).replace(/[,$%]/g, "")))) &&
                            c > 0,
                    );
                    if (numeric && t.rows.length >= 2 && t.rows.length <= 60) {
                        const overTime = /month|year|date|quarter|week|day|period/i.test(t.columns[0] ?? "");
                        await ed
                            .execute("insert.chart", {
                                range: `A1:${last}`,
                                type: overTime ? "line" : "column",
                                title: t.title,
                            })
                            .catch(() => undefined);
                    }
                }
                // a new workbook's empty first sheet isn't needed once PulseIQ has written its own
                const blank = before.length == 1 && !before[0].used && !before[0].usedRange && !before[0].dimension;
                if (blank && count > 1)
                    await ed.execute("home.deleteSheet", { sheet: before[0].name }).catch(() => undefined);
                if (count > before.length)
                    await ed
                        .execute("sheet.activate", { sheet: before.length == 1 && blank ? 0 : before.length })
                        .catch(() => undefined);
            } else if (attrs.app == "deckcraft") {
                // one slide per section (h2/h3 → title, list items and paragraphs → bullets)
                const doc = new DOMParser().parseFromString(msg.html, "text/html");
                let title = "",
                    body: Array<string> = [];
                const flush = async () => {
                    if (title || body.length)
                        await ed.execute("slide.new", {
                            layout: "titleAndContent",
                            title: title || attrs.file.name,
                            body: body.slice(0, 8).join("\n"),
                        });
                    title = "";
                    body = [];
                };
                for (const el of [...doc.body.querySelectorAll("h1,h2,h3,p,li")]) {
                    if (/^H[123]$/.test(el.tagName)) {
                        await flush();
                        title = el.textContent?.trim() ?? "";
                    } else if (el.tagName == "LI" || !el.closest("li")) body.push(el.textContent?.trim() ?? "");
                }
                await flush();
            }
            msg.inserted = true;
            m.redraw();
        } catch (e: any) {
            $U.toast.open({ type: "error", message: e?.message ?? $L.l104 });
        }
    };
    const htmlTables = (html: string) =>
        [...new DOMParser().parseFromString(html, "text/html").querySelectorAll("table")].map((t) => {
            const rows = [...t.querySelectorAll("tr")].map((r) =>
                [...r.querySelectorAll("th,td")].map((c) => c.textContent?.trim() ?? ""),
            );
            return { title: "", columns: rows[0] ?? [], rows: rows.slice(1) };
        });

    /** Runs one PulseIQ research or query on each added source; returns the report and its tables. */
    const queryProducts = async (prompt: string, research: boolean) => {
        const connection = await connect();
        const parts: Array<string> = [],
            tables: Array<any> = [],
            sql: Array<string> = [];
        for (const s of state.sources) {
            const conv = await connection.invoke($V.api.hub.methods.search, {
                sessionId: `${session}-${s.id}`,
                query: prompt,
                mode: 0,
                // the hub reads the entity as text (a number fails before PulseIQ even starts)
                source: { from: "product", entity: String(s.id) },
                parentContextId: null,
                research,
            });
            const r = chunksToHtml(conv);
            parts.push(state.sources.length > 1 ? `<h2>${esc(s.name)}</h2>${r.html}` : r.html);
            tables.push(...r.tables.map((t) => ({ ...t, product: s.name })));
            JSON.stringify(conv ?? {}).replace(
                /"executedSql":"((?:[^"\\]|\\.)*)"/gi,
                (_, q) => (sql.push(JSON.parse(`"${q}"`)), ""),
            );
        }
        return { html: parts.join("\n"), tables, sql };
    };

    /** Nothing written in the open file yet (a new document, workbook or deck). */
    const isEmpty = async () => {
        const d: any = await editor()
            ?.docInspect({})
            .catch(() => null);
        if (!d) return false;
        if (attrs.app == "wordcraft") return !d.words && (d.blocks ?? []).length <= 2;
        if (attrs.app == "gridcraft")
            return (d.sheets ?? []).every((x: any) => !x.used && !x.usedRange && !x.dimension);
        // a new deck: one slide whose placeholders are still empty
        if (attrs.app == "deckcraft")
            return (
                (d.slides ?? []).length <= 1 &&
                !(d.slides ?? []).some((x: any) => String(x.title ?? "").trim() || x.notes)
            );
        return false;
    };
    /**
     * The Work writer (PulseIQ's Work mode) on the first added product: deep research, then the file written with the
     * data-rich rules (WorkStyle.DataAnalysis); the server builds the native file and it replaces the empty one.
     */
    const workWrite = async (prompt: string, answer: Message) => {
        const s = state.sources[0];
        if (!s) return null;
        const connection = await connect();
        const work = attrs.app == "gridcraft" ? "sheet" : attrs.app == "deckcraft" ? "slides" : "document";
        const format = attrs.app == "gridcraft" ? "xlsx" : attrs.app == "deckcraft" ? "pptx" : "docx";
        const conv = await connection.invoke($V.api.hub.methods.search, {
            sessionId: `${session}-work-${s.id}`,
            query: prompt,
            mode: 0,
            source: { from: s.kit == "asset" ? "asset" : "product", entity: String(s.id) },
            parentContextId: null,
            research: true,
            work,
        });
        const find = (x: any): any =>
            !x || typeof x != "object"
                ? null
                : x.type == "document" && x.data
                  ? x
                  : (Array.isArray(x) ? x : Object.values(x)).reduce((hit: any, v: any) => hit ?? find(v), null);
        const doc = parseDoc(find(conv)?.data);
        if (!doc) return null;
        const res = await fetch($V.api.endpoints.root + "/pulseiq/work/file", {
            method: "POST",
            credentials: "include",
            headers: { "Content-Type": "application/json" },
            body: JSON.stringify({ doc, format }),
        });
        if (!res.ok) return null;
        await WorkIq.api.saveContent(attrs.file.id, await res.arrayBuffer());
        const parts = (doc as any).sections ?? (doc as any).slides ?? (doc as any).sheets ?? [];
        answer.html =
            `<p><strong>${esc((doc as any).title ?? "")}</strong></p>` +
            (parts.length
                ? `<ul>${parts
                      .slice(0, 12)
                      .map((x: any) => `<li>${esc(x.title ?? x.heading ?? x.name ?? "")}</li>`)
                      .join("")}</ul>`
                : "") +
            `<p>${esc($L.l5031)}</p>`;
        answer.inserted = true;
        const sql: Array<string> = [];
        JSON.stringify(conv ?? {}).replace(
            /"executedSql":"((?:[^"\\]|\\.)*)"/gi,
            (_, q) => (sql.push(JSON.parse(`"${q}"`)), ""),
        );
        // the editor reopens on the written file
        attrs.reopen?.();
        return { sql };
    };

    /** Polish the open file the way its type takes it (Word on the server; sheets in place; decks rebuilt). */
    const polish = async (answer: Message, palette?: string) => {
        const ed = editor();
        if (attrs.app == "wordcraft") {
            await ed?.execute("file.save", {}).catch(() => undefined); // keep unsaved edits
            await new Promise((r) => setTimeout(r, 1500));
            await $U.http.query({
                method: "POST",
                url: "/workiq/files/:id/polish",
                params: { id: attrs.file.id },
                body: { palette: palette ?? PALETTES[0]!.name },
            });
            answer.html = `<p>${esc($L.l2238)} <strong>${esc(palette ?? PALETTES[0]!.name)}</strong>.</p>`;
            attrs.reopen?.();
        } else if (attrs.app == "gridcraft") {
            const r = await polishSheet(ed!);
            answer.html = `<p>${esc($L.l2239)} (${r.columns} × ${r.rows}).</p>`;
        } else if (attrs.app == "deckcraft") {
            const deck = await readDeck(ed!);
            const bytes = await buildDeck({ title: deck.title, slides: deck.slides }, palette ?? PALETTES[1]!.name);
            await WorkIq.api.saveContent(attrs.file.id, bytes);
            answer.html = `<p>${esc($L.l2240)} <strong>${esc(palette ?? PALETTES[1]!.name)}</strong> (${deck.slides.length}).</p>`;
            attrs.reopen?.();
        } else answer.html = `<p>${esc($L.l2241)}</p>`;
        answer.palettes = attrs.app != "gridcraft";
        answer.inserted = true;
    };

    /** dictation: the words go into the box, after what's already typed */
    const dictate = () =>
        voice.phase == "listening"
            ? voiceFinish()
            : voiceStart("dictate", (text) => {
                  state.input = [state.input.trim(), text].filter(Boolean).join(" ");
                  m.redraw();
              });
    /** voice chat: each spoken request is sent; the answer is read aloud, then it listens again */
    const talkTurn = () =>
        voiceStart("talk", (text) => {
            ask(text).then(() => {
                const last = state.messages[state.messages.length - 1];
                const said =
                    last?.error ??
                    (last?.html ? new DOMParser().parseFromString(last.html, "text/html").body.innerText : "");
                if (voice.talking && said) speak(said.slice(0, 1200), () => voice.talking && talkTurn());
                else if (voice.talking) talkTurn();
            });
        });

    /** Word files: what's highlighted, polled while the panel is open (the editor has no selection event across the frame). */
    const watchSelection = () => {
        if (attrs.app != "wordcraft" || !canEdit()) return;
        selectionTimer = window.setInterval(async () => {
            if (state.busy) return;
            try {
                const r = await editor()?.execute("document.selection", {});
                const text = String(r?.text ?? "").trim();
                if (text != state.selection) {
                    state.selection = text.length > 1 ? text : "";
                    m.redraw();
                }
            } catch {
                /* the editor is loading */
            }
        }, 1200);
    };

    /**
     * Writes into the document as PulseIQ writes: track changes on, then each finished paragraph, heading, list or table
     * goes in at the cursor as soon as it closes (a rewrite replaces the selection once it's complete). The person then
     * accepts or rejects the suggestions.
     */
    const liveWrite = async (prompt: string, opts: { selection?: string; label?: string } = {}) => {
        const ed = editor();
        if (!ed || state.busy) return;
        state.busy = true;
        state.input = "";
        state.messages.push({
            role: "user",
            text: opts.label
                ? `${opts.label}: “${opts.selection!.slice(0, 120)}${opts.selection!.length > 120 ? "…" : ""}”`
                : prompt,
        });
        const answer: Message = { role: "assistant", route: "write", live: "writing", html: "" };
        state.messages.push(answer);
        scroll();
        const replace = !!opts.selection;
        let buf = "",
            pasted = 0;
        try {
            await ed.execute("review.trackChanges", { value: true }).catch(() => undefined);
            const res = await fetch(`${$V.api.endpoints.root}/workiq/files/${attrs.file.id}/assist/stream`, {
                method: "POST",
                credentials: "include",
                headers: { "Content-Type": "application/json" },
                body: JSON.stringify({
                    prompt,
                    document: await fileText(),
                    selection: opts.selection,
                    mode: replace ? "replace" : undefined,
                    // new writing draws on PulseIQ's sources (company, web), as chosen in the + menu
                    research: replace ? undefined : researchOf(state.scope),
                }),
            });
            if (!res.ok || !res.body) throw new Error((await res.text().catch(() => "")) || res.statusText);
            const reader = res.body.getReader(),
                decoder = new TextDecoder();
            for (;;) {
                const { value, done } = await reader.read();
                if (done) break;
                buf += decoder.decode(value, { stream: true });
                const err = buf.indexOf("\u0001ERROR:");
                if (err >= 0) throw new Error(buf.slice(err + 7).trim());
                answer.html = clean(buf);
                // writing at the cursor: each finished block goes in now
                if (!replace) {
                    const end = finishedBlocks(buf, pasted);
                    if (end > pasted) {
                        // each block starts its own paragraph (pasting mid-paragraph would run them together)
                        await ed.execute("text.newParagraph", {});
                        await ed.execute("edit.paste", { html: clean(buf.slice(pasted, end)) });
                        pasted = end;
                    }
                }
                m.redraw();
                scroll();
            }
            const html = clean(buf.replace(/^```(html)?|```$/g, "").trim());
            if (replace) {
                // one paragraph replaces inline (no new paragraph); more structure goes in as HTML
                const doc = new DOMParser().parseFromString(html, "text/html");
                const blocks = doc.body.children;
                if (blocks.length <= 1 && (!blocks[0] || blocks[0].tagName == "P"))
                    await ed.execute("edit.paste", { text: doc.body.innerText.trim() });
                else await ed.execute("edit.paste", { html });
            } else if (pasted < buf.length && buf.slice(pasted).trim()) {
                await ed.execute("text.newParagraph", {});
                await ed.execute("edit.paste", { html: clean(buf.slice(pasted)) });
            }
            answer.html = html;
            answer.live = "review";
            answer.inserted = true;
            state.reviewing = answer;
            state.selection = "";
        } catch (e: any) {
            answer.error = e?.message ?? $L.l104;
            answer.live = undefined;
        } finally {
            state.busy = false;
            m.redraw();
            scroll();
        }
    };

    /** Accept or reject what PulseIQ just wrote (its tracked changes), then stop tracking. */
    const resolve = async (accept: boolean) => {
        const ed = editor(),
            msg = state.reviewing;
        if (!ed || !msg) return;
        try {
            await ed.execute(accept ? "review.acceptAll" : "review.rejectAll", accept ? { stopTracking: true } : {});
            await ed.execute("review.trackChanges", { value: false }).catch(() => undefined);
            msg.live = accept ? "accepted" : "rejected";
            if (!accept) msg.inserted = false;
        } catch (e: any) {
            $U.toast.open({ type: "error", message: e?.message ?? $L.l104 });
        } finally {
            state.reviewing = null;
            m.redraw();
        }
    };

    /** A highlighted-text action: rewrite in place (as a suggestion), or explain in the panel. */
    const onSelection = async (a: (typeof SELECTION_ACTIONS)[number]) => {
        const sel = state.selection;
        if (!sel) return;
        if (a.explain) {
            if (state.busy) return;
            state.busy = true;
            state.messages.push({
                role: "user",
                text: `${a.label}: “${sel.slice(0, 120)}${sel.length > 120 ? "…" : ""}”`,
            });
            const answer: Message = { role: "assistant", route: "write" };
            state.messages.push(answer);
            scroll();
            try {
                const r = await WorkIq.api.assist(attrs.file.id, {
                    prompt: a.prompt,
                    document: await fileText(),
                    selection: sel,
                });
                answer.html = clean(r.html);
                answer.inserted = true; // an explanation isn't for the document
            } catch (e: any) {
                answer.error = e?.response?.message ?? e?.message ?? $L.l104;
            } finally {
                state.busy = false;
                m.redraw();
                scroll();
            }
            return;
        }
        await liveWrite(a.prompt, { selection: sel, label: a.label });
    };

    /** "@" typed: the name after it is looked up (data products, assets, BI reports, KPIs, tables, files) */
    const onType = (el: HTMLTextAreaElement) => {
        state.input = el.value;
        const before = el.value.slice(0, el.selectionStart ?? el.value.length);
        const mt = before.match(/(^|\s)@([^@\n]{0,40})$/);
        if (!mt) return void (state.mention = null);
        const q = mt[2];
        state.mention = {
            at: before.length - q.length - 1,
            q,
            hits: state.mention?.hits ?? [],
            index: 0,
            loading: true,
        };
        clearTimeout(mentionTimer);
        mentionTimer = window.setTimeout(async () => {
            const hits: any = q.trim()
                ? await $U.http
                      .query({
                          method: "GET",
                          url: "/workiq/mentions",
                          params: { q: q.trim() },
                          background: true,
                      } as any)
                      .catch(() => [])
                : [];
            if (state.mention?.q != q) return;
            state.mention.hits = (Array.isArray(hits) ? hits : (hits?.data ?? [])).filter((h: Ref) => h?.name && h?.id);
            state.mention.loading = false;
            m.redraw();
        }, 180);
    };
    /** a pick: products and assets become the panel's sources (researched); the rest go with the request by name */
    const pickMention = (hit: Ref) => {
        const mn = state.mention;
        if (!mn) return;
        const after = state.input.slice(mn.at + 1 + mn.q.length);
        state.input = `${state.input.slice(0, mn.at)}@${hit.name} ${after.replace(/^\s+/, "")}`;
        if ((hit.kind == "product" || hit.kind == "asset") && !isNaN(Number(hit.id))) {
            if (!state.sources.some((x) => x.id == Number(hit.id)))
                state.sources.push({
                    id: Number(hit.id),
                    name: hit.name,
                    kit: hit.kind == "product" ? "360" : "asset",
                });
        } else if (!state.refs.some((r) => r.kind == hit.kind && r.id == hit.id)) state.refs.push(hit);
        state.mention = null;
        if (box) {
            box.value = state.input;
            const caret = mn.at + hit.name.length + 2;
            requestAnimationFrame(() => (box!.focus(), box!.setSelectionRange(caret, caret)));
        }
    };
    /** the request as sent: the named dashboards, KPIs, tables and files spelled out for PulseIQ */
    const withRefs = (text: string) => {
        const named = state.refs.filter((r) => text.includes(`@${r.name}`));
        state.refs = [];
        return named.length
            ? `${text}\n\n(${$L.l3017}: ${named.map((r) => `${r.name} — ${REF_LABEL[r.kind] ?? r.kind}`).join("; ")})`
            : text;
    };
    const send = () => {
        const text = state.input;
        state.mention = null;
        if (box) box.value = "";
        ask(withRefs(text));
    };

    /**
     * The PulseIQ router decides what a request needs, then the panel does it: write (from the file), polish (the open
     * file), research (deep research on the added sources, written into the file), find_data (a dataset from a data
     * product into the sheet), search_files (WorkIQ files the person can open) or search_catalog (360 products, assets).
     */
    const ask = async (text: string) => {
        const prompt = text.trim();
        if (!prompt || state.busy) return;
        // Word: "write / draft / add …" writes at the cursor, live, as suggestions
        if (attrs.app == "wordcraft" && canEdit() && !state.sources.length && WRITES.test(prompt))
            return liveWrite(prompt);
        state.input = "";
        state.busy = true;
        state.messages.push({ role: "user", text: prompt });
        const answer: Message = { role: "assistant", steps: [], research: !!state.sources.length };
        state.messages.push(answer);
        scroll();
        try {
            const route = await $U.http.query<{ name: string; query: string; why: string }>({
                method: "POST",
                url: "/workiq/route",
                body: { prompt, kind: attrs.file.kind, hasSources: state.sources.length > 0 },
                background: true,
            });
            answer.route = route.name;
            answer.research = route.name == "research";
            m.redraw();
            switch (route.name) {
                case "polish":
                    if (!canEdit()) throw new Error($L.l2242);
                    await polish(answer);
                    break;
                case "search_files":
                case "search_catalog": {
                    const kind = route.name == "search_files" ? "files" : "catalog";
                    answer.hits = await $U.http.query<Array<Hit>>({
                        method: "POST",
                        url: "/workiq/search",
                        body: { query: route.query || prompt, scope: kind },
                        background: true,
                    });
                    answer.hitKind = kind;
                    answer.html = `<p>${esc(answer.hits.length ? (kind == "files" ? $L.l2243 : $L.l2244) : $L.l2245)}</p>`;
                    break;
                }
                case "find_data": {
                    if (!state.sources.length) {
                        // no source yet: suggest data products and assets to pull from
                        answer.hits = await $U.http.query<Array<Hit>>({
                            method: "POST",
                            url: "/workiq/search",
                            body: { query: route.query || prompt, scope: "catalog" },
                            background: true,
                        });
                        answer.hitKind = "catalog";
                        answer.html = `<p>${esc($L.l2246)}</p>`;
                        state.pending = prompt;
                        break;
                    }
                    const r = await queryProducts(prompt, false);
                    const data = r.tables[0];
                    if (attrs.app == "gridcraft" && data && canEdit()) {
                        const placed = await datasetToSheet(editor()!, data, {
                            product: data.product,
                            question: prompt,
                            sql: r.sql[0],
                        });
                        answer.html = `<p>${esc($L.l2247)} <strong>${esc(placed.sheet)}</strong> (${placed.rows} × ${placed.columns}).</p>${r.html}`;
                        answer.inserted = true;
                        recordSources("dataset", r.sql);
                    } else {
                        answer.html = r.html || `<p>${esc($L.l2097)}</p>`;
                        if (canEdit() && data) (await insert(answer, r.tables), recordSources("dataset", r.sql));
                    }
                    break;
                }
                case "research": {
                    if (!state.sources.length) {
                        answer.hits = await $U.http.query<Array<Hit>>({
                            method: "POST",
                            url: "/workiq/search",
                            body: { query: route.query || prompt, scope: "catalog" },
                            background: true,
                        });
                        answer.hitKind = "catalog";
                        answer.html = `<p>${esc($L.l2248)}</p>`;
                        state.pending = prompt;
                        break;
                    }
                    // a new, empty file: PulseIQ's Work writer builds it whole from the product's data (KPI tiles,
                    // native charts and a table from the query results, each with a "Based on" line)
                    if (canEdit() && attrs.app != "pdfcraft" && (await isEmpty())) {
                        const made = await workWrite(prompt, answer);
                        if (made) {
                            recordSources("research", made.sql);
                            break;
                        }
                    }
                    const r = await queryProducts(prompt, state.research);
                    answer.html = r.html || `<p>${esc($L.l2097)}</p>`;
                    // the report goes straight into the file; undo or version history reverts it
                    if (canEdit()) (await insert(answer, r.tables), recordSources("research", r.sql));
                    break;
                }
                default: {
                    const r = await WorkIq.api.assist(attrs.file.id, {
                        prompt,
                        document: await fileText(),
                        research: researchOf(state.scope),
                    });
                    answer.html = clean(r.html);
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

    /** A catalog hit becomes a source: products directly; tables through their asset product. */
    const addHit = async (h: Hit) => {
        let src: Source | null = null;
        if (/product/i.test(h.type) && h.id && !isNaN(Number(h.id)))
            src = { id: Number(h.id), name: h.name, kit: "360" };
        else {
            const r: any = await $U.http
                .query({
                    method: "GET",
                    url: $V.api.endpoints.products.collection,
                    params: { search: h.name, limit: 5 },
                    background: true,
                })
                .catch(() => null);
            const p = (r?.data ?? []).find((x: any) => x.kit == "asset") ?? (r?.data ?? [])[0];
            if (p) src = { id: p.id, name: p.name, kit: p.kit };
        }
        if (!src) return $U.toast.open({ type: "warning", message: $L.l2249 });
        if (!state.sources.some((s) => s.id == src!.id)) state.sources.push(src);
        if (state.pending) {
            const again = state.pending;
            state.pending = "";
            ask(again);
        }
        m.redraw();
    };

    const searchSources = (kit: "360" | "asset", q: string) => {
        state.pickQuery = q;
        clearTimeout(pickTimer);
        pickTimer = window.setTimeout(async () => {
            const r: any = await $U.http
                .query({
                    method: "GET",
                    url: $V.api.endpoints.products.collection,
                    params: { search: q || undefined, limit: 20, kit },
                    background: true,
                })
                .catch(() => ({ data: [] }));
            state.pickList = (r?.data ?? r ?? []).map((p: any) => ({ id: p.id, name: p.name, kit: p.kit }));
            m.redraw();
        }, 200);
    };
    const openPicker = (kit: "360" | "asset") => {
        state.picker = kit;
        state.pickList = [];
        searchSources(kit, "");
    };

    // made from Ask PulseIQ (in WorkIQ): the conversation carries on here (the request, what PulseIQ did, its sources)
    const h = workiqAsk.handoff;
    if (h && h.fileId == attrs.file.id) {
        workiqAsk.handoff = null;
        state.messages.push({ role: "user", text: h.prompt });
        state.messages.push({
            role: "assistant",
            html: `<p>${esc($L.l2995)} <strong>${esc(h.title)}</strong> ${esc($L.l2996)}</p>`,
            made: { seconds: h.seconds, questions: h.questions, sources: h.sources },
            inserted: true,
        });
    }
    /** Undo a file PulseIQ just made: to the trash, back to WorkIQ */
    const undoMade = async (msg: Message) => {
        try {
            await WorkIq.api.patch(attrs.file.id, { trashed: true });
            msg.made!.undone = true;
            $U.toast.open({ type: "success", message: $L.l2997 });
            m.route.set($V.routes.list.workiq);
        } catch (e: any) {
            $U.toast.open({ type: "error", message: e?.message ?? $L.l104 });
        }
    };
    /** what to do next with a file PulseIQ just made */
    const NEXT: Record<string, Array<[string, string, boolean]>> = {
        document: [
            [
                $L.l2998,
                "Write a short executive summary of this document: a heading and four or five crisp bullets.",
                true,
            ],
            [
                $L.l2999,
                "Suggest how to make this document more concise: which sections to cut or merge, and a tighter version of the longest one.",
                false,
            ],
            [$L.l3000, "Review this document: what's missing, unclear or unsupported, and what to add.", false],
        ],
        presentation: [
            [$L.l3001, "Suggest speaker notes for each slide.", false],
            [$L.l3002, "Polish this deck.", false],
        ],
        spreadsheet: [
            [$L.l3003, "Explain what this spreadsheet contains and the main patterns in the numbers.", false],
            [$L.l3004, "Suggest formulas, a pivot table and a chart that would make this sheet more useful.", false],
        ],
    };

    let seen = attrs.seed?.n ?? 0;
    if (attrs.seed?.text) state.input = attrs.seed.text;
    return {
        oncreate: () => watchSelection(),
        onremove: () => (
            hub?.stop(),
            clearInterval(selectionTimer),
            voice.phase != "idle" && voiceStop(true),
            speakStop()
        ),
        onbeforeupdate: ({ attrs: a }) => {
            if (a.seed && a.seed.n != seen) {
                seen = a.seed.n;
                state.input = a.seed.text;
            }
        },
        view: () => {
            const kind = attrs.file.kind;
            return (
                <aside data-workiq-assistant>
                    <header>
                        <i class="vp:i-[octicon--sparkle-fill-24] vp:text-primary" />
                        <span data-ask-title>
                            <b>PulseIQ</b>
                            <small>{$L.l3027}</small>
                        </span>
                        <span class="vp:grow" />
                        {state.messages.length > 0 && (
                            <button
                                type="button"
                                class="vp:btn vp:btn-ghost vp:btn-xs"
                                title={$L.l2098}
                                onclick={() => (state.messages = [])}
                            >
                                <i class="vp:i-[solar--restart-linear]" />
                            </button>
                        )}
                        <button type="button" class="vp:btn vp:btn-square vp:btn-ghost vp:btn-sm" onclick={attrs.close}>
                            <i class="vp:i-[solar--close-circle-linear]" />
                        </button>
                    </header>
                    <div data-assistant-body oncreate={({ dom }) => (scroller = dom as HTMLElement)}>
                        {!state.messages.length ? (
                            <div data-assistant-intro>
                                <b class="vp:sh-text-gradient-linear">{$L.l2099}</b>
                                <p>{$L.l2100}</p>
                                {attrs.app == "wordcraft" &&
                                    canEdit() &&
                                    WRITE_STARTERS.map(([label, p]) => (
                                        <button type="button" onclick={() => liveWrite(p)}>
                                            <i class="vp:i-[solar--pen-new-round-linear]" />
                                            {label}
                                        </button>
                                    ))}
                                {(SUGGEST[kind] ?? SUGGEST.document)!.map(([label, p]) => (
                                    <button type="button" onclick={() => ask(p)}>
                                        <i class="vp:i-[solar--arrow-right-up-linear]" />
                                        {label}
                                    </button>
                                ))}
                                {attrs.app == "wordcraft" && canEdit() && <small data-assistant-tip>{$L.l2989}</small>}
                                {state.sources.length > 0 && (
                                    <button
                                        type="button"
                                        onclick={() =>
                                            ask(
                                                `Conduct deep research on ${state.sources.map((s) => s.name).join(" and ")}: key figures, trends, breakdowns, risks and recommendations.`,
                                            )
                                        }
                                    >
                                        <i class="vp:i-[solar--arrow-right-up-linear]" />
                                        {$L.l2101}
                                    </button>
                                )}
                            </div>
                        ) : (
                            state.messages.map((msg) =>
                                msg.role == "user" ? (
                                    <p data-msg-user>{(msg.text ?? "").replace(/\n\n\([^()]*\)$/, "")}</p>
                                ) : (
                                    <div data-msg-assistant>
                                        {msg.error ? (
                                            <p class="vp:text-sm vp:text-error">{msg.error}</p>
                                        ) : !msg.html ? (
                                            <div data-thinking>
                                                <span class="vp:loading vp:loading-sm vp:loading-dots" />
                                                <span>{msg.research ? $L.l2102 : $L.l2103}</span>
                                                {msg.steps?.map((s) => (
                                                    <small>{s}</small>
                                                ))}
                                            </div>
                                        ) : (
                                            <>
                                                {msg.route && (
                                                    <small data-route>
                                                        {(
                                                            {
                                                                write: $L.l2250,
                                                                polish: $L.l2251,
                                                                research: $L.l2252,
                                                                find_data: $L.l2253,
                                                                search_files: $L.l2254,
                                                                search_catalog: $L.l2255,
                                                            } as Record<string, string>
                                                        )[msg.route] ?? msg.route}
                                                    </small>
                                                )}
                                                {msg.live == "writing" && (
                                                    <small data-live>
                                                        <span class="vp:loading vp:loading-xs vp:loading-dots" />
                                                        {$L.l2990}
                                                    </small>
                                                )}
                                                <article data-answer data-live={msg.live}>
                                                    {m.trust(msg.html)}
                                                </article>
                                                {msg.made && (
                                                    <div data-made>
                                                        <small data-made-what>
                                                            <i class="vp:i-[octicon--sparkle-fill-24] vp:text-primary" />
                                                            {$L.l3005} {msg.made.questions} {$L.l3006}
                                                            {msg.made.seconds ? ` · ${msg.made.seconds}s` : ""}
                                                        </small>
                                                        {msg.made.sources.length > 0 && (
                                                            <div data-made-sources>
                                                                <small>{$L.l3007}</small>
                                                                <ul>
                                                                    {msg.made.sources.map((src) => (
                                                                        <li>
                                                                            <a
                                                                                href={src.url}
                                                                                target="_blank"
                                                                                rel="noopener"
                                                                            >
                                                                                {src.url && (
                                                                                    <img
                                                                                        src={`https://www.google.com/s2/favicons?domain=${(() => {
                                                                                            try {
                                                                                                return new URL(src.url)
                                                                                                    .hostname;
                                                                                            } catch {
                                                                                                return "";
                                                                                            }
                                                                                        })()}&sz=32`}
                                                                                        alt=""
                                                                                    />
                                                                                )}
                                                                                {src.site}
                                                                            </a>
                                                                        </li>
                                                                    ))}
                                                                </ul>
                                                            </div>
                                                        )}
                                                        {!msg.made.undone && canEdit() && (
                                                            <button
                                                                type="button"
                                                                class="vp:btn vp:rounded-full vp:btn-ghost vp:btn-xs"
                                                                onclick={() => undoMade(msg)}
                                                            >
                                                                <i class="vp:i-[solar--undo-left-round-linear]" />
                                                                {$L.l2144}
                                                            </button>
                                                        )}
                                                        <div data-made-next>
                                                            {(NEXT[kind] ?? NEXT.document)!.map(
                                                                ([label, prompt, write]) => (
                                                                    <button
                                                                        type="button"
                                                                        onclick={() =>
                                                                            write &&
                                                                            attrs.app == "wordcraft" &&
                                                                            canEdit()
                                                                                ? liveWrite(prompt)
                                                                                : ask(prompt)
                                                                        }
                                                                    >
                                                                        <i class="vp:i-[hugeicons--arrow-turn-forward]" />
                                                                        {label}
                                                                    </button>
                                                                ),
                                                            )}
                                                        </div>
                                                    </div>
                                                )}
                                                {msg.live == "review" && state.reviewing == msg && (
                                                    <div data-review>
                                                        <span>{$L.l2991}</span>
                                                        <button
                                                            type="button"
                                                            class="vp:btn vp:rounded-full vp:btn-primary vp:btn-xs"
                                                            onclick={() => resolve(true)}
                                                        >
                                                            <i class="vp:i-[solar--check-circle-linear]" />
                                                            {$L.l1632}
                                                        </button>
                                                        <button
                                                            type="button"
                                                            class="vp:btn vp:rounded-full vp:btn-ghost vp:btn-xs"
                                                            onclick={() => resolve(false)}
                                                        >
                                                            <i class="vp:i-[solar--close-circle-linear]" />
                                                            {$L.l2992}
                                                        </button>
                                                    </div>
                                                )}
                                                {(msg.live == "accepted" || msg.live == "rejected") && (
                                                    <small data-live data-done>
                                                        <i
                                                            class={
                                                                msg.live == "accepted"
                                                                    ? "vp:i-[solar--check-circle-bold] vp:text-success"
                                                                    : "vp:i-[solar--undo-left-round-linear]"
                                                            }
                                                        />
                                                        {msg.live == "accepted" ? $L.l2993 : $L.l2994}
                                                    </small>
                                                )}
                                                {msg.hits?.length ? (
                                                    <ul data-hits>
                                                        {msg.hits.map((h) => (
                                                            <li>
                                                                <span class="vp:grid vp:min-w-0 vp:grow">
                                                                    {msg.hitKind == "files" ? (
                                                                        <a href={h.route} target="_blank">
                                                                            <b class="vp:truncate">{h.name}</b>
                                                                        </a>
                                                                    ) : (
                                                                        <b class="vp:truncate">{h.name}</b>
                                                                    )}
                                                                    <small class="vp:truncate vp:opacity-60">
                                                                        {h.type}
                                                                        {h.owner ? ` · ${h.owner}` : ""}
                                                                        {h.description ? ` · ${h.description}` : ""}
                                                                    </small>
                                                                </span>
                                                                {msg.hitKind == "catalog" && (
                                                                    <button
                                                                        type="button"
                                                                        class="vp:btn vp:rounded-full vp:btn-outline vp:btn-xs"
                                                                        onclick={() => addHit(h)}
                                                                    >
                                                                        <i class="vp:i-[solar--add-circle-linear]" />
                                                                        {$L.l2256}
                                                                    </button>
                                                                )}
                                                            </li>
                                                        ))}
                                                    </ul>
                                                ) : null}
                                                {msg.palettes && canEdit() && (
                                                    <div data-palettes>
                                                        {PALETTES.map((p) => (
                                                            <button
                                                                type="button"
                                                                title={p.name}
                                                                style={{ background: `#${p.primary}` }}
                                                                onclick={async () => {
                                                                    state.busy = true;
                                                                    try {
                                                                        await polish(msg, p.name);
                                                                    } finally {
                                                                        state.busy = false;
                                                                        m.redraw();
                                                                    }
                                                                }}
                                                            />
                                                        ))}
                                                    </div>
                                                )}
                                                <footer>
                                                    {msg.inserted ? (
                                                        <span class="vp:text-xs vp:text-success">
                                                            <i class="vp:i-[solar--check-circle-linear]" /> {$L.l2104}
                                                        </span>
                                                    ) : (
                                                        canEdit() && (
                                                            <button
                                                                type="button"
                                                                class="vp:btn vp:rounded-full vp:btn-primary vp:btn-xs"
                                                                onclick={() => insert(msg)}
                                                            >
                                                                <i class="vp:i-[solar--add-square-linear]" />
                                                                {$L.l2105}
                                                            </button>
                                                        )
                                                    )}
                                                    <button
                                                        type="button"
                                                        class="vp:btn vp:rounded-full vp:btn-ghost vp:btn-xs"
                                                        onclick={() =>
                                                            navigator.clipboard.writeText(
                                                                new DOMParser().parseFromString(msg.html!, "text/html")
                                                                    .body.innerText,
                                                            )
                                                        }
                                                    >
                                                        <i class="vp:i-[solar--copy-linear]" />
                                                        {$L.l2106}
                                                    </button>
                                                </footer>
                                            </>
                                        )}
                                    </div>
                                ),
                            )
                        )}
                    </div>
                    {/** Sources: data products and assets from PulseIQ */}
                    {state.picker && (
                        <div data-assistant-picker>
                            <header>
                                <b class="vp:text-sm">{state.picker == "360" ? $L.l2107 : $L.l2108}</b>
                                <button
                                    type="button"
                                    class="vp:btn vp:btn-square vp:btn-ghost vp:btn-xs"
                                    onclick={() => (state.picker = null)}
                                >
                                    <i class="vp:i-[solar--close-circle-linear]" />
                                </button>
                            </header>
                            <input
                                class="vp:input vp:w-full vp:input-sm"
                                placeholder={$L.l2109}
                                value={state.pickQuery}
                                oncreate={({ dom }) => (dom as HTMLInputElement).focus()}
                                oninput={(e: Event) =>
                                    searchSources(state.picker!, (e.target as HTMLInputElement).value)
                                }
                            />
                            <ul>
                                {state.pickList.map((p) => (
                                    <li
                                        data-picked={state.sources.some((s) => s.id == p.id)}
                                        onclick={() => {
                                            if (!state.sources.some((s) => s.id == p.id)) state.sources.push(p);
                                            state.picker = null;
                                        }}
                                    >
                                        <i
                                            class={
                                                p.kit == "360"
                                                    ? "vp:i-[solar--widget-6-bold-duotone] vp:text-primary"
                                                    : "vp:i-[solar--database-bold-duotone] vp:text-info"
                                            }
                                        />
                                        {p.name}
                                    </li>
                                ))}
                            </ul>
                        </div>
                    )}
                    {state.selection && !state.busy && (
                        <div data-selection-bar>
                            <p>
                                <i class="vp:i-[solar--text-selection-linear]" />
                                <span>
                                    “
                                    {state.selection.length > 90 ? state.selection.slice(0, 90) + "…" : state.selection}
                                    ”
                                </span>
                            </p>
                            <div>
                                {SELECTION_ACTIONS.map((a) => (
                                    <button type="button" onclick={() => onSelection(a)}>
                                        <i class={a.icon} />
                                        {a.label}
                                    </button>
                                ))}
                            </div>
                        </div>
                    )}
                    <footer data-assistant-input>
                        {state.sources.length > 0 && (
                            <div data-sources>
                                {state.sources.map((s) => (
                                    <span class="vp:badge vp:gap-1 vp:badge-soft vp:badge-primary">
                                        <i
                                            class={
                                                s.kit == "360"
                                                    ? "vp:i-[solar--widget-6-linear]"
                                                    : "vp:i-[solar--database-linear]"
                                            }
                                        />
                                        {s.name}
                                        <button
                                            type="button"
                                            onclick={() => state.sources.splice(state.sources.indexOf(s), 1)}
                                        >
                                            <i class="vp:i-[solar--close-circle-linear]" />
                                        </button>
                                    </span>
                                ))}
                                <label class="vp:label vp:ml-auto vp:gap-1 vp:text-xs">
                                    <input
                                        type="checkbox"
                                        class="vp:toggle vp:toggle-primary vp:toggle-xs"
                                        checked={state.research}
                                        onchange={(e: Event) =>
                                            (state.research = (e.target as HTMLInputElement).checked)
                                        }
                                    />
                                    {$L.l2110}
                                </label>
                            </div>
                        )}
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
                                            onmousedown={(e: Event) => (e.preventDefault(), pickMention(h))}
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
                                        <button
                                            type="button"
                                            onclick={() => state.refs.splice(state.refs.indexOf(r), 1)}
                                        >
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
                                        <i
                                            style={`--h:${Math.max(0.14, Math.min(1, voice.level * k * 1.6)).toFixed(2)}`}
                                        />
                                    ))}
                                </span>
                                <span>
                                    {voice.phase == "transcribing"
                                        ? $L.l2814
                                        : voice.phase == "speaking"
                                          ? $L.l2815
                                          : voice.interim || (voice.mode == "talk" ? $L.l2816 : $L.l2817)}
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
                                    title={$L.l2733}
                                    onclick={() => (voiceStop(), speakStop())}
                                >
                                    <i class="vp:i-[hugeicons--cancel-01]" />
                                </button>
                            </div>
                        )}
                        <textarea
                            rows={2}
                            placeholder={$L.l2111}
                            value={state.input}
                            disabled={state.busy}
                            oncreate={({ dom }) => (box = dom as HTMLTextAreaElement)}
                            oninput={(e: Event) => onType(e.target as HTMLTextAreaElement)}
                            onclick={(e: Event) => onType(e.target as HTMLTextAreaElement)}
                            onblur={() => setTimeout(() => ((state.mention = null), m.redraw()), 150)}
                            onkeydown={(e: KeyboardEvent) => {
                                const mn = state.mention;
                                if (mn && mn.hits.length && (e.key == "ArrowDown" || e.key == "ArrowUp")) {
                                    e.preventDefault();
                                    mn.index =
                                        (mn.index + (e.key == "ArrowDown" ? 1 : mn.hits.length - 1)) % mn.hits.length;
                                    return;
                                }
                                if (mn && mn.hits.length && (e.key == "Enter" || e.key == "Tab")) {
                                    e.preventDefault();
                                    return pickMention(mn.hits[mn.index]);
                                }
                                if (e.key == "Escape" && mn) return void (state.mention = null);
                                if (e.key == "Enter" && !e.shiftKey) {
                                    e.preventDefault();
                                    send();
                                }
                            }}
                        />
                        <div class="vp:flex vp:items-center vp:gap-1">
                            {m(WorkIqSourcesButton, { state: state.scope, product: (kit) => openPicker(kit) })}
                            {m(WorkIqSourcesPill, { state: state.scope })}
                            <span class="vp:grow vp:text-xs vp:opacity-50">
                                {state.sources.length
                                    ? $L.l2115
                                    : state.scope.mode == "enterprise"
                                      ? $L.l3028
                                      : state.scope.mode == "websearch"
                                        ? $L.l3029
                                        : $L.l3030}
                            </span>
                            {canVoice() && (
                                <span data-ask-actions class="vp:flex vp:items-center vp:gap-1">
                                    <button
                                        type="button"
                                        data-ask-mic
                                        data-active={voice.phase == "listening" && voice.mode == "dictate"}
                                        disabled={state.busy || voice.talking}
                                        class="vp:btn vp:btn-circle vp:btn-ghost vp:btn-sm"
                                        title={
                                            voice.phase == "listening" && voice.mode == "dictate" ? $L.l2820 : $L.l2821
                                        }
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
                                        title={voice.talking ? $L.l2818 : $L.l2822}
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
                                </span>
                            )}
                            <button
                                type="button"
                                class="vp:btn vp:btn-circle vp:btn-primary vp:btn-sm"
                                disabled={state.busy || !state.input.trim()}
                                onclick={() => send()}
                            >
                                <i
                                    class={
                                        state.busy
                                            ? "vp:i-[svg-spinners--ring-resize]"
                                            : "vp:i-[solar--arrow-up-linear]"
                                    }
                                />
                            </button>
                        </div>
                        <small class="vp:text-center vp:text-[10px] vp:opacity-50">{$L.l2117}</small>
                    </footer>
                </aside>
            );
        },
    };
};
