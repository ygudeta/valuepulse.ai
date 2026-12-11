import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import { figureText } from "@modules/repositories/figureText";
import { $A } from "@core/associatives";

export const ProductCounts: m.Component<{ entity: VPTypeProducts.CompoundLight }> = {
    view: ({ attrs: { entity } }) =>
        entity.kit == "360" ? (
            <span>
                <i class={$A.safe.icon("repository", "360")} />
                <b>{entity.assets?.length || 0}</b>
                {$A.safe.label("figure", "assets")}
                <em>|</em>
                {$L.l160}
            </span>
        ) : (
            <span>
                <i class={$A.safe.icon("repository", entity?.repository?.type)} />
                <b>{figureText(entity.repository?.figure?.value)}</b>
                {$A.safe.label("figure", entity.repository?.figure?.label)}
                <em>|</em>
                {$U.text.ellipsis(entity.connection?.platform?.label, 15)}
            </span>
        ),
};
