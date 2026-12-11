import m from "mithril";
import { $L } from "@core/locales";

/**
 * What the dashboard analyst found in the returned data, above the widgets: the bottom line, then anything a
 * reader must know before trusting the charts (e.g. "Data feed changed in Feb 2026"), with key findings on demand.
 */

type Warning = { title: string; detail?: string; likelyCause?: string; at?: string; widgets?: Array<string> };
export type BoardAnalysis = { headline?: string; warnings?: Array<Warning>; findings?: Array<string> };

const causeLabel = (cause?: string) => (cause == "data feed" ? $L.l1092 : cause == "real change" ? $L.l1093 : $L.l1094);

export const BIBoardAnalysis: m.ClosureComponent<{ analysis?: BoardAnalysis | null; filtered?: boolean }> = () => {
    let showFindings = false;
    // the first warning is open; the rest show their title until clicked (keeps the charts in view)
    const open = new Set<number>([0]);
    return {
        view: ({ attrs: { analysis, filtered } }) => {
            if (!analysis || (!analysis.headline && !analysis.warnings?.length)) return null;
            const warnings = analysis.warnings ?? [],
                findings = analysis.findings ?? [];
            return (
                <section class="BIBoardAnalysis" data-has-warning={!!warnings.length}>
                    {analysis.headline && (
                        <p data-headline>
                            <i class="vp:i-[hugeicons--ai-idea]" />
                            <span>{analysis.headline}</span>
                            {/* written from the whole data when the board was built: the filters don't change it */}
                            {filtered && <small data-unfiltered>{$L.l6206}</small>}
                        </p>
                    )}
                    {warnings.map((w, i) => (
                        <div
                            data-warning={w.likelyCause || "unknown"}
                            data-open={open.has(i)}
                            onclick={() => (open.has(i) ? open.delete(i) : open.add(i))}
                        >
                            <i class="vp:i-[hugeicons--alert-02]" />
                            <div>
                                <b>
                                    {w.title}
                                    <small>{causeLabel(w.likelyCause)}</small>
                                </b>
                                {open.has(i) && w.detail && <p>{w.detail}</p>}
                                {open.has(i) && !!w.widgets?.length && (
                                    <small data-affects>
                                        {$L.l1095} {w.widgets.slice(0, 4).join(", ")}
                                        {w.widgets.length > 4 ? "…" : ""}
                                    </small>
                                )}
                            </div>
                        </div>
                    ))}
                    {!!findings.length && (
                        <div data-findings>
                            <button type="button" data-link onclick={() => (showFindings = !showFindings)}>
                                {$L.l1096.replace("%n%", String(findings.length))}
                                <i
                                    class={
                                        showFindings
                                            ? "vp:i-[solar--alt-arrow-down-linear]"
                                            : "vp:i-[solar--alt-arrow-right-linear]"
                                    }
                                />
                            </button>
                            {showFindings && (
                                <ul>
                                    {findings.map((f) => (
                                        <li>{f}</li>
                                    ))}
                                </ul>
                            )}
                        </div>
                    )}
                </section>
            );
        },
    };
};
