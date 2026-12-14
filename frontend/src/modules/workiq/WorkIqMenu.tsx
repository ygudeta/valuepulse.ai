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

/** Whether the last thing the person did was a key press: a menu opened that way takes the focus. */
let byKeyboard = false;
document.addEventListener("keydown", () => (byKeyboard = true), true);
document.addEventListener("pointerdown", () => (byKeyboard = false), true);

/** The items of one menu (not of its submenus) that can take the focus. */
const focusable = (ul: Element) => [...ul.querySelectorAll<HTMLElement>(":scope > li > a:not([data-disabled])")];

/**
 * A menu with optional submenus. A submenu opens on hover or click and stays open briefly when the pointer leaves, so a
 * diagonal move into it doesn't close it; it opens to the side with room. `close` runs after any action. Falsy entries
 * are skipped, so callers can write `cond && item`.
 *
 * With the keyboard: opened by a key press it takes the focus; Up, Down, Home and End move, Enter or Space choose,
 * Right opens a submenu, Left or Escape steps back, and leaving the menu returns the focus to what opened it.
 */
export const WorkIqMenu: m.ClosureComponent<{
    items: Array<WorkIqMenuItem | false | null | undefined>;
    close: () => void;
    flip?: boolean;
    className?: string;
    /** set on submenus by the menu that holds them */
    sub?: { takeFocus: boolean; back: () => void; leave: () => void };
}> = () => {
    let open = -1;
    let timer = 0;
    /** the submenu to focus once it is on screen */
    let enter = -1;
    let opener: HTMLElement | null = null;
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
        oncreate: ({ dom, attrs }) => {
            let take = attrs.sub?.takeFocus;
            if (!attrs.sub) {
                opener = document.activeElement as HTMLElement | null;
                // never from someone who is typing
                take = byKeyboard && !opener?.closest("input, textarea, select, [contenteditable]");
            }
            // on the next frame: the popover around the menu is shown after the menu is created
            if (take) requestAnimationFrame(() => focusable(dom)[0]?.focus({ preventScroll: true }));
        },
        onremove: () => clearTimeout(timer),
        view: ({ attrs: { items, close, flip, className, sub } }) => {
            const leave = sub?.leave ?? (() => opener?.focus());
            const choose = (it: Exclude<WorkIqMenuItem, "divider">, i: number) => {
                if (it.disabled) return;
                if (it.items) return show(i, true);
                close();
                it.run?.();
            };
            const keys = (e: KeyboardEvent, it: Exclude<WorkIqMenuItem, "divider">, i: number) => {
                const a = e.currentTarget as HTMLElement,
                    all = focusable(a.closest("[data-wq-menu]")!),
                    at = all.indexOf(a),
                    to = (n: number) => all[(n + all.length) % all.length]?.focus();
                if (e.key == "ArrowDown") to(at + 1);
                else if (e.key == "ArrowUp") to(at - 1);
                else if (e.key == "Home") to(0);
                else if (e.key == "End") to(-1);
                else if ((e.key == "Enter" || e.key == " " || e.key == "ArrowRight") && it.items && !it.disabled) {
                    const shown = a.parentElement!.querySelector("[data-sub] > [data-wq-menu]");
                    if (shown) focusable(shown)[0]?.focus();
                    else enter = i;
                    show(i, true);
                } else if (e.key == "Enter" || e.key == " ") {
                    if (!it.disabled) leave(); // first, so a dialog the action opens keeps the focus
                    choose(it, i);
                } else if (e.key == "ArrowLeft" && sub) sub.back();
                else if (e.key == "Escape") sub ? sub.back() : (leave(), close());
                else return;
                e.preventDefault();
                e.stopPropagation();
            };
            const list = items.filter(Boolean) as Array<WorkIqMenuItem>;
            // no leading, trailing or doubled dividers once items are filtered out
            const clean = list.filter(
                (it, i) => it != "divider" || (i > 0 && i < list.length - 1 && list[i - 1] != "divider"),
            );
            return (
                <ul data-wq-menu role="menu" class={className} data-flip={flip}>
                    {clean.map((it, i) =>
                        it == "divider" ? (
                            <li data-divider role="separator" />
                        ) : (
                            <li
                                role="none"
                                data-has-sub={!!it.items}
                                data-open={open == i}
                                onmouseenter={() => (it.items ? show(i) : open != -1 && hide(open))}
                                onmouseleave={() => it.items && hide(i)}
                            >
                                <a
                                    role="menuitem"
                                    tabindex={it.disabled ? -1 : 0}
                                    aria-disabled={it.disabled ? "true" : undefined}
                                    aria-haspopup={it.items ? "menu" : undefined}
                                    aria-expanded={it.items ? String(open == i) : undefined}
                                    data-disabled={it.disabled}
                                    data-danger={it.danger}
                                    // a click leaves the focus (and a document's selection) where it was
                                    onmousedown={(e: Event) => e.preventDefault()}
                                    onkeydown={(e: KeyboardEvent) => keys(e, it, i)}
                                    onclick={(e: Event) => {
                                        e.stopPropagation();
                                        choose(it, i);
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
                                        { oncreate: ({ dom }) => ((enter = -1), place(dom as HTMLElement)) },
                                        m(WorkIqMenu, {
                                            items: it.items,
                                            close,
                                            flip,
                                            className: "",
                                            sub: {
                                                takeFocus: enter == i,
                                                leave,
                                                back: () => {
                                                    const parent = document.activeElement
                                                        ?.closest("[data-sub]")
                                                        ?.parentElement?.querySelector<HTMLElement>(":scope > a");
                                                    parent?.focus();
                                                    set(-1);
                                                },
                                            },
                                        }),
                                    )}
                            </li>
                        ),
                    )}
                </ul>
            );
        },
    };
};
