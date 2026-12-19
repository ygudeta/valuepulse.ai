import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";

/**
 * Catalog trust signals shown next to a product: Deprecated (reason, date, "Use this instead" link) and use over
 * the last 30 days as counts. Counts only: no person's name is ever shown here.
 */
export type Deprecation = VPTypeProducts.Deprecation;
export type Usage = VPTypeProducts.Usage;

const day = (v?: string | null) => (v ? $U.date.local(v as any) : "");

/** "12 queries · 2 boards · 3 people in the last 30 days" */
export const usageText = (u?: Usage | null) =>
    !u
        ? ""
        : $L.l14241
              .replace("%queries%", String(u.queries ?? 0))
              .replace("%boards%", String(u.boards ?? 0))
              .replace("%people%", String(u.people ?? 0))
              .replace("%days%", String(u.days ?? 30));

/** "Deprecated 18 Dec 2026: reason" */
export const deprecationText = (d: Deprecation) =>
    $L.l14235.replace("%date%", day(d.at)).replace("%reason%", d.reason ?? "");

/** The deprecation as a plain sentence (toasts and warnings): reason, and the replacement when there is one */
export const deprecationWarning = (name: string, d: Deprecation) =>
    $L.l14244.replace("%name%", name).replace("%reason%", d.reason ?? "") +
    (d.replacementName ? " " + $L.l14245.replace("%name%", d.replacementName) : "");

/** The "Use this instead" link to the replacement's page */
export const UseInstead: m.Component<{ deprecated: Deprecation }> = {
    view: ({ attrs: { deprecated } }) =>
        deprecated.replacementId ? (
            m(
                m.route.Link,
                {
                    href: `/products/${deprecated.replacementId}`,
                    class: "vp:link vp:link-primary",
                    "data-use-instead": "",
                    onclick: (e: Event) => e.stopPropagation(),
                },
                `${$L.l14234}: ${deprecated.replacementName ?? ""}`.trim(),
            )
        ) : null,
};

/** The Deprecated badge, its reason and date, the retire date and "Use this instead" */
export const DeprecationNotice: m.Component<{ deprecated: Deprecation; banner?: boolean }> = {
    view: ({ attrs: { deprecated, banner } }) => (
        <div data-trust-deprecation role={banner ? "alert" : undefined} class={banner ? "vp:alert vp:alert-warning" : undefined}>
            <span data-trust-deprecated>
                <i class="vp:i-[solar--danger-triangle-bold-duotone] vp:text-warning" />
                {$L.l14231}
            </span>
            <small data-trust-reason>{deprecationText(deprecated)}</small>
            {deprecated.retireOn && <small data-trust-retire>{$L.l14236.replace("%date%", day(deprecated.retireOn))}</small>}
            {m(UseInstead, { deprecated })}
        </div>
    ),
};

/** Usage counts line */
export const UsageLine: m.Component<{ usage?: Usage | null }> = {
    view: ({ attrs: { usage } }) =>
        usage ? (
            <small data-trust-usage title={usageText(usage)}>
                {usageText(usage)}
            </small>
        ) : null,
};
