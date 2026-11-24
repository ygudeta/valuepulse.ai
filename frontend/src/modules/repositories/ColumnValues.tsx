import m from "mithril";
import { $L } from "@core/locales";

/**
 * Value dictionary of a categorical column on the table Details tab (read-only): every stored value with its row count
 * and what it means. Meanings start as AI drafts; people confirm or correct them in the column's edit panel (pencil),
 * which certifies them. Certified meanings are what PulseIQ's SQL generation reads.
 */
export const ColumnValues: m.Component<{ definition: VPTypeRepositories.RepositoryDefinitionFull }> = {
    view: ({ attrs: { definition } }) => {
        const values = definition.values ?? [];
        if (!values.length) return null;
        const pending = values.filter((v) => v.meaningBy !== "person").length;
        return (
            <details data-column-values>
                <summary title={$L.l1935}>
                    <i class="vp:i-[tabler--list-details]" />
                    {$L.l1929.replace("%n%", String(values.length))}
                    <span data-pending={pending > 0}>
                        {pending > 0 ? $L.l1930.replace("%n%", String(pending)) : $L.l1931}
                    </span>
                </summary>
                <ul>
                    {values.map((v) => (
                        <li data-certified={v.meaningBy === "person"}>
                            <code>{v.value === "" ? "' '" : v.value}</code>
                            <small>{Number(v.count).toLocaleString()}</small>
                            <span>{v.meaning || "—"}</span>
                            {v.meaningBy === "person" ? (
                                <i class="vp:i-[tabler--rosette-discount-check]" title={$L.l1936} />
                            ) : v.meaning ? (
                                <em>{$L.l1937}</em>
                            ) : null}
                        </li>
                    ))}
                </ul>
                {pending > 0 && <p>{$L.l1941}</p>}
            </details>
        );
    },
};
