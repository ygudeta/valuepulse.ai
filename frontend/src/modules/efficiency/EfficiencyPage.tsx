import m from "mithril";
import { $L } from "@core/locales";
import { $A } from "@core/associatives";
import { PageWrapper } from "@elements/PageWrapper";
import { PagePlaceholder } from "@elements/PagePlaceholder";

export const EfficiencyPage: m.Component = {
    view: () =>
        m(
            PageWrapper,
            { className: "EfficiencyPage" },
            m(PagePlaceholder, {
                theme: "warning",
                icon: $A.icons.ui.chargeDT,
                title: $L.l611,
                description: $L.l612,
            }),
        ),
};
