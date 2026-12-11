import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $A } from "@core/associatives";
import { EntityAvatar } from "@elements/EntityAvatar";
import { DialogControls } from "@elements/DialogControls";
import { EngineUpsert } from "@modules/connections/EngineUpsert";
import { CATALOG_PLATFORMS, KIND_PLATFORM, catalogTone, engineApi, engineStatus, engineType, shortTime } from "@modules/connections/engineShared";
import type { Engine, EngineCatalog, EngineCatalogTest } from "@modules/connections/engineShared";

interface EngineRecords extends VPTypeApp.DialogAttributes {
    entity: Engine;
    callback?: () => void;
    test?: boolean;
}

/** Engine details drawer, in the record/form style of Connections: the engine, then each catalog with its own test. */
export const EngineRecords: m.ClosureComponent<EngineRecords> = ({ attrs }) => {
    const dialog = attrs as Required<VPTypeApp.DialogAttributes>,
        testing = new Set<string>(); // "*" = all catalogs
    let engine = attrs.entity;
    dialog._screen.controls = true;
    dialog._screen.mode = "drawer";
    dialog._screen.size = "large";
    const test = (catalog?: string) => {
        testing.add(catalog ?? "*");
        engineApi
            .test(engine.key, catalog)
            .then((t) => {
                engine = { ...engine, lastTest: t };
                attrs.callback?.();
            })
            .catch((e: any) => $U.toast.open({ type: "error", message: e?.response?.message || $L.l104 }))
            .finally(() => {
                testing.delete(catalog ?? "*");
                m.redraw();
            });
    };
    attrs.test && test();

    const row = (label: string, value: m.Children) => (
        <tr>
            <th class="vp:text-ash">{label}</th>
            <td>{value}</td>
        </tr>
    );

    const toneLabel = (tone: string, r?: EngineCatalogTest) =>
        tone == "idle"
            ? $L.l3894
            : tone == "ok"
              ? $L.l3920.replace("%rows%", (r?.rows ?? 0).toLocaleString())
              : tone == "empty"
                ? $L.l3932
                : tone == "partial"
                  ? $L.l3921
                  : $L.l3898;

    const catalogBlock = (c: EngineCatalog, r?: EngineCatalogTest) => {
        const p = CATALOG_PLATFORMS[c.platform ?? KIND_PLATFORM[c.kind ?? ""] ?? ""],
            tone = catalogTone(r),
            busy = testing.has(c.name) || testing.has("*");
        return (
            <div class="vp:sh-row-info" data-catalog data-tone={tone}>
                <div data-catalog-head>
                    {m(EntityAvatar, { src: p?.image, symbol: $A.icons.ui.serverDT })}
                    <div>
                        <b>{c.name}</b>
                        <small>{p?.kind ?? c.kind}</small>
                    </div>
                    <span data-pill={tone}>{toneLabel(tone, r)}</span>
                    <button type="button" class="vp:btn vp:btn-xs" disabled={busy} onclick={() => test(c.name)} title={$L.l3934}>
                        <i class={busy ? $A.icons.ui.spinnerRing : "vp:i-[hugeicons--play]"} />
                        {$L.l3879}
                    </button>
                </div>
                <div class="vp:mt-1.5 vp:sh-info-table">
                    <table class="vp:table vp:table-sm">
                        <tbody>
                            {row($L.l3864, c.connection)}
                            {row($L.l3935, p?.label ?? c.platform)}
                            {row(p?.field ?? $L.l5698, <code>{c.warehouse}</code>)}
                            {row($L.l3854, <code data-break>{c.uri}</code>)}
                            {row(
                                $L.l3922,
                                !r ? (
                                    <span class="vp:opacity-60">–</span>
                                ) : r.tables.length ? (
                                    <span data-tables>
                                        {r.tables.slice(0, 12).map((x) => (
                                            <code>{x}</code>
                                        ))}
                                        {r.tables.length > 12 && <small>+{r.tables.length - 12}</small>}
                                    </span>
                                ) : (
                                    <span class="vp:opacity-60">{$L.l3923}</span>
                                ),
                            )}
                            {row(
                                $L.l3924,
                                !r ? (
                                    <span class="vp:opacity-60">–</span>
                                ) : tone == "ok" ? (
                                    $L.l3925.replace("%rows%", (r.rows ?? 0).toLocaleString()).replace("%table%", r.sample ?? "").replace("%ms%", String(Math.round(r.ms)))
                                ) : tone == "partial" ? (
                                    $L.l3926
                                ) : (
                                    <span class="vp:opacity-60">–</span>
                                ),
                            )}
                            {r && row($L.l3936, `${Math.round(r.ms)} ms`)}
                        </tbody>
                    </table>
                </div>
                {r?.error && (
                    <details data-error>
                        <summary>
                            <i class="vp:i-[hugeicons--alert-02]" />
                            {r.error.includes("NoAuthenticationInformation") || r.error.toLowerCase().includes("metadata for table")
                                ? $L.l3927
                                : $L.l3929}
                        </summary>
                        <pre>{r.error}</pre>
                    </details>
                )}
            </div>
        );
    };

    return {
        view: () => {
            const t = engineType(engine.type),
                status = engineStatus(engine),
                results = new Map((engine.lastTest?.catalogs ?? []).map((c) => [c.name, c]));
            return (
                <article class="EngineRecords">
                    <header>
                        <div data-title>
                            {m(EntityAvatar, { src: t?.image })}
                            <div>
                                <h3>{engine.name}</h3>
                                <small>{t?.label}</small>
                            </div>
                        </div>
                        <span data-status={status.tone}>{status.label}</span>
                        <button type="button" class="vp:btn vp:btn-sm vp:btn-primary" disabled={testing.size > 0} onclick={() => test()}>
                            <i class={testing.has("*") ? $A.icons.ui.spinnerRing : "vp:i-[hugeicons--play]"} />
                            {testing.has("*") ? $L.l3919 : $L.l3937}
                        </button>
                        <button
                            type="button"
                            class="vp:btn vp:btn-sm"
                            onclick={() =>
                                $U.dialog.open(EngineUpsert, {
                                    entity: engine,
                                    callback: (saved: Engine) => {
                                        engine = { ...saved, lastTest: engine.lastTest };
                                        attrs.callback?.();
                                    },
                                })
                            }
                        >
                            <i class={$A.icons.ui.edit} />
                            {$L.l3880}
                        </button>
                        {m(DialogControls, { dialog: attrs })}
                    </header>
                    <div class="vp:sh-record-grid">
                        {engine.description && <p>{engine.description}</p>}
                        {/** Engine */}
                        <div class="vp:sh-row-info">
                            <small>{$L.l3853}</small>
                            <div class="vp:mt-1.5 vp:sh-info-table">
                                <table class="vp:table vp:table-sm">
                                    <tbody>
                                        {row($L.l3852, engine.name)}
                                        {row($L.l3938, t?.label)}
                                        {row($L.l3854, <code>{engine.endpoint}</code>)}
                                        {engine.type == "trino" && row($L.l3855, engine.username || "–")}
                                        {engine.type == "trino" && row($L.l3856, engine.hasPassword ? "••••••••" : "–")}
                                        {row($L.l3939, engine.lastTest?.engine ?? "–")}
                                        {row($L.l3940, engine.lastTest ? shortTime(engine.lastTest.at) : $L.l3894)}
                                    </tbody>
                                </table>
                            </div>
                        </div>
                        {/** How it reads */}
                        <div class="vp:sh-row-info">
                            <small>{$L.l3941}</small>
                            <p data-how>
                                <i class="vp:i-[hugeicons--shield-key]" />
                                <span>{t?.help()}</span>
                            </p>
                        </div>
                        {/** Catalogs */}
                        <div class="vp:sh-row-info">
                            <small>
                                {$L.l3861} ({engine.catalogs.length})
                            </small>
                            {engine.catalogs.length == 0 && <p class="vp:opacity-60">{$L.l3881}</p>}
                        </div>
                        {engine.catalogs.map((c) => catalogBlock(c, results.get(c.name)))}
                    </div>
                </article>
            );
        },
    };
};
