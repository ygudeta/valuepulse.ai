import m from "mithril";

interface DisksProfile {
    disks: Array<VPTypeData.DiskView>;
    className?: string;
}

const progress = (value: number) =>
    value > 0.8
        ? "vp:progress vp:progress-error"
        : value > 0.6
          ? "vp:progress vp:progress-warning"
          : value > 0.4
            ? "vp:progress vp:progress-primary"
            : "vp:progress vp:progress-success";

export const DisksProfile: m.Component<DisksProfile> = {
    view: ({ attrs }) => (
        <ul class="DisksProfile">
            {attrs.disks.map(({ name, letter, used, capacity }) => (
                <li>
                    <span>
                        <b>{letter}</b> - {name}
                    </span>
                    <progress
                        class={progress(used.value / capacity.value)}
                        value={used.value}
                        max={capacity.value}
                    ></progress>
                    <small>
                        {used.label} / {capacity.label}
                    </small>
                </li>
            ))}
        </ul>
    ),
};
