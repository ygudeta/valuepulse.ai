import m from "mithril";
import {
    ICON_GLYPH,
    carryOver,
    cellNumber,
    defaultIcon,
    defaultLabel,
    defaultTone,
    parseRuleSentence,
    ruleIcon,
    ruleText,
    type Rule,
    type RuleIcon,
    type RuleOp,
    type RuleTone,
} from "@core/boardRules";

/**
 * "Targets and rules" (A26): the widget editor's place for the target (the existing goal, or another measure), the
 * colour rules (above, below, between), data bars and colour scales for table columns, and a sentence box
 * ("mark revenue below plan in red"). It extends display.goal / display.better / display.analytics and never keeps a
 * second copy of them. Rules are stored in display.rules, by meaning, so a chart type change keeps them.
 */

type Attrs = {
    widget: VPTypeBI.WidgetCompound;
    display: VPTypeBI.WidgetDisplay;
    set: <K extends keyof VPTypeBI.WidgetDisplay>(key: K, value: VPTypeBI.WidgetDisplay[K]) => void;
};

const TONES: Array<[RuleTone, string]> = [
    ["bad", "Red (bad)"],
    ["warn", "Amber (watch)"],
    ["good", "Green (good)"],
    ["neutral", "Grey (neutral)"],
];
const OPS: Array<[RuleOp, string]> = [
    ["below", "is below"],
    ["above", "is above"],
    ["between", "is between"],
];

/** The measures a rule can look at: a chart's value columns, a table's numeric columns. */
export const ruleMeasures = (widget: VPTypeBI.WidgetCompound): Array<string> => {
    const w = widget as any;
    if (widget.type == "table") {
        const columns = (w.option?.columns ?? []) as Array<any>,
            rows = (w.option?.rows ?? []) as Array<Array<any>>;
        return columns
            .map(String)
            .filter((_, c) => c > 0 && rows.some((r) => cellNumber(r?.[c]) !== null));
    }
    return ((w.view?.dataset?.dimensions ?? []) as Array<any>)
        .slice(1)
        .filter((d) => (d?.type ?? "number") == "number" || d?.role)
        .filter((d) => !d?.role)
        .map((d) => String(d?.displayName ?? d?.name ?? ""));
};

/** What the sentence did last: shown in the panel with its Undo (the board assistant and the panel share it). */
export const said: { note: string; undo?: () => void; widget?: string } = { note: "" };

/**
 * A sentence such as "mark revenue below plan in red" as a visible rule on the widget: one rule is added, the
 * explanation is shown with Undo. No model is called, so nothing is ever applied that the author cannot see.
 * Returns false when the sentence is not a rule request (the assistant then handles it as usual).
 */
export const applySentence = (
    widget: VPTypeBI.WidgetCompound,
    text: string,
    commit: (rules: Array<Rule>) => void,
): boolean => {
    const display = (widget.display ??= {}),
        measures = ruleMeasures(widget),
        parsed = parseRuleSentence(text, measures, display.goal != null || !!display.goalMeasure, display.better ?? "higher");
    if (!parsed) return false;
    const before = display.rules ?? [];
    commit([...before, parsed.rule]);
    said.widget = String(widget.id ?? "");
    said.note = parsed.explanation;
    said.undo = () => {
        commit(before);
        said.note = "Undone: the rule was removed.";
        said.undo = undefined;
    };
    return true;
};

let nextId = 0;
const newId = () => `r${Date.now().toString(36)}${(nextId++).toString(36)}`;

export const BIRulesPanel: m.Component<Attrs, { draft?: Partial<Rule> & { pct?: boolean }; say: string; editing?: string }> = {
    oninit: ({ state }) => {
        state.say = "";
    },
    view: ({ attrs: { widget, display, set }, state }) => {
        const measures = ruleMeasures(widget),
            isTable = widget.type == "table",
            rules = display.rules ?? [],
            { hidden } = carryOver(rules, widget.type, measures),
            hiddenIds = new Map(hidden.map((h) => [h.rule.id, h.reason])),
            better = display.better ?? "higher",
            save = (next: Array<Rule>) => set("rules", next),
            draft = state.draft,
            cell = (label: string, body: any) => (
                <label class="vp:flex vp:items-center vp:gap-1 vp:text-xs">
                    <span>{label}</span>
                    {body}
                </label>
            );
        return (
            <div data-rules-panel data-field>
                <strong class="vp:text-xs">Targets and rules</strong>
                <p data-rule-note>
                    The target and "better when" above and the average, median and reference line below belong here too;
                    they are set once. Every rule shows an icon and a text, not only a colour.
                </p>

                {/* Target from another measure (extends the fixed goal) */}
                {!isTable && measures.length > 1 && (
                    <div data-rule-row data-goal-measure>
                        {cell(
                            "Target from measure",
                            <select
                                class="vp:select vp:select-xs"
                                onchange={(e: Event) => {
                                    const v = (e.target as HTMLSelectElement).value;
                                    set("goalMeasure", v || null);
                                }}
                            >
                                <option value="" selected={!display.goalMeasure}>
                                    Fixed number (above)
                                </option>
                                {measures.map((x) => (
                                    <option value={x} selected={display.goalMeasure == x}>
                                        {x}
                                    </option>
                                ))}
                            </select>,
                        )}
                    </div>
                )}

                {/* Table columns: data bars and colour scales */}
                {isTable &&
                    measures.map((name) => (
                        <div data-rule-row data-cell-style={name}>
                            {cell(
                                name,
                                <select
                                    class="vp:select vp:select-xs"
                                    onchange={(e: Event) => {
                                        const v = (e.target as HTMLSelectElement).value,
                                            next = { ...(display.cellStyle ?? {}) };
                                        if (v == "bars" || v == "scale") next[name] = v;
                                        else delete next[name];
                                        set("cellStyle", next);
                                    }}
                                >
                                    {[
                                        ["", "Plain"],
                                        ["bars", "Data bars"],
                                        ["scale", "Colour scale"],
                                    ].map(([id, label]) => (
                                        <option value={id} selected={(display.cellStyle?.[name] ?? "") == id}>
                                            {label}
                                        </option>
                                    ))}
                                </select>,
                            )}
                        </div>
                    ))}

                {/* The rules */}
                <ul data-rule-list class="vp:m-0 vp:p-0 vp:list-none vp:flex vp:flex-col vp:gap-1">
                    {rules.map((rule) => {
                        const reason = hiddenIds.get(rule.id);
                        return (
                            <li data-rule-row data-rule-item={rule.id} data-tone={rule.tone}>
                                <span aria-hidden="true">{ruleIcon(rule)}</span>
                                <span class="vp:text-xs">
                                    <b>{ruleText(rule)}</b>: {rule.measure}{" "}
                                    {rule.op == "between"
                                        ? `between ${rule.from ?? "…"} and ${rule.to ?? "…"}`
                                        : `${rule.op} ${rule.value ?? "…"}`}
                                    {rule.of ? `% of ${rule.of == "goal" ? "target" : rule.of}` : ""}
                                </span>
                                {reason && (
                                    <span data-rule-note data-rule-hidden={reason}>
                                        {reason == "type"
                                            ? "not shown for this chart type"
                                            : "not shown: this measure is not in the data"}
                                    </span>
                                )}
                                <button
                                    type="button"
                                    class="vp:btn vp:btn-xs vp:btn-ghost"
                                    data-rule-edit
                                    onclick={() => {
                                        state.editing = rule.id;
                                        state.draft = { ...rule, pct: !!rule.of };
                                    }}
                                >
                                    Edit
                                </button>
                                <button
                                    type="button"
                                    class="vp:btn vp:btn-xs vp:btn-ghost"
                                    data-rule-remove
                                    aria-label={`Remove rule ${ruleText(rule)} on ${rule.measure}`}
                                    onclick={() => {
                                        save(rules.filter((x) => x.id != rule.id));
                                        if (state.editing == rule.id) state.draft = state.editing = undefined;
                                    }}
                                >
                                    Remove
                                </button>
                            </li>
                        );
                    })}
                </ul>

                {/* Add or edit a rule */}
                {draft ? (
                    <div data-rule-form class="vp:flex vp:flex-col vp:gap-1">
                        <div data-rule-row>
                            {cell(
                                "Measure",
                                <select
                                    class="vp:select vp:select-xs"
                                    data-rule-measure
                                    onchange={(e: Event) => (draft.measure = (e.target as HTMLSelectElement).value)}
                                >
                                    {measures.map((x) => (
                                        <option value={x} selected={draft.measure == x}>
                                            {x}
                                        </option>
                                    ))}
                                </select>,
                            )}
                            <select
                                class="vp:select vp:select-xs"
                                data-rule-op
                                aria-label="Condition"
                                onchange={(e: Event) => {
                                    draft.op = (e.target as HTMLSelectElement).value as RuleOp;
                                    draft.tone = defaultTone(draft.op, better);
                                }}
                            >
                                {OPS.map(([id, label]) => (
                                    <option value={id} selected={draft.op == id}>
                                        {label}
                                    </option>
                                ))}
                            </select>
                            {draft.op == "between" ? (
                                [
                                    <input
                                        type="number"
                                        class="vp:input vp:input-xs"
                                        data-rule-from
                                        aria-label="From"
                                        value={draft.from ?? ""}
                                        onchange={(e: Event) => {
                                            const v = (e.target as HTMLInputElement).value;
                                            draft.from = v === "" ? null : Number(v);
                                        }}
                                    />,
                                    <span class="vp:text-xs">and</span>,
                                    <input
                                        type="number"
                                        class="vp:input vp:input-xs"
                                        data-rule-to
                                        aria-label="To"
                                        value={draft.to ?? ""}
                                        onchange={(e: Event) => {
                                            const v = (e.target as HTMLInputElement).value;
                                            draft.to = v === "" ? null : Number(v);
                                        }}
                                    />,
                                ]
                            ) : (
                                <input
                                    type="number"
                                    class="vp:input vp:input-xs"
                                    data-rule-value
                                    aria-label="Value"
                                    value={draft.value ?? ""}
                                    onchange={(e: Event) => {
                                        const v = (e.target as HTMLInputElement).value;
                                        draft.value = v === "" ? null : Number(v);
                                    }}
                                />
                            )}
                            <select
                                class="vp:select vp:select-xs"
                                data-rule-of
                                aria-label="Compared with"
                                onchange={(e: Event) => {
                                    const v = (e.target as HTMLSelectElement).value;
                                    draft.of = v || null;
                                }}
                            >
                                <option value="" selected={!draft.of}>
                                    a number
                                </option>
                                {(display.goal != null || display.goalMeasure) && (
                                    <option value="goal" selected={draft.of == "goal"}>
                                        % of the target
                                    </option>
                                )}
                                {measures
                                    .filter((x) => x != draft.measure)
                                    .map((x) => (
                                        <option value={x} selected={draft.of == x}>
                                            % of {x}
                                        </option>
                                    ))}
                            </select>
                        </div>
                        <div data-rule-row>
                            {cell(
                                "Colour",
                                <select
                                    class="vp:select vp:select-xs"
                                    data-rule-tone
                                    onchange={(e: Event) => {
                                        draft.tone = (e.target as HTMLSelectElement).value as RuleTone;
                                    }}
                                >
                                    {TONES.map(([id, label]) => (
                                        <option value={id} selected={draft.tone == id}>
                                            {label}
                                        </option>
                                    ))}
                                </select>,
                            )}
                            {cell(
                                "Icon",
                                <select
                                    class="vp:select vp:select-xs"
                                    data-rule-icon
                                    onchange={(e: Event) => (draft.icon = (e.target as HTMLSelectElement).value as RuleIcon)}
                                >
                                    {(Object.keys(ICON_GLYPH) as Array<RuleIcon>).map((id) => (
                                        <option
                                            value={id}
                                            selected={(draft.icon ?? defaultIcon(draft.tone ?? "bad", draft.op ?? "below")) == id}
                                        >
                                            {ICON_GLYPH[id]} {id}
                                        </option>
                                    ))}
                                </select>,
                            )}
                            {cell(
                                "Text",
                                <input
                                    type="text"
                                    class="vp:input vp:input-xs"
                                    data-rule-label
                                    placeholder={defaultLabel({ op: draft.op ?? "below", of: draft.of })}
                                    value={draft.label ?? ""}
                                    // kept as typed: Save right after typing must not lose the text
                                    oninput={(e: Event) => (draft.label = (e.target as HTMLInputElement).value)}
                                />,
                            )}
                            <button
                                type="button"
                                class="vp:btn vp:btn-xs vp:btn-primary"
                                data-rule-save
                                onclick={() => {
                                    const { pct: _pct, ...rest } = draft,
                                        tone = (rest.tone ?? "bad") as RuleTone,
                                        op = (rest.op ?? "below") as RuleOp,
                                        rule: Rule = {
                                            id: rest.id ?? newId(),
                                            measure: rest.measure ?? measures[0] ?? "",
                                            op,
                                            value: op == "between" ? null : (rest.value ?? null),
                                            from: op == "between" ? (rest.from ?? null) : null,
                                            to: op == "between" ? (rest.to ?? null) : null,
                                            of: rest.of || null,
                                            tone,
                                            icon: rest.icon ?? defaultIcon(tone, op),
                                            label: rest.label?.trim() || defaultLabel({ op, of: rest.of }),
                                        };
                                    if (!rule.measure) return;
                                    save(
                                        state.editing
                                            ? rules.map((x) => (x.id == state.editing ? rule : x))
                                            : [...rules, rule],
                                    );
                                    state.draft = state.editing = undefined;
                                }}
                            >
                                Save rule
                            </button>
                            <button
                                type="button"
                                class="vp:btn vp:btn-xs vp:btn-ghost"
                                onclick={() => (state.draft = state.editing = undefined)}
                            >
                                Cancel
                            </button>
                        </div>
                    </div>
                ) : (
                    measures.length > 0 && (
                        <button
                            type="button"
                            class="vp:btn vp:btn-xs"
                            data-rule-add
                            onclick={() => {
                                state.editing = undefined;
                                state.draft = {
                                    measure: measures[0],
                                    op: "below",
                                    tone: defaultTone("below", better),
                                    value: null,
                                    of: display.goalMeasure || display.goal != null ? "goal" : null,
                                };
                                if (state.draft.of) state.draft.value = 100;
                            }}
                        >
                            Add a colour rule
                        </button>
                    )
                )}

                {/* The sentence */}
                {measures.length > 0 && (
                    <div data-rule-row data-rule-say>
                        <input
                            type="text"
                            class="vp:input vp:input-xs vp:grow"
                            aria-label="Describe a rule in words"
                            placeholder="e.g. mark revenue below plan in red"
                            value={state.say}
                            oninput={(e: Event) => (state.say = (e.target as HTMLInputElement).value)}
                            onkeydown={(e: KeyboardEvent) => {
                                if (e.key == "Enter") (e.target as HTMLInputElement).closest("[data-rule-say]")?.querySelector<HTMLButtonElement>("[data-rule-say-go]")?.click();
                            }}
                        />
                        <button
                            type="button"
                            class="vp:btn vp:btn-xs"
                            data-rule-say-go
                            onclick={() => {
                                if (!applySentence(widget, state.say, (rules) => save(rules))) {
                                    said.widget = String(widget.id ?? "");
                                    said.note =
                                        "I could not read that. Try: mark <measure> below <target or measure or number> in red.";
                                    said.undo = undefined;
                                    return;
                                }
                                state.say = "";
                            }}
                        >
                            Add
                        </button>
                    </div>
                )}
                {/* the note belongs to the widget the sentence was about, not to the next widget opened */}
                {said.note && said.widget == String(widget.id ?? "") && (
                    <p data-rule-note data-rule-explain role="status">
                        {said.note}{" "}
                        {said.undo && (
                            <button type="button" class="vp:btn vp:btn-xs vp:btn-ghost" data-rule-undo onclick={() => said.undo?.()}>
                                Undo
                            </button>
                        )}
                    </p>
                )}
            </div>
        );
    },
};
