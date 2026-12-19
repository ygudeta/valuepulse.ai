import m from "mithril";
import { $U } from "@core/utilities";

/**
 * Computed properties and business rules on an object type, inside the explorer (the Data tab). The owner writes a sentence,
 * PulseIQ drafts a structured definition, the owner edits any condition, previews the count and examples, checks the count
 * against an independent one, and saves. Nothing is saved until Save. Cycles and type errors come back as plain messages.
 * What a viewer sees of a rule comes from the server, which hides any input that viewer may not read.
 */
type Kind = "text" | "number" | "date" | "bool";
type Prop = { name: string; kind: Kind };
type LinkInfo = { id: string; name: string; verb: string; properties: Array<Prop> };
type Cond = {
    id?: string;
    kind: "property" | "link" | "computed";
    property?: string;
    op: string;
    value?: string;
    link?: string;
    agg?: string;
    aggProperty?: string;
    whereProperty?: string;
    whereOp?: string;
    whereValue?: string;
    computed?: string;
};
type Rule = { id?: string; name: string; description?: string; sentence?: string; combine: "all" | "any"; conditions: Array<Cond> };
type View = { id: string; name: string; description?: string; sentence?: string; combine: string; conditions: Array<{ condition?: Cond; hidden: boolean; text: string }>; sql?: string; updatedBy?: string; partlyHidden: boolean };
type Preview = { total: number; matching: number; examples: Array<{ id: string; name: string }>; sql: string; partlyHidden: boolean; notice?: string };
type Check = { preview: number; direct: number; agree: boolean; method: string; notice?: string };
type Draft = { rule: Rule; notes: Array<string>; problems: Array<string> };

type Attrs = {
    productId: string | number;
    entity: string;
    entityName: string;
    properties: Array<Prop>;
    links: Array<LinkInfo>;
    onSaved: () => void;
    onShowMatching: (name: string) => void;
};

const textOps = [["contains", "contains"], ["eq", "is"], ["neq", "is not"], ["starts", "starts with"], ["empty", "is empty"], ["notempty", "is not empty"]];
const numOps = [["eq", "="], ["neq", "≠"], ["gt", ">"], ["gte", "≥"], ["lt", "<"], ["lte", "≤"], ["empty", "is empty"], ["notempty", "is not empty"]];
const dateOps = [["withinDays", "within the last (days)"], ["olderThanDays", "older than (days)"], ["eq", "is on"], ["gt", "after"], ["lt", "before"], ["empty", "is empty"], ["notempty", "is not empty"]];
const boolOps = [["eq", "is"]];
const opsFor = (k: string) => (k == "text" ? textOps : k == "bool" ? boolOps : k == "date" ? dateOps : numOps);
const aggs = [["count", "number of"], ["sum", "total of"], ["avg", "average of"], ["min", "lowest / earliest of"], ["max", "highest / latest of"]];
const base = (id: string | number, entity: string) => `/products/${id}/ontology/computed/${encodeURIComponent(entity)}`;
const unwrap = (r: any) => (r && !Array.isArray(r) && r.data !== undefined && Object.keys(r).length <= 2 ? r.data : r);
const call = <T,>(url: string, method = "GET", body?: unknown): Promise<T> =>
    $U.http.query({ url, method, background: true, ...(body === undefined ? {} : { body }) } as any).then((r: any) => unwrap(r) as T);
const errorText = (e: any) => e?.response?.message || e?.message || "Something went wrong.";
const noValueOps = ["empty", "notempty"];

export const ComputedProperties: m.ClosureComponent<Attrs> = () => {
    let list: Array<View> = [],
        listError = "",
        open = false,
        sentence = "",
        rule: Rule | undefined,
        notes: Array<string> = [],
        problems: Array<string> = [],
        preview: Preview | undefined,
        check: Check | undefined,
        error = "",
        status = "",
        busy = "",
        loadedFor = "",
        canEdit = false;
    let a!: Attrs;
    const redraw = () => m.redraw();

    const load = async () => {
        loadedFor = a.entity;
        try {
            const r = await call<{ rules: Array<View>; canEdit: boolean }>(base(a.productId, a.entity));
            list = r.rules;
            canEdit = !!r.canEdit;
            listError = "";
        } catch (e) {
            list = [];
            listError = errorText(e);
        }
        redraw();
    };
    const reset = () => {
        rule = undefined; notes = []; problems = []; preview = undefined; check = undefined; error = ""; status = ""; sentence = "";
    };
    const touch = () => {
        // any edit makes the earlier preview stale
        preview = undefined; check = undefined; error = ""; status = "";
    };
    const draft = async () => {
        if (!sentence.trim()) { error = "Write the rule in a sentence first."; return; }
        busy = "draft"; error = ""; status = ""; preview = undefined; check = undefined; redraw();
        try {
            const d = await call<Draft>(`${base(a.productId, a.entity)}/draft`, "POST", { sentence });
            rule = d.rule; notes = d.notes; problems = d.problems;
            status = `Drafted ${d.rule.conditions.length} condition${d.rule.conditions.length == 1 ? "" : "s"}. Check them, then preview.`;
        } catch (e) { error = errorText(e); }
        busy = ""; redraw();
    };
    const act = async (what: "preview" | "check" | "save") => {
        if (!rule) return;
        busy = what; error = ""; status = ""; redraw();
        try {
            if (what == "preview") { preview = await call<Preview>(`${base(a.productId, a.entity)}/preview`, "POST", rule); check = undefined; }
            else if (what == "check") check = await call<Check>(`${base(a.productId, a.entity)}/check`, "POST", rule);
            else {
                await call(`${base(a.productId, a.entity)}`, "POST", rule);
                const name = rule.name;
                reset(); open = false;
                status = `Saved "${name}". It now shows as a column in the data.`;
                await load();
                a.onSaved();
            }
        } catch (e) { error = errorText(e); }
        busy = ""; redraw();
    };
    const remove = async (v: View) => {
        busy = "delete"; error = ""; redraw();
        try { await call(`${base(a.productId, a.entity)}/${encodeURIComponent(v.id)}`, "DELETE"); status = `Removed "${v.name}".`; await load(); a.onSaved(); }
        catch (e) { error = errorText(e); }
        busy = ""; redraw();
    };
    const edit = (v: View) => {
        if (v.partlyHidden) return;
        reset(); open = true;
        rule = { id: v.id, name: v.name, description: v.description, sentence: v.sentence, combine: v.combine == "any" ? "any" : "all", conditions: v.conditions.map((c) => ({ ...c.condition! })) };
        redraw();
    };

    const props = () => a.properties;
    const propOf = (name?: string) => props().find((p) => p.name == name);
    const linkOf = (id?: string) => a.links.find((l) => l.id == id);
    const otherRules = () => list.filter((v) => v.id != rule?.id && !v.partlyHidden);
    const newCond = (): Cond => ({ kind: "property", property: props()[0]?.name, op: opsFor(props()[0]?.kind ?? "text")[0][0], value: "" });

    const Sel = (value: string | undefined, options: Array<[string, string]>, onchange: (v: string) => void, label: string, data: string) => (
        <select class="vp:select vp:select-sm" aria-label={label} {...{ [data]: "" }} onchange={(e: any) => (onchange(e.target.value), touch(), redraw())}>
            {options.map(([v, t]) => (
                <option value={v} selected={v == value}>
                    {t}
                </option>
            ))}
        </select>
    );
    const Val = (value: string | undefined, onchange: (v: string) => void, label: string, data: string, hide = false) =>
        hide ? null : <input class="vp:input vp:input-sm vp:w-32" aria-label={label} {...{ [data]: "" }} value={value ?? ""} oninput={(e: any) => (onchange(e.target.value), touch())} />;

    const CondRow = (c: Cond, i: number) => {
        const p = propOf(c.property);
        const l = linkOf(c.link);
        const lprops = l?.properties ?? [];
        const aggProp = lprops.find((x) => x.name == c.aggProperty);
        const wprop = lprops.find((x) => x.name == c.whereProperty);
        const valueKind = c.agg && c.agg != "count" ? aggProp?.kind ?? "number" : "number";
        return (
            <li class="vp:flex vp:flex-wrap vp:items-center vp:gap-2 vp:border-b vp:pb-2" data-computed-condition={i}>
                <span class="vp:opacity-70 vp:w-6">{i + 1}.</span>
                {Sel(c.kind, [["property", `A property of ${a.entityName}`], ["link", "Linked objects"], ["computed", "Another computed property"]], (v) => {
                    const keep = c.id;
                    Object.keys(c).forEach((k) => delete (c as any)[k]);
                    Object.assign(c, v == "property" ? newCond() : v == "link" ? { kind: "link", link: a.links[0]?.id, agg: "count", op: "gt", value: "0" } : { kind: "computed", computed: otherRules()[0]?.name, op: "eq", value: "true" }, { id: keep });
                }, "What the condition looks at", "data-cond-kind")}
                {c.kind == "property" && [
                    Sel(c.property, props().map((x) => [x.name, x.name]), (v) => { c.property = v; c.op = opsFor(propOf(v)?.kind ?? "text")[0][0]; }, "Property", "data-cond-property"),
                    Sel(c.op, opsFor(p?.kind ?? "text") as Array<[string, string]>, (v) => (c.op = v), "Condition", "data-cond-op"),
                    Val(c.value, (v) => (c.value = v), "Value", "data-cond-value", noValueOps.includes(c.op)),
                ]}
                {c.kind == "link" && [
                    Sel(c.link, a.links.map((x) => [x.id, x.name]), (v) => (c.link = v, c.aggProperty = undefined, c.whereProperty = undefined), "Linked object type", "data-cond-link"),
                    Sel(c.agg ?? "count", aggs as Array<[string, string]>, (v) => ((c.agg = v), (c.aggProperty = lprops[0]?.name), (c.op = "gt")), "How to summarise them", "data-cond-agg"),
                    c.agg && c.agg != "count" && Sel(c.aggProperty, lprops.map((x) => [x.name, x.name]), (v) => (c.aggProperty = v), "Property to summarise", "data-cond-agg-property"),
                    <span class="vp:opacity-70">where</span>,
                    Sel(c.whereProperty ?? "", [["", "(any)"], ...lprops.map((x): [string, string] => [x.name, x.name])], (v) => { c.whereProperty = v || undefined; c.whereOp = opsFor(lprops.find((x) => x.name == v)?.kind ?? "text")[0][0]; }, "Only those where", "data-cond-where-property"),
                    c.whereProperty && Sel(c.whereOp, opsFor(wprop?.kind ?? "text") as Array<[string, string]>, (v) => (c.whereOp = v), "Where condition", "data-cond-where-op"),
                    c.whereProperty && Val(c.whereValue, (v) => (c.whereValue = v), "Where value", "data-cond-where-value", noValueOps.includes(c.whereOp ?? "")),
                    <span class="vp:opacity-70">is</span>,
                    Sel(c.op, opsFor(valueKind) as Array<[string, string]>, (v) => (c.op = v), "Compare with", "data-cond-op"),
                    Val(c.value, (v) => (c.value = v), "Value", "data-cond-value", noValueOps.includes(c.op)),
                ]}
                {c.kind == "computed" && [
                    Sel(c.computed, otherRules().map((x) => [x.name, x.name]), (v) => (c.computed = v), "Computed property", "data-cond-computed"),
                    Sel(c.value ?? "true", [["true", "is true"], ["false", "is false"]], (v) => (c.value = v), "Is true or false", "data-cond-value"),
                ]}
                <button type="button" class="vp:btn vp:btn-ghost vp:btn-xs vp:ml-auto" data-cond-remove aria-label={`Remove condition ${i + 1}`} onclick={() => (rule!.conditions.splice(i, 1), touch(), redraw())}>
                    Remove
                </button>
            </li>
        );
    };

    const Editor = () => {
        const r = rule!;
        return (
            <div data-computed-editor class="vp:flex vp:flex-col vp:gap-2 vp:border vp:rounded vp:p-3">
                <div class="vp:flex vp:flex-wrap vp:items-end vp:gap-3">
                    <label class="vp:flex vp:flex-col vp:gap-1">
                        Name
                        <input class="vp:input vp:input-sm" data-computed-name value={r.name} oninput={(e: any) => ((r.name = e.target.value), touch())} />
                    </label>
                    <label class="vp:flex vp:flex-col vp:gap-1">
                        The rule is true when
                        <select class="vp:select vp:select-sm" data-computed-combine onchange={(e: any) => ((r.combine = e.target.value), touch(), redraw())}>
                            <option value="all" selected={r.combine == "all"}>all of these hold</option>
                            <option value="any" selected={r.combine == "any"}>any one of these holds</option>
                        </select>
                    </label>
                </div>
                {notes.length > 0 && (
                    <ul class="vp:text-sm vp:opacity-80 vp:list-disc vp:ml-5" data-computed-notes>
                        {notes.map((n) => (<li>{n}</li>))}
                    </ul>
                )}
                <ol class="vp:flex vp:flex-col vp:gap-2" aria-label="Conditions" data-computed-conditions>
                    {r.conditions.map(CondRow)}
                </ol>
                <div>
                    <button type="button" class="vp:btn vp:btn-sm" data-computed-add-condition onclick={() => (r.conditions.push(newCond()), touch(), redraw())}>
                        Add a condition
                    </button>
                </div>
                {problems.length > 0 && !error && <p class="vp:text-sm vp:opacity-80" data-computed-problems>{problems[0]}</p>}
                <div class="vp:flex vp:flex-wrap vp:gap-2">
                    <button type="button" class="vp:btn vp:btn-sm" data-computed-preview disabled={!!busy} onclick={() => act("preview")}>
                        {busy == "preview" ? "Counting…" : "Preview"}
                    </button>
                    <button type="button" class="vp:btn vp:btn-sm" data-computed-check disabled={!!busy || !preview} onclick={() => act("check")}>
                        {busy == "check" ? "Checking…" : "Check against direct query"}
                    </button>
                    <button type="button" class="vp:btn vp:btn-sm vp:btn-primary" data-computed-save disabled={!!busy} onclick={() => act("save")}>
                        {busy == "save" ? "Saving…" : "Save"}
                    </button>
                    <button type="button" class="vp:btn vp:btn-sm vp:btn-ghost" data-computed-cancel onclick={() => (reset(), (open = false), redraw())}>
                        Cancel
                    </button>
                </div>
                {preview && (
                    <div data-computed-preview-result class="vp:text-sm vp:flex vp:flex-col vp:gap-1">
                        <p>
                            <strong data-computed-count>{preview.matching.toLocaleString()}</strong> of {preview.total.toLocaleString()} {a.entityName} objects match.
                        </p>
                        {preview.notice && <p class="vp:opacity-80">{preview.notice}</p>}
                        {preview.examples.length > 0 && (
                            <p>
                                Examples: <span data-computed-examples>{preview.examples.map((x) => x.name).join(", ")}</span>
                            </p>
                        )}
                    </div>
                )}
                {check && (
                    <p class="vp:text-sm" data-computed-check-result role="status">
                        Direct count: <strong data-computed-direct>{check.direct < 0 ? "not available" : check.direct.toLocaleString()}</strong>
                        {check.direct >= 0 && (check.agree ? " — it matches the preview." : ` — it does not match the preview (${check.preview.toLocaleString()}).`)}
                        {check.notice ? ` ${check.notice}` : ` ${check.method}`}
                    </p>
                )}
            </div>
        );
    };

    return {
        oninit: ({ attrs }) => {
            a = attrs;
            load();
        },
        view: ({ attrs }) => {
            a = attrs;
            if (loadedFor != attrs.entity) { reset(); open = false; load(); }
            return (
                <section data-computed-panel aria-label="Computed properties and rules" class="vp:border vp:rounded vp:p-3 vp:flex vp:flex-col vp:gap-2">
                    <div class="vp:flex vp:items-center vp:gap-2">
                        <h3 class="vp:font-semibold">Computed properties and rules</h3>
                        {canEdit && !open && (
                            <button type="button" class="vp:btn vp:btn-sm vp:ml-auto" data-computed-add onclick={() => ((open = true), (status = ""), redraw())}>
                                Add computed property / rule
                            </button>
                        )}
                    </div>
                    {listError && <p class="vp:text-sm vp:opacity-70">{listError}</p>}
                    {list.length == 0 && !open && !listError && <p class="vp:text-sm vp:opacity-70">No computed properties on {a.entityName} yet.</p>}
                    <ul class="vp:flex vp:flex-col vp:gap-2" data-computed-list>
                        {list.map((v) => (
                            <li class="vp:flex vp:flex-wrap vp:items-start vp:gap-2" data-computed-rule={v.name}>
                                <div class="vp:flex vp:flex-col">
                                    <strong>{v.name}</strong>
                                    <span class="vp:text-sm vp:opacity-80">
                                        {v.conditions.map((c) => c.text).join(v.combine == "any" ? " or " : " and ")}
                                    </span>
                                    {v.partlyHidden && <span class="vp:text-sm vp:opacity-80" data-computed-hidden-note>Part of this rule uses information you can't see.</span>}
                                </div>
                                <div class="vp:flex vp:gap-1 vp:ml-auto">
                                    <button type="button" class="vp:btn vp:btn-xs" data-computed-show onclick={() => a.onShowMatching(v.name)}>
                                        Show matching
                                    </button>
                                    {canEdit && !v.partlyHidden && (
                                        <button type="button" class="vp:btn vp:btn-xs" data-computed-edit aria-label={`Edit ${v.name}`} onclick={() => edit(v)}>
                                            Edit
                                        </button>
                                    )}
                                    {canEdit && (
                                        <button type="button" class="vp:btn vp:btn-xs vp:btn-ghost" data-computed-delete aria-label={`Remove ${v.name}`} onclick={() => remove(v)}>
                                            Remove
                                        </button>
                                    )}
                                </div>
                            </li>
                        ))}
                    </ul>
                    {open && !rule && (
                        <form
                            class="vp:flex vp:flex-wrap vp:items-end vp:gap-2"
                            aria-label="Describe the rule"
                            onsubmit={(e: Event) => {
                                e.preventDefault();
                                draft();
                            }}
                        >
                            <label class="vp:flex vp:flex-col vp:gap-1 vp:grow">
                                Describe it in plain words
                                <input
                                    class="vp:input vp:input-sm"
                                    data-computed-sentence
                                    placeholder="at risk when no order in 90 days and more than 2 open complaints"
                                    value={sentence}
                                    oninput={(e: any) => (sentence = e.target.value)}
                                />
                            </label>
                            <button type="submit" class="vp:btn vp:btn-sm vp:btn-primary" data-computed-draft disabled={!!busy}>
                                {busy == "draft" ? "Drafting…" : "Draft"}
                            </button>
                            <button type="button" class="vp:btn vp:btn-sm vp:btn-ghost" onclick={() => (reset(), (open = false), redraw())}>
                                Cancel
                            </button>
                        </form>
                    )}
                    {open && rule && Editor()}
                    <p role="status" aria-live="polite" class="vp:text-sm" data-computed-status>
                        {status}
                    </p>
                    {error && (
                        <p role="alert" class="vp:text-error vp:text-sm" data-computed-error>
                            {error}
                        </p>
                    )}
                </section>
            );
        },
    };
};

type WhyItem = { text: string; hidden: boolean; value?: string; expected?: string; met?: boolean | null; path?: string };
export type Why = { rule: string; objectName: string; result?: boolean | null; headline: string; combine: string; items: Array<WhyItem>; notice?: string };

/** The reason for one object: each condition with the object's own value, whether it holds, and the path followed. */
export const WhyPanel = (w: Why) => (
    <section data-why aria-label={`Why: ${w.rule}`} class="vp:border vp:rounded vp:p-3 vp:flex vp:flex-col vp:gap-2">
        <p class="vp:font-semibold" data-why-headline role="status">
            {w.headline}
        </p>
        <p class="vp:text-sm vp:opacity-80">{w.combine == "any" ? `"${w.rule}" holds when any one of these does:` : `"${w.rule}" holds when all of these do:`}</p>
        <ul class="vp:flex vp:flex-col vp:gap-1" data-why-items>
            {w.items.map((i) => (
                <li data-why-item class="vp:text-sm">
                    {i.hidden ? (
                        <span data-why-hidden>{i.text}</span>
                    ) : (
                        <span>
                            {i.text}: <strong data-why-value>{i.value}</strong> (needs {i.expected}) →{" "}
                            <span data-why-met>{i.met == true ? "met" : i.met == false ? "not met" : "unknown"}</span>
                            {i.path ? <span class="vp:opacity-70" data-why-path> · path: {i.path}</span> : null}
                        </span>
                    )}
                </li>
            ))}
        </ul>
        {w.notice && <p class="vp:text-sm vp:opacity-80" data-why-notice>{w.notice}</p>}
    </section>
);

export const loadWhy = (productId: string | number, entity: string, rule: string, key: string) =>
    call<Why>(`${base(productId, entity)}/why?rule=${encodeURIComponent(rule)}&key=${encodeURIComponent(key)}`);
