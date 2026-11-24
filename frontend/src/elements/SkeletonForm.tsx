import m from "mithril";
import { $U } from "@core/utilities";

const skeletonBorder = "vp:skeleton vp:border vp:border-base-content/50 vp:opacity-20",
    inputCommon = () => (
        <div class="vp:grid vp:gap-2">
            <div class="vp:h-3.5 vp:skeleton" style={`width:${$U.random.between(20, 40)}%`}></div>
            <div class={`vp:h-8 vp:rounded-lg ${skeletonBorder}`}></div>
        </div>
    );

export const SkeletonForm: m.Component<{ repeat?: number }> = {
    view: ({ attrs: { repeat = 1 } }) => (
        <div class="vp:grid vp:gap-6 vp:pb-4" onbeforeupdate={() => false}>
            {Array(repeat)
                .fill(0)
                .map(() => (
                    <>
                        {inputCommon()}
                        {inputCommon()}
                        <div class="vp:grid vp:gap-2">
                            <div class="vp:h-3.5 vp:skeleton" style={`width:${$U.random.between(20, 40)}%`}></div>
                            <div class={`vp:h-24 ${skeletonBorder}`}></div>
                        </div>
                        <div class="vp:grid vp:gap-2">
                            <div class="vp:h-3.5 vp:skeleton" style={`width:${$U.random.between(20, 40)}%`}></div>
                            <div class="vp:grid vp:grid-cols-2 vp:gap-2">
                                <div class={`vp:h-14 ${skeletonBorder}`}></div>
                                <div class={`vp:h-14 ${skeletonBorder}`}></div>
                            </div>
                        </div>
                        {inputCommon()}
                    </>
                ))}
        </div>
    ),
};
