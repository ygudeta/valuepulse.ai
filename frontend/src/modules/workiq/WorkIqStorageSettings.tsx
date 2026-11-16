import m from "mithril";
import { $L } from "@core/locales";
import { PanelToggle } from "@elements/PanelToggle";
import { WorkIq } from "@modules/workiq/workiq";

type Provider = "local" | "azure" | "s3";
type Field = { key: string; title: string; secret?: boolean; placeholder?: string };

const FIELDS: Record<Provider, Array<Field>> = {
    local: [],
    azure: [
        { key: "container", title: $L.l2010, placeholder: "workiq" },
        { key: "prefix", title: $L.l2011, placeholder: "valuepulse" },
        { key: "accountName", title: $L.l2013 },
        { key: "accountKey", title: $L.l2014, secret: true },
        { key: "connectionString", title: $L.l2012, secret: true },
        { key: "sasUrl", title: $L.l2015, secret: true },
    ],
    s3: [
        { key: "bucket", title: $L.l2016 },
        { key: "region", title: $L.l2017, placeholder: "us-east-1" },
        { key: "prefix", title: $L.l2011, placeholder: "valuepulse" },
        { key: "accessKeyId", title: $L.l2019 },
        { key: "secretAccessKey", title: $L.l2020, secret: true },
        { key: "serviceUrl", title: $L.l2018, placeholder: "https://…" },
    ],
};

/** Company admin: where Work IQ files are stored (Azure Blob Storage or Amazon S3; local disk in development). */
export const WorkIqStorageSettings: m.ClosureComponent<{ canEdit: boolean }> = () => {
    const state = {
        loaded: null as WorkIq.Storage | null,
        provider: "local" as Provider,
        values: {} as Record<string, string>,
        busy: false,
        result: null as null | { ok: boolean; message: string },
    };
    const reset = (s: WorkIq.Storage) => {
        state.loaded = s;
        state.provider = s.provider;
        state.values = Object.fromEntries(Object.entries(s.settings ?? {}).map(([k, v]) => [k, v ?? ""]));
    };
    WorkIq.api
        .storage()
        .then((s) => (reset(s), m.redraw()))
        .catch(() => undefined);
    const payload = () => Object.fromEntries(FIELDS[state.provider].map((f) => [f.key, state.values[f.key] ?? ""]));
    const run = async (save: boolean) => {
        state.busy = true;
        state.result = null;
        try {
            if (save) {
                reset(await WorkIq.api.saveStorage(state.provider, payload()));
                state.result = { ok: true, message: `${$L.l2024} · ${$L.l1989}` };
            } else {
                const r = await WorkIq.api.testStorage(state.provider, payload());
                state.result = { ok: r.ok, message: r.ok ? $L.l2025 : (r.error ?? $L.l104) };
            }
        } catch (e: any) {
            state.result = { ok: false, message: e?.response?.message ?? $L.l104 };
        } finally {
            state.busy = false;
            m.redraw();
        }
    };
    return {
        view: ({ attrs: { canEdit } }) => {
            const s = state.loaded,
                stored = new Set(s?.provider == state.provider ? s.secretsSet : []);
            return (
                <div class="vp:grid vp:gap-5" data-workiq-storage>
                    {m(PanelToggle, { title: $L.l2004, description: $L.l2005 })}
                    {!canEdit && <p class="vp:text-sm vp:opacity-70">{$L.l2038}</p>}
                    <fieldset disabled={!canEdit || state.busy || !s} class="vp:grid vp:gap-4">
                        <div class="vp:flex vp:flex-wrap vp:gap-2">
                            {(
                                [
                                    ["azure", "vp:i-[logos--microsoft-azure]", $L.l2008],
                                    ["s3", "vp:i-[logos--aws-s3]", $L.l2009],
                                    ["local", "vp:i-[solar--server-linear]", $L.l2007],
                                ] as Array<[Provider, string, string]>
                            ).map(([p, icon, label]) => (
                                <label
                                    class={`vp:btn vp:btn-sm ${state.provider == p ? "vp:btn-primary" : "vp:btn-outline"}`}
                                >
                                    <input
                                        type="radio"
                                        class="vp:hidden"
                                        name="workiq-provider"
                                        checked={state.provider == p}
                                        onchange={() => ((state.provider = p), (state.result = null))}
                                    />
                                    <i class={icon} />
                                    {label}
                                </label>
                            ))}
                        </div>
                        {state.provider == "local" && <p class="vp:text-sm vp:opacity-70">{$L.l2034}</p>}
                        {state.provider == "azure" && <p class="vp:text-xs vp:opacity-60">{$L.l2026}</p>}
                        {state.provider == "s3" && <p class="vp:text-xs vp:opacity-60">{$L.l2027}</p>}
                        <div class="vp:grid vp:gap-3 vp:sm:grid-cols-2">
                            {FIELDS[state.provider].map((f) => (
                                <label class="vp:grid vp:gap-1">
                                    <span class="vp:text-sm">{f.title}</span>
                                    <input
                                        class="vp:input vp:w-full vp:input-sm"
                                        type={f.secret ? "password" : "text"}
                                        autocomplete="off"
                                        placeholder={
                                            f.secret && stored.has(f.key) ? `•••••• ${$L.l2021}` : (f.placeholder ?? "")
                                        }
                                        value={f.secret ? (state.values[f.key] ?? "") : (state.values[f.key] ?? "")}
                                        oninput={(e: Event) =>
                                            (state.values[f.key] = (e.target as HTMLInputElement).value)
                                        }
                                    />
                                </label>
                            ))}
                        </div>
                        <div class="vp:flex vp:flex-wrap vp:items-center vp:gap-3">
                            <span
                                class={`vp:badge ${s?.status == "connected" ? "vp:badge-success" : "vp:badge-ghost"}`}
                            >
                                {s?.status == "connected"
                                    ? `${$L.l2024}: ${s.provider}`
                                    : s?.status == "default"
                                      ? $L.l2007
                                      : $L.l2039}
                            </span>
                            {state.result && (
                                <span class={`vp:text-sm ${state.result.ok ? "vp:text-success" : "vp:text-error"}`}>
                                    <i
                                        class={
                                            state.result.ok
                                                ? "vp:i-[solar--check-circle-linear]"
                                                : "vp:i-[solar--danger-circle-linear]"
                                        }
                                    />{" "}
                                    {state.result.message}
                                </span>
                            )}
                            <span class="vp:grow" />
                            <button type="button" class="vp:btn vp:btn-sm" onclick={() => run(false)}>
                                <i
                                    class={
                                        state.busy
                                            ? "vp:i-[svg-spinners--ring-resize]"
                                            : "vp:i-[solar--plug-circle-linear]"
                                    }
                                />
                                {$L.l2022}
                            </button>
                            <button type="button" class="vp:btn vp:btn-primary vp:btn-sm" onclick={() => run(true)}>
                                <i class="vp:i-[solar--diskette-linear]" />
                                {$L.l2023}
                            </button>
                        </div>
                    </fieldset>
                </div>
            );
        },
    };
};
