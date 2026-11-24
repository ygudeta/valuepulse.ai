import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { $A } from "@core/associatives";
import { PageWrapper } from "@elements/PageWrapper";
import { PagePlaceholder } from "@elements/PagePlaceholder";
import { AccessRisk } from "@modules/governance/AccessRisk";

export const GovernancePage: m.Component = {
    view: () =>
        m(
            PageWrapper,
            { className: "GovernancePage" },
            // Reviewing who can access data products needs the right to see product permissions.
            $U.auth.can($A.permissions.productPermissionsList, $A.scopes.products)
                ? m(AccessRisk)
                : m(PagePlaceholder, {
                      theme: "info",
                      icon: $A.icons.ui.shieldDT,
                      title: $L.l020,
                      description: $L.l021,
                  }),
        ),
};
