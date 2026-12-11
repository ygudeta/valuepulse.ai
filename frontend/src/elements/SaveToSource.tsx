import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { $A } from "@core/associatives";
import { DialogControls } from "@elements/DialogControls";

/**
 * Writing back to a source system, in one look for Explorer ("Save to source": the query and the grid's steps as a new
 * view or table) and DecisionIQ ("Publish plan": a run's plan as rows of a plan table). Both show where it goes (the
 * connection, a schema picker and the name), what it creates, and the exact statement before anything runs.
 */

const PLATFORM: Record<string, { label: string; image: string }> = {
    postgresql: { label: "PostgreSQL", image: "/images/platforms/pgsql_db.png" },
    mysql: { label: "MySQL", image: "/images/platforms/mysql_db.png" },
    mssql: { label: "SQL Server", image: "/images/platforms/mssql_db.png" },
    oracledb: { label: "Oracle", image: "/images/platforms/oracle_db.png" },
    databricks: { label: "Databricks", image: "/images/platforms/databricks.png" },
    snowflake: { label: "Snowflake", image: "/images/platforms/snowflake.png" },
    bigquery: { label: "BigQuery", image: "/images/platforms/google_bigquery.png" },
    engine_trino: { label: "Trino · Iceberg", image: "/images/platforms/engine_trino.svg" },
    engine_spark: { label: "Apache Spark · Iceberg", image: "/images/platforms/engine_spark.svg" },
    engine_duckdb: { label: "DuckDB · Iceberg", image: "/images/platforms/engine_duckdb.svg" },
};
const platformOf = (p?: string) => PLATFORM[(p ?? "").toLowerCase()] ?? { label: p ?? "", image: "" };

const post = async <T,>(path: string, body: object): Promise<T> => {
    const res = await fetch(`${$V.api.endpoints.root}${path}`, {
        method: "POST",
        credentials: "include",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify(body),
    });
    const out = await res.json().catch(() => null);
    if (!res.ok) throw new Error(out?.message ?? res.statusText);
    return out as T;
};

/** schema + name, split from a 1–3 part target (catalog.schema.name keeps the catalog with the schema) */
const split = (target: string) => {
    const parts = target.split(".");
    return { schema: parts.slice(0, -1).join("."), name: parts.at(-1) ?? "" };
};
const NAME = /^[A-Za-z_][A-Za-z0-9_]{0,127}$/;

/** Destination: the connection, a schema picker, the name and the full name it will have. */
const destination = (
    st: {
        connection?: string;
        platform?: string;
        schemas: Array<string>;
        schema: string;
        name: string;
        exists?: boolean;
        existsNote: string;
    },
    onchange: () => void,
) => {
    // the catalog lists bare schemas; a DB.SCHEMA (catalog.schema) target keeps its prefix on the others too
    const p = platformOf(st.platform),
        prefix = st.schema.includes(".") ? st.schema.slice(0, st.schema.lastIndexOf(".") + 1) : "",
        listed = st.schemas.map((x) => (prefix && !x.includes(".") ? prefix + x : x)),
        schemas = st.schema && !listed.includes(st.schema) ? [st.schema, ...listed] : listed;
    return (
        <div data-destination>
            <div data-connection>
                {p.image ? <img src={p.image} alt="" /> : <i class="vp:i-[hugeicons--database-01]" />}
                <span>
                    <b>{st.connection || "…"}</b>
                    <small>{p.label}</small>
                </span>
            </div>
            <div data-target-fields>
                <label>
                    <small>{$L.l4108}</small>
                    {schemas.length > 0 ? (
                        [
                            <select
                                key={schemas.join("|")}
                                class="vp:select vp:select-sm"
                                value={st.schema}
                                onchange={(e: Event) => (
                                    (st.schema = (e.target as HTMLSelectElement).value),
                                    onchange()
                                )}
                            >
                                {schemas.map((s) => (
                                    <option value={s} selected={s == st.schema}>
                                        {s}
                                    </option>
                                ))}
                            </select>,
                        ]
                    ) : (
                        <input
                            class="vp:input vp:input-sm"
                            value={st.schema}
                            oninput={(e: Event) => ((st.schema = (e.target as HTMLInputElement).value), onchange())}
                        />
                    )}
                </label>
                <span data-dot>.</span>
                <label data-name>
                    <small>{$L.l4109}</small>
                    <input
                        class={`vp:input vp:input-sm ${st.name && !NAME.test(st.name) ? "vp:input-error" : ""}`}
                        value={st.name}
                        spellcheck={false}
                        oninput={(e: Event) => (
                            (st.name = (e.target as HTMLInputElement).value.replace(/\s+/g, "_")),
                            onchange()
                        )}
                    />
                </label>
            </div>
            <p data-fullname>
                <code>{[st.schema, st.name].filter(Boolean).join(".")}</code>
                {st.name && !NAME.test(st.name) ? (
                    <span data-badge="error">{$L.l4110}</span>
                ) : st.exists ? (
                    <span data-badge="warn">{st.existsNote}</span>
                ) : (
                    <span data-badge="new">{$L.l4111}</span>
                )}
            </p>
        </div>
    );
};

const statementBlock = (sql: string, loading: boolean, note?: string) => (
    <details data-statement>
        <summary>
            <i class="vp:i-[hugeicons--source-code]" />
            {$L.l4112}
            {loading && <i class={$A.icons.ui.spinnerRing} />}
            {note && <small>{note}</small>}
        </summary>
        <pre>
            <code>{sql || "…"}</code>
        </pre>
        <button
            type="button"
            class="vp:btn vp:btn-ghost vp:btn-xs"
            onclick={() => sql && navigator.clipboard?.writeText(sql)}
        >
            <i class={$A.icons.ui.copy ?? "vp:i-[hugeicons--copy-01]"} />
            {$L.l4113}
        </button>
    </details>
);

// ---------------------------------------------------------------------------------------------------------- Explorer

type SaveAttrs = VPTypeApp.DialogAttributes & {
    repositoryId: string;
    sourceSql: string;
    transform: string;
    summary: string;
    path: string;
};
type SavePreview = {
    statement: string;
    target: string;
    platform?: string;
    connection?: string;
    schemas?: Array<string>;
    exists?: boolean;
};

/** Explorer: the query and the grid's steps saved in the table's own database as a view (the logic) or a table (the rows). */
export const SaveToSource: m.ClosureComponent<SaveAttrs> = ({ attrs }) => {
    const dialog = attrs as Required<VPTypeApp.DialogAttributes>;
    dialog._screen.size = "medium";
    const parts = attrs.path.split("."),
        base = (parts.at(-1) || "result").replace(/\W/g, "_").toLowerCase();
    const st = {
        kind: "view" as "view" | "table",
        connection: "",
        platform: "",
        schemas: [] as Array<string>,
        schema: parts.slice(0, -1).join("."),
        name: `${base}_saved`,
        exists: false,
        existsNote: $L.l4114,
        statement: "",
        loading: false,
        saving: false,
        error: "",
        done: null as null | { kind: string; target: string },
    };
    let timer: any = 0,
        seq = 0;
    const target = () => [st.schema, st.name].filter(Boolean).join(".");
    const preview = () => {
        clearTimeout(timer);
        if (!NAME.test(st.name)) return;
        st.loading = true;
        timer = setTimeout(() => {
            const n = ++seq;
            post<SavePreview>(`/repository/${encodeURIComponent(attrs.repositoryId)}/writeback?preview=true`, {
                sourceSql: attrs.sourceSql,
                transform: attrs.transform,
                target: target(),
                kind: st.kind,
            })
                .then((p) => {
                    if (n != seq) return;
                    st.statement = p.statement;
                    st.connection = p.connection ?? "";
                    st.platform = p.platform ?? "";
                    st.schemas = p.schemas ?? [];
                    st.exists = !!p.exists;
                    st.error = "";
                })
                .catch((e) => n == seq && ((st.error = e.message), (st.statement = "")))
                .finally(() => n == seq && ((st.loading = false), m.redraw()));
        }, 250);
    };
    const save = () => {
        st.saving = true;
        st.error = "";
        post<{ kind: string; target: string }>(`/repository/${encodeURIComponent(attrs.repositoryId)}/writeback`, {
            sourceSql: attrs.sourceSql,
            transform: attrs.transform,
            target: target(),
            kind: st.kind,
        })
            .then((r) => {
                st.done = r;
                $U.toast.open({ type: "success", message: `${$L.l2516} ${r.kind} ${r.target}` });
            })
            .catch((e) => (st.error = e.message))
            .finally(() => ((st.saving = false), m.redraw()));
    };
    preview();
    const kinds: Array<["view" | "table", string, string, string]> = [
        ["view", "vp:i-[hugeicons--view]", $L.l2513, $L.l4115],
        ["table", "vp:i-[hugeicons--table-02]", $L.l2514, $L.l4116],
    ];
    return {
        view: () => (
            <article class="SaveToSource">
                <header data-hero>
                    <span data-hero-icon>
                        <i class="vp:i-[hugeicons--database-export]" />
                    </span>
                    <div data-hero-text>
                        <h3>{$L.l2510}</h3>
                        <p>{$L.l4117}</p>
                        {attrs.summary && (
                            <p data-steps>
                                <i class="vp:i-[hugeicons--filter]" />
                                {attrs.summary}
                            </p>
                        )}
                    </div>
                    {m(DialogControls, { dialog: attrs })}
                </header>
                {st.done ? (
                    <div data-done>
                        <i class="vp:i-[hugeicons--checkmark-circle-02]" />
                        <b>{$L.l4118.replace("%k%", st.done.kind)}</b>
                        <code>{st.done.target}</code>
                        <small>{$L.l4119}</small>
                        <button
                            type="button"
                            class="vp:btn vp:btn-primary vp:btn-sm"
                            onclick={() => $U.dialog.close(attrs)}
                        >
                            {$L.l4120}
                        </button>
                    </div>
                ) : (
                    [
                        <section data-step>
                            <h4>
                                <span>1</span>
                                {$L.l4121}
                            </h4>
                            <div data-kinds role="radiogroup">
                                {kinds.map(([k, icon, label, help]) => (
                                    <button
                                        type="button"
                                        data-kind
                                        aria-checked={String(st.kind == k)}
                                        onclick={() => ((st.kind = k), preview())}
                                    >
                                        <i class={icon} />
                                        <span>
                                            <b>{label}</b>
                                            <small>{help}</small>
                                        </span>
                                        <i data-check class="vp:i-[hugeicons--checkmark-circle-02]" />
                                    </button>
                                ))}
                            </div>
                        </section>,
                        <section data-step>
                            <h4>
                                <span>2</span>
                                {$L.l4122}
                            </h4>
                            {destination(st, preview)}
                        </section>,
                        statementBlock(st.statement, st.loading),
                        st.error && <div class="vp:alert vp:text-sm vp:alert-error">{st.error}</div>,
                        <footer data-actions>
                            <small>
                                <i class="vp:i-[hugeicons--shield-01]" />
                                {$L.l4123}
                            </small>
                            <button
                                type="button"
                                class="vp:btn vp:ml-auto vp:btn-sm"
                                onclick={() => $U.dialog.close(attrs)}
                            >
                                {$L.l3870}
                            </button>
                            <button
                                type="button"
                                class="vp:btn vp:btn-primary vp:btn-sm"
                                disabled={st.saving || !NAME.test(st.name) || st.exists || !st.statement}
                                onclick={save}
                            >
                                <i class={st.saving ? $A.icons.ui.spinnerRing : "vp:i-[hugeicons--database-export]"} />
                                {st.kind == "view" ? $L.l4124 : $L.l4125}
                            </button>
                        </footer>,
                    ]
                )}
            </article>
        ),
    };
};

// ---------------------------------------------------------------------------------------------------------- DecisionIQ

type PublishAttrs = VPTypeApp.DialogAttributes & {
    productId: string | number;
    runKey: string;
    scenario: string;
    onPublished?: () => void;
};
type Publication = {
    table: string;
    target: string;
    connection: string;
    platform: string;
    rows: number;
    at: string;
    by?: string;
    via?: string;
    fileId?: string;
};
type Destination = { id: string; kind: "pushdown" | "engine" | "workiq"; label: string; detail: string; type: string };
type PublishPreview = {
    connection: string;
    platform: string;
    sourceTable?: string;
    schemas: Array<string>;
    tables: Array<{ key: string; title: string; rows: number; defaultTarget: string }>;
    table: string;
    target: string;
    exists: boolean;
    rows: number;
    columns: Array<{ name: string; label: string; type: string; sqlType: string; meta: boolean }>;
    statement: string;
    batches: number;
    published: Array<Publication>;
    destinations: Array<Destination>;
    via: string;
    replaces: boolean;
};

const ENGINE_IMAGE: Record<string, string> = {
    trino: "/images/platforms/engine_trino.svg",
    spark: "/images/platforms/engine_spark.svg",
    duckdb: "/images/platforms/engine_duckdb.svg",
};
const destinationIcon = (d: Destination) =>
    d.kind == "workiq" ? (
        <i data-xlsx class="vp:i-[hugeicons--xls-02]" />
    ) : d.kind == "engine" ? (
        <img src={ENGINE_IMAGE[d.type] ?? ""} alt="" />
    ) : platformOf(d.type).image ? (
        <img src={platformOf(d.type).image} alt="" />
    ) : (
        <i class="vp:i-[hugeicons--database-01]" />
    );

/**
 * DecisionIQ: a run's plan written back to the source (compute pushdown: the source's own SQL), through a composable
 * engine to the Iceberg catalog (Trino, Spark, DuckDB), or saved as an Excel workbook in WorkIQ.
 */
export const PublishPlan: m.ClosureComponent<PublishAttrs> = ({ attrs }) => {
    const dialog = attrs as Required<VPTypeApp.DialogAttributes>;
    dialog._screen.size = "large";
    const st = {
        via: "pushdown",
        table: "",
        sheets: [] as Array<string>,
        connection: "",
        platform: "",
        schemas: [] as Array<string>,
        schema: "",
        name: "",
        exists: false,
        existsNote: $L.l4126,
        loading: true,
        saving: false,
        error: "",
        data: null as PublishPreview | null,
        done: null as Publication | null,
    };
    let timer: any = 0,
        seq = 0;
    const base = `/products/${attrs.productId}/decisioniq/runs/${encodeURIComponent(attrs.runKey)}/publish`;
    const target = () => [st.schema, st.name].filter(Boolean).join(".");
    const workiq = () => st.via == "workiq";
    /** fresh = take the default target of the destination / table */
    const preview = (fresh = false) => {
        clearTimeout(timer);
        if (!fresh && !workiq() && !NAME.test(st.name)) return;
        st.loading = true;
        timer = setTimeout(
            () => {
                const n = ++seq;
                post<PublishPreview>(`${base}/preview`, {
                    table: st.table,
                    target: fresh || workiq() ? null : target(),
                    via: st.via,
                    tables: st.sheets,
                })
                    .then((p) => {
                        if (n != seq) return;
                        st.data = p;
                        st.table = p.table;
                        st.connection = p.connection;
                        st.platform = p.platform;
                        st.schemas = p.schemas;
                        st.exists = p.exists;
                        if (fresh && !workiq()) Object.assign(st, split(p.target));
                        if (!st.sheets.length) st.sheets = p.tables.map((t) => t.key);
                        st.error = "";
                    })
                    .catch((e) => n == seq && (st.error = e.message))
                    .finally(() => n == seq && ((st.loading = false), m.redraw()));
            },
            fresh ? 0 : 250,
        );
    };
    const chooseVia = (id: string) => {
        if (st.via == id) return;
        st.via = id;
        st.error = "";
        preview(true);
    };
    const chooseTable = (key: string) => {
        if (workiq()) {
            st.sheets = st.sheets.includes(key) ? st.sheets.filter((k) => k != key) : [...st.sheets, key];
            return preview();
        }
        st.table = key;
        preview(true);
    };
    const publish = () => {
        st.saving = true;
        st.error = "";
        post<Publication>(base, { table: st.table, target: workiq() ? null : target(), via: st.via, tables: st.sheets })
            .then((r) => {
                st.done = r;
                attrs.onPublished?.();
            })
            .catch((e) => (st.error = e.message))
            .finally(() => ((st.saving = false), m.redraw()));
    };
    preview(true);
    return {
        view: () => {
            const d = st.data,
                cols = d?.columns ?? [],
                dest = d?.destinations.find((x) => x.id == st.via),
                rows = workiq()
                    ? (d?.tables.filter((t) => st.sheets.includes(t.key)).reduce((a, t) => a + t.rows, 0) ?? 0)
                    : (d?.tables.find((t) => t.key == st.table)?.rows ?? d?.rows ?? 0);
            return (
                <article class="SaveToSource">
                    <header data-hero>
                        <span data-hero-icon data-tone="plan">
                            <i class="vp:i-[hugeicons--upload-square-02]" />
                        </span>
                        <div data-hero-text>
                            <h3>{$L.l4127}</h3>
                            <p>{$L.l4128.replace("%s%", attrs.scenario)}</p>
                        </div>
                        {m(DialogControls, { dialog: attrs })}
                    </header>
                    {st.done ? (
                        <div data-done>
                            <i class="vp:i-[hugeicons--checkmark-circle-02]" />
                            <b>
                                {(st.done.via == "workiq" ? $L.l4154 : $L.l4129).replace(
                                    "%n%",
                                    st.done.rows.toLocaleString(),
                                )}
                            </b>
                            <code>{st.done.target}</code>
                            <small>
                                {st.done.via == "workiq" ? $L.l4155 : $L.l4130.replace("%c%", st.done.connection)}
                            </small>
                            <div data-done-actions>
                                {st.done.fileId && (
                                    <a
                                        class="vp:btn vp:btn-sm"
                                        href={$V.routes.list.workiqfile.replace(":id", st.done.fileId)}
                                        onclick={() => $U.dialog.close(attrs)}
                                    >
                                        <i class="vp:i-[hugeicons--xls-02]" />
                                        {$L.l4156}
                                    </a>
                                )}
                                <button
                                    type="button"
                                    class="vp:btn vp:btn-primary vp:btn-sm"
                                    onclick={() => $U.dialog.close(attrs)}
                                >
                                    {$L.l4120}
                                </button>
                            </div>
                        </div>
                    ) : !d && st.loading ? (
                        <p class="vp:h-48 vp:skeleton vp:rounded-box" />
                    ) : !d ? (
                        <div class="vp:alert vp:text-sm vp:alert-error">{st.error || $L.l104}</div>
                    ) : (
                        [
                            <section data-step>
                                <h4>
                                    <span>1</span>
                                    {$L.l4147}
                                </h4>
                                <div data-vias role="radiogroup">
                                    {d.destinations.map((x) => (
                                        <button
                                            type="button"
                                            data-via={x.kind}
                                            aria-checked={String(st.via == x.id)}
                                            title={x.detail}
                                            onclick={() => chooseVia(x.id)}
                                        >
                                            <span data-via-icon>{destinationIcon(x)}</span>
                                            <span>
                                                <b>{x.label}</b>
                                                <small>
                                                    {x.kind == "pushdown"
                                                        ? $L.l4148
                                                        : x.kind == "engine"
                                                          ? $L.l4149
                                                          : $L.l4150}
                                                </small>
                                            </span>
                                        </button>
                                    ))}
                                </div>
                                {dest && <p data-via-detail>{dest.detail}</p>}
                            </section>,
                            <section data-step>
                                <h4>
                                    <span>2</span>
                                    {workiq() ? $L.l4151 : $L.l4131}
                                </h4>
                                <div data-kinds data-tables role={workiq() ? "group" : "radiogroup"}>
                                    {d.tables.map((t) => (
                                        <button
                                            type="button"
                                            data-kind
                                            aria-checked={String(
                                                workiq() ? st.sheets.includes(t.key) : st.table == t.key,
                                            )}
                                            onclick={() => chooseTable(t.key)}
                                        >
                                            <i class="vp:i-[hugeicons--table-02]" />
                                            <span>
                                                <b>{t.title}</b>
                                                <small>{$L.l4132.replace("%n%", t.rows.toLocaleString())}</small>
                                            </span>
                                            <i data-check class="vp:i-[hugeicons--checkmark-circle-02]" />
                                        </button>
                                    ))}
                                </div>
                            </section>,
                            workiq() ? (
                                <section data-step>
                                    <h4>
                                        <span>3</span>
                                        {$L.l4122}
                                    </h4>
                                    <div data-destination>
                                        <div data-connection>
                                            <i data-xlsx class="vp:i-[hugeicons--xls-02]" />
                                            <span>
                                                <b>{d.target}</b>
                                                <small>{$L.l4152.replace("%n%", String(st.sheets.length + 1))}</small>
                                            </span>
                                        </div>
                                    </div>
                                </section>
                            ) : (
                                [
                                    <section data-step>
                                        <h4>
                                            <span>3</span>
                                            {$L.l4122}
                                        </h4>
                                        {destination(st, preview)}
                                    </section>,
                                    <section data-step>
                                        <h4>
                                            <span>4</span>
                                            {$L.l4133}
                                        </h4>
                                        <div data-columns>
                                            {cols.map((c) => (
                                                <span data-col data-meta={c.meta} title={`${c.label} · ${c.sqlType}`}>
                                                    {c.name}
                                                    <small>{c.sqlType.replace(/\(.*\)/, "").toLowerCase()}</small>
                                                </span>
                                            ))}
                                        </div>
                                        <ul data-facts>
                                            <li>
                                                <i class="vp:i-[hugeicons--add-circle]" />
                                                {st.exists ? $L.l4134 : $L.l4135}
                                            </li>
                                            <li>
                                                <i class="vp:i-[hugeicons--refresh]" />
                                                {d.replaces ? $L.l4136 : $L.l4153}
                                            </li>
                                            <li>
                                                <i class="vp:i-[hugeicons--clock-01]" />
                                                {$L.l4137}
                                            </li>
                                        </ul>
                                    </section>,
                                ]
                            ),
                            d.published.length > 0 && (
                                <div data-history>
                                    <small>{$L.l4138}</small>
                                    {d.published.map((p) => (
                                        <p>
                                            <code>{p.target}</code>
                                            <span>
                                                {p.connection} · {p.rows.toLocaleString()} {$L.l4139} ·{" "}
                                                {new Date(p.at).toLocaleString()} {p.by ? `· ${p.by}` : ""}
                                            </span>
                                        </p>
                                    ))}
                                </div>
                            ),
                            !workiq() &&
                                statementBlock(
                                    d.statement,
                                    st.loading,
                                    d.batches > 1 ? $L.l4140.replace("%n%", String(d.batches)) : undefined,
                                ),
                            st.error && <div class="vp:alert vp:text-sm vp:alert-error">{st.error}</div>,
                            <footer data-actions>
                                <small>
                                    <i class="vp:i-[hugeicons--shield-01]" />
                                    {workiq() ? $L.l4157 : $L.l4141}
                                </small>
                                <button
                                    type="button"
                                    class="vp:btn vp:ml-auto vp:btn-sm"
                                    onclick={() => $U.dialog.close(attrs)}
                                >
                                    {$L.l3870}
                                </button>
                                <button
                                    type="button"
                                    class="vp:btn vp:btn-primary vp:btn-sm"
                                    disabled={
                                        st.saving ||
                                        st.loading ||
                                        (workiq() ? st.sheets.length == 0 : !NAME.test(st.name))
                                    }
                                    onclick={publish}
                                >
                                    <i
                                        class={
                                            st.saving
                                                ? $A.icons.ui.spinnerRing
                                                : workiq()
                                                  ? "vp:i-[hugeicons--xls-02]"
                                                  : "vp:i-[hugeicons--upload-square-02]"
                                        }
                                    />
                                    {(workiq() ? $L.l4158 : $L.l4142).replace("%n%", rows.toLocaleString())}
                                </button>
                            </footer>,
                        ]
                    )}
                </article>
            );
        },
    };
};
