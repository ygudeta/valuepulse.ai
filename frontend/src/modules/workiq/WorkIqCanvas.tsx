import m from "mithril";
import { $L } from "@core/locales";
import { $U } from "@core/utilities";
import type { WorkIqMenuItem } from "@modules/workiq/WorkIqMenu";

/**
 * WorkIQ's own editing surface (no ribbon, no menu bar): a command box in the header that runs any action or asks
 * PulseIQ, a slim tool rail for the file type, and a toolbar beside the selection. The editor underneath runs in its
 * Focus mode (patched for WorkIQ: light canvas, no bar), so there is one of everything.
 */

export type CanvasAction = { label: string; path: string; icon?: string; shortcut?: string; run: () => unknown };

/** Every menu item as one searchable action ("Insert › Table"). */
export const flattenMenus = (menus: Array<[string, Array<WorkIqMenuItem | false | null | undefined>]>) => {
    const out: Array<CanvasAction> = [];
    const walk = (items: Array<WorkIqMenuItem | false | null | undefined>, path: string) => {
        for (const it of items) {
            if (!it || it == "divider" || it.disabled) continue;
            if (it.items?.length) walk(it.items, `${path} › ${it.label}`);
            else if (it.run) {
                // "2 × 2" alone means nothing in a list: "Table 2 × 2"
                const label = /[a-z]/i.test(it.label) ? it.label : `${path.split(" › ").pop()} ${it.label}`;
                out.push({ label, path, icon: it.icon, shortcut: it.shortcut, run: it.run });
            }
        }
    };
    for (const [title, items] of menus) walk(items, title);
    return out;
};

const score = (a: CanvasAction, q: string) => {
    const l = a.label.toLowerCase(),
        p = a.path.toLowerCase();
    if (!q) return 1;
    if (l.startsWith(q)) return 4;
    if (l.includes(q)) return 3;
    if (`${p} ${l}`.includes(q)) return 2;
    // every word somewhere
    return q.split(/\s+/).every((w) => `${p} ${l}`.includes(w)) ? 1 : 0;
};

/** The header's command box: type to find any action, or press Enter to ask PulseIQ (⌘K / Ctrl+K). */
export const CommandBox: m.ClosureComponent<{
    actions: () => Array<CanvasAction>;
    ask: (q: string) => void;
    placeholder: string;
}> = () => {
    const st = { q: "", open: false, index: 0, el: null as HTMLInputElement | null };
    const onKey = (e: KeyboardEvent) => {
        if ((e.metaKey || e.ctrlKey) && e.key.toLowerCase() == "k") (e.preventDefault(), st.el?.focus());
    };
    document.addEventListener("keydown", onKey);
    return {
        onremove: () => document.removeEventListener("keydown", onKey),
        view: ({ attrs }) => {
            const q = st.q.trim().toLowerCase();
            const hits = attrs
                .actions()
                .map((a) => ({ a, s: score(a, q) }))
                .filter((x) => x.s > 0)
                .sort((x, y) => y.s - x.s)
                .slice(0, q ? 7 : 6)
                .map((x) => x.a);
            const rows: Array<{ label: string; sub: string; icon: string; ai?: boolean; run: () => unknown }> = [
                ...(q
                    ? [
                          {
                              label: st.q.trim(),
                              sub: $L.l4547,
                              icon: "vp:i-[octicon--sparkle-fill-24]",
                              ai: true,
                              run: () => attrs.ask(st.q.trim()),
                          },
                      ]
                    : []),
                ...hits.map((a) => ({
                    label: a.label,
                    sub: a.path,
                    icon: a.icon ?? "vp:i-[solar--command-linear]",
                    run: a.run,
                })),
            ];
            const go = (i: number) => {
                const r = rows[i];
                if (!r) return;
                st.open = false;
                st.q = "";
                st.el?.blur();
                void r.run();
            };
            return (
                <div data-cmdbox data-open={st.open && rows.length > 0 ? "" : undefined}>
                    <label>
                        <i class="vp:i-[octicon--sparkle-fill-24]" />
                        <input
                            aria-label={attrs.placeholder}
                            placeholder={attrs.placeholder}
                            value={st.q}
                            oncreate={({ dom }) => (st.el = dom as HTMLInputElement)}
                            onfocus={() => ((st.open = true), (st.index = 0))}
                            onblur={() => setTimeout(() => ((st.open = false), m.redraw()), 150)}
                            oninput={(e: Event) => (
                                (st.q = (e.target as HTMLInputElement).value),
                                (st.index = 0),
                                (st.open = true)
                            )}
                            onkeydown={(e: KeyboardEvent) => {
                                if (e.key == "ArrowDown")
                                    (e.preventDefault(), (st.index = Math.min(st.index + 1, rows.length - 1)));
                                else if (e.key == "ArrowUp")
                                    (e.preventDefault(), (st.index = Math.max(st.index - 1, 0)));
                                else if (e.key == "Enter") (e.preventDefault(), go(st.index));
                                else if (e.key == "Escape") ((st.open = false), st.el?.blur());
                            }}
                        />
                        <kbd>{/Mac/.test(navigator.platform) ? "⌘K" : "Ctrl K"}</kbd>
                    </label>
                    {st.open && rows.length > 0 && (
                        <ul role="listbox">
                            {rows.map((r, i) => (
                                <li
                                    role="option"
                                    aria-selected={i == st.index}
                                    data-ai={r.ai ? "" : undefined}
                                    onmousedown={(e: Event) => (e.preventDefault(), go(i))}
                                >
                                    <i class={r.icon} />
                                    <span class="vp:grid vp:min-w-0 vp:grow">
                                        <b class="vp:truncate">{r.label}</b>
                                        <small class="vp:truncate">{r.sub}</small>
                                    </span>
                                    {i == st.index && <kbd>↵</kbd>}
                                </li>
                            ))}
                        </ul>
                    )}
                </div>
            );
        },
    };
};

export type RailItem =
    | "divider"
    | "spacer"
    | {
          id: string;
          label: string;
          icon?: string;
          text?: string;
          data?: boolean;
          active?: boolean;
          run?: () => unknown;
          menu?: Array<{ label: string; hint?: string; run: () => unknown }>;
      };

/** The slim tool rail on the left: a few tools for the file type, the data tools in violet, All tools at the end. */
export const Rail: m.ClosureComponent<{ items: Array<RailItem> }> = () => {
    let open = "";
    const close = () => ((open = ""), m.redraw());
    return {
        view: ({ attrs }) => (
            <nav data-rail aria-label={$L.l4548} onmouseleave={() => open && setTimeout(close, 400)}>
                {attrs.items.map((it) =>
                    it == "divider" ? (
                        <hr />
                    ) : it == "spacer" ? (
                        <span class="vp:grow" />
                    ) : (
                        <div class="vp:relative">
                            <button
                                type="button"
                                aria-label={it.label}
                                title={it.label}
                                data-data={it.data ? "" : undefined}
                                data-active={it.active || open == it.id ? "" : undefined}
                                onclick={() =>
                                    it.menu ? (open = open == it.id ? "" : it.id) : ((open = ""), it.run?.())
                                }
                            >
                                {it.icon ? <i class={it.icon} /> : <span>{it.text}</span>}
                            </button>
                            {it.menu && open == it.id && (
                                <ul data-rail-menu>
                                    <li data-title>{it.label}</li>
                                    {it.menu.map((x) => (
                                        <li>
                                            <button type="button" onclick={() => (close(), x.run())}>
                                                <span>{x.label}</span>
                                                {x.hint && <small>{x.hint}</small>}
                                            </button>
                                        </li>
                                    ))}
                                </ul>
                            )}
                        </div>
                    ),
                )}
            </nav>
        ),
    };
};

export type SelectionTool =
    | "divider"
    | {
          id: string;
          label: string;
          icon?: string;
          text?: string;
          class?: string;
          active?: boolean;
          primary?: boolean;
          ai?: boolean;
          run: () => unknown;
      };

/** The toolbar beside the selection (placed by the editor page, which knows where the selection is). */
export const SelectionBar: m.Component<{
    x?: number;
    y?: number;
    dock?: boolean;
    summary?: string;
    tools: Array<SelectionTool>;
}> = {
    view: ({ attrs }) => (
        <div
            data-selbar
            data-dock={attrs.dock ? "" : undefined}
            role="toolbar"
            style={attrs.dock ? undefined : `left:${attrs.x}px;top:${attrs.y}px`}
            onmousedown={(e: Event) => e.preventDefault()}
        >
            {attrs.summary && <span data-summary>{attrs.summary}</span>}
            {attrs.tools.map((t) =>
                t == "divider" ? (
                    <span data-sep />
                ) : (
                    <button
                        type="button"
                        aria-label={t.label}
                        title={t.label}
                        aria-pressed={t.active ? "true" : undefined}
                        data-ai={t.ai ? "" : undefined}
                        class={t.class}
                        onclick={() => t.run()}
                    >
                        {t.icon && <i class={t.icon} />}
                        {t.text && <span>{t.text}</span>}
                    </button>
                ),
            )}
        </div>
    ),
};

export type PickItem = { label: string; sub?: string; icon?: string; value: unknown };

/** A small search-and-pick dialog (smart chips: a person, a file, a data product). */
export const PickDialog: m.ClosureComponent<
    VPTypeApp.DialogAttributes & {
        title: string;
        load: (q: string) => Promise<Array<PickItem>>;
        pick: (value: unknown) => unknown;
    }
> = ({ attrs }) => {
    const st = { q: "", items: [] as Array<PickItem>, busy: true, index: 0 };
    let timer = 0;
    const load = () => {
        st.busy = true;
        attrs
            .load(st.q)
            .then((x) => ((st.items = x.slice(0, 30)), (st.index = 0)))
            .catch(() => (st.items = []))
            .finally(() => ((st.busy = false), m.redraw()));
    };
    load();
    attrs._screen && (attrs._screen.size = "small");
    const choose = (it?: PickItem) => {
        if (!it) return;
        void attrs.pick(it.value);
        // close this dialog
        $U.dialog.close(attrs);
    };
    return {
        view: () => (
            <article data-pick-dialog>
                <header>
                    <b>{attrs.title}</b>
                </header>
                <input
                    class="vp:input vp:w-full"
                    placeholder={$L.l4981}
                    value={st.q}
                    oncreate={({ dom }) => (dom as HTMLInputElement).focus()}
                    oninput={(e: Event) => {
                        st.q = (e.target as HTMLInputElement).value;
                        clearTimeout(timer);
                        timer = window.setTimeout(load, 200);
                    }}
                    onkeydown={(e: KeyboardEvent) => {
                        if (e.key == "ArrowDown")
                            (e.preventDefault(), (st.index = Math.min(st.index + 1, st.items.length - 1)));
                        if (e.key == "ArrowUp") (e.preventDefault(), (st.index = Math.max(0, st.index - 1)));
                        if (e.key == "Enter") (e.preventDefault(), choose(st.items[st.index]));
                    }}
                />
                <ul>
                    {st.busy && <li class="vp:h-10 vp:skeleton vp:rounded-lg" />}
                    {!st.busy && !st.items.length && <li data-empty>{$L.l4982}</li>}
                    {st.items.map((it, i) => (
                        <li aria-selected={i == st.index} onclick={() => choose(it)}>
                            {it.icon && <i class={it.icon} />}
                            <span class="vp:grid vp:min-w-0">
                                <b class="vp:truncate">{it.label}</b>
                                {it.sub && <small class="vp:truncate">{it.sub}</small>}
                            </span>
                        </li>
                    ))}
                </ul>
            </article>
        ),
    };
};
