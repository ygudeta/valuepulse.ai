import m from "mithril";

export const SkeletonIntroduction: m.Component<{
    className?: string;
}> = {
    view: ({ attrs: { className = "" } }) => (
        <div class={`vp:grid vp:gap-6 vp:pb-12 ${className}`.trim()} onbeforeupdate={() => false}>
            <div class="vp:flex vp:flex-col vp:items-center vp:gap-4">
                <div class="vp:mask vp:size-13 vp:skeleton vp:mask-squircle"></div>
                <div class="vp:h-5 vp:w-1/3 vp:skeleton"></div>
                <div class="vp:h-2 vp:w-2/3 vp:skeleton"></div>
            </div>
            <div class="vp:grid vp:grid-cols-3 vp:gap-4">
                {Array(3)
                    .fill(0)
                    .map(() => (
                        <div class="vp:h-32 vp:skeleton vp:border vp:border-base-content/7"></div>
                    ))}
            </div>
        </div>
    ),
};
