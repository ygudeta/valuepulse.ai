import m from "mithril";
import { $L } from "@core/locales";
import { $V } from "@core/values";
import { $A } from "@core/associatives";

const linkProps = (link: string) => ({
    href: link,
    disabled: $V.routes.resolved.route == link,
    className: "vp:btn vp:join-item",
});

export const BOLinks: m.Component = {
    onbeforeupdate: () => false,
    view: () => (
        <div class="vp:join">
            {m(
                m.route.Link,
                linkProps($V.routes.list.boCompanies),
                <>
                    <i class={$A.icons.ui.building} />
                    {$L.l742}
                </>,
            )}
            {m(
                m.route.Link,
                linkProps($V.routes.list.boAdmins),
                <>
                    <i class={$A.icons.ui.manager} />
                    {$L.l743}
                </>,
            )}
            {m(
                m.route.Link,
                linkProps($V.routes.list.boUsage),
                <>
                    <i class="vp:i-[hugeicons--analytics-01]" />
                    {$L.l5586}
                </>,
            )}
            {m(
                m.route.Link,
                linkProps($V.routes.list.boBilling),
                <>
                    <i class="vp:i-[hugeicons--invoice-03]" />
                    {$L.l5621}
                </>,
            )}
        </div>
    ),
};
