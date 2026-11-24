import m from "mithril";
import { $U } from "@core/utilities";

export const SkeletonRecord: m.Component<{
    repeat?: number;
    variant?: boolean;
    className?: string;
}> = {
    view: ({ attrs: { repeat = 1, variant, className = "" } }) => (
        <div class={`vp:grid vp:gap-6 vp:p-5 vp:pb-12 ${className}`.trim()} onbeforeupdate={() => false}>
            {Array(repeat)
                .fill(0)
                .map(() => (
                    <>
                        <div class="vp:-mb-8 vp:flex vp:justify-between vp:gap-4">
                            <div
                                class="vp:h-4 vp:skeleton"
                                style={`width:calc(${$U.random.between(40, 70)}% - 3rem)`}
                            ></div>
                            <div class="vp:size-12 vp:skeleton"></div>
                        </div>
                        <div
                            class="vp:h-4 vp:skeleton"
                            style={`width:calc(${$U.random.between(30, 60)}% - 3rem)`}
                        ></div>
                        {variant || (
                            <div class="vp:h-3 vp:skeleton" style={`width:${$U.random.between(70, 100)}%`}></div>
                        )}
                        <div class="vp:grid vp:grid-cols-2 vp:gap-4">
                            <div class="vp:h-32 vp:skeleton"></div>
                            <div class="vp:h-32 vp:skeleton"></div>
                        </div>
                        <div class="vp:flex vp:justify-between vp:gap-4">
                            {Array(variant ? 1 : 7)
                                .fill(0)
                                .map(() => (
                                    <div class="vp:size-8 vp:skeleton"></div>
                                ))}
                        </div>
                        {variant || <div class="vp:h-36 vp:skeleton"></div>}
                        {Array(variant ? 2 : 3)
                            .fill(0)
                            .map(() => (
                                <div class="vp:grid vp:grid-cols-3 vp:gap-4">
                                    <div class="vp:h-4 vp:skeleton"></div>
                                    <div class="vp:col-span-2 vp:h-4 vp:skeleton"></div>
                                </div>
                            ))}
                    </>
                ))}
        </div>
    ),
};
