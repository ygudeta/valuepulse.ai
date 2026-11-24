import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import { $A } from "@core/associatives";
import { DialogControls } from "@elements/DialogControls";
import type { OntologyReviewContext } from "@modules/products/OntologyReview";

type Match = {
    name: string;
    description?: string;
    tableHint?: string;
    table?: string;
    tableName?: string;
    score: number;
    attributes: number;
    attributesMatched?: number;
    unmatchedAttributes?: Array<string>;
};
type Table = { key: string; name: string; columns: number };
type Preview = {
    format: string;
    domain?: string;
    entities: Array<Match>;
    tables: Array<Table>;
    unmatchedTables: Array<Table>;
    relationships: number;
    relationshipsKept: number;
    rules: number;
    rulesKept: number;
    hasOntology: boolean;
    certified: boolean;
    warnings: Array<string>;
};

interface OntologyImport extends VPTypeApp.DialogAttributes {
    ctx: OntologyReviewContext;
    /** Called with the new ontology after it is applied (the page reloads its graph). */
    onApplied?: () => void;
}

/**
 * Build this product's ontology from an ontology file: an export of another product (ValuePulse JSON, Turtle, OWL,
 * JSON-LD) or any OWL model. Classes are matched to this product's tables and properties to columns; relationships and
 * decision rules come along when both ends match. The result is a draft to review and certify.
 */
export const OntologyImport: m.ClosureComponent<OntologyImport> = ({ attrs }) => {
    const { ctx } = attrs,
        dialog = attrs as Required<VPTypeApp.DialogAttributes>;
    dialog._screen.mode = "drawer";
    dialog._screen.size = "large";
    dialog._screen.controls = true;
    let file: { name: string; content: string } | null = null,
        preview: Preview | null = null,
        mapping: Record<string, string> = {},
        addUnmatched = true,
        busy: "" | "read" | "preview" | "apply" = "",
        error = "";
    const call = (path: string, body: object) =>
        $U.http
            .query<any>({ url: path, method: "POST", params: { id: ctx.productId() }, body, background: true })
            .then((r: any) => r?.data ?? r);
    const runPreview = () => {
        if (!file) return;
        busy = "preview";
        error = "";
        call($V.api.endpoints.products.ontologyTemplatePreview, { fileName: file.name, content: file.content, mapping })
            .then((p: Preview) => (preview = p))
            .catch((e: any) => ((error = e?.response?.message || $L.l104), (preview = null)))
            .finally(() => ((busy = ""), m.redraw()));
    };
    const pick = (input: HTMLInputElement) => {
        const f = input.files?.[0];
        if (!f) return;
        busy = "read";
        mapping = {};
        f.text()
            .then((content) => {
                file = { name: f.name, content };
                runPreview();
            })
            .catch(() => ((error = $L.l104), (busy = "")))
            .finally(m.redraw);
    };
    const apply = () => {
        if (!file || !preview) return;
        if (preview.hasOntology && !confirm(preview.certified ? $L.l4059 : $L.l4060)) return;
        busy = "apply";
        error = "";
        call($V.api.endpoints.products.ontologyTemplateApply, { fileName: file.name, content: file.content, mapping, addUnmatchedTables: addUnmatched })
            .then((graph: any) => {
                ctx.apply(graph);
                attrs.onApplied?.();
                $U.toast.open({ type: "success", message: $L.l4061 });
                $U.dialog.close(attrs);
            })
            .catch((e: any) => (error = e?.response?.message || $L.l104))
            .finally(() => ((busy = ""), m.redraw()));
    };
    return {
        view: () => {
            const matched = preview?.entities.filter((e) => e.table).length ?? 0;
            return (
                <article class="OntologyImport">
                    <header>
                        <div>
                            <h3 class="vp:sh-text-gradient-linear vp:text-xl">{$L.l4045}</h3>
                            <p class="vp:text-xs vp:opacity-70">{$L.l4046}</p>
                        </div>
                        {m(DialogControls, { dialog: attrs })}
                    </header>
                    <label data-file>
                        <i class={busy == "read" || busy == "preview" ? $A.icons.ui.spinnerRing : "vp:i-[hugeicons--file-import]"} />
                        <span>
                            <b>{file ? file.name : $L.l4047}</b>
                            <small>{$L.l4048}</small>
                        </span>
                        <input type="file" accept=".json,.ttl,.owl,.rdf,.xml,.jsonld" onchange={(e: Event) => pick(e.target as HTMLInputElement)} />
                    </label>
                    {error && <div class="vp:alert vp:alert-error vp:text-sm">{error}</div>}
                    {preview && (
                        <>
                            <div data-summary>
                                <span>
                                    <b>{preview.format}</b>
                                    {preview.domain && <small> · {preview.domain}</small>}
                                </span>
                                <span data-good={matched == preview.entities.length ? "" : undefined}>
                                    {$L.l4049.replace("%m%", String(matched)).replace("%n%", String(preview.entities.length))}
                                </span>
                                <span>{$L.l4050.replace("%m%", String(preview.relationshipsKept)).replace("%n%", String(preview.relationships))}</span>
                                <span>{$L.l4051.replace("%m%", String(preview.rulesKept)).replace("%n%", String(preview.rules))}</span>
                            </div>
                            {preview.warnings.map((w) => (
                                <div class="vp:alert vp:alert-warning vp:text-sm">{w}</div>
                            ))}
                            <table class="vp:table vp:table-sm" data-matches>
                                <thead>
                                    <tr>
                                        <th>{$L.l4052}</th>
                                        <th>{$L.l4053}</th>
                                        <th>{$L.l4054}</th>
                                    </tr>
                                </thead>
                                <tbody>
                                    {preview.entities.map((e) => (
                                        <tr data-unmatched={e.table ? undefined : ""}>
                                            <td>
                                                <b>{e.name}</b>
                                                {e.tableHint && <small>{$L.l4055.replace("%t%", e.tableHint)}</small>}
                                            </td>
                                            <td>
                                                <select
                                                    class="vp:select vp:select-sm vp:w-full"
                                                    value={e.table ?? ""}
                                                    onchange={(ev: Event) => {
                                                        mapping[e.name] = (ev.target as HTMLSelectElement).value;
                                                        runPreview();
                                                    }}
                                                >
                                                    <option value="">{$L.l4056}</option>
                                                    {preview!.tables.map((t) => (
                                                        <option value={t.key}>{t.name}</option>
                                                    ))}
                                                </select>
                                            </td>
                                            <td>
                                                {e.table ? (
                                                    <span title={(e.unmatchedAttributes ?? []).join(", ")}>
                                                        {e.attributesMatched ?? 0}/{e.attributes}
                                                        {!!e.unmatchedAttributes?.length && <small> · {$L.l4057.replace("%a%", e.unmatchedAttributes.join(", "))}</small>}
                                                    </span>
                                                ) : (
                                                    <small>{$L.l4058}</small>
                                                )}
                                            </td>
                                        </tr>
                                    ))}
                                </tbody>
                            </table>
                            {preview.unmatchedTables.length > 0 && (
                                <label data-extra>
                                    <input type="checkbox" class="vp:checkbox vp:checkbox-sm" checked={addUnmatched} onchange={(e: Event) => (addUnmatched = (e.target as HTMLInputElement).checked)} />
                                    <span>
                                        {$L.l4062.replace("%n%", String(preview.unmatchedTables.length))}
                                        <small>{preview.unmatchedTables.map((t) => t.name).join(", ")}</small>
                                    </span>
                                </label>
                            )}
                            <footer>
                                <small>{preview.hasOntology ? (preview.certified ? $L.l4059 : $L.l4060) : $L.l4063}</small>
                                <button type="button" class="vp:btn vp:btn-sm vp:btn-primary vp:ml-auto" disabled={!!busy || matched == 0} onclick={apply}>
                                    <i class={busy == "apply" ? $A.icons.ui.spinnerRing : "vp:i-[hugeicons--file-import]"} />
                                    {$L.l4064}
                                </button>
                            </footer>
                        </>
                    )}
                </article>
            );
        },
    };
};

/** Header button: build the ontology from a file (also when the product has no ontology yet). */
export const OntologyImportButton: m.Component<{ ctx: OntologyReviewContext; onApplied?: () => void }> = {
    view: ({ attrs: { ctx, onApplied } }) => (
        <button type="button" class="vp:btn vp:btn-xs" data-import-button title={$L.l4046} onclick={() => $U.dialog.open(OntologyImport, { ctx, onApplied })}>
            <i class="vp:i-[hugeicons--file-import]" />
            {$L.l4065}
        </button>
    ),
};
