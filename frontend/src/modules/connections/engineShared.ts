import { $V } from "@core/values";
import { $U } from "@core/utilities";
import { $L } from "@core/locales";

/** Composable engines: shared types, labels, logos and API calls (list, details drawer, upsert dialog). */
export type EngineType = "trino" | "spark" | "duckdb";
export type EngineCatalog = {
    name: string;
    connectionId: number;
    connection?: string;
    platform?: string;
    kind?: string;
    warehouse: string;
    uri?: string;
    customUri?: boolean;
    project?: string;
};
export type EngineCatalogTest = { name: string; ok: boolean; stage: string; tables: Array<string>; sample?: string; rows?: number; ms: number; error?: string };
export type EngineTest = { at: string; ok: boolean; engine?: string; catalogs: Array<EngineCatalogTest> };
export type Engine = {
    key: string;
    name: string;
    type: EngineType;
    endpoint: string;
    username?: string;
    hasPassword?: boolean;
    description?: string;
    catalogs: Array<EngineCatalog>;
    lastTest?: EngineTest;
    updatedAt?: string;
};

export const ENGINE_TYPES: Array<{ id: EngineType; label: string; endpoint: string; image: string; help: () => string }> = [
    { id: "trino", label: "Trino", endpoint: "http://localhost:8088", image: "/images/platforms/engine_trino.svg", help: () => $L.l3859 },
    { id: "duckdb", label: "DuckDB", endpoint: "http://localhost:8001", image: "/images/platforms/engine_duckdb.svg", help: () => $L.l3858 },
    { id: "spark", label: "Apache Spark", endpoint: "sc://vp-spark:15002", image: "/images/platforms/engine_spark.svg", help: () => $L.l3860 },
];
export const engineType = (t?: string) => ENGINE_TYPES.find((x) => x.id == t);

/** Catalog platforms: logo, catalog product name, and what the Iceberg REST "warehouse" parameter is there (field label + hint). */
export const CATALOG_PLATFORMS: Record<string, { label: string; kind: string; image: string; field: string; warehouse: string; placeholder: string }> = {
    databricks: { label: "Databricks", kind: "Unity Catalog", image: "/images/platforms/databricks.png", field: $L.l5695, warehouse: $L.l3890, placeholder: "decisioniq" },
    snowflake: { label: "Snowflake", kind: "Snowflake Horizon", image: "/images/platforms/snowflake.png", field: $L.l5696, warehouse: $L.l3891, placeholder: "VALUEPULSE_DEV" },
    bigquery: { label: "BigQuery", kind: "BigLake metastore", image: "/images/platforms/google_bigquery.png", field: $L.l5697, warehouse: $L.l3892, placeholder: "bl://projects/<project>/catalogs/<catalog>" },
};
export const KIND_PLATFORM: Record<string, string> = { unity: "databricks", "snowflake-horizon": "snowflake", biglake: "bigquery" };

/** One status for the list and drawer, from the last test. */
export const engineStatus = (e: Engine): { tone: "ok" | "partial" | "error" | "idle"; label: string } => {
    const t = e.lastTest;
    if (!e.catalogs.length) return { tone: "idle", label: $L.l3893 };
    if (!t) return { tone: "idle", label: $L.l3894 };
    const tones = t.catalogs.map(catalogTone),
        counted = tones.filter((x) => x != "empty"),
        read = counted.filter((x) => x == "ok").length;
    if (counted.length == 0) return { tone: "ok", label: $L.l3933 };
    if (read == counted.length) return { tone: "ok", label: $L.l3895 };
    if (read > 0) return { tone: "partial", label: $L.l3896.replace("%n%", String(read)).replace("%of%", String(counted.length)) };
    if (counted.some((x) => x == "partial")) return { tone: "partial", label: $L.l3897 };
    return { tone: "error", label: $L.l3898 };
};

/** Per-catalog tone from a test result: read data / listed only / reachable but empty / failed / not tested. */
export const catalogTone = (r?: EngineCatalogTest): "ok" | "partial" | "empty" | "error" | "idle" =>
    !r ? "idle" : r.ok && r.stage == "read" ? "ok" : r.ok && r.tables.length == 0 ? "empty" : r.tables.length ? "partial" : "error";

export const shortTime = (iso?: string) =>
    iso ? new Date(iso).toLocaleString(undefined, { month: "short", day: "numeric", hour: "2-digit", minute: "2-digit" }) : "";

const ep = () => $V.api.endpoints.engines;
const unwrap = <T,>(r: any) => (r?.data ?? r) as T;
export const engineApi = {
    list: () => $U.http.query({ url: ep().collection, method: "GET", background: true }).then(unwrap<Array<Engine>>),
    save: (body: object, key?: string) =>
        (key
            ? $U.http.query({ url: ep().document, method: "PUT", params: { key }, body, background: true })
            : $U.http.query({ url: ep().collection, method: "POST", body, background: true })
        ).then(unwrap<Engine>),
    /** All catalogs, or one (its result is merged into the engine's last test). */
    test: (key: string, catalog?: string) =>
        $U.http.query({ url: ep().test + (catalog ? `?catalog=${encodeURIComponent(catalog)}` : ""), method: "POST", params: { key }, background: true }).then(unwrap<EngineTest>),
    remove: (key: string) => $U.http.query({ url: ep().document, method: "DELETE", params: { key }, background: true }),
};
