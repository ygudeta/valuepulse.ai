import m from "mithril";
import { $L } from "@core/locales";
import { $A } from "@core/associatives";
import { PageWrapper } from "@elements/PageWrapper";
import { PagePlaceholder } from "@elements/PagePlaceholder";

export const RepositoriesPage: m.Component = {
    view: () =>
        m(
            PageWrapper,
            { className: "RepositoriesPage" },
            m(PagePlaceholder, {
                theme: "secondary",
                icon: $A.icons.ui.library,
                title: $L.l613,
            }),
        ),
};
