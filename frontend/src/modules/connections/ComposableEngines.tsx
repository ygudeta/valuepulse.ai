import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $A } from "@core/associatives";
import { EntityAvatar } from "@elements/EntityAvatar";
import { FloatingPopper } from "@elements/FloatingPopper";
import { EngineUpsert } from "@modules/connections/EngineUpsert";
import { EngineRecords } from "@modules/connections/EngineRecords";
import { CATALOG_PLATFORMS, KIND_PLATFORM, catalogTone, engineApi, engineStatus, engineType, shortTime } from "@modules/connections/engineShared";
import type { Engine } from "@modules/connections/engineShared";

/**
 * Composable engines on the Connections page, in the same list style as connections: compute the customer brings
 * (Trino, Spark, DuckDB) reading the Iceberg tables of Databricks, Snowflake and BigQuery connections through each
 * platform's Iceberg REST catalog with vended credentials.
 */
export const ComposableEngines: m.ClosureComponent = () => {
    let engines: Array<Engine> | null = null,
        error = "";
    const testing = new Set<string>(),
        load = () =>
            engineApi
                .list()
                .then((list) => (engines = list))
                .catch((e: any) => (error = e?.response?.message || $L.l104))
                .finally(m.redraw),
        test = (e: Engine) => {
            testing.add(e.key);
            engineApi
                .test(e.key)
                .then((t) => (e.lastTest = t))
                .catch((x: any) => $U.toast.open({ type: "error", message: x?.response?.message || $L.l104 }))
                .finally(() => {
                    testing.delete(e.key);
                    m.redraw();
                });
        },
        remove = (e: Engine) => {
            if (!confirm($L.l3851.replace("%name%", e.name))) return;
            engineApi
                .remove(e.key)
                .then(load)
                .catch((x: any) => $U.toast.open({ type: "error", message: x?.response?.message || $L.l104 }));
        },
        open = (e: Engine, runTest = false) => $U.dialog.open(EngineRecords, { entity: e, callback: load, test: runTest }),
        canCreate = () => $U.auth.can($A.permissions.connectionCreate, $A.scopes.connections),
        canUpdate = () => $U.auth.can($A.permissions.connectionUpdate, $A.scopes.connections),
        canDelete = () => $U.auth.can($A.permissions.connectionDelete, $A.scopes.connections);
    load();

    const options = (e: Engine) =>
        m(FloatingPopper, {
            options: { trigger: "hover", placement: "bottom-end", propagate: false },
            anchor: (
                <button class="vp:btn vp:join-item vp:btn-square vp:cursor-default vp:text-base vp:btn-sm" onclick={(ev: Event) => ev.stopPropagation()}>
                    <i class={$A.icons.ui.dotsThree} />
                </button>
            ),
            content: (
                <ul class="vp:sh-menu vp:text-smx">
                    <li>
                        <button onclick={() => open(e)}>
                            <i class={$A.icons.ui.note} />
                            {$L.l041}
                        </button>
                    </li>
                    <li>
                        <button onclick={() => test(e)}>
                            <i class="vp:i-[hugeicons--play]" />
                            {$L.l3879}
                        </button>
                    </li>
                    {canUpdate() && (
                        <li>
                            <button class="vp:text-primary" onclick={() => $U.dialog.open(EngineUpsert, { entity: e, callback: load })}>
                                <i class={$A.icons.ui.edit} />
                                {$L.l044}
                            </button>
                        </li>
                    )}
                    {canDelete() && (
                        <li>
                            <button class="vp:text-error" onclick={() => remove(e)}>
                                <i class={$A.icons.ui.delete} />
                                {$L.l045}
                            </button>
                        </li>
                    )}
                </ul>
            ),
        });

    return {
        view: () => (
            <section class="ComposableEngines">
                {/** Section header, in the page-header style of Connections */}
                <div class="vp:sh-page-header">
                    <b data-pageheader-title>
                        <i class="vp:i-[hugeicons--cpu]" />
                        {$L.l3850}
                    </b>
                    <div data-pageheader-tools>
                        {canCreate() && (
                            <button class="vp:btn vp:btn-primary" onclick={() => $U.dialog.open(EngineUpsert, { callback: load })}>
                                <i class={$A.icons.ui.plus} />
                                {$L.l3877}
                            </button>
                        )}
                    </div>
                </div>
                <p data-intro>{$L.l3876}</p>
                {error && <div class="vp:alert vp:alert-error vp:text-sm">{error}</div>}
                {!engines && !error ? (
                    <p class="vp:h-24 vp:skeleton vp:rounded-box" />
                ) : engines && engines.length == 0 ? (
                    <div data-empty-state>
                        <i class="vp:i-[hugeicons--cpu]" />
                        <b>{$L.l3878}</b>
                        <p>{$L.l3930}</p>
                    </div>
                ) : (
                    <div class="vp:sh-list-table">
                        <table class="vp:table">
                            <thead>
                                <tr>
                                    <td>{$L.l3853}</td>
                                    <td>{$L.l3861}</td>
                                    <td>{$L.l3931}</td>
                                    <td />
                                </tr>
                            </thead>
                            <tbody>
                                {(engines ?? []).map((e) => {
                                    const t = engineType(e.type),
                                        s = engineStatus(e);
                                    return (
                                        <tr onclick={() => open(e)}>
                                            <td>
                                                <a class="vp:sh-row-profile" data-entity-host data-engine-name>
                                                    {m(EntityAvatar, { src: t?.image })}
                                                    <div>
                                                        <p>
                                                            <span class="vp:font-semibold">{e.name}</span>
                                                        </p>
                                                        <small>
                                                            {t?.label} · {e.endpoint.replace(/^https?:\/\//, "")}
                                                        </small>
                                                    </div>
                                                </a>
                                            </td>
                                            <td>
                                                <div data-catalog-pills>
                                                    {e.catalogs.length == 0 && <small class="vp:opacity-60">{$L.l3881}</small>}
                                                    {e.catalogs.map((c) => {
                                                        const p = CATALOG_PLATFORMS[c.platform ?? KIND_PLATFORM[c.kind ?? ""] ?? ""],
                                                            tone = catalogTone(e.lastTest?.catalogs.find((x) => x.name == c.name));
                                                        return (
                                                            <span data-pill data-tone={tone} title={`${p?.kind ?? c.kind} · ${c.connection} · ${c.warehouse}`}>
                                                                {p && <img src={p.image} alt="" />}
                                                                {c.name}
                                                            </span>
                                                        );
                                                    })}
                                                </div>
                                            </td>
                                            <td>
                                                <div class="vp:sh-row-info">
                                                    <p>
                                                        <span data-status={testing.has(e.key) ? "testing" : s.tone}>
                                                            {testing.has(e.key) && <i class={$A.icons.ui.spinnerRing} />}
                                                            {testing.has(e.key) ? $L.l3919 : s.label}
                                                        </span>
                                                    </p>
                                                    <small>{e.lastTest ? `${e.lastTest.engine ?? ""} · ${shortTime(e.lastTest.at)}` : t?.label}</small>
                                                </div>
                                            </td>
                                            <td onclick={(ev: Event) => ev.stopPropagation()}>{options(e)}</td>
                                        </tr>
                                    );
                                })}
                            </tbody>
                        </table>
                    </div>
                )}
            </section>
        ),
    };
};
