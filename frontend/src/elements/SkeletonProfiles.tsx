import m from "mithril";
import { $U } from "@core/utilities";

interface SkeletonProfiles {
    repeat?: number;
}

export const SkeletonProfiles: m.Component<SkeletonProfiles> = {
    view: ({ attrs: { repeat = 4 } }) => (
        <ul class="vp:grid vp:gap-5">
            {Array(repeat)
                .fill(0)
                .map(() => (
                    <li class="vp:flex vp:items-center vp:gap-3">
                        <div class="vp:mask vp:size-8.5 vp:animate-pulse vp:bg-ash/40 vp:mask-squircle"></div>
                        <div class="vp:grid vp:grow vp:gap-1.5">
                            <p class="vp:h-3 vp:skeleton" style={`width:${$U.random.between(30, 60)}%`}></p>
                            <small class="vp:h-1.5 vp:skeleton" style={`width:${$U.random.between(50, 80)}%`}></small>
                        </div>
                    </li>
                ))}
        </ul>
    ),
};
