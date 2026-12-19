import m from "mithril";
import { $U } from "@core/utilities";
import { NoData } from "@elements/NoData";
import { SkeletonRecord } from "@elements/SkeletonRecord";

type Col = { name: string; type: string; nullable?: string };
type Item = { kind: string; column: string; from?: string; to?: string; breaking: boolean };
type Change = {
    id: number;
    detectedAt: string;
    breaking: number;
    safe: number;
    items: Array<Item>;
    notified: boolean;
    review?: { by: string; at: string } | null;
};
type ImpactItem = { type: string; id: string; name: string; route?: string; owner?: string; column?: string; why: string };
type Impact = { items: Array<ImpactItem>; hidden: number; basis: string };
type Overview = {
    lastRefresh?: { at: string; status: string; error?: string; lastGoodAt?: string } | null;
    current?: { id: number; takenAt: string; dropped: boolean; columns: Array<Col> } | null;
    snapshots: Array<{ id: number; takenAt: string; dropped: boolean; columns: number }>;
    changes: Array<Change>;
};

const when = (s?: string) => (s ? new Date(s).toLocaleString() : "");
const describe = (i: Item) =>
    i.kind == "dropped"
        ? "Table dropped"
        : i.kind == "added"
          ? `Column added: ${i.column} (${i.to})`
          : i.kind == "removed"
            ? `Column removed: ${i.column} (${i.from})`
            : `Column retyped: ${i.column} (${i.from} → ${i.to})`;

/** Impact list: what rests on the changed columns; only items the viewer can open are named, the rest are counted. */
const ImpactList = (impact: Impact | undefined | "loading" | "error") =>
    impact === "loading" || impact === undefined ? (
        <p class="vp:text-sm vp:opacity-70">Finding what is affected…</p>
    ) : impact === "error" ? (
        <p class="vp:text-sm vp:text-error">The impact could not be loaded.</p>
    ) : (
        <div data-impact>
            {impact.items.length == 0 ? (
                <p class="vp:text-sm vp:opacity-70" data-impact-empty>
                    Nothing you can open is built on this.
                </p>
            ) : (
                <div class="vp:block vp:overflow-x-auto">
                <table class="vp:table vp:table-sm vp:w-full">
                    <thead>
                        <tr>
                            <th>Type</th>
                            <th>Name</th>
                            <th>Owner</th>
                            <th>Column</th>
                            <th>Why</th>
                        </tr>
                    </thead>
                    <tbody>
                        {impact.items.map((i) => (
                            <tr data-impact-row data-impact-type={i.type}>
                                <td>
                                    <span class="vp:badge vp:badge-sm">{i.type}</span>
                                </td>
                                <td>{i.route ? <a href={`#!${i.route}`}>{i.name}</a> : i.name}</td>
                                <td>{i.owner ?? "—"}</td>
                                <td>{i.column ?? "—"}</td>
                                <td class="vp:opacity-70">{i.why}</td>
                            </tr>
                        ))}
                    </tbody>
                </table>
                </div>
            )}
            {impact.hidden > 0 && (
                <p class="vp:text-sm vp:mt-2" data-impact-hidden>
                    {impact.hidden} more item{impact.hidden == 1 ? "" : "s"} you can't open
                </p>
            )}
            <p class="vp:text-xs vp:opacity-60 vp:mt-2">{impact.basis}</p>
        </div>
    );

/** Table › Changes: what the last refreshes found (breaking or safe), what is affected, the review, history, and "what if". */
export const RepositoryChanges: m.ClosureComponent<{ state: VPTypeApp.ArchetypeState<Overview>; entity: { id: string } }> = ({ attrs }) => {
    const { state, entity } = attrs;
    const impacts: Record<number, Impact | "loading" | "error"> = {};
    let busy = false,
        message = "",
        whatIf = { open: false, column: "", action: "remove", newType: "", result: null as null | { breaking: boolean; impact: Impact; column: string; action: string }, loading: false };
    const load = () => state.get({ options: { background: true } } as any).catch(() => null);
    state.touched || load();

    const loadImpact = (id: number) => {
        if (impacts[id]) return;
        impacts[id] = "loading";
        $U.http
            .query<Impact>({ method: "GET", url: "/schema-drift/change/:id/impact", params: { id }, background: true } as any)
            .then((r: any) => (impacts[id] = r?.data ?? r))
            .catch(() => (impacts[id] = "error"))
            .finally(() => m.redraw());
    };
    const refresh = async () => {
        busy = true;
        message = "Refreshing metadata…";
        m.redraw();
        const before = state.data?.lastRefresh?.at;
        try {
            const started: any = await $U.http.query({ method: "POST", url: "/schema-drift/table/:id/refresh", params: { id: entity.id }, background: true } as any);
            if ((started?.data ?? started)?.started === false) {
                message = (started?.data ?? started).message ?? "A refresh is already running.";
                busy = false;
                m.redraw();
                return;
            }
            for (let i = 0; i < 40; i++) {
                await new Promise((r) => setTimeout(r, 3000));
                await load();
                if (state.data?.lastRefresh?.at && state.data.lastRefresh.at != before) break;
                m.redraw();
            }
            message = "";
        } catch (e: any) {
            message = e?.response?.message ?? "The refresh could not be started.";
        }
        busy = false;
        m.redraw();
    };
    const review = (c: Change) =>
        $U.http
            .query({ method: "POST", url: "/schema-drift/change/:id/review", params: { id: c.id }, background: true } as any)
            .then(() => load())
            .finally(() => m.redraw());
    const runWhatIf = () => {
        whatIf.loading = true;
        whatIf.result = null;
        $U.http
            .query<any>({
                method: "POST",
                url: "/schema-drift/table/:id/what-if",
                params: { id: entity.id },
                body: { column: whatIf.column, action: whatIf.action, newType: whatIf.newType || null },
                background: true,
            } as any)
            .then((r: any) => (whatIf.result = r?.data ?? r))
            .catch((e: any) => (message = e?.response?.message ?? "The what-if check failed."))
            .finally(() => {
                whatIf.loading = false;
                m.redraw();
            });
    };

    return {
        view: () => {
            const data = state.data as Overview | undefined | null;
            if (!state.touched) return m(SkeletonRecord);
            if (!data) return m(NoData, { state });
            const failed = data.lastRefresh && data.lastRefresh.status != "ok";
            const columns = data.current?.columns ?? [];
            if (!whatIf.column && columns.length) whatIf.column = columns[0].name;
            data.changes.slice(0, 1).forEach((c) => loadImpact(c.id));
            return (
                <div class="vp:flex vp:flex-col vp:gap-4 vp:p-5" data-schema-changes>
                    <div class="vp:flex vp:items-center vp:gap-2">
                        <h3 class="vp:font-bold vp:mr-auto">Changes</h3>
                        <button type="button" class="vp:btn vp:btn-sm" data-whatif-open onclick={() => (whatIf.open = !whatIf.open)}>
                            What if this column changes
                        </button>
                        <button type="button" class="vp:btn vp:btn-sm vp:btn-primary" data-schema-refresh disabled={busy} onclick={refresh}>
                            Refresh metadata
                        </button>
                    </div>
                    {message && <p class="vp:text-sm" data-refresh-message>{message}</p>}
                    {failed && (
                        <div class="vp:alert vp:alert-warning" data-refresh-failed>
                            <span>
                                Last refresh {data.lastRefresh!.status == "suspect" ? "looked incomplete" : "failed"}, showing the last good snapshot
                                {data.lastRefresh!.lastGoodAt ? ` (${when(data.lastRefresh!.lastGoodAt)})` : ""}. Nothing was reported as removed.
                                {data.lastRefresh!.error ? ` ${data.lastRefresh!.error}` : ""}
                            </span>
                        </div>
                    )}
                    {whatIf.open && (
                        <div class="vp:border vp:rounded vp:p-3 vp:block" data-whatif>
                            <div class="vp:flex vp:gap-2 vp:items-end vp:flex-wrap">
                                <label class="vp:flex vp:flex-col vp:text-sm">
                                    Column
                                    <select class="vp:select vp:select-sm" data-whatif-column onchange={(e: any) => (whatIf.column = e.target.value)}>
                                        {columns.map((c) => (
                                            <option value={c.name} selected={c.name == whatIf.column}>
                                                {c.name} ({c.type})
                                            </option>
                                        ))}
                                    </select>
                                </label>
                                <label class="vp:flex vp:flex-col vp:text-sm">
                                    Change
                                    <select class="vp:select vp:select-sm" data-whatif-action onchange={(e: any) => (whatIf.action = e.target.value)}>
                                        <option value="remove" selected={whatIf.action == "remove"}>Remove</option>
                                        <option value="retype" selected={whatIf.action == "retype"}>Retype</option>
                                        <option value="rename" selected={whatIf.action == "rename"}>Rename</option>
                                    </select>
                                </label>
                                {whatIf.action == "retype" && (
                                    <label class="vp:flex vp:flex-col vp:text-sm">
                                        New type
                                        <input class="vp:input vp:input-sm" placeholder="bigint" value={whatIf.newType} oninput={(e: any) => (whatIf.newType = e.target.value)} />
                                    </label>
                                )}
                                <button type="button" class="vp:btn vp:btn-sm" data-whatif-run disabled={whatIf.loading || !whatIf.column} onclick={runWhatIf}>
                                    Show what would break
                                </button>
                            </div>
                            <p class="vp:text-xs vp:opacity-60 vp:mt-1">Nothing is changed and no snapshot is stored.</p>
                            {whatIf.result && (
                                <div class="vp:mt-3" data-whatif-result>
                                    <p class="vp:text-sm vp:mb-2">
                                        {whatIf.action} {whatIf.result.column}:{" "}
                                        <span class={`vp:badge vp:badge-sm ${whatIf.result.breaking ? "vp:badge-error" : "vp:badge-success"}`}>
                                            {whatIf.result.breaking ? "Breaking" : "Safe"}
                                        </span>
                                    </p>
                                    {ImpactList(whatIf.result.impact)}
                                </div>
                            )}
                        </div>
                    )}
                    {data.changes.length == 0 ? (
                        <p class="vp:text-sm vp:opacity-70" data-no-changes>
                            No changes yet
                        </p>
                    ) : (
                        data.changes.map((c, idx) => (
                            <div class="vp:border vp:rounded vp:p-3 vp:block" data-change data-change-id={c.id}>
                                <div class="vp:flex vp:items-center vp:gap-2">
                                    <strong>{when(c.detectedAt)}</strong>
                                    <span class="vp:badge vp:badge-sm vp:badge-error">{c.breaking} breaking</span>
                                    <span class="vp:badge vp:badge-sm vp:badge-success">{c.safe} safe</span>
                                    <span class="vp:ml-auto" data-review-status>
                                        {c.review ? (
                                            <span class="vp:badge vp:badge-sm">
                                                Reviewed by {c.review.by} · {when(c.review.at)}
                                            </span>
                                        ) : (
                                            <button type="button" class="vp:btn vp:btn-xs" data-mark-reviewed onclick={() => review(c)}>
                                                Mark reviewed
                                            </button>
                                        )}
                                    </span>
                                </div>
                                <ul class="vp:mt-2 vp:text-sm">
                                    {c.items.map((i) => (
                                        <li data-change-item>
                                            <span class={`vp:badge vp:badge-xs vp:mr-2 ${i.breaking ? "vp:badge-error" : "vp:badge-success"}`}>
                                                {i.breaking ? "Breaking" : "Safe"}
                                            </span>
                                            {describe(i)}
                                        </li>
                                    ))}
                                </ul>
                                <details class="vp:mt-2" open={idx == 0} ontoggle={(e: any) => e.target.open && loadImpact(c.id)}>
                                    <summary class="vp:text-sm vp:cursor-pointer">Impact: what will break</summary>
                                    <div class="vp:mt-2">{ImpactList(impacts[c.id])}</div>
                                </details>
                            </div>
                        ))
                    )}
                    <div class="vp:block" data-snapshots>
                        <h4 class="vp:font-bold vp:text-sm vp:mb-1">History</h4>
                        <ul class="vp:text-sm">
                            {data.snapshots.map((s, idx) => (
                                <li data-snapshot-row>
                                    {when(s.takenAt)} · {s.dropped ? "table dropped" : `${s.columns} columns`}
                                    {idx == 0 ? " · current" : ""}
                                </li>
                            ))}
                        </ul>
                    </div>
                </div>
            );
        },
    };
};
