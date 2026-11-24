import m from "mithril";
import { $L } from "@core/locales";
import { FloatingPopper } from "@elements/FloatingPopper";

type Classification = NonNullable<VPTypeRepositories.RepositoryDefinitionFull["classification"]>;

export const KIND_LABEL: Record<string, string> = {
    identifier: $L.l1460,
    measure: $L.l1461,
    category: $L.l1462,
    datetime: $L.l1463,
    location: $L.l1464,
    text: $L.l1465,
    flag: $L.l1466,
};
export const SENSITIVITY_LABEL: Record<string, string> = {
    public: $L.l1467,
    internal: $L.l1468,
    confidential: $L.l1469,
    restricted: $L.l1470,
};

/** "high" ≥ 0.85, "medium" ≥ 0.6, else "low" (a person's choice is always high) */
export const confidenceLevel = (c?: Classification) =>
    c?.method == "person" ? "high" : (c?.confidence ?? 0) >= 0.85 ? "high" : (c?.confidence ?? 0) >= 0.6 ? "medium" : "low";

/**
 * A column needs a person's look when: it isn't classified; the AI is unsure (< 85%); it is confidential or restricted
 * and no person confirmed it; the AI now suggests something else; or its values contradict its type.
 */
export const needsReview = (d: VPTypeRepositories.RepositoryDefinitionFull) => {
    const c = d.classification,
        st = (d as any).stewardship;
    if (!c?.attribute?.key || c.attribute.key == "class.unclassified") return true;
    if (st?.suggestedClassification) return true;
    if (c.method == "person" || st?.classificationBy == "person") return false;
    if (c.storageIssue) return true;
    return (c.confidence ?? 0) < 0.85 || c.sensitivity == "confidential" || c.sensitivity == "restricted";
};

/**
 * A column's classification at a glance: what it is (with its unit), how sensitive, and how sure we are. The detail
 * (the exact class, why, the values seen) is one hover away, so the table stays readable.
 */
export const ClassificationChips: m.Component<{ classification?: Classification }> = {
    view: ({ attrs: { classification: c } }) => {
        if (!c?.attribute?.key) return <span data-class-none>{$L.l082}</span>;
        const kind = c.kind ? KIND_LABEL[c.kind] ?? c.kind : c.semantic?.label,
            sens = c.sensitivity ?? "internal",
            level = confidenceLevel(c),
            how = c.method == "person" ? $L.l1471 : c.method == "pattern" ? $L.l1472 : $L.l1473;
        return m(FloatingPopper, {
            options: { trigger: "hover", arrow: true, placement: "left" },
            anchor: (
                <span data-class-chips>
                    <i data-confidence={level} title={`${how} · ${Math.round((c.confidence ?? 0) * 100)}%`} />
                    <b data-kind={c.kind}>
                        {kind}
                        {c.unit && <small> · {c.unit}</small>}
                    </b>
                    {sens != "internal" && (
                        <b data-sensitivity={sens}>
                            {(sens == "restricted" || sens == "confidential") && <i class="vp:i-[tabler--lock]" />}
                            {SENSITIVITY_LABEL[sens] ?? sens}
                            {!!c.regulations?.length && <small> · {c.regulations.join(", ")}</small>}
                        </b>
                    )}
                    {c.storageIssue && <i data-storage-issue class="vp:i-[tabler--alert-triangle]" />}
                </span>
            ),
            content: (
                <div data-class-detail>
                    <b>{c.attribute.label}</b>
                    <small>
                        {c.semantic?.label} · {how}
                        {c.method != "person" && ` · ${Math.round((c.confidence ?? 0) * 100)}%`}
                    </small>
                    {c.evidence && <p>{c.evidence}</p>}
                    {c.storageIssue && (
                        <p data-warn>
                            <i class="vp:i-[tabler--alert-triangle]" />
                            {c.storageIssue}
                        </p>
                    )}
                    {!!c.allowedValues?.length && (
                        <p>
                            <span>{$L.l1474}</span> {c.allowedValues.slice(0, 12).join(", ")}
                        </p>
                    )}
                </div>
            ),
        });
    },
};
