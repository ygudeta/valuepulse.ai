import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";

interface ProjectImportPanel {
    tableId: string | number;
}

const body = (r: any) => (r && r.data && typeof r.data === "object" && !Array.isArray(r.data) ? r.data : r);

/** Marks a value as brought in by a project import: the import's name and date. */
const Origin = (name: string, at: string) => (
    <span class="vp:sh-status-badge vp:ml-2" data-import-origin style="--color: var(--color-info);">
        {$L.l14442.replace("%name%", name).replace("%when%", $U.date.local(at))}
    </span>
);
const Person = () => (
    <span class="vp:sh-status-badge vp:ml-2" data-origin-person style="--color: var(--color-warning);">
        {$L.l14460}
    </span>
);

const STATUS_COLOR: Record<string, string> = { passed: "var(--color-success)", failed: "var(--color-error)", warning: "var(--color-warning)" };

/**
 * What a project import added to this table: description, tags, column documentation, model lineage and last test status,
 * each with its origin. A text a person edited stays and shows the person as its origin. All text is shown as plain text.
 */
export const ProjectImportPanel: m.ClosureComponent<ProjectImportPanel> = ({ attrs }) => {
    let data: any = null,
        loadedFor: string | number = attrs.tableId;
    const load = () =>
        $U.http
            .query({ url: "/catalog/imports/tables/:id", method: "GET", params: { id: loadedFor }, background: true } as any)
            .then((r: any) => (data = body(r)))
            .catch(() => (data = null))
            .finally(() => m.redraw());
    const statusText = (s: string) => ({ passed: $L.l14453, failed: $L.l14454, warning: $L.l14455 })[s] ?? $L.l14456;
    load();
    return {
        view: ({ attrs: current }) => {
            if (current.tableId !== loadedFor) {
                loadedFor = current.tableId;
                data = null;
                load();
            }
            if (!data?.hasImport) return null;
            return (
                <section class="vp:my-3 vp:rounded-box vp:border vp:border-base-300 vp:p-3" data-project-import-details aria-label={$L.l14451}>
                    {data.description && (
                        <div class="vp:mt-1" data-import-description>
                            <small>{$L.l14452}</small>
                            <p>
                                {data.description.text}
                                {Origin(data.description.import, data.description.importedAt)}
                                {data.description.kept && Person()}
                            </p>
                        </div>
                    )}
                    {data.tags?.length > 0 && (
                        <div class="vp:mt-2" data-import-tags>
                            <small>{$L.l14447}</small>
                            <p class="vp:mt-1 vp:flex vp:flex-wrap vp:gap-2">
                                {data.tags.map((t: any) => (
                                    <span class="vp:badge vp:badge-outline" data-import-tag title={$L.l14442.replace("%name%", t.import).replace("%when%", $U.date.local(t.importedAt))}>
                                        {t.name}
                                    </span>
                                ))}
                            </p>
                            <small class="vp:text-ash">{$L.l14442.replace("%name%", data.tags[0].import).replace("%when%", $U.date.local(data.tags[0].importedAt))}</small>
                        </div>
                    )}
                    {data.columns?.length > 0 && (
                        <div class="vp:mt-2" data-import-columns>
                            <small>{$L.l14446}</small>
                            <ul class="vp:mt-1 vp:text-sm">
                                {data.columns.map((c: any) => (
                                    <li>
                                        <b>{c.name}</b>: {c.text}
                                        {Origin(c.import, c.importedAt)}
                                        {c.kept && Person()}
                                    </li>
                                ))}
                            </ul>
                        </div>
                    )}
                    {(data.upstream?.length > 0 || data.downstream?.length > 0) && (
                        <div class="vp:mt-2" data-import-lineage>
                            <small>{$L.l14443}</small>
                            <p class="vp:text-sm">
                                {data.upstream.map((u: any) => (
                                    <span class="vp:mr-3" data-import-upstream>
                                        {u.name}
                                        {Origin(u.import, u.importedAt)}
                                    </span>
                                ))}
                            </p>
                            {data.downstream?.length > 0 && (
                                <p class="vp:text-sm vp:text-ash" data-import-downstream>
                                    {$L.l14444}: {data.downstream.length}
                                </p>
                            )}
                        </div>
                    )}
                    {data.tests?.length > 0 && (
                        <div class="vp:mt-2" data-import-tests>
                            <small>{$L.l14445}</small>
                            <p class="vp:mt-1 vp:flex vp:flex-wrap vp:gap-2">
                                {data.tests.map((t: any) => (
                                    <span class="vp:sh-status-badge" data-import-test data-status={t.value} title={$L.l14442.replace("%name%", t.import).replace("%when%", $U.date.local(t.importedAt))} style={`--color: ${STATUS_COLOR[t.value] ?? "var(--color-base-content)"};`}>
                                        {t.name}: {statusText(t.value)}
                                    </span>
                                ))}
                            </p>
                        </div>
                    )}
                    {data.stale && (
                        <p class="vp:mt-2 vp:text-sm vp:text-ash" data-import-stale-note>
                            {$L.l14438}
                        </p>
                    )}
                </section>
            );
        },
    };
};
