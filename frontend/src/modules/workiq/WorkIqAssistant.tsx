import m from "mithril";
import { marked } from "marked";
import { HubConnectionBuilder, LogLevel, type HubConnection } from "@microsoft/signalr";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { FloatingPopper } from "@elements/FloatingPopper";
import { WorkIq } from "@modules/workiq/workiq";
import { WorkIqMenu } from "@modules/workiq/WorkIqMenu";

type Source = { id: number; name: string; kit: "asset" | "360" };
type Message = {
    role: "user" | "assistant";
    text?: string;
    html?: string;
    steps?: Array<string>;
    error?: string;
    inserted?: boolean;
    research?: boolean;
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
    };
    let hub: HubConnection | undefined, scroller: HTMLElement | undefined, pickTimer: number | undefined;
    const session = $U.random.id();
    const editor = () =>
        (attrs.frame()?.contentWindow as any)?.[attrs.app] as
            undefined | { execute: (c: string, p?: any) => Promise<any>; docInspect: (p?: any) => Promise<any> };
    const canEdit = () => WorkIq.rank(attrs.file.role) >= 2;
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
                if (!list.length) {
                    // no table: the text goes down column A of a new sheet
                    await ed.execute("home.insertSheet", { name: "PulseIQ" }).catch(() => undefined);
                    const lines = new DOMParser()
                        .parseFromString(msg.html, "text/html")
                        .body.innerText.split("\n")
                        .filter((l) => l.trim());
                    await ed.execute("range.setValues", { range: "A1", values: lines.map((l) => [l]), parse: false });
                }
                for (const [i, t] of list.entries()) {
                    await ed
                        .execute("home.insertSheet", {
                            name: (t.title || `PulseIQ ${i + 1}`).replace(/[\[\]:*?/\\]/g, " ").slice(0, 31),
                        })
                        .catch(() => undefined);
                    await ed.execute("range.setValues", { range: "A1", values: [t.columns, ...t.rows] });
                    await ed
                        .execute("insert.table", {
                            range: `A1:${String.fromCharCode(64 + Math.min(t.columns.length, 26))}${t.rows.length + 1}`,
                        })
                        .catch(() => undefined);
                }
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

    const ask = async (text: string) => {
        const prompt = text.trim();
        if (!prompt || state.busy) return;
        state.input = "";
        state.busy = true;
        state.messages.push({ role: "user", text: prompt });
        const answer: Message = { role: "assistant", steps: [], research: !!state.sources.length };
        state.messages.push(answer);
        scroll();
        try {
            if (state.sources.length) {
                // PulseIQ deep research on the added product(s): one run per source, reports one after another
                const connection = await connect();
                const parts: Array<string> = [],
                    tables: Array<any> = [];
                for (const s of state.sources) {
                    const conv = await connection.invoke($V.api.hub.methods.search, {
                        sessionId: `${session}-${s.id}`,
                        query: prompt,
                        mode: 0,
                        source: { from: "product", entity: s.id },
                        parentContextId: null,
                        research: state.research,
                    });
                    const r = chunksToHtml(conv);
                    parts.push(state.sources.length > 1 ? `<h2>${esc(s.name)}</h2>${r.html}` : r.html);
                    tables.push(...r.tables);
                }
                answer.html = parts.join("\n") || `<p>${esc($L.l2097)}</p>`;
                // the report goes straight into the file (step 5 of the WorkIQ flow); undo in the editor reverts it
                if (canEdit()) await insert(answer, tables);
            } else {
                const r = await WorkIq.api.assist(attrs.file.id, { prompt, document: await fileText() });
                answer.html = clean(r.html);
            }
        } catch (e: any) {
            answer.error = e?.response?.message ?? e?.message ?? $L.l104;
        } finally {
            state.busy = false;
            m.redraw();
            scroll();
        }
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

    return {
        onremove: () => hub?.stop(),
        view: () => {
            const kind = attrs.file.kind;
            return (
                <aside data-workiq-assistant>
                    <header>
                        <i class="vp:i-[octicon--sparkle-fill-24] vp:text-primary" />
                        <b>PulseIQ</b>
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
                                {(SUGGEST[kind] ?? SUGGEST.document)!.map(([label, p]) => (
                                    <button type="button" onclick={() => ask(p)}>
                                        <i class="vp:i-[solar--arrow-right-up-linear]" />
                                        {label}
                                    </button>
                                ))}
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
                                    <p data-msg-user>{msg.text}</p>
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
                                                <article data-answer>{m.trust(msg.html)}</article>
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
                        <textarea
                            rows={2}
                            placeholder={$L.l2111}
                            value={state.input}
                            disabled={state.busy}
                            oninput={(e: Event) => (state.input = (e.target as HTMLTextAreaElement).value)}
                            onkeydown={(e: KeyboardEvent) => {
                                if (e.key == "Enter" && !e.shiftKey) {
                                    e.preventDefault();
                                    ask(state.input);
                                }
                            }}
                        />
                        <div class="vp:flex vp:items-center vp:gap-1">
                            {m(FloatingPopper, {
                                options: { placement: "top-start" },
                                anchor: (
                                    <button
                                        type="button"
                                        class="vp:btn vp:btn-circle vp:btn-ghost vp:btn-sm"
                                        title={$L.l2112}
                                    >
                                        <i class="vp:i-[solar--add-circle-linear] vp:text-lg" />
                                    </button>
                                ),
                                content: (close: () => void) =>
                                    m(WorkIqMenu, {
                                        close,
                                        items: [
                                            {
                                                label: $L.l2113,
                                                icon: "vp:i-[solar--widget-6-linear]",
                                                run: () => openPicker("360"),
                                            },
                                            {
                                                label: $L.l2114,
                                                icon: "vp:i-[solar--database-linear]",
                                                run: () => openPicker("asset"),
                                            },
                                        ],
                                    }),
                            })}
                            <span class="vp:grow vp:text-xs vp:opacity-50">
                                {state.sources.length ? $L.l2115 : $L.l2116}
                            </span>
                            <button
                                type="button"
                                class="vp:btn vp:btn-circle vp:btn-primary vp:btn-sm"
                                disabled={state.busy || !state.input.trim()}
                                onclick={() => ask(state.input)}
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
