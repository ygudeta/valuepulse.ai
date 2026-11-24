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

/** Keeps a submenu on screen: flips it to the other side, and lifts it when it would run off the bottom. */
const place = (ul: HTMLElement) => {
    ul.style.removeProperty("top");
    ul.removeAttribute("data-side");
    const r = ul.getBoundingClientRect(),
        li = ul.parentElement!.getBoundingClientRect();
    if (r.right > innerWidth - 8 && li.left - r.width > 8) ul.setAttribute("data-side", "left");
    else if (r.left < 8) ul.setAttribute("data-side", "right");
    const over = r.bottom - (innerHeight - 8);
    if (over > 0) ul.style.top = `${-6 - Math.min(over, r.top - 8)}px`;
};

/**
 * A menu with optional submenus. A submenu opens on hover or click and stays open briefly when the pointer leaves, so a
 * diagonal move into it doesn't close it; it opens to the side with room. `close` runs after any action. Falsy entries
 * are skipped, so callers can write `cond && item`.
 */
export const WorkIqMenu: m.ClosureComponent<{
    items: Array<WorkIqMenuItem | false | null | undefined>;
    close: () => void;
    flip?: boolean;
    className?: string;
}> = () => {
    let open = -1;
    let timer = 0;
    const set = (i: number) => {
        if (open != i) {
            open = i;
            m.redraw();
        }
    };
    /** Opens submenu i: at once when none is open (or on click), otherwise after a pause, so crossing other items on
     * the way into the open submenu doesn't switch it. Reaching the open submenu cancels a pending switch. */
    const show = (i: number, now = false) => {
        clearTimeout(timer);
        if (now || open == -1 || open == i) return set(i);
        timer = window.setTimeout(() => set(i), 300);
    };
    const hide = (i: number) => {
        clearTimeout(timer);
        timer = window.setTimeout(() => open == i && set(-1), 350);
    };
    return {
        onremove: () => clearTimeout(timer),
        view: ({ attrs: { items, close, flip, className } }) => {
            const list = items.filter(Boolean) as Array<WorkIqMenuItem>;
            // no leading, trailing or doubled dividers once items are filtered out
            const clean = list.filter(
                (it, i) => it != "divider" || (i > 0 && i < list.length - 1 && list[i - 1] != "divider"),
            );
            return (
                <ul data-wq-menu class={className} data-flip={flip}>
                    {clean.map((it, i) =>
                        it == "divider" ? (
                            <li data-divider />
                        ) : (
                            <li
                                data-has-sub={!!it.items}
                                data-open={open == i}
                                onmouseenter={() => (it.items ? show(i) : open != -1 && hide(open))}
                                onmouseleave={() => it.items && hide(i)}
                            >
                                <a
                                    data-disabled={it.disabled}
                                    data-danger={it.danger}
                                    onclick={(e: Event) => {
                                        e.stopPropagation();
                                        if (it.disabled) return;
                                        if (it.items) return show(i, true);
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
                                {it.items &&
                                    open == i &&
                                    m(
                                        "div[data-sub]",
                                        { oncreate: ({ dom }) => place(dom as HTMLElement) },
                                        m(WorkIqMenu, { items: it.items, close, flip, className: "" }),
                                    )}
                            </li>
                        ),
                    )}
                </ul>
            );
        },
    };
};
