import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { DialogControls } from "@elements/DialogControls";
import { RepositoryProfile } from "@modules/repositories/RepositoryProfile";
import { openInvestigate } from "@modules/repositories/QualityInvestigate";

interface ProfileAdd extends VPTypeApp.DialogAttributes {
    entity: VPTypeRepositories.RepositoryCompound;
    callback?: () => void;
}

/** One check, in the rule catalog's terms, plus what testing it found. */
export type Check = {
    /** the saved rule's key (editing); absent for a new check */
    ruleId?: string;
    column: string;
    columnId: string;
    /** completeness | uniqueness | plausibility | conformity | timeliness | validity | integrity | accuracy | consistency */
    type: string;
    conditions: Record<string, any>;
    severity: "blocking" | "warning";
    reason?: string;
    result?: { status: string; failingRows?: number; detail?: string };
};

/** The kinds of check a person adds by hand, and the conditions each starts with. */
const KINDS: Array<[string, string, Record<string, any>]> = [
    ["completeness", $L.l1490, { nullCheck: "enabled", maxMissing: 0 }],
    ["uniqueness", $L.l1491, { maxDuplicatePercent: 0 }],
    ["plausibility", $L.l1492, { minValue: 0 }],
    ["conformity", $L.l1493, { allowedValues: [] }],
    ["conformity:format", $L.l1494, { format: "" }],
    ["timeliness", $L.l1495, { maxAgeDays: 2 }],
    ["validity", $L.l1496, { lookupTable: "", lookupField: "" }],
];

const num = (v: any) => (v === "" || v == null || isNaN(Number(v)) ? undefined : Number(v));
const values = (v: any): string[] =>
    Array.isArray(v) ? v.map(String) : typeof v == "string" ? v.split(",").map((x) => x.trim()).filter(Boolean) : [];

/** A small inline number input that edits a condition in place. */
const NumIn = (c: Check, key: string, unit?: string, width = "vp:w-16") => [
    <input
        type="number"
        class={`vp:input vp:input-xs ${width}`}
        value={c.conditions[key] ?? ""}
        oninput={(e: Event) => ((c.conditions[key] = num((e.target as HTMLInputElement).value)), (c.result = undefined))}
    />,
    unit && <small> {unit}</small>,
];

/** The check as a sentence, its thresholds editable where they appear. */
export const CheckSentence: m.Component<{ check: Check; unit?: string; readonly?: boolean }> = {
    view: ({ attrs: { check: c, unit, readonly } }) => {
        const col = <b>{c.column}</b>,
            k = c.conditions;
        if (readonly) return <span>{sentenceText(c, unit)}</span>;
        switch (c.type) {
            case "completeness":
                return (num(k.maxMissing) ?? 0) == 0 ? (
                    <span>
                        {col} {$L.l1500}
                    </span>
                ) : (
                    <span>
                        {col} {$L.l1501} {NumIn(c, "maxMissing")} {$L.l1502}
                    </span>
                );
            case "uniqueness":
                return (
                    <span>
                        {col} {$L.l1503}
                        {(num(k.maxDuplicatePercent) ?? 0) > 0 && (
                            <small>
                                {" "}
                                ({$L.l1504} {NumIn(c, "maxDuplicatePercent", "%", "vp:w-14")})
                            </small>
                        )}
                    </span>
                );
            case "plausibility":
            case "accuracy": {
                const [lo, hi] = c.type == "accuracy" ? ["minScore", "maxScore"] : ["minValue", "maxValue"],
                    hasLo = lo in k,
                    hasHi = hi in k;
                // one side set: "is at least 0" / "is at most 40", with the other side one click away
                if (hasLo && !hasHi)
                    return (
                        <span>
                            {col} {$L.l1560} {NumIn(c, lo, unit)}{" "}
                            <button type="button" data-add-bound onclick={() => ((k as any)[hi] = null)}>
                                {$L.l1562}
                            </button>
                        </span>
                    );
                if (hasHi && !hasLo)
                    return (
                        <span>
                            {col} {$L.l1561} {NumIn(c, hi, unit)}{" "}
                            <button type="button" data-add-bound onclick={() => ((k as any)[lo] = null)}>
                                {$L.l1563}
                            </button>
                        </span>
                    );
                return (
                    <span>
                        {col} {$L.l1505} {NumIn(c, lo)} {$L.l1506} {NumIn(c, hi)} {unit && <small>{unit}</small>}
                    </span>
                );
            }
            case "conformity":
                return k.format != null && !k.allowedValues ? (
                    <span>
                        {col} {$L.l1507}{" "}
                        <input
                            class="vp:input vp:input-xs vp:w-48 vp:font-mono"
                            value={k.format ?? ""}
                            oninput={(e: Event) => ((k.format = (e.target as HTMLInputElement).value), (c.result = undefined))}
                        />
                    </span>
                ) : (
                    <span>
                        {col} {$L.l1508}{" "}
                        <input
                            class="vp:input vp:input-xs vp:w-64"
                            value={values(k.allowedValues).join(", ")}
                            placeholder="a, b, c"
                            onchange={(e: Event) => ((k.allowedValues = values((e.target as HTMLInputElement).value)), (c.result = undefined))}
                        />
                    </span>
                );
            case "timeliness":
                return (
                    <span>
                        {col} {$L.l1509} {NumIn(c, "maxAgeDays", $L.l1510)}
                    </span>
                );
            case "validity":
            case "integrity": {
                const [t, f] = c.type == "validity" ? ["lookupTable", "lookupField"] : ["fkReferenceTable", "fkReferenceField"];
                return (
                    <span>
                        {col} {$L.l1511}{" "}
                        <input
                            class="vp:input vp:input-xs vp:w-48 vp:font-mono"
                            placeholder="catalog.schema.table"
                            value={k[t] ?? ""}
                            oninput={(e: Event) => ((k[t] = (e.target as HTMLInputElement).value.trim()), (c.result = undefined))}
                        />
                        .
                        <input
                            class="vp:input vp:input-xs vp:w-28 vp:font-mono"
                            placeholder="column"
                            value={k[f] ?? ""}
                            oninput={(e: Event) => ((k[f] = (e.target as HTMLInputElement).value.trim()), (c.result = undefined))}
                        />
                    </span>
                );
            }
            default:
                return <span>{sentenceText(c, unit)}</span>;
        }
    },
};

/** The same sentence as plain text (results lists, history). */
export const sentenceText = (c: Pick<Check, "column" | "type" | "conditions">, unit?: string) => {
    const k = c.conditions ?? {},
        u = unit ? ` ${unit}` : "";
    switch (c.type) {
        case "completeness":
            return (num(k.maxMissing) ?? 0) == 0 ? `${c.column} ${$L.l1500}` : `${c.column} ${$L.l1501} ${k.maxMissing} ${$L.l1502}`;
        case "uniqueness":
            return `${c.column} ${$L.l1503}${(num(k.maxDuplicatePercent) ?? 0) > 0 ? ` (${$L.l1504} ${k.maxDuplicatePercent}%)` : ""}`;
        case "plausibility":
        case "accuracy": {
            const lo = num(c.type == "accuracy" ? k.minScore : k.minValue),
                hi = num(c.type == "accuracy" ? k.maxScore : k.maxValue);
            return lo != null && hi != null
                ? `${c.column} ${$L.l1505} ${lo} ${$L.l1506} ${hi}${u}`
                : lo != null
                  ? `${c.column} ${$L.l1560} ${lo}${u}`
                  : `${c.column} ${$L.l1561} ${hi}${u}`;
        }
        case "conformity":
            return k.format && !k.allowedValues
                ? `${c.column} ${$L.l1507} ${k.format}`
                : `${c.column} ${$L.l1508} ${values(k.allowedValues).join(", ")}`;
        case "timeliness":
            return `${c.column} ${$L.l1509} ${k.maxAgeDays} ${$L.l1510}`;
        case "validity":
        case "integrity":
            return `${c.column} ${$L.l1511} ${k.lookupTable ?? k.fkReferenceTable}.${k.lookupField ?? k.fkReferenceField}`;
        case "consistency":
            return `${c.column}: ${$L.l1512}`;
        default:
            return `${c.column}: ${c.type}`;
    }
};

type ColumnPlan = { id: string; name: string; kind: string; unit?: string; report: boolean; distribution: boolean; shape: boolean };
const AUDIENCES = ["Executive", "Operations", "Finance", "Commercial", "Network", "Maintenance", "Data team"];
const KIND_ICON: Record<string, string> = {
    category: "vp:i-[tabler--tags]",
    flag: "vp:i-[tabler--toggle-right]",
    measure: "vp:i-[tabler--hash]",
    identifier: "vp:i-[tabler--key]",
    datetime: "vp:i-[tabler--clock]",
    location: "vp:i-[tabler--map-pin]",
    text: "vp:i-[tabler--letter-case]",
};

/**
 * Create (or edit) a quality report in three steps: 1. what it is and who reads it; 2. what to report on each column
 * (value mix, number shape) and the checks that matter; 3. when it runs and how long reports are kept. Every step is
 * pre-filled from the columns' classifications and the run history, so creating one is mostly confirming.
 */
export const ProfileAdd: m.ClosureComponent<ProfileAdd> = ({ attrs }) => {
    const { entity, callback } = attrs,
        dialog = attrs as Required<VPTypeApp.DialogAttributes>;
    let step = 1,
        name = `${entity.name} ${$L.l1700}`,
        purpose = "",
        audience = "",
        cadence: "daily" | "weekly" | "monthly" = "daily",
        time = "06:00",
        weekday = 1,
        summaryDays = 395,
        detailDays = 90,
        checks: Check[] = [],
        units: Record<string, string> = {},
        plan: ColumnPlan[] = [],
        loading = true,
        suggesting = false,
        testing = false,
        saving = false,
        runAfter = true,
        profileId: string | undefined,
        error = "";

    const key = (c: Check) => `${c.column}|${c.type}|${c.conditions.format != null ? "f" : c.conditions.allowedValues != null ? "v" : ""}`,
        suggest = () => {
            suggesting = true;
            return $U.http
                .query({ url: $V.api.endpoints.repository.checksSuggest, params: { id: entity.id }, background: true } as any)
                .then((r: any) => {
                    const list: Check[] = (Array.isArray(r) ? r : r?.data ?? []).map((s: any) => ({
                        column: s.column,
                        columnId: s.columnId,
                        type: s.type,
                        conditions: s.conditions ?? {},
                        severity: s.severity == "blocking" ? "blocking" : "warning",
                        reason: s.reason,
                    }));
                    const have = new Set(checks.map(key));
                    checks = checks.concat(list.filter((c) => !have.has(key(c))));
                })
                .catch(() => undefined)
                .finally(() => ((suggesting = false), m.redraw()));
        },
        test = () => {
            if (!checks.length) return;
            testing = true;
            error = "";
            $U.http
                .query({
                    method: "POST",
                    url: $V.api.endpoints.repository.checksTest,
                    params: { id: entity.id },
                    body: { checks: checks.map(({ column, type, conditions, severity }) => ({ column, type, conditions, severity })) },
                    background: true,
                } as any)
                .then((r: any) => {
                    const out = Array.isArray(r) ? r : r?.data ?? [];
                    checks.forEach((c, i) => (c.result = out[i]));
                })
                .catch((e: any) => (error = e?.response?.message ?? $L.l1514))
                .finally(() => ((testing = false), m.redraw()));
        },
        cron = () => {
            const [h, mi] = time.split(":").map((x) => Number(x) || 0);
            return cadence == "weekly" ? `${mi} ${h} * * ${weekday}` : cadence == "monthly" ? `${mi} ${h} 1 * *` : `${mi} ${h} * * *`;
        },
        save = () => {
            if (saving) return;
            saving = true;
            error = "";
            const byColumn = new Map<string, Check[]>();
            checks.forEach((c) => byColumn.set(c.columnId, [...(byColumn.get(c.columnId) ?? []), c]));
            $U.http
                .query({
                    url: profileId ? $V.api.endpoints.repository.profileUpdate : $V.api.endpoints.repository.profiles,
                    method: profileId ? "PUT" : "POST",
                    params: profileId ? { id: entity.id, profileId } : { id: entity.id },
                    background: true,
                    body: {
                        name: name.trim() || `${entity.name} ${$L.l1700}`,
                        note: "",
                        purpose: purpose.trim() || null,
                        audience: audience || null,
                        schedule: { cron: cron(), mode: "simple", timezone: Intl.DateTimeFormat().resolvedOptions().timeZone },
                        retention: { summaryDays, detailDays, rawDays: 30 },
                        reportColumns: plan.map((c) => ({ name: c.name, skip: !c.report, distribution: c.distribution, shape: c.shape })),
                        checks: Array.from(byColumn, ([id, list]) => ({
                            id,
                            rules: list.map((c) => ({
                                id: c.type,
                                ruleId: c.ruleId,
                                severity: c.severity,
                                conditions: Object.entries(c.conditions)
                                    .filter(([, value]) => value !== null && value !== undefined && value !== "")
                                    .map(([id, value]) => ({ id, value })),
                            })),
                        })),
                    },
                } as any)
                .then(() =>
                    runAfter
                        ? $U.http
                              .query({ method: "POST", url: $V.api.endpoints.repository.checksRun, params: { id: entity.id }, background: true } as any)
                              .catch(() => undefined)
                        : undefined,
                )
                .then(() => {
                    $U.toast.open({ type: "success", message: runAfter ? $L.l1701 : $L.l1702 });
                    $U.dialog.close(attrs);
                    callback?.();
                })
                .catch((e: any) => (error = e?.response?.message ?? $L.l104))
                .finally(() => ((saving = false), m.redraw()));
        };

    dialog._screen.size = "large";
    // the columns and what they are, then the saved report (or suggestions for a new one)
    $U.http
        .query({ url: $V.api.endpoints.repository.document, params: { id: entity.id }, background: true } as any)
        .then((r: any) => {
            const repo: VPTypeRepositories.RepositoryCompound = r?.data ?? r;
            const defs = (repo?.definitions ?? []) as any[];
            defs.forEach((d) => d.classification?.unit && (units[d.name] = d.classification.unit));
            plan = defs.map((d) => {
                const kind = d.classification?.kind ?? (/int|decimal|double|float/i.test(d.type) ? "measure" : "text"),
                    system = d.classification?.semantic?.key == "system_metadata" && kind != "datetime";
                return { id: String(d.id), name: d.name, kind, unit: d.classification?.unit, report: !system, distribution: kind == "category" || kind == "flag", shape: kind == "measure" };
            });
            return $U.http
                .query({ url: $V.api.endpoints.repository.checks, params: { id: entity.id }, background: true } as any)
                .then((r2: any) => {
                    const saved = r2?.data ?? r2;
                    if (!saved?.profileId) return suggest();
                    profileId = String(saved.profileId);
                    name = saved.name || name;
                    purpose = saved.purpose ?? "";
                    audience = saved.audience ?? "";
                    summaryDays = saved.retention?.summaryDays ?? summaryDays;
                    detailDays = saved.retention?.detailDays ?? detailDays;
                    const c = String(saved.schedule?.cron ?? "").trim(),
                        parts = c.split(/\s+/);
                    if (parts.length == 5 && /^\d+$/.test(parts[0]) && /^\d+$/.test(parts[1])) {
                        time = `${parts[1].padStart(2, "0")}:${parts[0].padStart(2, "0")}`;
                        cadence = parts[2] != "*" ? "monthly" : parts[4] != "*" ? "weekly" : "daily";
                        if (parts[4] != "*") weekday = Number(parts[4]) || 1;
                    } else cadence = c.includes("week") ? "weekly" : c.includes("month") ? "monthly" : "daily";
                    (saved.reportColumns ?? []).forEach((rc: any) => {
                        const p = plan.find((x) => x.name == rc.name);
                        p && Object.assign(p, { report: !rc.skip, distribution: rc.distribution, shape: rc.shape });
                    });
                    checks = (saved.checks ?? []).map((c: any) => ({
                        ruleId: c.ruleId,
                        column: c.column,
                        columnId: c.columnId,
                        type: c.type,
                        conditions: c.conditions ?? {},
                        severity: c.severity == "blocking" ? "blocking" : "warning",
                    }));
                });
        })
        .catch(() => (error = $L.l104))
        .finally(() => ((loading = false), m.redraw()));

    const addCheck = (col: ColumnPlan, kindKey: string) => {
        const k = KINDS.find(([x]) => x == kindKey);
        if (!k) return;
        checks = checks.concat({ column: col.name, columnId: col.id, type: k[0].split(":")[0], conditions: JSON.parse(JSON.stringify(k[2])), severity: "warning" });
    };

    const CheckRow = (c: Check) => (
        <li data-check-status={c.result?.status}>
            <button type="button" data-severity={c.severity} title={$L.l1532} onclick={() => (c.severity = c.severity == "blocking" ? "warning" : "blocking")} />
            <div>
                {m(CheckSentence, { check: c, unit: units[c.column] })}
                {c.result ? <small data-result={c.result.status}>{c.result.detail}</small> : c.reason && <small>{c.reason}</small>}
            </div>
            {c.result?.status == "Failed" ? (
                <button type="button" class="vp:btn vp:btn-xs vp:btn-ghost" title={$L.l1617} onclick={() => openInvestigate(entity, c)}>
                    <i class="vp:i-[tabler--sparkles]" />
                </button>
            ) : (
                <span />
            )}
            <span data-result-badge={c.result?.status}>
                {c.result && ({ Success: "✓", Failed: "✕", Error: "!", Unsupported: "–", Skipped: "–" } as any)[c.result.status]}
            </span>
            <button type="button" data-remove title={$L.l079} onclick={() => (checks = checks.filter((x) => x !== c))}>
                <i class="vp:i-[tabler--x]" />
            </button>
        </li>
    );

    return {
        view: () => {
            const steps = [$L.l1703, $L.l1704, $L.l1705],
                tested = checks.filter((c) => c.result),
                failing = tested.filter((c) => c.result?.status == "Failed").length;
            return (
                <article class="ProfileAdd" data-checks-editor data-wizard>
                    <header>
                        <h3 class="vp:sh-text-gradient-linear vp:text-xl">{profileId ? $L.l1706 : $L.l1685}</h3>
                        {m(DialogControls, { dialog: attrs })}
                    </header>
                    <ol data-wizard-steps>
                        {steps.map((label, i) => (
                            <li data-state={step == i + 1 ? "current" : step > i + 1 ? "done" : undefined}>
                                <button type="button" disabled={loading} onclick={() => (step = i + 1)}>
                                    <i>{step > i + 1 ? "✓" : i + 1}</i>
                                    {label}
                                </button>
                            </li>
                        ))}
                    </ol>
                    <div data-checks-body>
                        {m(RepositoryProfile, { entity, profile: { alternate: true } })}
                        {error && (
                            <p data-checks-error role="alert">
                                <i class="vp:i-[tabler--alert-triangle]" />
                                {error}
                            </p>
                        )}

                        {/** 1. what the report is, and who reads it */}
                        {step == 1 && (
                            <div data-wizard-form>
                                <label>
                                    <span>{$L.l064}</span>
                                    <input class="vp:input vp:input-sm vp:w-full" value={name} oninput={(e: Event) => (name = (e.target as HTMLInputElement).value)} />
                                </label>
                                <label>
                                    <span>
                                        {$L.l1707} <small>{$L.l1708}</small>
                                    </span>
                                    <textarea
                                        class="vp:textarea vp:textarea-sm vp:w-full"
                                        rows={2}
                                        placeholder={$L.l1709}
                                        value={purpose}
                                        oninput={(e: Event) => (purpose = (e.target as HTMLTextAreaElement).value)}
                                    />
                                </label>
                                <div>
                                    <span>
                                        {$L.l1710} <small>{$L.l1711}</small>
                                    </span>
                                    <div data-chips>
                                        {AUDIENCES.map((a) => (
                                            <button type="button" aria-pressed={audience == a ? "true" : "false"} onclick={() => (audience = audience == a ? "" : a)}>
                                                {a}
                                            </button>
                                        ))}
                                    </div>
                                </div>
                            </div>
                        )}

                        {/** 2. per column: what to report, and the checks that matter */}
                        {step == 2 && (
                            <>
                                <div data-checks-bar>
                                    <span>
                                        {loading || suggesting ? (
                                            $L.l1522
                                        ) : (
                                            <>
                                                <b>
                                                    {$L.l1712.replace("%n%", String(plan.filter((c) => c.report).length))} · {$L.l1523.replace("%n%", String(checks.length))}
                                                </b>
                                                {tested.length > 0 && (
                                                    <small data-failing={failing ? "true" : undefined}>{failing ? $L.l1524.replace("%n%", String(failing)) : $L.l1525}</small>
                                                )}
                                            </>
                                        )}
                                    </span>
                                    <button type="button" class="vp:btn vp:btn-xs vp:btn-ghost" disabled={suggesting || loading} onclick={suggest}>
                                        <i class="vp:i-[tabler--sparkles]" />
                                        {$L.l1526}
                                    </button>
                                    <button type="button" class="vp:btn vp:btn-xs" disabled={testing || !checks.length} onclick={test}>
                                        <i class={testing ? "vp:loading vp:loading-spinner vp:loading-xs" : "vp:i-[tabler--player-play]"} />
                                        {$L.l1527}
                                    </button>
                                </div>
                                <ul data-wizard-columns>
                                    {plan.map((c) => {
                                        const its = checks.filter((x) => x.column == c.name);
                                        return (
                                            <li data-off={c.report ? undefined : "true"}>
                                                <div data-col-head>
                                                    <input type="checkbox" class="vp:checkbox vp:checkbox-xs" checked={c.report} onchange={() => (c.report = !c.report)} title={$L.l1713} />
                                                    <i class={KIND_ICON[c.kind] ?? "vp:i-[tabler--point]"} />
                                                    <b>{c.name}</b>
                                                    <small>
                                                        {c.kind}
                                                        {c.unit ? ` · ${c.unit}` : ""}
                                                    </small>
                                                    {c.report && (
                                                        <span data-col-opts>
                                                            {(c.kind == "category" || c.kind == "flag" || c.kind == "text" || c.kind == "location") && (
                                                                <label>
                                                                    <input type="checkbox" class="vp:checkbox vp:checkbox-xs" checked={c.distribution} onchange={() => (c.distribution = !c.distribution)} />
                                                                    {$L.l1714}
                                                                </label>
                                                            )}
                                                            {c.kind == "measure" && (
                                                                <label>
                                                                    <input type="checkbox" class="vp:checkbox vp:checkbox-xs" checked={c.shape} onchange={() => (c.shape = !c.shape)} />
                                                                    {$L.l1715}
                                                                </label>
                                                            )}
                                                            <label data-always>{$L.l1716}</label>
                                                        </span>
                                                    )}
                                                    <select
                                                        class="vp:select vp:select-xs vp:w-auto"
                                                        onchange={(e: Event) => {
                                                            const el = e.target as HTMLSelectElement;
                                                            addCheck(c, el.value);
                                                            el.value = "";
                                                        }}
                                                    >
                                                        <option value="">{$L.l1717}</option>
                                                        {KINDS.map(([k, label]) => (
                                                            <option value={k}>{label}</option>
                                                        ))}
                                                    </select>
                                                </div>
                                                {its.length > 0 && <ul data-checks-group-list>{its.map(CheckRow)}</ul>}
                                            </li>
                                        );
                                    })}
                                </ul>
                            </>
                        )}

                        {/** 3. when it runs, and how long reports are kept */}
                        {step == 3 && (
                            <div data-wizard-form>
                                <div>
                                    <span>{$L.l1518}</span>
                                    <div data-chips>
                                        {(["daily", "weekly", "monthly"] as const).map((v) => (
                                            <button type="button" aria-pressed={cadence == v ? "true" : "false"} onclick={() => (cadence = v)}>
                                                {{ daily: $L.l1519, weekly: $L.l1520, monthly: $L.l1521 }[v]}
                                            </button>
                                        ))}
                                    </div>
                                </div>
                                <div data-wizard-row>
                                    {cadence == "weekly" && (
                                        <label>
                                            <span>{$L.l1718}</span>
                                            <select class="vp:select vp:select-sm" onchange={(e: Event) => (weekday = Number((e.target as HTMLSelectElement).value))}>
                                                {[1, 2, 3, 4, 5, 6, 0].map((d) => (
                                                    <option value={d} selected={weekday == d}>
                                                        {new Date(2026, 10, 15 + d).toLocaleDateString(undefined, { weekday: "long" })}
                                                    </option>
                                                ))}
                                            </select>
                                        </label>
                                    )}
                                    <label>
                                        <span>{$L.l1719}</span>
                                        <input type="time" class="vp:input vp:input-sm vp:w-36" value={time} oninput={(e: Event) => (time = (e.target as HTMLInputElement).value || time)} />
                                    </label>
                                    <label>
                                        <span>{$L.l1720}</span>
                                        <input class="vp:input vp:input-sm" disabled value={Intl.DateTimeFormat().resolvedOptions().timeZone} />
                                    </label>
                                </div>
                                <div data-wizard-row>
                                    <label>
                                        <span>{$L.l1721}</span>
                                        <select class="vp:select vp:select-sm" onchange={(e: Event) => (summaryDays = Number((e.target as HTMLSelectElement).value))}>
                                            {[
                                                [180, $L.l1722],
                                                [395, $L.l1723],
                                                [730, $L.l1724],
                                                [2555, $L.l1725],
                                            ].map(([d, l]) => (
                                                <option value={d} selected={summaryDays == d}>
                                                    {l}
                                                </option>
                                            ))}
                                        </select>
                                    </label>
                                    <label>
                                        <span>{$L.l1726}</span>
                                        <select class="vp:select vp:select-sm" onchange={(e: Event) => (detailDays = Number((e.target as HTMLSelectElement).value))}>
                                            {[30, 90, 180].map((d) => (
                                                <option value={d} selected={detailDays == d}>
                                                    {$L.l1727.replace("%d%", String(d))}
                                                </option>
                                            ))}
                                        </select>
                                    </label>
                                </div>
                                <small data-wizard-note>{$L.l1728}</small>
                            </div>
                        )}
                    </div>
                    <footer>
                        {step == 3 ? (
                            <label data-run-after>
                                <input type="checkbox" class="vp:checkbox vp:checkbox-xs" checked={runAfter} onchange={() => (runAfter = !runAfter)} />
                                {$L.l1729}
                            </label>
                        ) : (
                            <span data-run-after />
                        )}
                        {step > 1 && (
                            <button type="button" class="vp:btn vp:btn-ghost" onclick={() => step--}>
                                {$L.l1730}
                            </button>
                        )}
                        {step < 3 ? (
                            <button type="button" class="vp:btn vp:btn-primary" disabled={loading || (step == 1 && !name.trim())} onclick={() => step++}>
                                {$L.l1731}
                            </button>
                        ) : (
                            <button type="button" class="vp:btn vp:btn-primary" disabled={saving} onclick={save}>
                                <i class={saving ? "vp:loading vp:loading-spinner vp:loading-xs" : "vp:i-[tabler--device-floppy]"} />
                                {profileId ? $L.l1732 : $L.l1685}
                            </button>
                        )}
                    </footer>
                </article>
            );
        },
    };
};
