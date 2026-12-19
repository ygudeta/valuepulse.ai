import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";

interface SourceCatalogSync {
    connectionId: number | string;
}

const BASE = "/catalog/source/connections/:id";
const body = (r: any) => (r && r.data && typeof r.data === "object" && !Array.isArray(r.data) ? r.data : r);

/**
 * "Sync catalog details" on a source page: brings descriptions, tags or labels, owners and source access in from the
 * warehouse catalog (read only), with a schedule and the summary of the last run, including every skipped item and its fix.
 * Without the right to change the source there is no action, only the last summary.
 */
export const SourceCatalogSync: m.ClosureComponent<SourceCatalogSync> = ({ attrs }) => {
    let state: any = null,
        busy = false,
        error = "",
        last: any = null;
    const load = () =>
        $U.http
            .query({ url: BASE, method: "GET", params: { id: attrs.connectionId }, background: true } as any)
            .then((r: any) => {
                state = body(r);
                last = state?.runs?.[0] ?? last;
            })
            .catch(() => (state = null))
            .finally(() => m.redraw());
    const sync = () => {
        busy = true;
        error = "";
        $U.http
            .query({ url: BASE + "/sync", method: "POST", params: { id: attrs.connectionId } } as any)
            .then((r: any) => {
                const run = body(r);
                last = { ...run, finishedAt: new Date().toISOString(), trigger: "manual" };
                $U.toast.open({ type: "success", message: $L.l14315 });
                return load();
            })
            .catch(() => (error = $L.l14316))
            .finally(() => ((busy = false), m.redraw()));
    };
    const schedule = (frequency: string) =>
        $U.http
            .query({ url: BASE + "/schedule", method: "PUT", params: { id: attrs.connectionId }, body: { frequency } } as any)
            .then(() => {
                state && (state.frequency = frequency);
                $U.toast.open({ type: "success", message: $L.l14331 });
            })
            .finally(() => m.redraw());
    load();
    return {
        view: () => {
            if (!state?.supported) return null;
            const counts: Array<[string, number]> = last
                ? [
                      [$L.l14307, last.added],
                      [$L.l14308, last.updated],
                      [$L.l14309, last.unchanged],
                      [$L.l14310, last.keptEdit],
                      [$L.l14311, last.skipped],
                  ]
                : [];
            return (
                <div class="vp:sh-row-info" data-source-catalog-sync>
                    <small>{$L.l14303}</small>
                    <p class="vp:text-sm vp:text-ash">{$L.l14302}</p>
                    {state.canManage && (
                        <div class="vp:mt-2 vp:flex vp:flex-wrap vp:items-center vp:gap-2">
                            <button
                                type="button"
                                class="vp:btn vp:btn-sm vp:btn-primary"
                                data-testid="sync-catalog-details"
                                disabled={busy}
                                onclick={sync}
                            >
                                <i class={busy ? "vp:i-[tabler--loader-2] vp:animate-spin" : "vp:i-[tabler--refresh]"} />
                                {busy ? $L.l14301 : $L.l14300}
                            </button>
                            <label class="vp:flex vp:items-center vp:gap-2 vp:text-sm">
                                {$L.l14330}
                                <select
                                    class="vp:select vp:select-sm"
                                    data-testid="sync-catalog-schedule"
                                    value={state.frequency}
                                    onchange={(e: Event) => schedule((e.target as HTMLSelectElement).value)}
                                >
                                    <option value="none" selected={state.frequency === "none"}>{$L.l14304}</option>
                                    <option value="daily" selected={state.frequency === "daily"}>{$L.l14305}</option>
                                    <option value="weekly" selected={state.frequency === "weekly"}>{$L.l14306}</option>
                                </select>
                            </label>
                        </div>
                    )}
                    {!state.canManage && state.frequency !== "none" && (
                        <p class="vp:text-sm">
                            {$L.l14330}: {state.frequency === "daily" ? $L.l14305 : $L.l14306}
                        </p>
                    )}
                    {error && (
                        <p class="vp:mt-2 vp:text-error" role="alert">
                            {error}
                        </p>
                    )}
                    {last ? (
                        <div class="vp:mt-3" data-source-sync-summary aria-live="polite">
                            <p class="vp:text-sm vp:text-ash">
                                {$L.l14314
                                    .replace("%when%", $U.date.local(last.finishedAt || last.startedAt))
                                    .replace("%trigger%", last.trigger || "manual")}
                            </p>
                            <div class="vp:mt-1 vp:flex vp:flex-wrap vp:gap-3">
                                {counts.map(([label, n]) => (
                                    <span class="vp:sh-status-badge" style="--color: var(--color-base-content);">
                                        {label}: <b>{n}</b>
                                    </span>
                                ))}
                            </div>
                            {(last.skips?.length ?? 0) > 0 && (
                                <div class="vp:mt-2" data-source-sync-skips>
                                    <small>{$L.l14313}</small>
                                    <ul class="vp:mt-1 vp:list-disc vp:pl-5 vp:text-sm">
                                        {last.skips.map((s: any) => (
                                            <li>
                                                <b>{s.area}</b>: {s.reason}. {s.fix}
                                            </li>
                                        ))}
                                    </ul>
                                </div>
                            )}
                        </div>
                    ) : (
                        <p class="vp:mt-2 vp:text-sm vp:text-ash">{$L.l14312}</p>
                    )}
                </div>
            );
        },
    };
};
