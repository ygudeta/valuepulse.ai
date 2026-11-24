import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { WorkIq } from "@modules/workiq/workiq";
import { WorkIqDialog } from "@modules/workiq/WorkIqDialog";

type Device = {
    id: string;
    name: string;
    platform?: string | null;
    localPath?: string | null;
    rootFolderId?: string | null;
    status: string;
    createdDate: string;
    lastSeenAt?: string | null;
    lastSyncAt?: string | null;
    filesSynced: number;
    bytesSynced: number;
};

const size = (b: number) =>
    b < 1024
        ? `${b} B`
        : b < 1048576
          ? `${(b / 1024).toFixed(0)} KB`
          : b < 1073741824
            ? `${(b / 1048576).toFixed(1)} MB`
            : `${(b / 1073741824).toFixed(1)} GB`;
const ago = (iso?: string | null) => {
    if (!iso) return "—";
    const s = Math.max(0, (Date.now() - new Date(/[zZ]|[+-]\d\d:?\d\d$/.test(iso) ? iso : iso + "Z").getTime()) / 1000);
    return s < 60
        ? $L.l2360
        : s < 3600
          ? `${Math.round(s / 60)} min`
          : s < 86400
            ? `${Math.round(s / 3600)} h`
            : new Date(iso).toLocaleDateString();
};

/**
 * WorkIQ › Computers (Drive's Computers): folders on people's computers kept in sync by WorkIQ for desktop. Add a computer
 * shows a one-time pairing code and the command to run; each computer's folder opens like any WorkIQ folder.
 */
export const WorkIqComputers: m.ClosureComponent<{ open: (folderId: string) => void }> = () => {
    const state = {
        devices: [] as Array<Device>,
        loading: true,
        pairing: null as null | { code: string; expires: string },
        banner: true,
        copied: false,
    };
    try {
        state.banner = localStorage.getItem("workiq.syncBanner") != "0";
    } catch {}
    const load = () =>
        $U.http
            .query<Array<Device>>({ method: "GET", url: "/workiq/devices", background: true })
            .then((d) => (state.devices = d))
            .catch(() => undefined)
            .finally(() => ((state.loading = false), m.redraw()));
    load();
    let timer = window.setInterval(load, 15000);
    const pair = async () => {
        state.pairing = await $U.http.query<{ code: string; expires: string }>({
            method: "POST",
            url: "/workiq/devices/pair",
        });
        m.redraw();
    };
    const server = () => new URL($V.api.endpoints.root, location.origin).toString().replace(/\/$/, "");
    const command = () =>
        `workiq-sync pair --server ${server()} --code ${state.pairing!.code.slice(0, 4)}-${state.pairing!.code.slice(4)} --folder ~/WorkIQ`;
    const revoke = async (d: Device) => {
        if (
            !(await WorkIqDialog.confirm({
                title: `${$L.l2361} "${d.name}"?`,
                message: $L.l2437,
                ok: $L.l2361,
                danger: true,
            }))
        )
            return;
        await $U.http.query({ method: "DELETE", url: "/workiq/devices/:id", params: { id: d.id } });
        load();
    };
    const icon = (p?: string | null) =>
        p == "Windows" ? "vp:i-[mdi--microsoft-windows]" : p == "Linux" ? "vp:i-[mdi--linux]" : "vp:i-[mdi--apple]";
    return {
        onremove: () => clearInterval(timer),
        view: ({ attrs }) => (
            <div data-workiq-computers onclick={(e: Event) => e.stopPropagation()}>
                {state.banner && (
                    <div data-sync-banner>
                        <i class="vp:i-[solar--info-circle-linear]" />
                        <span class="vp:grid vp:grow">
                            <b>{$L.l2362}</b>
                            <small>{$L.l2363}</small>
                        </span>
                        <button
                            type="button"
                            onclick={() => {
                                state.banner = false;
                                try {
                                    localStorage.setItem("workiq.syncBanner", "0");
                                } catch {}
                            }}
                        >
                            <i class="vp:i-[solar--close-circle-linear]" />
                        </button>
                    </div>
                )}
                {state.pairing && (
                    <div data-pairing>
                        <b>{$L.l2364}</b>
                        <ol>
                            <li>{$L.l2365}</li>
                            <li>
                                {$L.l2366}
                                <code>{command()}</code>
                                <button
                                    type="button"
                                    class="vp:btn vp:rounded-full vp:btn-xs"
                                    onclick={async () => {
                                        await navigator.clipboard.writeText(command()).catch(() => undefined);
                                        state.copied = true;
                                        setTimeout(() => ((state.copied = false), m.redraw()), 1500);
                                    }}
                                >
                                    <i
                                        class={
                                            state.copied
                                                ? "vp:i-[solar--check-read-linear]"
                                                : "vp:i-[solar--copy-linear]"
                                        }
                                    />{" "}
                                    {$L.l2106}
                                </button>
                            </li>
                            <li>
                                {$L.l2367} <code>workiq-sync run</code>
                            </li>
                        </ol>
                        <p>
                            {$L.l2368}{" "}
                            <span data-code>
                                {state.pairing.code.slice(0, 4)}-{state.pairing.code.slice(4)}
                            </span>{" "}
                            · {$L.l2369}{" "}
                            {new Date(state.pairing.expires).toLocaleTimeString([], {
                                hour: "numeric",
                                minute: "2-digit",
                            })}
                        </p>
                    </div>
                )}
                {state.loading ? (
                    <div class="vp:h-32 vp:skeleton vp:rounded-xl" />
                ) : !state.devices.length ? (
                    <div data-workiq-empty>
                        <i class="vp:i-[solar--laptop-minimalistic-bold-duotone]" />
                        <b>{$L.l2370}</b>
                        <span>{$L.l2371}</span>
                        {!state.pairing && (
                            <button
                                type="button"
                                class="vp:btn vp:mt-3 vp:rounded-full vp:btn-primary"
                                onclick={pair}
                                disabled={!WorkIq.can("workiqComputerSync")}
                            >
                                <i class="vp:i-[solar--add-circle-linear]" /> {$L.l2372}
                            </button>
                        )}
                    </div>
                ) : (
                    <>
                        <div data-device-list>
                            {state.devices.map((d) => (
                                <article ondblclick={() => d.rootFolderId && attrs.open(d.rootFolderId)}>
                                    <span data-device-icon data-online={d.status == "online"}>
                                        <i class="vp:i-[solar--laptop-minimalistic-bold-duotone]" />
                                    </span>
                                    <span
                                        class="vp:grid vp:min-w-0 vp:grow"
                                        onclick={() => d.rootFolderId && attrs.open(d.rootFolderId)}
                                    >
                                        <b class="vp:truncate">{d.name}</b>
                                        <small class="vp:truncate vp:opacity-70">
                                            <i class={icon(d.platform)} /> {d.platform ?? ""} · {d.localPath ?? ""}
                                        </small>
                                        <small class="vp:opacity-70">
                                            <span data-dot data-online={d.status == "online"} />{" "}
                                            {d.status == "online" ? $L.l2373 : $L.l2374} · {$L.l2375}{" "}
                                            {ago(d.lastSyncAt)} · {d.filesSynced} {$L.l2376} · {size(d.bytesSynced)}
                                        </small>
                                    </span>
                                    <button
                                        type="button"
                                        class="vp:btn vp:rounded-full vp:btn-ghost vp:btn-sm"
                                        onclick={() => d.rootFolderId && attrs.open(d.rootFolderId)}
                                    >
                                        <i class="vp:i-[solar--folder-open-linear]" /> {$L.l1968}
                                    </button>
                                    <button
                                        type="button"
                                        class="vp:btn vp:btn-circle vp:btn-ghost vp:btn-sm"
                                        title={$L.l2361}
                                        onclick={() => revoke(d)}
                                    >
                                        <i class="vp:i-[solar--link-broken-linear]" />
                                    </button>
                                </article>
                            ))}
                        </div>
                        {!state.pairing && (
                            <button
                                type="button"
                                class="vp:btn vp:w-fit vp:rounded-full vp:btn-outline"
                                onclick={pair}
                                disabled={!WorkIq.can("workiqComputerSync")}
                            >
                                <i class="vp:i-[solar--add-circle-linear]" /> {$L.l2372}
                            </button>
                        )}
                    </>
                )}
            </div>
        ),
    };
};
