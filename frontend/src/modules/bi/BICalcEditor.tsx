import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { DialogControls } from "@elements/DialogControls";
import { signedCurrency } from "@modules/bi/headlineValue";

/**
 * Create / edit a calculated field (Tableau's "Create Calculated Field"): a formula over the dataset's fields, in SQL or
 * the Tableau spellings people know ([Field], IF … THEN … ELSE … END, IIF, COUNTD, ZN). "Check" runs it once on the
 * board's data and shows the value (or the database's error) before the field is used.
 */

export type BoardCalculation = {
    id: string;
    name: string;
    formula: string;
    /** the formula as SQL for the board's engine (what goes into a widget's query) */
    sql: string;
    kind: "measure" | "dimension";
    /** dataset (table or metric view) the field is calculated on */
    semantic: string;
    format?: "number" | "percent" | "currency";
};

type Check = {
    ok: boolean;
    sql?: string;
    kind?: "measure" | "dimension";
    value?: unknown;
    lod?: boolean;
    top?: Array<{ value: unknown; rows: unknown }>;
    error?: string;
    ms?: number;
};

/** The field as the widget editor's lists show it (its SQL travels as the expression). */
export const calcAsField = (c: BoardCalculation) =>
    ({
        id: c.id,
        name: c.name,
        label: c.name,
        flag: c.kind,
        type: c.kind == "measure" ? "numeric" : "string",
        expression: c.sql,
        description: c.formula,
        // the number format travels as "format": "display" is the name the field lists show
        format: c.format,
    }) as unknown as VPTypeData.SemanticView;

/**
 * A rebuilt widget comes back with its calculated fields reduced to an id (they aren't in the dataset the editor matches
 * fields against): put the board's definition back, keeping the column alias the query gave it.
 */
export const restoreCalcFields = (board: VPTypeBI.BoardFull, widget: any) => {
    const calcs = ((board as any).calculations ?? []) as Array<BoardCalculation>;
    for (const k of ["x", "y", "single"])
        (widget?.metrics?.[k] ?? []).forEach((f: any, i: number, arr: Array<any>) => {
            const c = f?.id?.startsWith?.("calc:") && calcs.find((x) => x.id == f.id);
            if (c) arr[i] = { ...calcAsField(c), ...(f.sqlAlias ? { sqlAlias: f.sqlAlias } : {}) };
        });
    return widget;
};

/** The widgets of the board that use this calculated field (by name). */
export const calcUsers = (board: VPTypeBI.BoardFull, id: string) =>
    (board.widgets ?? [])
        .filter((w: any) => ["x", "y", "single"].some((k) => (w.metrics?.[k] ?? []).some((f: any) => f?.id == id)))
        .map((w: any) => w.name || w.id);

/** Saves an edited field on the board and in every widget field list that holds it (they rebuild with the new SQL). */
export const replaceCalc = (board: VPTypeBI.BoardFull, calc: BoardCalculation) => {
    const list = ((board as any).calculations ??= []) as Array<BoardCalculation>;
    const at = list.findIndex((c) => c.id == calc.id);
    at >= 0 ? (list[at] = calc) : list.push(calc);
    for (const w of (board.widgets ?? []) as Array<any>)
        for (const k of ["x", "y", "single"])
            (w.metrics?.[k] ?? []).forEach((f: any, i: number, arr: Array<any>) => f?.id == calc.id && (arr[i] = calcAsField(calc)));
    return calcUsers(board, calc.id);
};

/** Removes a field nobody uses; one a widget still uses stays, and its users are returned. */
export const removeCalc = (board: VPTypeBI.BoardFull, id: string) => {
    const usedBy = calcUsers(board, id);
    if (!usedBy.length) (board as any).calculations = ((board as any).calculations ?? []).filter((c: BoardCalculation) => c.id != id);
    return { removed: !usedBy.length, usedBy };
};

export const SNIPPETS: Array<[string, string]> = [
    ["SUM", "SUM([field])"],
    ["AVG", "AVG([field])"],
    ["COUNTD", "COUNTD([field])"],
    ["IF", "IF [field] = 'value' THEN 1 ELSE 0 END"],
    ["IIF", "IIF([field] > 0, 'Yes', 'No')"],
    ["ZN", "ZN([field])"],
    ["FIXED", "{FIXED [field] : SUM([value])}"],
    ["Ratio", "SUM([a]) / NULLIF(SUM([b]), 0)"],
];

/** "Cancellation rate" → calc:cancellation-rate (unique on the board) */
export const calcId = (board: VPTypeBI.BoardFull, name: string, current?: string) => {
    const base = `calc:${name.toLowerCase().replace(/[^a-z0-9]+/g, "-").replace(/^-|-$/g, "") || "field"}`;
    const taken = new Set(((board as any).calculations ?? []).map((c: BoardCalculation) => c.id).filter((id: string) => id != current));
    let id = base;
    for (let n = 2; taken.has(id); n++) id = `${base}-${n}`;
    return id;
};

export const shown = (v: unknown, format?: string) => {
    const n = typeof v == "number" ? v : Number(v);
    if (v == null || v === "") return "—";
    if (!Number.isFinite(n)) return String(v);
    if (format == "percent") return `${(n * 100).toLocaleString(undefined, { maximumFractionDigits: 2 })}%`;
    if (format == "currency") return signedCurrency(n, (a) => a.toLocaleString(undefined, { maximumFractionDigits: 2 }));
    return n.toLocaleString(undefined, { maximumFractionDigits: 4 });
};

export const BICalcEditor: m.ClosureComponent<
    VPTypeApp.DialogAttributes & {
        board: VPTypeBI.BoardFull;
        semantic: string;
        calc?: BoardCalculation;
        onSave: (calc: BoardCalculation) => void;
    }
> = ({ attrs }) => {
    const dialog = attrs as Required<VPTypeApp.DialogAttributes>,
        board = attrs.board,
        dataset = board.semantics?.find((s) => s.id == attrs.semantic),
        fields = [...(dataset?.columns ?? []), ...(dataset?.dimensions ?? [])].filter(
            (f, i, all) => all.findIndex((x) => x.name == f.name) == i,
        );
    dialog._screen.size = "large";
    const draft = {
        name: attrs.calc?.name ?? "",
        formula: attrs.calc?.formula ?? "",
        kind: (attrs.calc?.kind ?? "auto") as "auto" | "measure" | "dimension",
        format: attrs.calc?.format ?? "number",
    };
    let check: Check | null = null,
        checking = false,
        /** "Describe it": the request in words, and what the assistant said about its formula */
        ask = "",
        asking = false,
        aiNote: { explanation?: string; warning?: string } | null = null,
        fieldSearch = "",
        area: HTMLTextAreaElement | null = null;
    const insert = (text: string) => {
            if (!area) return void (draft.formula += text);
            const s = area.selectionStart ?? draft.formula.length,
                e = area.selectionEnd ?? s;
            draft.formula = draft.formula.slice(0, s) + text + draft.formula.slice(e);
            check = null;
            requestAnimationFrame(() => {
                area?.focus();
                area?.setSelectionRange(s + text.length, s + text.length);
            });
        },
        run = async () => {
            checking = true;
            check = null;
            m.redraw();
            try {
                const r: any = await $U.http.query({
                    url: `/bi/${board.id}/calculations/check`,
                    method: "POST",
                    body: { semantic: attrs.semantic, formula: draft.formula, kind: draft.kind == "auto" ? null : draft.kind },
                    background: true,
                } as any);
                check = (r?.data ?? r) as Check;
            } catch (e: any) {
                check = { ok: false, error: e?.response?.message || $L.l104 };
            } finally {
                checking = false;
                m.redraw();
            }
            return check;
        },
        /** The assistant writes the formula from the request; it comes back checked on the data, ready to edit or save. */
        describe = async () => {
            if (!ask.trim() || asking) return;
            asking = true;
            aiNote = null;
            m.redraw();
            try {
                const r: any = await $U.http.query({
                    url: `/bi/${board.id}/calculations/suggest`,
                    method: "POST",
                    body: { semantic: attrs.semantic, ask: ask.trim() },
                    background: true,
                } as any);
                const d = r?.data ?? r;
                if (!d?.ok) {
                    aiNote = { warning: d?.error || $L.l104 };
                    return;
                }
                if (!draft.name.trim() || !attrs.calc) draft.name = d.name ?? draft.name;
                draft.formula = d.formula ?? draft.formula;
                draft.kind = d.kind ?? "auto";
                draft.format = d.format ?? draft.format;
                check = d.check ?? null;
                aiNote = { explanation: d.explanation, warning: d.warning };
            } catch (e: any) {
                aiNote = { warning: e?.response?.message || $L.l104 };
            } finally {
                asking = false;
                m.redraw();
            }
        },
        save = async () => {
            const c = check?.ok && check.sql ? check : await run();
            if (!c?.ok || !c.sql) return;
            attrs.onSave({
                id: attrs.calc?.id ?? calcId(board, draft.name),
                name: draft.name.trim(),
                formula: draft.formula.trim(),
                sql: c.sql,
                kind: (draft.kind == "auto" ? c.kind : draft.kind) ?? "measure",
                semantic: attrs.semantic,
                format: draft.format as BoardCalculation["format"],
            });
            $U.dialog.close(attrs);
        };

    return {
        view: () => (
            <article class="BICalcEditor">
                <header>
                    <div>
                        <h3>{attrs.calc ? $L.l5408 : $L.l5407}</h3>
                        <small>{dataset?.name ?? attrs.semantic}</small>
                    </div>
                    {m(DialogControls, { dialog: attrs })}
                </header>
                <form
                    data-calc-body
                    onsubmit={(e: Event) => {
                        e.preventDefault();
                        save();
                    }}
                >
                    {/* Describe it: say what the field should calculate, the assistant writes the formula */}
                    <div data-calc-ask>
                        <span>
                            <i class="vp:i-[hugeicons--magic-wand-01]" /> {$L.l5441}
                        </span>
                        <div>
                            <textarea
                                class="vp:textarea vp:textarea-sm"
                                rows={2}
                                maxlength={600}
                                placeholder={$L.l5442}
                                value={ask}
                                oninput={(e: InputEvent) => (ask = (e.target as HTMLTextAreaElement).value)}
                                onkeydown={(e: KeyboardEvent) => {
                                    if (e.key == "Enter" && !e.shiftKey) {
                                        e.preventDefault();
                                        describe();
                                    }
                                }}
                            />
                            <button type="button" class="vp:btn vp:btn-sm vp:btn-primary" data-calc-describe disabled={asking || !ask.trim()} onclick={describe}>
                                {asking ? <i class="vp:i-[svg-spinners--ring-resize]" /> : <i class="vp:i-[hugeicons--sparkles]" />}
                                {asking ? $L.l5443 : $L.l5444}
                            </button>
                        </div>
                        {aiNote?.explanation && <p data-calc-explain>{aiNote.explanation}</p>}
                        {aiNote?.warning && <p data-calc-warn>{aiNote.warning}</p>}
                        <small>{$L.l5445}</small>
                    </div>
                    <label data-calc-name>
                        <span>{$L.l5409}</span>
                        <input
                            class="vp:input vp:input-sm"
                            required
                            maxlength={80}
                            placeholder={$L.l5410}
                            value={draft.name}
                            oninput={(e: InputEvent) => (draft.name = (e.target as HTMLInputElement).value)}
                        />
                    </label>
                    <div data-calc-main>
                        <div data-calc-formula>
                            <span>{$L.l5411}</span>
                            <textarea
                                class="vp:textarea"
                                rows={6}
                                spellcheck={false}
                                placeholder="SUM(IIF([status] = 'Cancelled', 1, 0)) / COUNT(*)"
                                oncreate={({ dom }) => (area = dom as HTMLTextAreaElement)}
                                value={draft.formula}
                                oninput={(e: InputEvent) => {
                                    draft.formula = (e.target as HTMLTextAreaElement).value;
                                    check = null;
                                }}
                            />
                            <div data-calc-snippets>
                                {SNIPPETS.map(([label, text]) => (
                                    <button type="button" class="vp:btn vp:btn-xs" title={text} onclick={() => insert(text)}>
                                        {label}
                                    </button>
                                ))}
                            </div>
                            <small data-calc-help>{$L.l5412}</small>
                        </div>
                        <aside data-calc-fields>
                            <input
                                class="vp:input vp:input-xs"
                                placeholder={$L.l5413}
                                value={fieldSearch}
                                oninput={(e: InputEvent) => (fieldSearch = (e.target as HTMLInputElement).value)}
                            />
                            <ul>
                                {fields
                                    .filter((f) =>
                                        `${f.name} ${f.label ?? ""}`.toLowerCase().includes(fieldSearch.trim().toLowerCase()),
                                    )
                                    .map((f) => (
                                        <li>
                                            <button type="button" title={f.description} onclick={() => insert(`[${f.name}]`)}>
                                                <b>{f.label || f.name}</b>
                                                <small>{f.name}</small>
                                            </button>
                                        </li>
                                    ))}
                            </ul>
                        </aside>
                    </div>
                    <div data-calc-options>
                        <label>
                            <span>{$L.l5414}</span>
                            <select class="vp:select vp:select-sm" value={draft.kind} onchange={(e: Event) => ((draft.kind = (e.target as HTMLSelectElement).value as any), (check = null))}>
                                <option value="auto">{$L.l5415}</option>
                                <option value="measure">{$L.l5416}</option>
                                <option value="dimension">{$L.l5417}</option>
                            </select>
                        </label>
                        <label>
                            <span>{$L.l5418}</span>
                            <select class="vp:select vp:select-sm" value={draft.format} onchange={(e: Event) => (draft.format = (e.target as HTMLSelectElement).value as any)}>
                                <option value="number">{$L.l5419}</option>
                                <option value="percent">{$L.l5420}</option>
                                <option value="currency">{$L.l5421}</option>
                            </select>
                        </label>
                        <span data-spacer />
                        <button type="button" class="vp:btn vp:btn-sm" data-calc-check disabled={checking || !draft.formula.trim()} onclick={run}>
                            {checking ? <i class="vp:i-[svg-spinners--ring-resize]" /> : <i class="vp:i-[hugeicons--play]" />}
                            {$L.l5422}
                        </button>
                    </div>
                    {check && (
                        <div data-calc-result data-ok={check.ok ? "" : undefined}>
                            {!check.ok ? (
                                <p>{check.error}</p>
                            ) : check.kind == "measure" ? (
                                <p>
                                    {$L.l5423} <b>{shown(check.value, draft.format)}</b>
                                </p>
                            ) : (
                                <div>
                                    <p>{$L.l5424}</p>
                                    <ul>
                                        {(check.top ?? []).map((t) => (
                                            <li>
                                                <b>{t.value == null ? "∅" : String(t.value)}</b>
                                                <small>{Number(t.rows).toLocaleString()}</small>
                                            </li>
                                        ))}
                                    </ul>
                                </div>
                            )}
                            {check.sql && <code>{check.sql}</code>}
                        </div>
                    )}
                    <footer>
                        <button type="button" class="vp:btn vp:btn-sm vp:btn-ghost" onclick={() => $U.dialog.close(attrs)}>
                            {$L.l080}
                        </button>
                        <button type="submit" class="vp:btn vp:btn-sm vp:btn-primary" data-calc-save disabled={checking || !draft.name.trim() || !draft.formula.trim()}>
                            {$L.l5425}
                        </button>
                    </footer>
                </form>
            </article>
        ),
    };
};
