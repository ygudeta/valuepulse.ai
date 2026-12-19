import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";

interface SourceDetailsPanel {
    tableId: string | number;
    /** called after a source description was accepted, so the page shows the new text */
    onAccepted?: () => void;
}

const URL_TABLE = "/catalog/source/tables/:id";
const body = (r: any) => (r && r.data && typeof r.data === "object" && !Array.isArray(r.data) ? r.data : r);

/** Marks a value as brought in from the source: "From source" with the platform and the time of the sync. */
const FromSource = (platform: string, syncedAt: string) => (
    <span class="vp:sh-status-badge vp:ml-2" data-from-source title={$L.l14318.replace("%platform%", platform).replace("%when%", $U.date.local(syncedAt))}
        style="--color: var(--color-info);">
        {$L.l14317} · {platform} · {$U.date.local(syncedAt)}
    </span>
);

/**
 * What the warehouse catalog holds for this table: description (beside the page's own text when they differ, with
 * "Accept source value"), tags or labels, owners, column descriptions and a read-only "Source access" list.
 */
export const SourceDetailsPanel: m.ClosureComponent<SourceDetailsPanel> = ({ attrs }) => {
    let data: any = null,
        busy = 0,
        loadedFor: string | number = attrs.tableId;
    const load = () =>
        $U.http
            .query({ url: URL_TABLE, method: "GET", params: { id: loadedFor }, background: true } as any)
            .then((r: any) => (data = body(r)))
            .catch(() => (data = null))
            .finally(() => m.redraw());
    const accept = (detailId: number) => {
        busy = detailId;
        $U.http
            .query({ url: "/catalog/source/tables/:id/accept/:detail", method: "POST", params: { id: attrs.tableId, detail: detailId } } as any)
            .then(() => {
                $U.toast.open({ type: "success", message: $L.l14322 });
                attrs.onAccepted?.();
                return load();
            })
            .finally(() => ((busy = 0), m.redraw()));
    };
    const Describe = (label: string, d: any) =>
        d && (
            <div class="vp:mt-2" data-source-description>
                <small>{label}</small>
                {d.conflict ? (
                    <div class="vp:mt-1 vp:grid vp:gap-3 vp:sm:grid-cols-2" data-source-conflict>
                        <div>
                            <b class="vp:text-sm">{$L.l14319}</b>
                            <p>{d.current}</p>
                        </div>
                        <div>
                            <b class="vp:text-sm">{$L.l14320}</b>
                            {FromSource(d.platform, d.syncedAt)}
                            <p>{d.source}</p>
                            {d.canAccept && (
                                <button type="button" class="vp:btn vp:btn-xs vp:btn-primary vp:mt-1" data-testid="accept-source-value"
                                    disabled={busy === d.id} onclick={() => accept(d.id)}>
                                    {$L.l14321}
                                </button>
                            )}
                        </div>
                    </div>
                ) : (
                    <p>
                        {d.source}
                        {FromSource(d.platform, d.syncedAt)}
                    </p>
                )}
            </div>
        );
    load();
    return {
        view: ({ attrs: current }) => {
            if (current.tableId !== loadedFor) {
                // another table opened in the same panel: read its details
                loadedFor = current.tableId;
                data = null;
                load();
            }
            if (!data?.hasSource) return null;
            const colDescs = (data.columns ?? []).filter((c: any) => c.description);
            return (
                <section class="vp:my-3 vp:rounded-box vp:border vp:border-base-300 vp:p-3" data-source-details aria-label={$L.l14317}>
                    {Describe($L.l14320, data.description)}
                    {data.owners?.length > 0 && (
                        <div class="vp:mt-2" data-source-owners>
                            <small>{$L.l14325}</small>
                            <p>
                                {data.owners.map((o: any) => (
                                    <span class="vp:mr-3">
                                        {o.value}
                                        {FromSource(o.platform, o.syncedAt)}
                                    </span>
                                ))}
                            </p>
                        </div>
                    )}
                    {data.tags?.length > 0 && (
                        <div class="vp:mt-2" data-source-tags>
                            <small>{$L.l14326}</small>
                            <p class="vp:mt-1 vp:flex vp:flex-wrap vp:gap-2">
                                {data.tags.map((t: any) => (
                                    <span class="vp:badge vp:badge-outline" data-source-tag title={`${$L.l14317} · ${t.platform}`}>
                                        {t.name}
                                        {t.value ? `: ${t.value}` : ""}
                                    </span>
                                ))}
                            </p>
                            <small class="vp:text-ash">{$L.l14317} · {data.tags[0].platform} · {$U.date.local(data.tags[0].syncedAt)}</small>
                        </div>
                    )}
                    {colDescs.length > 0 && (
                        <div class="vp:mt-2" data-source-columns>
                            <small>{$L.l14327}</small>
                            <ul class="vp:mt-1 vp:text-sm">
                                {colDescs.map((c: any) => (
                                    <li>
                                        <b>{c.detail.column}</b>{c.description.conflict ? "" : ": " + c.description.source}
                                        {c.description.conflict ? Describe(c.detail.column, c.description) : FromSource(c.detail.platform, c.detail.syncedAt)}
                                    </li>
                                ))}
                            </ul>
                        </div>
                    )}
                    {data.grants?.length > 0 && (
                        <div class="vp:mt-3" data-source-access>
                            <small>{$L.l14323}</small>
                            <p class="vp:text-sm vp:text-ash">{$L.l14324}</p>
                            <table class="vp:table vp:table-sm vp:mt-1">
                                <tbody>
                                    {data.grants.map((g: any) => (
                                        <tr>
                                            <td>{g.name}</td>
                                            <td>{g.value}</td>
                                            <td>{FromSource(g.platform, g.syncedAt)}</td>
                                        </tr>
                                    ))}
                                </tbody>
                            </table>
                        </div>
                    )}
                </section>
            );
        },
    };
};
