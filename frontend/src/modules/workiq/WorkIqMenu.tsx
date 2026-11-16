import m from "mithril";

/** One entry of a WorkIQ menu: an action, a submenu, or a divider (Google Drive style). */
export type WorkIqMenuItem =
    | "divider"
    | {
          label: string;
          icon?: string;
          shortcut?: string;
          badge?: string;
          disabled?: boolean;
          danger?: boolean;
          run?: () => unknown;
          items?: Array<WorkIqMenuItem | false | null | undefined>;
      };

export const isMac = /Mac|iPhone|iPad/.test(navigator.platform);
/** Google Drive's two-key shortcuts: Ctrl+C then a letter (shown ⌃C then F on a Mac). */
export const chord = (key: string) => (isMac ? `⌃C then ${key}` : `Ctrl+C then ${key}`);

/**
 * A menu with optional submenus (open on hover, to the right, or to the left near the screen edge). `close` runs after
 * any action. Falsy entries are skipped, so callers can write `cond && item`.
 */
export const WorkIqMenu: m.Component<{
    items: Array<WorkIqMenuItem | false | null | undefined>;
    close: () => void;
    flip?: boolean;
    className?: string;
}> = {
    view: ({ attrs: { items, close, flip, className } }) => {
        const list = items.filter(Boolean) as Array<WorkIqMenuItem>;
        // no leading, trailing or doubled dividers once items are filtered out
        const clean = list.filter(
            (it, i) => it != "divider" || (i > 0 && i < list.length - 1 && list[i - 1] != "divider"),
        );
        return (
            <ul data-wq-menu class={className} data-flip={flip}>
                {clean.map((it) =>
                    it == "divider" ? (
                        <li data-divider />
                    ) : (
                        <li data-has-sub={!!it.items}>
                            <a
                                data-disabled={it.disabled}
                                data-danger={it.danger}
                                onclick={(e: Event) => {
                                    e.stopPropagation();
                                    if (it.disabled || it.items) return;
                                    close();
                                    it.run?.();
                                }}
                            >
                                <i class={it.icon ?? ""} />
                                <span>{it.label}</span>
                                {it.badge && <em data-badge>{it.badge}</em>}
                                {it.shortcut && <kbd>{it.shortcut}</kbd>}
                                {it.items && (
                                    <i class="vp:i-[solar--alt-arrow-right-linear] vp:opacity-60" data-chevron />
                                )}
                            </a>
                            {it.items && m(WorkIqMenu, { items: it.items, close, flip, className: "" })}
                        </li>
                    ),
                )}
            </ul>
        );
    },
};
