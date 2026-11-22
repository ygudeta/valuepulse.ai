import m from "mithril";
import { $L } from "@core/locales";
import { WorkIq } from "@modules/workiq/workiq";

const INTERVALS: Array<[number, string]> = [
    [15, "15 min"],
    [60, "1 h"],
    [360, "6 h"],
    [1440, "24 h"],
];

/**
 * Connections page (company admins): where WorkIQ files are stored. Either an S3 / ADLS storage connection, or the
 * local drive with an optional scheduled copy to one of those connections.
 */
export const WorkIqStorageSettings: m.ClosureComponent<{ addConnection: () => void }> = () => {
    const state = {
        s: null as WorkIq.Storage | null,
        provider: "local" as "local" | "connection",
        connectionId: null as number | null,
        syncConnectionId: null as number | null,
        syncMinutes: 15,
        busy: false,
        open: false,
        result: null as null | { ok: boolean; message: string },
    };
    const reset = (s: WorkIq.Storage) => {
        state.s = s;
        state.provider = s.provider;
        state.connectionId = s.connectionId ?? null;
        state.syncConnectionId = s.syncConnectionId ?? null;
        state.syncMinutes = s.syncMinutes || 15;
    };
    const load = () =>
        WorkIq.api
            .storage()
            .then(reset)
            .catch(() => undefined)
            .finally(() => m.redraw());
    load();
    const run = async (fn: () => Promise<void>) => {
        state.busy = true;
        state.result = null;
        try {
            await fn();
        } catch (e: any) {
            state.result = { ok: false, message: e?.response?.message ?? $L.l104 };
        } finally {
            state.busy = false;
            m.redraw();
        }
    };
    const save = () =>
        run(async () => {
            reset(
                await WorkIq.api.saveStorage({
                    provider: state.provider,
                    connectionId: state.provider == "connection" ? state.connectionId : null,
                    syncConnectionId: state.provider == "local" ? state.syncConnectionId : null,
                    syncMinutes: state.syncMinutes,
                }),
            );
            state.result = { ok: true, message: $L.l2120 };
        });
    const syncNow = () =>
        run(async () => {
            const r = await WorkIq.api.syncNow();
            state.result = r.error
                ? { ok: false, message: r.error }
                : { ok: true, message: `${$L.l2121}: ${r.files} (${r.versions})` };
            await load();
        });
    const icon = (platform: string) =>
        platform == "s3"
            ? "/images/platforms/amazon_s3.png"
            : platform == "gcs"
              ? "/images/platforms/google_cloud_storage.png"
              : "/images/platforms/azure_storage.png";
    const platformName = (platform: string) =>
        platform == "s3" ? "Amazon S3" : platform == "gcs" ? "Google Cloud Storage" : "Azure Data Lake Storage";
    const summary = (s: WorkIq.Storage) => {
        const name = (id?: number | null) => s.connections.find((c) => c.id == id)?.name ?? "—";
        return s.provider == "connection"
            ? `${$L.l2122}: ${name(s.connectionId)}`
            : s.syncConnectionId
              ? `${$L.l2123} → ${name(s.syncConnectionId)} · ${s.pendingSync} ${$L.l2124}`
              : $L.l2125;
    };

    return {
        view: ({ attrs }) => {
            const s = state.s,
                conns = s?.connections ?? [];
            return (
                <div data-workiq-storage>
                    <header onclick={() => (state.open = !state.open)}>
                        <i class="vp:i-[solar--folder-cloud-bold-duotone] vp:text-2xl vp:text-primary" />
                        <span class="vp:grid">
                            <b>{$L.l2004}</b>
                            <small class="vp:opacity-70">{s ? summary(s) : "…"}</small>
                        </span>
                        <span class="vp:grow" />
                        {s?.lastSyncError && <span class="vp:badge vp:badge-sm vp:badge-error">{$L.l2126}</span>}
                        <i
                            class={
                                state.open ? "vp:i-[solar--alt-arrow-up-linear]" : "vp:i-[solar--alt-arrow-down-linear]"
                            }
                        />
                    </header>
                    {state.open && s && (
                        <fieldset disabled={state.busy} class="vp:grid vp:gap-4 vp:pt-3">
                            <p class="vp:text-sm vp:opacity-70">{$L.l2005}</p>
                            {/** Destination */}
                            <label data-option data-checked={state.provider == "connection"}>
                                <input
                                    type="radio"
                                    name="workiq-dest"
                                    checked={state.provider == "connection"}
                                    onchange={() => (state.provider = "connection")}
                                />
                                <span class="vp:grid vp:grow vp:gap-2">
                                    <b>{$L.l2127}</b>
                                    <small class="vp:opacity-70">{$L.l2128}</small>
                                    {state.provider == "connection" &&
                                        (conns.length ? (
                                            <select
                                                class="vp:select vp:w-full vp:select-sm"
                                                onchange={(e: Event) =>
                                                    (state.connectionId = Number((e.target as HTMLSelectElement).value))
                                                }
                                            >
                                                <option value="" disabled selected={!state.connectionId}>
                                                    {$L.l2129}
                                                </option>
                                                {conns.map((c) => (
                                                    <option value={c.id} selected={state.connectionId == c.id}>
                                                        {c.name} · {platformName(c.platform)}
                                                    </option>
                                                ))}
                                            </select>
                                        ) : (
                                            <button
                                                type="button"
                                                class="vp:btn vp:w-fit vp:btn-outline vp:btn-sm"
                                                onclick={attrs.addConnection}
                                            >
                                                <img src={icon("s3")} class="vp:size-4" />
                                                <img src={icon("adls")} class="vp:size-4" />
                                                <img src={icon("gcs")} class="vp:size-4" />
                                                {$L.l2130}
                                            </button>
                                        ))}
                                </span>
                            </label>
                            <label data-option data-checked={state.provider == "local"}>
                                <input
                                    type="radio"
                                    name="workiq-dest"
                                    checked={state.provider == "local"}
                                    onchange={() => (state.provider = "local")}
                                />
                                <span class="vp:grid vp:grow vp:gap-2">
                                    <b>{$L.l2131}</b>
                                    <small class="vp:opacity-70">{$L.l2132}</small>
                                    {state.provider == "local" && (
                                        <div class="vp:flex vp:flex-wrap vp:items-center vp:gap-2">
                                            <select
                                                class="vp:select vp:w-auto vp:select-sm"
                                                onchange={(e: Event) => {
                                                    const v = (e.target as HTMLSelectElement).value;
                                                    state.syncConnectionId = v ? Number(v) : null;
                                                }}
                                            >
                                                <option value="" selected={!state.syncConnectionId}>
                                                    {$L.l2133}
                                                </option>
                                                {conns.map((c) => (
                                                    <option value={c.id} selected={state.syncConnectionId == c.id}>
                                                        {$L.l2134} {c.name}
                                                    </option>
                                                ))}
                                            </select>
                                            {state.syncConnectionId && (
                                                <select
                                                    class="vp:select vp:w-auto vp:select-sm"
                                                    onchange={(e: Event) =>
                                                        (state.syncMinutes = Number(
                                                            (e.target as HTMLSelectElement).value,
                                                        ))
                                                    }
                                                >
                                                    {INTERVALS.map(([v, t]) => (
                                                        <option value={v} selected={state.syncMinutes == v}>
                                                            {$L.l2135} {t}
                                                        </option>
                                                    ))}
                                                </select>
                                            )}
                                            {s.provider == "local" && s.syncConnectionId && (
                                                <button
                                                    type="button"
                                                    class="vp:btn vp:btn-ghost vp:btn-sm"
                                                    onclick={syncNow}
                                                >
                                                    <i class="vp:i-[solar--refresh-linear]" />
                                                    {$L.l2136}
                                                </button>
                                            )}
                                        </div>
                                    )}
                                    {state.provider == "local" && s.syncConnectionId && (
                                        <small class="vp:opacity-60">
                                            {s.lastSyncAt
                                                ? `${$L.l2137} ${new Date(s.lastSyncAt).toLocaleString()}`
                                                : $L.l2138}
                                            {s.lastSyncError ? ` · ${s.lastSyncError}` : ""}
                                        </small>
                                    )}
                                </span>
                            </label>
                            <div class="vp:flex vp:items-center vp:gap-3">
                                {state.result && (
                                    <span class={`vp:text-sm ${state.result.ok ? "vp:text-success" : "vp:text-error"}`}>
                                        {state.result.message}
                                    </span>
                                )}
                                <span class="vp:grow" />
                                <button
                                    type="button"
                                    class="vp:btn vp:rounded-full vp:btn-primary vp:btn-sm"
                                    onclick={save}
                                >
                                    <i
                                        class={
                                            state.busy
                                                ? "vp:i-[svg-spinners--ring-resize]"
                                                : "vp:i-[solar--diskette-linear]"
                                        }
                                    />
                                    {$L.l2023}
                                </button>
                            </div>
                        </fieldset>
                    )}
                </div>
            );
        },
    };
};
