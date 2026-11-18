import m from "mithril";
import { $L } from "@core/locales";
import { CATEGORIES, FUNCTIONS, functionInfo, type FnCategory } from "@elements/DataGrid/formula";

/**
 * The formula bar of a calculated column (Sigma-style): the column's name and its formula, with suggestions as you type
 * (functions by name, columns after "["), the signature of the function you are inside, a live preview of the first
 * values (or the error), and a browsable function library.
 */
export interface FormulaBar {
    name: string;
    text: string;
    columns: Array<string>;
    /** first values of the formula, or why it can't run */
    preview: (name: string, text: string) => Promise<{ type: string; values: Array<string> } | { error: string }>;
    /** keeps the column; returns an error message to show instead */
    save: (name: string, text: string) => Promise<string | void>;
    cancel: () => void;
    editing?: boolean;
}

type Suggestion = { label: string; insert: string; hint?: string; kind: "fn" | "col" };

/** What is being typed at the caret: a column after "[", a function name, or nothing. */
const context = (before: string) => {
    // inside a text literal: no suggestions
    const quotes = (before.match(/"/g)?.length ?? 0) % 2;
    if (quotes) return null;
    const open = before.lastIndexOf("["),
        close = before.lastIndexOf("]");
    if (open > close) return { kind: "col" as const, partial: before.slice(open + 1), from: open + 1 };
    const word = /([A-Za-z_][A-Za-z0-9_]*)$/.exec(before);
    if (word && !/[\]."]$/.test(before.slice(0, -word[1]!.length)))
        return { kind: "fn" as const, partial: word[1]!, from: before.length - word[1]!.length };
    return null;
};

/** The function call the caret is inside, and which argument (0-based). */
const callAt = (before: string) => {
    let depth = 0,
        arg = 0,
        inStr = false;
    for (let i = before.length - 1; i >= 0; i--) {
        const c = before[i]!;
        if (c == '"') inStr = !inStr;
        if (inStr) continue;
        if (c == ")") depth++;
        else if (c == "(") {
            if (depth == 0) {
                const name = /([A-Za-z_][A-Za-z0-9_]*)\s*$/.exec(before.slice(0, i))?.[1];
                return name ? { name, arg } : null;
            }
            depth--;
        } else if (c == "," && depth == 0) arg++;
    }
    return null;
};

export const FormulaBar: m.ClosureComponent<FormulaBar> = ({ attrs }) => {
    let name = attrs.name,
        text = attrs.text,
        caret = text.length,
        suggestions: Array<Suggestion> = [],
        active = 0,
        result: { type: string; values: Array<string> } | { error: string } | null = null,
        saving = false,
        browse: FnCategory | null = null,
        timer = 0,
        input: HTMLInputElement;

    const run = () => {
        clearTimeout(timer);
        timer = window.setTimeout(async () => {
            if (!text.trim()) return ((result = null), m.redraw());
            result = await attrs.preview(name, text);
            m.redraw();
        }, 250);
    };
    const suggest = () => {
        const ctx = context(text.slice(0, caret));
        active = 0;
        if (!ctx) return (suggestions = []);
        const p = ctx.partial.toLowerCase();
        if (ctx.kind == "col")
            suggestions = attrs.columns
                .filter((c) => c.toLowerCase().includes(p))
                .sort((a, b) => Number(!a.toLowerCase().startsWith(p)) - Number(!b.toLowerCase().startsWith(p)))
                .slice(0, 8)
                .map((c) => ({ label: c, insert: `${c}]`, kind: "col" }));
        else if (p.length >= 1)
            suggestions = FUNCTIONS.filter((f) => f.name.toLowerCase().includes(p))
                .sort((a, b) => Number(!a.name.toLowerCase().startsWith(p)) - Number(!b.name.toLowerCase().startsWith(p)))
                .slice(0, 8)
                .map((f) => ({ label: f.name, insert: `${f.name}(`, hint: f.desc, kind: "fn" }));
        else suggestions = [];
        // a finished word that is already exactly a function: keep quiet
        if (suggestions.length == 1 && suggestions[0]!.label.toLowerCase() == p && ctx.kind == "fn") suggestions = [];
    };
    const insert = (s: Suggestion | string) => {
        const before = text.slice(0, caret),
            after = text.slice(caret);
        let at = caret,
            piece = typeof s == "string" ? s : s.insert,
            skip = 0;
        if (typeof s != "string") {
            const ctx = context(before);
            if (ctx) at = ctx.from;
            // a column already closed after the caret: don't add a second ]
            if (s.kind == "col" && after.startsWith("]")) ((piece = piece.slice(0, -1)), (skip = 1));
        }
        text = text.slice(0, at) + piece + after;
        caret = at + piece.length + skip;
        suggestions = [];
        // into the input now, not at the next redraw: a key typed right after would otherwise read the old text back
        input.value = text;
        input.focus();
        input.setSelectionRange(caret, caret);
        run();
    };
    const save = async () => {
        if (saving) return;
        saving = true;
        const err = await attrs.save(name.trim(), text);
        saving = false;
        if (err) result = { error: err };
        m.redraw();
    };
    run();

    return {
        onremove: () => clearTimeout(timer),
        view: () => {
            const call = callAt(text.slice(0, caret)),
                info = call ? functionInfo(call.name) : undefined,
                ok = result && "values" in result ? result : null;
            return (
                <div data-formula-bar onmousedown={(e: Event) => e.stopPropagation()}>
                    <div data-formula-row>
                        <input
                            data-formula-name
                            value={name}
                            placeholder={$L.l2729}
                            oninput={(e: Event) => ((name = (e.target as HTMLInputElement).value), run())}
                        />
                        <b data-formula-eq>=</b>
                        <div data-formula-input>
                            <input
                                value={text}
                                spellcheck={false}
                                placeholder='e.g. [Revenue] - [Cost]   ·   If([Delay] > 15, "Late", "On time")   ·   CumulativeSum([Revenue])'
                                oncreate={({ dom }) => {
                                    input = dom as HTMLInputElement;
                                    input.focus();
                                    input.setSelectionRange(caret, caret);
                                }}
                                oninput={(e: Event) => {
                                    const el = e.target as HTMLInputElement;
                                    text = el.value;
                                    caret = el.selectionStart ?? text.length;
                                    suggest();
                                    run();
                                }}
                                onclick={(e: Event) => ((caret = (e.target as HTMLInputElement).selectionStart ?? caret), suggest())}
                                onkeyup={(e: KeyboardEvent) => {
                                    if (["ArrowLeft", "ArrowRight", "Home", "End"].includes(e.key))
                                        ((caret = (e.target as HTMLInputElement).selectionStart ?? caret), suggest());
                                }}
                                onkeydown={(e: KeyboardEvent) => {
                                    if (suggestions.length) {
                                        if (e.key == "ArrowDown") return (e.preventDefault(), (active = (active + 1) % suggestions.length));
                                        if (e.key == "ArrowUp")
                                            return (e.preventDefault(), (active = (active + suggestions.length - 1) % suggestions.length));
                                        if (e.key == "Enter" || e.key == "Tab") return (e.preventDefault(), insert(suggestions[active]!));
                                        if (e.key == "Escape") return (e.preventDefault(), (suggestions = []));
                                    }
                                    if (e.key == "Enter") return (e.preventDefault(), save());
                                    if (e.key == "Escape") return attrs.cancel();
                                }}
                            />
                            {suggestions.length > 0 && (
                                <ul data-formula-suggest>
                                    {suggestions.map((s, i) => (
                                        <li
                                            data-active={i == active}
                                            onmousedown={(e: Event) => (e.preventDefault(), insert(s))}
                                        >
                                            <i class={s.kind == "col" ? "vp:i-[solar--column-linear]" : "vp:i-[solar--function-linear]"} />
                                            <b>{s.label}</b>
                                            {s.hint && <small>{s.hint}</small>}
                                        </li>
                                    ))}
                                </ul>
                            )}
                        </div>
                        <button type="button" data-formula-fx title={$L.l2730} data-active={!!browse} onclick={() => (browse = browse ? null : "Aggregate")}>
                            ƒx
                        </button>
                        <button type="button" class="vp:btn vp:btn-primary vp:btn-xs" disabled={saving || !text.trim()} onclick={save}>
                            {attrs.editing ? $L.l2731 : $L.l2732}
                        </button>
                        <button type="button" class="vp:btn vp:btn-ghost vp:btn-xs" onclick={() => attrs.cancel()}>
                            {$L.l2733}
                        </button>
                    </div>
                    <div data-formula-help>
                        {info ? (
                            <span>
                                <code>{info.sig}</code> {info.desc}
                                {info.windowed && <em> · {$L.l2734}</em>}
                            </span>
                        ) : (
                            <span>
                                {$L.l2735} <code>[ ]</code>, {$L.l2736} <code>" "</code> · {$L.l2737} <code>+ - * / ^ % &amp; = != &lt; &gt; AND OR NOT</code>
                            </span>
                        )}
                        <span data-formula-result>
                            {result && "error" in result ? (
                                <em data-formula-error>{result.error}</em>
                            ) : ok ? (
                                <>
                                    <small>{ok.type}</small>
                                    {ok.values.map((v) => (
                                        <span>{v}</span>
                                    ))}
                                </>
                            ) : null}
                        </span>
                    </div>
                    {browse && (
                        <div data-formula-library>
                            <nav>
                                {CATEGORIES.map((c) => (
                                    <button type="button" data-active={browse == c} onclick={() => (browse = c)}>
                                        {c}
                                    </button>
                                ))}
                            </nav>
                            <ul>
                                {FUNCTIONS.filter((f) => f.cat == browse).map((f) => (
                                    <li onmousedown={(e: Event) => (e.preventDefault(), insert(`${f.name}(`))}>
                                        <code>{f.sig}</code>
                                        <small>{f.desc}</small>
                                    </li>
                                ))}
                            </ul>
                        </div>
                    )}
                </div>
            );
        },
    };
};
