import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { $A } from "@core/associatives";
import { DialogControls } from "@elements/DialogControls";
import { FloatingPopper } from "@elements/FloatingPopper";
import type { OntologyReviewContext } from "@modules/products/OntologyReview";

type Rule = VPTypeProducts.OntologyRule;
type TableRow = { from: string; to: string; limit?: number; limits?: Array<number> };
type Kind = { label: string; description: string; params: Array<{ name: string; label: string; unit?: string; options?: Array<string> }> };
type Pack = { id: string; name: string; description: string; source?: string; appliesTo: Array<string>; rules: Array<Rule> };
type Catalog = { kinds: Record<string, Kind>; packs: Array<Pack> };

interface OntologyRules extends VPTypeApp.DialogAttributes {
    ctx: OntologyReviewContext;
    /** "Make this a rule" from an entity attribute: start a new rule whose limit comes from that attribute. */
    seed?: { entity: string; attribute: string };
}

const NUMERIC = ["number", "integer", "decimal", "float", "double", "int", "bigint", "numeric"];
const SUBJECT_WORDS = ["employee", "crew member", "crew", "pilot", "driver", "staff", "worker", "associate", "operator", "technician", "nurse"];

/** Rule shape suggested by an attribute name (e.g. "Minimum Rest Hours" -> min rest before a duty). */
export const kindForAttribute = (name: string): { kind: string; windowHours?: number; unit: string } => {
    const n = name.toLowerCase();
    if (n.includes("rest")) return { kind: "min_rest_before_duty", unit: "h" };
    if (n.includes("consecutive")) return { kind: "max_consecutive_duty_days", unit: "days" };
    if ((n.includes("day") || n.includes("shift")) && (n.includes("week") || n.includes("per"))) return { kind: "max_duties_in_window", windowHours: 168, unit: "days" };
    if (n.includes("off")) return { kind: "min_time_off_in_window", windowHours: 168, unit: "h" };
    if (n.includes("segment") || n.includes("stop") || n.includes("task")) return { kind: "max_tasks_in_duty", unit: "tasks" };
    if (n.includes("hour") && (n.includes("week") || n.includes("month") || n.includes("672") || n.includes("168")))
        return { kind: "max_work_rolling", windowHours: n.includes("month") || n.includes("672") ? 672 : 168, unit: "h" };
    if (n.includes("duty") || n.includes("span") || n.includes("window")) return { kind: "max_duty_span", unit: "h" };
    return { kind: "max_work_in_duty", unit: "h" };
};

let catalogCache: Catalog | null = null;
const loadCatalog = (): Promise<Catalog> =>
    catalogCache
        ? Promise.resolve(catalogCache)
        : $U.http
              .query<Catalog>({ url: $V.api.endpoints.products.ontologyRuleCatalog, method: "GET", background: true })
              .then((r: any) => (catalogCache = (r?.data ?? r) as Catalog));

const clone = <T,>(x: T): T => JSON.parse(JSON.stringify(x));

/**
 * Decision rules of an ontology: operating rules (crew duty limits, driver hours of service, labor rules) that
 * DecisionIQ enforces when it builds a plan. They are certified with the ontology, so saving returns a certified
 * ontology to draft. Rules usually start from a pack (FAA Part 117, FMCSA HOS) and cite their source.
 */
export const OntologyRules: m.ClosureComponent<OntologyRules> = ({ attrs }) => {
    const { ctx } = attrs,
        dialog = attrs as Required<VPTypeApp.DialogAttributes>;
    dialog._screen.controls = true;
    dialog._screen.mode = "drawer";
    dialog._screen.size = "large";
    let catalog: Catalog | null = null,
        rules: Array<Rule> = clone(ctx.data?.rules ?? []),
        dirty = false,
        saving = false,
        error = "",
        addPack = "",
        addEntity = "",
        addKind = "";
    const open = new Set<string>();
    const suggested = new Set<string>(); // rules added by "Suggest rules", not saved yet
    const values = new Map<string, Promise<Array<any> | null> | Array<any> | null>(); // entity -> first row values
    const firstRow = (entity: string) => {
        if (!values.has(entity))
            values.set(
                entity,
                $U.http
                    .query<any>({ url: $V.api.endpoints.products.ontologyData, method: "GET", params: { id: ctx.productId(), key: entity }, background: true })
                    .then((r: any) => {
                        const row = (r?.data ?? [])[0]?.values ?? null;
                        values.set(entity, row);
                        m.redraw();
                        return row;
                    })
                    .catch(() => (values.set(entity, null), null)),
            );
        const v = values.get(entity);
        return Array.isArray(v) ? v : null;
    };
    const currentValue = (from: { entity: string; attribute: string }) => {
        const ent = entities().find((e) => e.key == from.entity),
            i = ent?.attributes?.findIndex((a) => a.name == from.attribute) ?? -1,
            row = firstRow(from.entity);
        return row && i >= 0 ? row[i] : undefined;
    };
    const numericAttrs = (key: string) => (entities().find((e) => e.key == key)?.attributes ?? []).filter((a) => NUMERIC.includes((a.type ?? "").toLowerCase()));
    const subjectGuess = () =>
        (entities().find((e) => SUBJECT_WORDS.some((w) => e.name.toLowerCase() == w)) ?? entities().find((e) => SUBJECT_WORDS.some((w) => e.name.toLowerCase().includes(w))))?.key ?? "";
    const canEdit = ctx.canEdit() && (!ctx.branch || ctx.branch.status == "open"), // a proposed branch is read-only
        entities =() => ctx.data?.entities ?? [],
        entityName = (key: string) => entities().find((e) => e.key == key)?.name ?? $L.l3961,
        touch = () => (dirty = true);
    loadCatalog()
        .then((c) => {
            catalog = c;
            addPack = c.packs[0]?.id ?? "";
            addKind = Object.keys(c.kinds)[0] ?? "";
            suggestEntity();
            if (attrs.seed) {
                const { entity, attribute } = attrs.seed,
                    guess = kindForAttribute(attribute),
                    kind = c.kinds[guess.kind],
                    id = `custom.${guess.kind}-${Date.now().toString(36)}`;
                rules = [
                    ...rules,
                    {
                        id,
                        name: attribute,
                        kind: guess.kind,
                        appliesTo: subjectGuess() || entity,
                        severity: "hard",
                        enabled: true,
                        pack: null,
                        citation: "",
                        description: kind?.description ?? "",
                        params: { unit: guess.unit, ...(guess.windowHours ? { windowHours: guess.windowHours } : {}), limitFrom: { entity, attribute } },
                    } as Rule,
                ];
                open.add(id);
                touch();
            }
        })
        .catch(() => (error = $L.l3962))
        .finally(m.redraw);

    /** The entity whose name best matches the pack's "applies to" words (Crew Member for FAA, Driver for FMCSA). */
    const suggestEntity = () => {
        const pack = catalog?.packs.find((p) => p.id == addPack),
            words = (pack?.appliesTo ?? []).map((w) => w.toLowerCase());
        const hit = entities().find((e) => words.some((w) => e.name.toLowerCase() == w))
            ?? entities().find((e) => words.some((w) => e.name.toLowerCase().includes(w)));
        addEntity = hit?.key ?? "";
    };

    const addFromPack = () => {
        const pack = catalog?.packs.find((p) => p.id == addPack);
        if (!pack || !addEntity) return;
        const have = new Set(rules.map((r) => r.id));
        /** Each pack rule names the kind of entity it belongs on (a lane, a plant product, demand); else the chosen entity. */
        const entityFor = (r: Rule & { appliesToHint?: Array<string> }) => {
            const words = (r.appliesToHint ?? []).map((w) => w.toLowerCase());
            // hints are in order of preference: the first hint that names an entity (exactly, then partly) wins
            for (const w of words) {
                const hit = entities().find((e) => e.name.toLowerCase() == w) ?? entities().find((e) => e.name.toLowerCase().includes(w));
                if (hit) return hit.key;
            }
            return addEntity;
        };
        const fresh = pack.rules
            .filter((r) => !have.has(r.id))
            .map((r) => {
                const { appliesToHint, ...rest } = clone(r) as Rule & { appliesToHint?: Array<string> };
                return { ...rest, appliesTo: entityFor(r), source: r.source ?? null } as Rule;
            });
        if (!fresh.length) return $U.toast.open({ type: "info", message: $L.l3963 });
        rules = [...rules, ...fresh];
        touch();
    };
    const addCustom = () => {
        if (!addKind || !addEntity) return;
        const kind = catalog?.kinds[addKind];
        const id = `custom.${addKind}-${Date.now().toString(36)}`;
        rules = [
            ...rules,
            {
                id,
                name: kind?.label ?? addKind,
                kind: addKind,
                appliesTo: addEntity,
                severity: "hard",
                enabled: true,
                pack: null,
                citation: "",
                description: kind?.description ?? "",
                params: { unit: "h" },
            } as Rule,
        ];
        open.add(id);
        touch();
    };
    /** Words of a name for matching ("Min Rest Hours" ~ "Minimum rest between shifts"). */
    const words = (x: string) =>
        new Set(
            x
                .toLowerCase()
                .replace(/\bminimum\b/g, "min")
                .replace(/\bmaximum\b/g, "max")
                .replace(/\bworkdays?\b/g, "days")
                .split(/[^a-z0-9]+/)
                .filter((w) => w && !["per", "of", "the", "a", "an", "in", "between", "for", "pct", "percent"].includes(w))
                .map((w) => (w.length > 3 && w.endsWith("s") ? w.slice(0, -1) : w)),
        );
    const overlap = (a: Set<string>, b: Set<string>) => [...a].filter((w) => b.has(w)).length;

    /**
     * Suggest rules from the ontology: the packs that fit its entities (Employee → labor, Crew Member → FAA Part 117,
     * Driver → FMCSA HOS, lanes / plant products / demand → supply), each rule's limit linked to the matching value of a
     * policy entity (Labor Policy · Min Rest Hours), plus a rule for other limit-like policy values. Nothing is saved:
     * the suggestions are marked so they can be checked, changed or removed first.
     */
    const suggest = () => {
        if (!catalog) return;
        const ents = entities(),
            lc = (e: { name: string }) => e.name.toLowerCase(),
            find = (ws: Array<string>) => {
                for (const w of ws) {
                    const hit = ents.find((e) => lc(e) == w) ?? ents.find((e) => lc(e).includes(w));
                    if (hit) return hit;
                }
                return undefined;
            };
        const crew = find(["crew member", "flightcrew", "pilot", "crew"]),
            driver = find(["driver", "trucker"]),
            employee = find(["employee", "staff member", "associate", "worker", "team member"]),
            supply = find(["plant dc lane", "plant to dc lane", "plant product", "demand forecast"]);
        const plan: Array<{ pack: string; subject?: string }> = [];
        if (crew) plan.push({ pack: "faa-part-117", subject: crew.key });
        if (driver) plan.push({ pack: "fmcsa-hos", subject: driver.key });
        if (employee && !crew) plan.push({ pack: "labor-company", subject: employee.key });
        if (supply) plan.push({ pack: "supply-company" });
        const policies = ents.filter((e) => /polic|rule|setting|guideline|limit/i.test(e.name));
        const isLimit = (a: { name: string; type?: string }) =>
            NUMERIC.includes((a.type ?? "").toLowerCase()) && !/(^|\s)id$|penalty|cost|price|amount|wage|rate per|fee/i.test(a.name);
        const used = new Set<string>();
        const have = new Set(rules.map((r) => r.id));
        const fresh: Array<Rule> = [];
        for (const step of plan) {
            const pack = catalog.packs.find((p) => p.id == step.pack);
            if (!pack) continue;
            for (const r of pack.rules as Array<Rule & { appliesToHint?: Array<string> }>) {
                if (have.has(r.id)) continue;
                const { appliesToHint, ...rest } = clone(r);
                const target = step.subject ?? find((appliesToHint ?? []).map((w) => w.toLowerCase()))?.key;
                if (!target) continue;
                const rule = { ...rest, appliesTo: target, source: r.source ?? null, params: { ...(rest.params ?? {}) } } as Rule;
                fresh.push(rule);
            }
        }
        // link limits to policy values: best matches first, only between the same rule shape
        // (a "days per week" value is a working-days limit, never an hours limit)
        const pairs: Array<{ rule: Rule; entity: string; attribute: string; score: number }> = [];
        for (const rule of fresh) {
            if (!rule.params || rule.params.table || rule.kind == "qualification") continue;
            const rw = words(rule.name);
            for (const pe of policies)
                for (const a of (pe.attributes ?? []).filter(isLimit)) {
                    const g = kindForAttribute(a.name);
                    if (g.kind != rule.kind && g.kind != "max_work_in_duty") continue;
                    const aw = words(a.name),
                        sense = (aw.has("min") && rw.has("min")) || (aw.has("max") && rw.has("max"));
                    const score = overlap(rw, aw) + (sense ? 1 : 0) + (g.kind == rule.kind ? 1 : 0);
                    if (score >= 3) pairs.push({ rule, entity: pe.key, attribute: a.name, score });
                }
        }
        const linkedRules = new Set<Rule>();
        for (const x of pairs.sort((a, b) => b.score - a.score)) {
            const key = `${x.entity}|${x.attribute}`;
            if (used.has(key) || linkedRules.has(x.rule)) continue;
            used.add(key);
            linkedRules.add(x.rule);
            x.rule.params!.limitFrom = { entity: x.entity, attribute: x.attribute };
            delete x.rule.params!.limit;
        }
        // other limit-like policy values become rules of their own (the shape guessed from the name)
        const subject = (employee ?? crew ?? driver)?.key;
        if (subject)
            for (const pe of policies)
                for (const a of (pe.attributes ?? []).filter(isLimit)) {
                    if (used.has(`${pe.key}|${a.name}`)) continue;
                    const g = kindForAttribute(a.name);
                    if (g.kind == "max_work_in_duty" && !/hour|driv|flight|work/i.test(a.name)) continue; // no clear shape
                    const kind = catalog.kinds[g.kind];
                    const id = `custom.${g.kind}-${pe.key.replace(/[^a-z0-9]+/gi, "-")}-${a.name.replace(/[^a-z0-9]+/gi, "-")}`.toLowerCase();
                    if (have.has(id)) continue;
                    used.add(`${pe.key}|${a.name}`);
                    fresh.push({
                        id,
                        name: a.name,
                        kind: g.kind,
                        appliesTo: subject,
                        severity: "hard",
                        enabled: true,
                        pack: null,
                        citation: pe.name,
                        description: kind?.description ?? "",
                        params: { unit: g.unit, ...(g.windowHours ? { windowHours: g.windowHours } : {}), limitFrom: { entity: pe.key, attribute: a.name } },
                    } as Rule);
                }
        // nothing new: say whether the rules are already here or no rule pack fits these entities at all
        if (!fresh.length) return $U.toast.open({ type: "info", message: rules.length ? $L.l4069 : $L.l5997 });
        fresh.forEach((r) => suggested.add(r.id));
        rules = [...rules, ...fresh];
        touch();
        const linked = fresh.filter((r) => r.params?.limitFrom).length;
        $U.toast.open({ type: "success", message: $L.l4070.replace("%n%", String(fresh.length)).replace("%l%", String(linked)) });
    };

    const save = (certify = false) => {
        error = "";
        saving = true;
        $U.http
            .query<any>({
                url: ctx.branch ? `/products/:id/ontology/branches/${ctx.branch.id}/rules` : $V.api.endpoints.products.ontologyRules,
                method: "PUT",
                params: { id: ctx.productId() },
                body: { version: ctx.data?.version ?? 1, rules },
                background: true,
            })
            .then(async (r: any) => {
                let graph = r?.data ?? r;
                if (certify && !ctx.branch) {
                    // the rules are what changed; entities keep their reviews, so the ontology can be certified again
                    const c: any = await $U.http.query<any>({
                        url: $V.api.endpoints.products.ontologyCertify,
                        method: "POST",
                        params: { id: ctx.productId() },
                        body: { version: graph.version },
                        background: true,
                    });
                    graph = c?.data ?? c;
                }
                ctx.apply(graph);
                rules = clone(graph.rules ?? []);
                suggested.clear();
                dirty = false;
                $U.toast.open({ type: "success", message: certify ? $L.l4071 : $L.l3964 });
            })
            .catch((e: any) => {
                error = e?.response?.message || $L.l104;
                if (e?.response?.details?.version) ctx.reload();
            })
            .finally(() => {
                saving = false;
                m.redraw();
            });
    };

    const num = (v: any) => (v === "" || v == null ? null : Number(v));
    const paramInputs = (r: Rule) => {
        const kind = catalog?.kinds[r.kind];
        const p = (r.params ??= {});
        return (kind?.params ?? [])
            .filter((x) => (x.name == "table" ? !!p.table : !(x.name == "limit" && p.table)))
            .map((x) =>
                x.name == "table" ? (
                    tableEditor(p.table as Array<TableRow>)
                ) : x.options ? (
                    <label>
                        <span>{x.label}</span>
                        <select
                            class="vp:select vp:select-sm"
                            disabled={!canEdit}
                            value={String(p[x.name] ?? x.options[0])}
                            onchange={(e: Event) => ((p[x.name] = (e.target as HTMLSelectElement).value), touch())}
                        >
                            {x.options.map((o) => (
                                <option value={o}>{o == "work" ? $L.l3965 : o == "duty" ? $L.l3966 : o}</option>
                            ))}
                        </select>
                    </label>
                ) : x.name == "limit" ? (
                    limitInput(r, x)
                ) : (
                    <label>
                        <span>
                            {x.label}
                            {x.unit && <small> ({x.unit})</small>}
                        </span>
                        <input
                            class="vp:input vp:input-sm"
                            type="number"
                            min="0"
                            step="any"
                            disabled={!canEdit}
                            value={p[x.name] ?? ""}
                            oninput={(e: Event) => ((p[x.name] = num((e.target as HTMLInputElement).value)), touch())}
                        />
                    </label>
                ),
            );
    };
    /** "Applies when": the rule only covers the records of its entity that meet every condition (role = Cashier, store = S01). */
    const OPS = ["=", "!=", ">", ">=", "<", "<=", "in"];
    const conditionEditor = (r: Rule) => {
        const p = (r.params ??= {}),
            when = (p.when ?? []) as Array<{ attribute: string; op: string; value: any }>,
            attrsOf = entities().find((e) => e.key == r.appliesTo)?.attributes ?? [];
        return (
            <div data-conditions data-wide>
                <span>
                    {$L.l4003}
                    <small> {$L.l4004.replace("%e%", entityName(r.appliesTo))}</small>
                </span>
                {when.map((c, i) => (
                    <div data-condition>
                        <select class="vp:select vp:select-sm" disabled={!canEdit} value={c.attribute} onchange={(e: Event) => ((c.attribute = (e.target as HTMLSelectElement).value), touch())}>
                            {attrsOf.map((a) => (
                                <option value={a.name}>{a.name}</option>
                            ))}
                        </select>
                        <select class="vp:select vp:select-sm" disabled={!canEdit} value={c.op} onchange={(e: Event) => ((c.op = (e.target as HTMLSelectElement).value), touch())}>
                            {OPS.map((o) => (
                                <option value={o}>{o == "in" ? $L.l4005 : o}</option>
                            ))}
                        </select>
                        <input
                            class="vp:input vp:input-sm"
                            disabled={!canEdit}
                            placeholder={c.op == "in" ? "A, B, C" : ""}
                            value={c.value ?? ""}
                            oninput={(e: Event) => ((c.value = (e.target as HTMLInputElement).value), touch())}
                        />
                        {canEdit && (
                            <button
                                type="button"
                                class="vp:btn vp:btn-ghost vp:btn-xs"
                                title={$L.l045}
                                onclick={() => {
                                    when.splice(i, 1);
                                    if (!when.length) delete p.when;
                                    touch();
                                }}
                            >
                                <i class={$A.icons.ui.cancelX} />
                            </button>
                        )}
                    </div>
                ))}
                {canEdit && attrsOf.length > 0 && (
                    <button
                        type="button"
                        class="vp:btn vp:btn-ghost vp:btn-xs vp:w-max"
                        onclick={() => {
                            p.when = [...when, { attribute: attrsOf[0].name, op: "=", value: "" }];
                            touch();
                        }}
                    >
                        <i class={$A.icons.ui.plus} />
                        {$L.l4006}
                    </button>
                )}
                {!when.length && <small>{$L.l4007}</small>}
            </div>
        );
    };

    /** A limit is typed in the rule, or comes from a value in the customer's data (an attribute of an ontology entity). */
    const limitInput = (r: Rule, x: { label: string; unit?: string }) => {
        const p = (r.params ??= {}),
            from = p.limitFrom as { entity: string; attribute: string } | undefined,
            cur = from ? currentValue(from) : undefined;
        return (
            <div data-limit data-wide>
                <span>
                    {x.label}
                    {x.unit && <small> ({x.unit})</small>}
                </span>
                <div class="vp:join" role="radiogroup">
                    <button type="button" class={`vp:join-item vp:btn vp:btn-xs ${!from ? "vp:btn-primary" : ""}`} disabled={!canEdit} onclick={() => (delete p.limitFrom, touch())}>
                        {$L.l3995}
                    </button>
                    <button
                        type="button"
                        class={`vp:join-item vp:btn vp:btn-xs ${from ? "vp:btn-primary" : ""}`}
                        disabled={!canEdit}
                        onclick={() => {
                            if (from) return;
                            const ent = entities().find((e) => numericAttrs(e.key).length && e.key != r.appliesTo) ?? entities().find((e) => numericAttrs(e.key).length);
                            p.limitFrom = { entity: ent?.key ?? "", attribute: ent ? numericAttrs(ent.key)[0].name : "" };
                            touch();
                        }}
                    >
                        <i class="vp:i-[hugeicons--database-01]" />
                        {$L.l3996}
                    </button>
                </div>
                {!from ? (
                    <input
                        class="vp:input vp:input-sm"
                        type="number"
                        min="0"
                        step="any"
                        disabled={!canEdit}
                        value={p.limit ?? ""}
                        oninput={(e: Event) => ((p.limit = num((e.target as HTMLInputElement).value)), touch())}
                    />
                ) : (
                    <div data-limit-from>
                        <select
                            class="vp:select vp:select-sm"
                            disabled={!canEdit}
                            value={from.entity}
                            onchange={(e: Event) => {
                                from.entity = (e.target as HTMLSelectElement).value;
                                from.attribute = numericAttrs(from.entity)[0]?.name ?? "";
                                touch();
                            }}
                        >
                            {entities()
                                .filter((e) => numericAttrs(e.key).length)
                                .map((e) => (
                                    <option value={e.key}>{e.name}</option>
                                ))}
                        </select>
                        <select class="vp:select vp:select-sm" disabled={!canEdit} value={from.attribute} onchange={(e: Event) => ((from.attribute = (e.target as HTMLSelectElement).value), touch())}>
                            {numericAttrs(from.entity).map((a) => (
                                <option value={a.name}>{a.name}</option>
                            ))}
                        </select>
                        <span data-limit-value data-missing={cur === null ? "" : undefined} title={$L.l3999}>
                            <span>=</span>
                            <b>{cur === undefined ? "…" : cur === null ? "–" : String(cur)}</b>
                            {x.unit && <small>{x.unit}</small>}
                        </span>
                        <small>{cur === null ? $L.l3997 : $L.l3999}</small>
                    </div>
                )}
            </div>
        );
    };

    const tableEditor = (rows: Array<TableRow>) => {
        const wide = rows.some((x) => x.limits);
        const cols = wide ? Math.max(...rows.map((x) => x.limits?.length ?? 1)) : 1;
        return (
            <div data-rule-table data-wide>
                <span>
                    {$L.l3967}
                    <small> (h)</small>
                </span>
                <table class="vp:table vp:table-xs">
                    <thead>
                        <tr>
                            <th>{$L.l3968}</th>
                            {wide ? Array.from({ length: cols }, (_, i) => <th>{i + 1 == cols ? `${cols}+` : i + 1}</th>) : <th>{$L.l3969}</th>}
                        </tr>
                    </thead>
                    <tbody>
                        {rows.map((row) => (
                            <tr>
                                <td>
                                    {row.from}–{row.to}
                                </td>
                                {(wide ? row.limits! : [row.limit!]).map((v, i) => (
                                    <td>
                                        <input
                                            type="number"
                                            min="0"
                                            step="0.5"
                                            disabled={!canEdit}
                                            value={v}
                                            oninput={(e: Event) => {
                                                const n = Number((e.target as HTMLInputElement).value);
                                                if (wide) row.limits![i] = n;
                                                else row.limit = n;
                                                touch();
                                            }}
                                        />
                                    </td>
                                ))}
                            </tr>
                        ))}
                    </tbody>
                </table>
                {wide && <small>{$L.l3970}</small>}
            </div>
        );
    };

    const ruleCard = (r: Rule) => {
        const kind = catalog?.kinds[r.kind],
            expanded = open.has(r.id),
            known = !!kind;
        return (
            <li data-rule data-enabled={String(r.enabled)} data-open={String(expanded)}>
                <div data-rule-head>
                    <input
                        type="checkbox"
                        class="vp:toggle vp:toggle-sm vp:toggle-primary"
                        checked={r.enabled}
                        disabled={!canEdit}
                        title={r.enabled ? $L.l3971 : $L.l3972}
                        onchange={(e: Event) => ((r.enabled = (e.target as HTMLInputElement).checked), touch())}
                    />
                    <button type="button" data-rule-title onclick={() => (expanded ? open.delete(r.id) : open.add(r.id))}>
                        <b>{r.name}</b>
                        <small>
                            {kind?.label ?? r.kind} · {summary(r)} · {entityName(r.appliesTo)}
                        </small>
                    </button>
                    {suggested.has(r.id) && <span data-pill="suggested">{$L.l4072}</span>}
                    {evidence.get(r.id)?.verified === false && (
                        <span data-pill="warn" title={$L.l4098}>
                            {$L.l4097}
                        </span>
                    )}
                    {r.severity == "soft" && <span data-pill="soft">{$L.l3973}</span>}
                    {!known && <span data-pill="warn">{$L.l3974}</span>}
                    {r.citation &&
                        (r.source ? (
                            <a data-citation href={r.source} target="_blank" rel="noopener" title={`${r.citation} · ${$L.l3975}`}>
                                {r.citation}
                            </a>
                        ) : (
                            <span data-citation title={r.citation ?? ""}>{r.citation}</span>
                        ))}
                    <i class={expanded ? $A.icons.ui.chevronUp : $A.icons.ui.chevronDown} />
                </div>
                {expanded && (
                    <div data-rule-body>
                        {r.description && <p>{r.description}</p>}
                        <div data-rule-fields>
                            <label data-wide>
                                <span>{$L.l3976}</span>
                                <input class="vp:input vp:input-sm" disabled={!canEdit} value={r.name} oninput={(e: Event) => ((r.name = (e.target as HTMLInputElement).value), touch())} />
                            </label>
                            <label>
                                <span>{$L.l3977}</span>
                                <select
                                    class="vp:select vp:select-sm"
                                    disabled={!canEdit}
                                    value={r.appliesTo}
                                    onchange={(e: Event) => ((r.appliesTo = (e.target as HTMLSelectElement).value), touch())}
                                >
                                    {!entities().some((e) => e.key == r.appliesTo) && <option value={r.appliesTo}>{$L.l3961}</option>}
                                    {entities().map((e) => (
                                        <option value={e.key}>{e.name}</option>
                                    ))}
                                </select>
                            </label>
                            <label>
                                <span>{$L.l3978}</span>
                                <select
                                    class="vp:select vp:select-sm"
                                    disabled={!canEdit}
                                    value={r.severity}
                                    onchange={(e: Event) => {
                                        r.severity = (e.target as HTMLSelectElement).value as "hard" | "soft";
                                        if (r.severity == "soft" && r.penalty == null) r.penalty = 0;
                                        touch();
                                    }}
                                >
                                    <option value="hard">{$L.l3979}</option>
                                    <option value="soft">{$L.l3980}</option>
                                </select>
                            </label>
                            {r.severity == "soft" && (
                                <label>
                                    <span>
                                        {$L.l3981} <small>($)</small>
                                    </span>
                                    <input
                                        class="vp:input vp:input-sm"
                                        type="number"
                                        min="0"
                                        disabled={!canEdit}
                                        value={r.penalty ?? 0}
                                        oninput={(e: Event) => ((r.penalty = num((e.target as HTMLInputElement).value)), touch())}
                                    />
                                </label>
                            )}
                            <label>
                                <span>{$L.l3982}</span>
                                <input class="vp:input vp:input-sm" disabled={!canEdit} value={r.citation ?? ""} oninput={(e: Event) => ((r.citation = (e.target as HTMLInputElement).value), touch())} />
                            </label>
                            {paramInputs(r)}
                            {conditionEditor(r)}
                        </div>
                        <footer>
                            <small>{r.updatedBy ? $L.l3983.replace("%by%", r.updatedBy).replace("%at%", r.updatedAt ? new Date(r.updatedAt).toLocaleDateString() : "") : ""}</small>
                            {canEdit && (
                                <button type="button" class="vp:btn vp:btn-ghost vp:btn-xs vp:text-error" onclick={() => ((rules = rules.filter((x) => x !== r)), touch())}>
                                    <i class={$A.icons.ui.delete} />
                                    {$L.l045}
                                </button>
                            )}
                        </footer>
                    </div>
                )}
            </li>
        );
    };

    const summary = (r: Rule) => {
        const p = r.params ?? {};
        if (r.kind == "qualification") return $L.l3984;
        if (p.table) return $L.l3985;
        const bits = [];
        if (p.limitFrom) {
            const v = currentValue(p.limitFrom);
            bits.push($L.l4000.replace("%a%", `${entityName(p.limitFrom.entity)} · ${p.limitFrom.attribute}`) + (v != null ? ` = ${v}` : ""));
        }
        else if (p.limit != null) bits.push(`${p.limit} ${p.unit ?? ""}`.trim());
        if (p.windowHours) bits.push($L.l3986.replace("%h%", String(p.windowHours)));
        const when = (p.when ?? []) as Array<{ attribute: string; op: string; value: any }>;
        if (when.length) bits.push($L.l4008.replace("%c%", when.map((c) => `${c.attribute} ${c.op == "in" ? $L.l4005 : c.op} ${c.value}`).join(" & ")));
        return bits.join(" ") || "–";
    };

    // ---------------------------------------------------------------- rules from a policy document
    type DocResult = {
        document: string;
        characters: number;
        summary?: string;
        rules: Array<Rule>;
        evidence: Record<string, { quote: string; section?: string; verified: boolean }>;
        skipped: Array<string>;
    };
    type WorkIqFile = { id: string; name: string; kind: string; size: number; updatedDate?: string; location?: string };
    const doc = {
        busy: "" as string, // name of the document being read
        result: null as DocResult | null,
        picker: false,
        q: "",
        files: null as Array<WorkIqFile> | null,
        timer: 0 as any,
    };
    const evidence = new Map<string, { quote: string; section?: string; verified: boolean }>();
    const readable = (n: string) => /\.(pdf|docx|txt|md|pptx)$/i.test(n);
    const searchWorkIq = (q: string) => {
        doc.q = q;
        clearTimeout(doc.timer);
        doc.timer = setTimeout(() => {
            $U.http
                .query<any>({ url: "/workiq/files", method: "GET", params: { q: q || "policy" }, background: true })
                .then((r: any) => (doc.files = ((r?.data ?? r)?.items ?? []).filter((f: WorkIqFile) => f.kind != "folder" && readable(f.name))))
                .catch(() => (doc.files = []))
                .finally(m.redraw);
        }, 250);
    };
    const fromDocument = (name: string, body: object) => {
        doc.busy = name;
        doc.picker = false;
        doc.result = null;
        error = "";
        m.redraw();
        $U.http
            .query<any>({ url: $V.api.endpoints.products.ontologyRulesExtract, method: "POST", params: { id: ctx.productId() }, body, background: true })
            .then((r: any) => {
                const res = (r?.data ?? r) as DocResult;
                const have = new Set(rules.map((x) => x.id));
                const fresh = res.rules.filter((x) => !have.has(x.id));
                fresh.forEach((x) => {
                    suggested.add(x.id);
                    if (res.evidence[x.id]) evidence.set(x.id, res.evidence[x.id]);
                });
                rules = [...rules, ...fresh];
                if (fresh.length) touch();
                doc.result = res;
            })
            .catch((e: any) => (error = e?.response?.message || $L.l104))
            .finally(() => ((doc.busy = ""), m.redraw()));
    };
    const upload = (input: HTMLInputElement) => {
        const f = input.files?.[0];
        if (!f) return;
        if (/\.doc$/i.test(f.name)) return (error = $L.l4090);
        const reader = new FileReader();
        reader.onload = () => fromDocument(f.name, { fileName: f.name, content: String(reader.result).split(",")[1] ?? "" });
        reader.readAsDataURL(f);
        input.value = "";
    };

    return {
        view: () => {
            const certified = ctx.data?.certification?.status == "certified",
                groups = new Map<string, Array<Rule>>();
            rules.forEach((r) => {
                const g = r.pack ?? "custom";
                groups.set(g, [...(groups.get(g) ?? []), r]);
            });
            const packName = (id: string) =>
                id == "custom" ? $L.l3987 : id == "document" ? $L.l4076 : (catalog?.packs.find((p) => p.id == id)?.name ?? id);
            const enabled = rules.filter((r) => r.enabled).length,
                linked = rules.filter((r) => r.params?.limitFrom).length;
            return (
                <article class="OntologyRules">
                    <header data-hero>
                        <span data-hero-icon>
                            <i class="vp:i-[hugeicons--shield-key]" />
                        </span>
                        <div data-hero-text>
                            <h3>{$L.l3954}</h3>
                            <p>{$L.l3955}</p>
                            <div data-chips>
                                <span data-chip={certified ? "ok" : "draft"}>
                                    <i class={certified ? "vp:i-[hugeicons--checkmark-badge-01]" : "vp:i-[hugeicons--edit-02]"} />
                                    {certified ? $L.l4077.replace("%v%", String(ctx.data?.version ?? "")) : $L.l4078}
                                </span>
                                <span data-chip>
                                    {enabled}/{rules.length} {$L.l3992}
                                </span>
                                {linked > 0 && (
                                    <span data-chip="data">
                                        <i class="vp:i-[hugeicons--database-01]" />
                                        {$L.l4079.replace("%n%", String(linked))}
                                    </span>
                                )}
                            </div>
                        </div>
                        {m(DialogControls, { dialog: attrs })}
                    </header>
                    {certified && canEdit && dirty && <p data-note>{$L.l3993}</p>}
                    {canEdit && catalog && (
                        <div data-add-grid>
                            {/* Suggest from the ontology */}
                            <div data-add-card>
                                <span data-card-icon data-tone="violet">
                                    <i class="vp:i-[hugeicons--magic-wand-01]" />
                                </span>
                                <b>{$L.l4080}</b>
                                <small>{$L.l4073}</small>
                                <button type="button" class="vp:btn vp:btn-sm vp:btn-primary" onclick={suggest}>
                                    <i class="vp:i-[hugeicons--sparkles]" />
                                    {$L.l4068}
                                </button>
                            </div>
                            {/* From a policy document */}
                            <div data-add-card>
                                <span data-card-icon data-tone="blue">
                                    <i class="vp:i-[hugeicons--file-02]" />
                                </span>
                                <b>{$L.l4081}</b>
                                <small>{$L.l4082}</small>
                                <div data-card-actions>
                                    <button
                                        type="button"
                                        class="vp:btn vp:btn-sm"
                                        disabled={!!doc.busy}
                                        onclick={() => {
                                            doc.picker = !doc.picker;
                                            if (doc.picker && !doc.files) searchWorkIq("");
                                        }}
                                    >
                                        <i class="vp:i-[hugeicons--folder-02]" />
                                        {$L.l4083}
                                    </button>
                                    <label class={`vp:btn vp:btn-sm ${doc.busy ? "vp:btn-disabled" : ""}`}>
                                        <i class="vp:i-[hugeicons--upload-04]" />
                                        {$L.l4084}
                                        <input type="file" hidden accept=".pdf,.docx,.txt,.md,.pptx,.doc" onchange={(e: Event) => upload(e.target as HTMLInputElement)} />
                                    </label>
                                </div>
                            </div>
                            {/* Rule pack */}
                            <div data-add-card>
                                <span data-card-icon data-tone="green">
                                    <i class="vp:i-[hugeicons--package]" />
                                </span>
                                <b>{$L.l3957}</b>
                                <select class="vp:select vp:select-sm vp:w-full" value={addPack} title={catalog.packs.find((p) => p.id == addPack)?.description} onchange={(e: Event) => ((addPack = (e.target as HTMLSelectElement).value), suggestEntity())}>
                                    {catalog.packs.map((p) => (
                                        <option value={p.id}>{p.name}</option>
                                    ))}
                                </select>
                                <div data-card-actions>
                                    <select class="vp:select vp:select-sm vp:min-w-0 vp:flex-1" value={addEntity} onchange={(e: Event) => (addEntity = (e.target as HTMLSelectElement).value)}>
                                        <option value="" disabled>
                                            {$L.l3959}
                                        </option>
                                        {entities().map((e) => (
                                            <option value={e.key}>{e.name}</option>
                                        ))}
                                    </select>
                                    <button type="button" class="vp:btn vp:btn-sm" disabled={!addEntity} onclick={addFromPack}>
                                        <i class={$A.icons.ui.plus} />
                                        {$L.l3960}
                                    </button>
                                </div>
                            </div>
                            {/* Custom rule */}
                            <div data-add-card>
                                <span data-card-icon data-tone="amber">
                                    <i class="vp:i-[hugeicons--add-square]" />
                                </span>
                                <b>{$L.l4085}</b>
                                <small>{$L.l4086}</small>
                                <div data-card-actions>
                                    <select class="vp:select vp:select-sm vp:min-w-0 vp:flex-1" value={addKind} onchange={(e: Event) => (addKind = (e.target as HTMLSelectElement).value)}>
                                        {Object.entries(catalog.kinds).map(([k, v]) => (
                                            <option value={k}>{v.label}</option>
                                        ))}
                                    </select>
                                    <button type="button" class="vp:btn vp:btn-sm" disabled={!addEntity} onclick={addCustom}>
                                        <i class={$A.icons.ui.plus} />
                                        {$L.l3989}
                                    </button>
                                </div>
                            </div>
                        </div>
                    )}
                    {/* WorkIQ picker */}
                    {doc.picker && (
                        <div data-doc-picker>
                            <label class="vp:input vp:input-sm vp:w-full">
                                <i class={$A.icons.ui.searchBold} />
                                <input type="search" placeholder={$L.l4087} value={doc.q} oncreate={({ dom }) => (dom as HTMLInputElement).focus()} oninput={(e: Event) => searchWorkIq((e.target as HTMLInputElement).value)} />
                            </label>
                            {doc.files == null ? (
                                <p class="vp:h-10 vp:skeleton vp:rounded-box" />
                            ) : doc.files.length == 0 ? (
                                <small>{$L.l4088}</small>
                            ) : (
                                <ul>
                                    {doc.files.slice(0, 12).map((f) => (
                                        <li>
                                            <button type="button" onclick={() => fromDocument(f.name, { workiqFileId: f.id })}>
                                                <i class={/\.pdf$/i.test(f.name) ? "vp:i-[hugeicons--pdf-02] vp:text-error" : "vp:i-[hugeicons--doc-02] vp:text-info"} />
                                                <span>
                                                    <b>{f.name}</b>
                                                    <small>
                                                        {f.location ?? ""}
                                                        {f.updatedDate ? ` · ${new Date(f.updatedDate).toLocaleDateString()}` : ""}
                                                    </small>
                                                </span>
                                            </button>
                                        </li>
                                    ))}
                                </ul>
                            )}
                        </div>
                    )}
                    {doc.busy && (
                        <div data-doc-status>
                            <i class={$A.icons.ui.spinnerRing} />
                            {$L.l4089.replace("%d%", doc.busy)}
                        </div>
                    )}
                    {doc.result && (
                        <div data-doc-result>
                            <i class="vp:i-[hugeicons--file-validation]" />
                            <div>
                                <b>
                                    {$L.l4091
                                        .replace("%n%", String(doc.result.rules.length))
                                        .replace("%d%", doc.result.document)}
                                </b>
                                {doc.result.summary && <small>{doc.result.summary}</small>}
                                <small>
                                    {$L.l4092
                                        .replace("%v%", String(Object.values(doc.result.evidence).filter((e) => e.verified).length))
                                        .replace("%n%", String(doc.result.rules.length))}
                                    {doc.result.skipped.length > 0 && ` · ${$L.l4093.replace("%n%", String(doc.result.skipped.length))}`}
                                </small>
                                {doc.result.skipped.length > 0 && <details><summary>{$L.l4094}</summary><ul>{doc.result.skipped.map((x) => <li>{x}</li>)}</ul></details>}
                            </div>
                            <button type="button" class="vp:btn vp:btn-ghost vp:btn-xs vp:btn-square" onclick={() => (doc.result = null)}>
                                <i class={$A.icons.ui.cancelX} />
                            </button>
                        </div>
                    )}
                    {error && <div class="vp:alert vp:alert-error vp:text-sm">{error}</div>}
                    {rules.length == 0 ? (
                        <div data-empty>
                            <i class="vp:i-[hugeicons--shield-key]" />
                            <b>{$L.l3990}</b>
                            <p>{$L.l4095}</p>
                        </div>
                    ) : (
                        Array.from(groups.entries()).map(([g, list]) => (
                            <div data-pack>
                                <h4>
                                    {g == "document" ? <i class="vp:i-[hugeicons--file-02]" /> : g == "custom" ? <i class="vp:i-[hugeicons--add-square]" /> : <i class="vp:i-[hugeicons--package]" />}
                                    {packName(g)}
                                    <small>
                                        {list.filter((r) => r.enabled).length}/{list.length} {$L.l3992}
                                    </small>
                                </h4>
                                <ul>{list.map(ruleCard)}</ul>
                            </div>
                        ))
                    )}
                    {canEdit && (
                        <footer data-actions>
                            {dirty ? <small data-dirty>{certified ? $L.l3993 : $L.l3994}</small> : <small>{$L.l4096}</small>}
                            <button type="button" class="vp:btn vp:btn-sm vp:ml-auto" disabled={!dirty || saving} onclick={() => ((rules = clone(ctx.data?.rules ?? [])), suggested.clear(), (dirty = false))}>
                                {$L.l3870}
                            </button>
                            <button type="button" class={`vp:btn vp:btn-sm ${ctx.canCertify() ? "" : "vp:btn-primary"}`} disabled={!dirty || saving} onclick={() => save(false)}>
                                <i class={saving ? $A.icons.ui.spinnerRing : $A.icons.ui.save} />
                                {$L.l047}
                            </button>
                            {ctx.canCertify() && !ctx.branch && (
                                <button type="button" class="vp:btn vp:btn-sm vp:btn-primary" disabled={!dirty || saving} onclick={() => save(true)} title={$L.l4075}>
                                    <i class={saving ? $A.icons.ui.spinnerRing : "vp:i-[hugeicons--checkmark-badge-01]"} />
                                    {$L.l4074}
                                </button>
                            )}
                        </footer>
                    )}
                </article>
            );
        },
    };
};

/** Header button: opens the rules drawer and shows how many rules the ontology has. */
export const OntologyRulesButton: m.Component<{ ctx: OntologyReviewContext }> = {
    view: ({ attrs: { ctx } }) => {
        const n = (ctx.data?.rules ?? []).filter((r) => r.enabled).length;
        return (
            <button type="button" class="vp:btn vp:btn-xs" data-rules-button onclick={() => $U.dialog.open(OntologyRules, { ctx })} title={$L.l3955}>
                <i class="vp:i-[hugeicons--shield-key]" />
                {$L.l3954}
                {n > 0 && <span class="vp:badge vp:badge-xs vp:badge-primary">{n}</span>}
            </button>
        );
    },
};

/** Export the ontology (header menu): open standards (Turtle, OWL/RDF-XML, JSON-LD) or the full ValuePulse file. */
const EXPORTS: Array<{ format: string; ext: string; label: () => string; hint: () => string }> = [
    { format: "ttl", ext: "ttl", label: () => "Turtle (.ttl)", hint: () => $L.l4037 },
    { format: "owl", ext: "owl", label: () => "OWL / RDF-XML (.owl)", hint: () => $L.l4038 },
    { format: "jsonld", ext: "jsonld", label: () => "JSON-LD (.jsonld)", hint: () => $L.l4039 },
    { format: "vp", ext: "vpontology.json", label: () => $L.l4040, hint: () => $L.l4041 },
];

export const OntologyExportButton: m.ClosureComponent<{ ctx: OntologyReviewContext; productName?: string }> = () => {
    let busy = "";
    const download = async (ctx: OntologyReviewContext, name: string, x: (typeof EXPORTS)[number]) => {
        busy = x.format;
        m.redraw();
        try {
            const url = `${$V.api.endpoints.root}${$V.api.endpoints.products.ontologyExport.replace(":id", String(ctx.productId()))}?format=${x.format}`;
            const res = await fetch(url, { credentials: "include" });
            if (!res.ok) throw new Error((await res.text().catch(() => "")) || $L.l104);
            const a = document.createElement("a");
            a.href = URL.createObjectURL(await res.blob());
            const slug = name.toLowerCase().replace(/[^a-z0-9]+/g, "-").replace(/^-+|-+$/g, "") || "ontology";
            a.download = `${slug}-ontology-v${ctx.data?.version ?? 1}.${x.ext}`;
            a.click();
            setTimeout(() => URL.revokeObjectURL(a.href), 2000);
        } catch (e: any) {
            $U.toast.open({ type: "error", message: e?.message || $L.l104 });
        } finally {
            busy = "";
            m.redraw();
        }
    };
    return {
        view: ({ attrs: { ctx, productName } }) => {
            const certified = ctx.data?.certification?.status == "certified";
            return m(FloatingPopper, {
                options: { placement: "bottom-end" },
                anchor: (
                    <button type="button" class="vp:btn vp:btn-xs" data-export-button title={$L.l4042}>
                        <i class={busy ? $A.icons.ui.spinnerRing : "vp:i-[hugeicons--download-04]"} />
                        {$L.l4042}
                    </button>
                ),
                content: (close: () => void) => (
                    <ul class="vp:sh-menu vp:w-80" data-export-menu>
                        <li data-menu-title>
                            {$L.l4043.replace("%v%", String(ctx.data?.version ?? 1))}
                            {!certified && <small> · {$L.l4044}</small>}
                        </li>
                        {EXPORTS.map((x) => (
                            <li>
                                <button type="button" disabled={!!busy} onclick={() => (close?.(), download(ctx, productName ?? "ontology", x))}>
                                    <i class={x.format == "vp" ? "vp:i-[hugeicons--file-02]" : "vp:i-[hugeicons--source-code]"} />
                                    <span>
                                        <b>{x.label()}</b>
                                        <small>{x.hint()}</small>
                                    </span>
                                </button>
                            </li>
                        ))}
                    </ul>
                ),
            });
        },
    };
};
