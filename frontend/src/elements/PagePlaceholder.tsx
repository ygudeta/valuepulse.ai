import m from "mithril";

interface PagePlaceholder {
    theme?: keyof typeof themes;
    icon?: string;
    title?: string;
    description?: string;
    className?: string;
}

const themes = {
    warning: {
        card: "vp:border-warning/22",
        grid: "vp:bg-[linear-gradient(oklch(from_var(--color-warning)_l_c_h/0.1)_1px,transparent_1px),linear-gradient(90deg,oklch(from_var(--color-warning)_l_c_h/0.1)_1px,transparent_1px)]",
        icon: "vp:text-warning",
    },
    info: {
        card: "vp:border-info/16",
        grid: "vp:bg-[linear-gradient(oklch(from_var(--color-info)_l_c_h/0.06)_1px,transparent_1px),linear-gradient(90deg,oklch(from_var(--color-info)_l_c_h/0.06)_1px,transparent_1px)]",
        icon: "vp:text-info",
    },
    primary: {
        card: "vp:border-primary/16",
        grid: "vp:bg-[linear-gradient(oklch(from_var(--color-primary)_l_c_h/0.06)_1px,transparent_1px),linear-gradient(90deg,oklch(from_var(--color-primary)_l_c_h/0.06)_1px,transparent_1px)]",
        icon: "vp:text-primary",
    },
    secondary: {
        card: "vp:border-secondary/16",
        grid: "vp:bg-[linear-gradient(oklch(from_var(--color-secondary)_l_c_h/0.06)_1px,transparent_1px),linear-gradient(90deg,oklch(from_var(--color-secondary)_l_c_h/0.06)_1px,transparent_1px)]",
        icon: "vp:text-secondary",
    },
    success: {
        card: "vp:border-success/16",
        grid: "vp:bg-[linear-gradient(oklch(from_var(--color-success)_l_c_h/0.06)_1px,transparent_1px),linear-gradient(90deg,oklch(from_var(--color-success)_l_c_h/0.06)_1px,transparent_1px)]",
        icon: "vp:text-success",
    },
};

export const PagePlaceholder: m.Component<PagePlaceholder> = {
    view: ({ attrs: { theme = "primary", icon, title, description, className = "" } }) => {
        const palette = themes[theme];
        return (
            <div class={`PagePlaceholder ${className}`.trim()}>
                <div data-palette-card class={palette.card}>
                    <div class={palette.grid} />
                    {icon && <i class={`${icon} ${palette.icon}`.trim()} />}
                    {title && <h2>{title}</h2>}
                    {description && <p>{description}</p>}
                </div>
            </div>
        );
    },
};
