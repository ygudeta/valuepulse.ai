import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { WorkIq } from "@modules/workiq/workiq";
import { WorkIqDialog } from "@modules/workiq/WorkIqDialog";

type Version = {
    version: number;
    size: number;
    createdDate: string;
    by: string;
    note?: string | null;
    current: boolean;
};

/** File › Version history: every saved version, newest first; download any, restore one as a new version. */
export const WorkIqVersions: m.ClosureComponent<{ file: WorkIq.File; close: () => void; restored: () => void }> = ({
    attrs,
}) => {
    const state = { list: [] as Array<Version>, loading: true, busy: 0 };
    const load = () =>
        $U.http
            .query<Array<Version>>({
                method: "GET",
                url: "/workiq/files/:id/versions",
                params: { id: attrs.file.id },
                background: true,
            })
            .then((l) => (state.list = l))
            .catch(() => undefined)
            .finally(() => ((state.loading = false), m.redraw()));
    load();
    const download = async (v: Version) => {
        const res = await fetch(
            `${$V.api.endpoints.root}/workiq/files/${attrs.file.id}/versions/${v.version}/content`,
            { credentials: "include" },
        );
        if (!res.ok)
            return $U.toast.open({ type: "error", message: (await res.json().catch(() => null))?.message ?? $L.l104 });
        const a = document.createElement("a");
        a.href = URL.createObjectURL(await res.blob());
        a.download = attrs.file.name.replace(/(\.[^.]+)$/, ` (version ${v.version})$1`);
        a.click();
        setTimeout(() => URL.revokeObjectURL(a.href), 2000);
    };
    const restore = async (v: Version) => {
        if (!(await WorkIqDialog.confirm({ title: `${$L.l2234} ${v.version}?`, message: $L.l2436, ok: $L.l1972 })))
            return;
        state.busy = v.version;
        try {
            await $U.http.query({
                method: "POST",
                url: "/workiq/files/:id/versions/:v/restore",
                params: { id: attrs.file.id, v: v.version },
            });
            $U.toast.open({ type: "success", message: `${$L.l2235} ${v.version}` });
            await load();
            attrs.restored();
        } finally {
            state.busy = 0;
            m.redraw();
        }
    };
    const day = (iso: string) =>
        new Date(iso).toLocaleDateString([], { month: "long", day: "numeric", year: "numeric" });
    return {
        view: () => {
            let lastDay = "";
            const canRestore = WorkIq.rank(attrs.file.role) >= 3;
            return (
                <aside data-workiq-versions>
                    <header>
                        <i class="vp:i-[solar--history-linear] vp:text-xl" />
                        <b>{$L.l2140}</b>
                        <span class="vp:grow" />
                        <button type="button" class="vp:btn vp:btn-square vp:btn-ghost vp:btn-sm" onclick={attrs.close}>
                            <i class="vp:i-[solar--close-circle-linear]" />
                        </button>
                    </header>
                    <ol>
                        {state.loading && <li class="vp:h-16 vp:skeleton vp:rounded-lg" />}
                        {state.list.map((v) => {
                            const d = day(v.createdDate),
                                head = d != lastDay;
                            lastDay = d;
                            return [
                                head && <li data-day>{d}</li>,
                                <li data-current={v.current}>
                                    <span class="vp:grid vp:grow">
                                        <b>
                                            {new Date(v.createdDate).toLocaleTimeString([], {
                                                hour: "numeric",
                                                minute: "2-digit",
                                            })}
                                            {v.current && <em>{$L.l2236}</em>}
                                        </b>
                                        <small>
                                            {$L.l2087} {v.version} · {v.by || "—"}
                                            {v.size ? ` · ${WorkIq.size(v.size)}` : ""}
                                            {v.note && v.note != "saved" ? ` · ${v.note}` : ""}
                                        </small>
                                    </span>
                                    <button
                                        type="button"
                                        class="vp:btn vp:btn-square vp:btn-ghost vp:btn-xs"
                                        title={$L.l2036}
                                        onclick={() => download(v)}
                                    >
                                        <i class="vp:i-[solar--download-linear]" />
                                    </button>
                                    {canRestore && !v.current && (
                                        <button
                                            type="button"
                                            class="vp:btn vp:rounded-full vp:btn-outline vp:btn-xs"
                                            disabled={!!state.busy}
                                            onclick={() => restore(v)}
                                        >
                                            <i
                                                class={
                                                    state.busy == v.version
                                                        ? "vp:i-[svg-spinners--ring-resize]"
                                                        : "vp:i-[solar--restart-linear]"
                                                }
                                            />
                                            {$L.l1972}
                                        </button>
                                    )}
                                </li>,
                            ];
                        })}
                    </ol>
                    <p class="vp:p-4 vp:text-xs vp:opacity-60">{$L.l2237}</p>
                </aside>
            );
        },
    };
};
