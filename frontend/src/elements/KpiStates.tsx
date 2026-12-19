import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";

/*
 * The loading, empty and error states of a KPI card, shared by PulseIQ answers, AutoChart and PulseBI widgets
 * so the same situation looks and reads the same everywhere (styles in widgets.css).
 */

export const kpiMissing = (value: unknown) => value === null || value === undefined || String(value).trim() === "";

export const KpiSkeleton: m.Component = {
    view: () => (
        <div data-kpi-card data-state="loading" role="status" aria-busy="true" aria-label={$L.l2543}>
            <span />
            <span />
            <span />
        </div>
    ),
};

/** Takes the place of the change line under a "—" value. */
export const KpiEmptyNote: m.Component = {
    view: () => <small data-kpi-note="empty">{$L.l6788}</small>,
};

/** Last N days vs the N before, as a business reader reads it: "▲ 2.1 pts vs previous 30 days" in good/bad colour. */
export const KpiCompare = (compare: any, format?: string) => {
    const change = $U.number.kpiChange(compare, format);
    if (!change) return null;
    return (
        <small data-kpi-compare={change.tone} title={$L.l1089.replace("%d%", String(compare.asOf ?? "").slice(0, 10))}>
            <span>
                <i aria-hidden="true">{change.direction == "up" ? "▲" : change.direction == "down" ? "▼" : "▬"}</i>{" "}
                {change.text} {$L.l1084.replace("%n%", String(compare.days ?? 30))}
            </span>
            <span data-kpi-recent>
                {$L.l1085
                    .replace("%n%", String(compare.days ?? 30))
                    .replace("%v%", String($U.number.formatted(Number(compare.current), format)))}
            </span>
        </small>
    );
};

/** The same change in words, for the card's screen-reader sentence ("" when there is nothing to compare). */
export const kpiChangeWords = (compare: any, format?: string) => {
    const c = $U.number.kpiChange(compare, format);
    return c
        ? [
              c.direction == "up" ? $L.l6786.toLowerCase() : c.direction == "down" ? $L.l6787.toLowerCase() : "",
              c.text,
              $L.l1084.replace("%n%", String(compare.days ?? 30)),
          ]
              .filter(Boolean)
              .join(" ")
        : "";
};

export const KpiError: m.Component<{ onretry: () => void }> = {
    view: ({ attrs }) => (
        <div data-chart-empty data-state="error" role="alert">
            <p>{$L.l104}</p>
            <button
                type="button"
                class="vp:btn vp:btn-ghost vp:btn-sm"
                onclick={(e: Event) => {
                    // a dashboard widget selects itself on click: retrying is not selecting
                    e.stopPropagation();
                    attrs.onretry();
                }}
            >
                {$L.l6789}
            </button>
        </div>
    ),
};
