import m from "mithril";
import { $U } from "@core/utilities";

interface SkeletonTable {
    repeat?: number;
    border?: boolean;
    plain?: boolean;
    className?: string;
}

export const SkeletonTable: m.Component<SkeletonTable> = {
    view: ({ attrs: { plain, repeat = 7, border, className = "" } }) => (
        <div
            data-list-plain={plain}
            class={`vp:sh-list-table ${border ? "vp:border vp:border-base-content/7 vp:shadow-none!" : ""} ${className}`.trim()}
            onbeforeupdate={() => false}
        >
            <table class="vp:table">
                <tbody>
                    {Array(repeat)
                        .fill(0)
                        .map((_, index) => (
                            <tr class={index == 0 ? "vp:bg-base-200/50" : undefined}>
                                <td>
                                    <div class="vp:size-4.5 vp:skeleton"></div>
                                </td>
                                <td class="vp:w-1/2">
                                    <div
                                        class={`vp:my-1 vp:skeleton ${index == 0 ? "vp:h-3" : "vp:h-6"}`}
                                        style={`width:${$U.random.between(30, 70)}%`}
                                    ></div>
                                </td>
                                <td class="vp:w-1/2">
                                    <div class="vp:h-3 vp:skeleton" style={`width:${$U.random.between(50, 80)}%`}></div>
                                </td>
                                <td>
                                    <div class="vp:size-6 vp:skeleton"></div>
                                </td>
                            </tr>
                        ))}
                </tbody>
            </table>
        </div>
    ),
};
