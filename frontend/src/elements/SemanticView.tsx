import m from "mithril";
import { $L } from "@core/locales";
import { $A } from "@core/associatives";

interface SemanticView {
    list?: Array<VPTypeData.SemanticView>;
    title?: string;
    blur?: boolean;
    small?: boolean;
}

export const SemanticView: m.Component<SemanticView> = {
    view: ({ attrs: { list, title, small, blur = true } }) =>
        !!list?.length && (
            <div>
                {title && (
                    <h4
                        class={`vp:sticky vp:top-0 vp:z-1 vp:flex vp:justify-between vp:text-ash vp:font-stretch-ultra-condensed ${blur ? "vp:backdrop-blur-md" : "vp:bg-base-100"} ${small ? "vp:py-3" : "vp:py-4 vp:text-lg"}`}
                    >
                        {title}
                        <span>{list.length || 0}</span>
                    </h4>
                )}
                <table
                    class={`vp:table vp:overflow-hidden vp:rounded-xl vp:border vp:border-base-content/7 ${small ? "vp:table-sm" : ""}`.trim()}
                >
                    <thead class="vp:bg-ash/3 vp:text-xs">
                        <tr>
                            <th>{$L.l064}</th>
                            <th>{$L.l452}</th>
                            <th>{$L.l320}</th>
                        </tr>
                    </thead>
                    <tbody>
                        {list.map(({ type, display, name, label, expression, description, note }) => (
                            <tr>
                                <td>
                                    <div class="vp:flex vp:gap-3">
                                        <i
                                            class={`${$A.safe.icon("columns", type)} vp:mt-0.75 vp:shrink-0 vp:opacity-60`}
                                        />
                                        <p class="vp:grid">
                                            {display || label}
                                            {name && <span class="vp:text-xsx vp:opacity-70">{name}</span>}
                                        </p>
                                    </div>
                                </td>
                                <td class="vp:font-mono vp:text-smx vp:text-info">{expression}</td>
                                <td class="vp:text-xs vp:text-base-content/82">{note || description}</td>
                            </tr>
                        ))}
                    </tbody>
                </table>
            </div>
        ),
};
