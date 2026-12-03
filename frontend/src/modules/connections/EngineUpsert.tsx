import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { $A } from "@core/associatives";
import { EntityAvatar } from "@elements/EntityAvatar";
import { DialogControls } from "@elements/DialogControls";
import { CATALOG_PLATFORMS, ENGINE_TYPES, engineApi, engineType } from "@modules/connections/engineShared";
import type { Engine, EngineCatalog, EngineType } from "@modules/connections/engineShared";

interface EngineUpsert extends VPTypeApp.DialogAttributes {
    entity?: Engine;
    callback?: (saved: Engine) => void;
}

type ConnectionLight = { id: string; name: string; platform?: { key?: string; label?: string; image?: string }; scope?: string };

/** Add or edit a composable engine: pick the engine, where it runs, and the Iceberg REST catalogs it reads. */
export const EngineUpsert: m.ClosureComponent<EngineUpsert> = ({ attrs }) => {
    const { entity, callback } = attrs,
        dialog = attrs as Required<VPTypeApp.DialogAttributes>,
        draft = {
            name: entity?.name ?? "",
            type: (entity?.type ?? "trino") as EngineType,
            endpoint: entity?.endpoint ?? ENGINE_TYPES[0].endpoint,
            username: entity?.username ?? "valuepulse",
            password: "",
            description: entity?.description ?? "",
            catalogs: (entity?.catalogs ?? []).map((c) => ({ ...c, uri: c.customUri ? c.uri : "" })) as Array<EngineCatalog>,
        };
    let connections: Array<ConnectionLight> | null = null,
        saving = false,
        error = "";
    dialog._screen.size = "large";
    $U.http
        .query<any>({ url: $V.api.endpoints.connections.collection, method: "GET", params: { limit: 200 }, background: true })
        .then((r: any) => (connections = ((r?.data ?? r) as Array<ConnectionLight>).filter((c) => !!CATALOG_PLATFORMS[c.platform?.key ?? ""])))
        .catch(() => (connections = []))
        .finally(m.redraw);

    const platformOf = (c: EngineCatalog) => connections?.find((x) => +x.id == +c.connectionId)?.platform?.key ?? c.platform ?? "",
        slug = (s: string) =>
            s
                .toLowerCase()
                .replace(/[^a-z0-9]+/g, "_")
                .replace(/^_+|_+$/g, "")
                .replace(/^([0-9])/, "c_$1")
                .slice(0, 40),
        /** What picking a connection fills in: the warehouse is the connection's own scope (Databricks catalog,
         * Snowflake database; BigLake needs its catalog, so only the project part), the engine name follows it. */
        defaultsFor = (conn?: ConnectionLight) => {
            const p = conn?.platform?.key ?? "",
                scope = conn?.scope ?? "",
                warehouse = p == "bigquery" ? (scope ? `bl://projects/${scope}/catalogs/` : "") : scope,
                name = slug(`${p == "databricks" ? "dbx" : p == "snowflake" ? "sf" : "bq"}_${(p != "bigquery" && scope) || (conn?.name.split("·").pop() ?? "")}`);
            return { warehouse, name };
        },
        pickConnection = (c: EngineCatalog, id: number) => {
            const before = defaultsFor(connections?.find((x) => +x.id == +c.connectionId)),
                conn = connections?.find((x) => +x.id == id),
                next = defaultsFor(conn);
            c.connectionId = id;
            c.platform = conn?.platform?.key ?? "";
            // fill what's empty or still the previous connection's default; keep what was typed
            if (!c.name || c.name == before.name) c.name = next.name;
            if (!c.warehouse || c.warehouse == before.warehouse) c.warehouse = next.warehouse;
        },
        save = () => {
            error = "";
            if (!draft.name.trim()) return (error = $L.l3899);
            saving = true;
            engineApi
                .save(
                    {
                        name: draft.name,
                        type: draft.type,
                        endpoint: draft.endpoint,
                        username: draft.type == "trino" ? draft.username : null,
                        password: draft.password ? draft.password : null,
                        description: draft.description,
                        catalogs: draft.catalogs.map(({ name, connectionId, warehouse, uri, project }) => ({ name, connectionId: +connectionId, warehouse, uri: uri || null, project: project || null })),
                    },
                    entity?.key,
                )
                .then((saved) => {
                    $U.toast.open({ type: "success", message: $L.l3900 });
                    callback?.(saved);
                    $U.dialog.close(attrs);
                })
                .catch((e: any) => (error = e?.response?.message || $L.l104))
                .finally(() => {
                    saving = false;
                    m.redraw();
                });
        };

    return {
        view: () => {
            const t = engineType(draft.type)!;
            return (
                <article class="EngineUpsert">
                    <header>
                        <div>
                            <h3 class="vp:sh-text-gradient-linear vp:text-xl">{entity ? $L.l3901 : $L.l3877}</h3>
                            {entity?.name && <p class="vp:text-xs vp:opacity-80">{entity.name}</p>}
                        </div>
                        {m(DialogControls, { dialog: attrs })}
                    </header>
                    <form
                        onsubmit={(e: Event) => {
                            e.preventDefault();
                            save();
                        }}
                    >
                        <fieldset disabled={saving}>
                            {/** Engine */}
                            <section data-step>
                                <h4>
                                    <span>1</span>
                                    {$L.l3902}
                                </h4>
                                <div data-engine-types role="radiogroup">
                                    {ENGINE_TYPES.map((x) => (
                                        <button
                                            type="button"
                                            role="radio"
                                            aria-checked={String(draft.type == x.id)}
                                            onclick={() => {
                                                if (ENGINE_TYPES.some((y) => y.endpoint == draft.endpoint) || !draft.endpoint) draft.endpoint = x.endpoint;
                                                draft.type = x.id;
                                            }}
                                        >
                                            {m(EntityAvatar, { src: x.image })}
                                            <span>
                                                <b>{x.label}</b>
                                                <small>{x.id == "duckdb" ? $L.l3903 : x.id == "trino" ? $L.l3904 : $L.l3905}</small>
                                            </span>
                                        </button>
                                    ))}
                                </div>
                                <p data-help>
                                    <i class="vp:i-[hugeicons--information-circle]" />
                                    {t.help()}
                                </p>
                            </section>
                            {/** Where it runs */}
                            <section data-step>
                                <h4>
                                    <span>2</span>
                                    {$L.l3906}
                                </h4>
                                <div data-fields>
                                    <label>
                                        <span>{$L.l3852}</span>
                                        <input
                                            class="vp:input vp:w-full"
                                            required
                                            maxlength={80}
                                            placeholder={`${t.label} · ${$L.l3907}`}
                                            value={draft.name}
                                            oninput={(e: Event) => (draft.name = (e.target as HTMLInputElement).value)}
                                        />
                                    </label>
                                    <label>
                                        <span>{$L.l3854}</span>
                                        <input
                                            class="vp:input vp:w-full"
                                            required
                                            value={draft.endpoint}
                                            oninput={(e: Event) => (draft.endpoint = (e.target as HTMLInputElement).value)}
                                        />
                                    </label>
                                    {draft.type == "trino" && (
                                        <label>
                                            <span>{$L.l3855}</span>
                                            <input class="vp:input vp:w-full" value={draft.username} oninput={(e: Event) => (draft.username = (e.target as HTMLInputElement).value)} />
                                        </label>
                                    )}
                                    {draft.type == "trino" && (
                                        <label>
                                            <span>{$L.l3856}</span>
                                            <input
                                                class="vp:input vp:w-full"
                                                type="password"
                                                autocomplete="new-password"
                                                placeholder={entity?.hasPassword ? $L.l3857 : draft.type == "trino" ? $L.l3908 : ""}
                                                oninput={(e: Event) => (draft.password = (e.target as HTMLInputElement).value)}
                                            />
                                        </label>
                                    )}
                                    <label data-wide>
                                        <span>{$L.l3909}</span>
                                        <input class="vp:input vp:w-full" maxlength={200} value={draft.description} oninput={(e: Event) => (draft.description = (e.target as HTMLInputElement).value)} />
                                    </label>
                                </div>
                            </section>
                            {/** Catalogs */}
                            <section data-step>
                                <h4>
                                    <span>3</span>
                                    {$L.l3861}
                                </h4>
                                <p data-help>
                                    <i class="vp:i-[hugeicons--shield-key]" />
                                    {$L.l3862}
                                </p>
                                {connections && connections.length == 0 && <p data-help>{$L.l3910}</p>}
                                <div data-catalog-cards>
                                    {draft.catalogs.map((c, i) => {
                                        const p = CATALOG_PLATFORMS[platformOf(c)];
                                        return (
                                            <div data-catalog-card>
                                                <header>
                                                    {m(EntityAvatar, { src: p?.image, symbol: $A.icons.ui.serverDT })}
                                                    <span>
                                                        <b>{p ? p.kind : $L.l3911}</b>
                                                        <small>{p ? $L.l3912.replace("%p%", p.label) : $L.l3913}</small>
                                                    </span>
                                                    <button type="button" class="vp:btn vp:btn-ghost vp:btn-xs vp:ml-auto" title={$L.l3835} onclick={() => draft.catalogs.splice(i, 1)}>
                                                        <i class="vp:i-[hugeicons--delete-02]" />
                                                    </button>
                                                </header>
                                                <div data-fields>
                                                    <label data-wide>
                                                        <span>{$L.l3864}</span>
                                                        <select
                                                            class="vp:select vp:w-full"
                                                            required
                                                            value={c.connectionId ? String(c.connectionId) : ""}
                                                            onchange={(e: Event) => pickConnection(c, +(e.target as HTMLSelectElement).value)}
                                                        >
                                                            <option value="" disabled>
                                                                {connections ? $L.l3867 : "…"}
                                                            </option>
                                                            {(connections ?? []).map((x) => (
                                                                <option value={x.id}>
                                                                    {x.name} · {x.platform?.label ?? x.platform?.key}
                                                                </option>
                                                            ))}
                                                        </select>
                                                    </label>
                                                    <label>
                                                        <span>{$L.l3863}</span>
                                                        <input
                                                            class="vp:input vp:w-full"
                                                            required
                                                            pattern="[a-z][a-z0-9_]*"
                                                            title={$L.l3914}
                                                            value={c.name}
                                                            oninput={(e: Event) => (c.name = (e.target as HTMLInputElement).value)}
                                                        />
                                                        <small>{$L.l3915}</small>
                                                    </label>
                                                    <label>
                                                        <span>{p?.field ?? $L.l5698}</span>
                                                        <input
                                                            class="vp:input vp:w-full"
                                                            required
                                                            placeholder={p?.placeholder ?? ""}
                                                            value={c.warehouse}
                                                            oninput={(e: Event) => (c.warehouse = (e.target as HTMLInputElement).value)}
                                                        />
                                                        <small>{p?.warehouse ?? $L.l3916}</small>
                                                    </label>
                                                    <details data-wide open={!!c.uri}>
                                                        <summary>{$L.l3917}</summary>
                                                        <label>
                                                            <span>{$L.l3866}</span>
                                                            <input class="vp:input vp:input-sm vp:w-full" placeholder={$L.l3868} value={c.uri ?? ""} oninput={(e: Event) => (c.uri = (e.target as HTMLInputElement).value)} />
                                                        </label>
                                                    </details>
                                                </div>
                                            </div>
                                        );
                                    })}
                                    <button type="button" data-add-catalog onclick={() => draft.catalogs.push({ name: "", connectionId: 0, warehouse: "" })}>
                                        <i class="vp:i-[hugeicons--add-circle]" />
                                        <span>
                                            <b>{$L.l3869}</b>
                                            <small>{$L.l3918}</small>
                                        </span>
                                    </button>
                                </div>
                            </section>
                        </fieldset>
                        {error && <div class="vp:alert vp:alert-error vp:text-sm">{error}</div>}
                        <footer>
                            <button type="button" class="vp:btn vp:ml-auto" onclick={() => $U.dialog.close(attrs)}>
                                {$L.l3870}
                            </button>
                            <button type="submit" class="vp:btn vp:btn-primary" disabled={saving}>
                                <i class={saving ? $A.icons.ui.spinnerRing : $A.icons.ui.save} />
                                {$L.l047}
                            </button>
                        </footer>
                    </form>
                </article>
            );
        },
    };
};
