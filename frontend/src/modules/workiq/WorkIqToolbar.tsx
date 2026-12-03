import m from "mithril";
import { $L } from "@core/locales";

/**
 * The editor toolbar, laid out like Google Docs / Sheets / Slides: one row of controls under the menus (search the
 * menus, undo/redo, print, paint format, zoom, styles, font, size, emphasis, colours, link, comment, image,
 * alignment, lists…), each running the editor's own command. The editor underneath shows no ribbon of its own.
 * Controls that don't fit fold into a "⋮" menu at the end of the row, as in Google's editors.
 */
export type TbItem =
    | "|"
    | {
          kind: "button";
          id: string;
          label: string;
          icon?: string;
          text?: string;
          cls?: string;
          active?: boolean;
          disabled?: boolean;
          run: () => unknown;
      }
    | {
          kind: "select";
          id: string;
          label: string;
          value: string;
          width?: string;
          options: Array<{ label: string; value: string; style?: string }>;
          pick: (v: string) => unknown;
      }
    | { kind: "size"; id: string; label: string; value: number | null; set: (n: number) => unknown }
    | {
          kind: "color";
          id: string;
          label: string;
          icon?: string;
          text?: string;
          swatch?: string | null;
          colors: Array<string | null>;
          pick: (c: string | null) => unknown;
      }
    | {
          kind: "menu";
          id: string;
          label: string;
          icon?: string;
          text?: string;
          items: Array<{ label: string; icon?: string; run: () => unknown }>;
      };

// prettier-ignore
export const PALETTE: Array<string> = [
    "000000", "434343", "666666", "999999", "B7B7B7", "D9D9D9", "EFEFEF", "FFFFFF", "980000", "FF0000",
    "FF9900", "FFFF00", "00FF00", "00FFFF", "4A86E8", "0000FF", "9900FF", "FF00FF", "E6B8AF", "F4CCCC",
    "FCE5CD", "FFF2CC", "D9EAD3", "D0E0E3", "C9DAF8", "CFE2F3", "D9D2E9", "EAD1DC", "CC4125", "E06666",
    "F6B26B", "FFD966", "93C47D", "76A5AF", "6D9EEB", "6FA8DC", "8E7CC3", "C27BA0",
];
export const FONTS = [
    "Arial",
    "Calibri",
    "Cambria",
    "Courier New",
    "Georgia",
    "Inter",
    "Roboto",
    "Times New Roman",
    "Trebuchet MS",
    "Verdana",
];
export const ZOOMS = ["50", "75", "90", "100", "125", "150", "200"];

export const Toolbar: m.ClosureComponent<{
    items: Array<TbItem>;
    search?: m.Children;
    mode?: {
        label: string;
        icon: string;
        /** a switch (Editing / Suggesting / Viewing), as in Docs */
        options?: Array<{ label: string; sub?: string; value: string }>;
        value?: string;
        pick?: (v: string) => unknown;
    };
}> = () => {
    let open = "";
    /** the "⋮" overflow panel (a dropdown inside it can open as well) */
    let more = false;
    /** index of the first control that doesn't fit (the rest go in "⋮"); Infinity while measuring */
    let fold = Infinity;
    let measured = "";
    let root: HTMLElement | null = null;
    const toggle = (id: string) => (open = open == id ? "" : id);
    const close = () => (open = "");
    const outside = (e: MouseEvent) => {
        if ((open || more) && !(e.target as Element)?.closest?.("[data-tb-pop],[data-tb-trigger]"))
            ((open = ""), (more = false), m.redraw());
    };
    const remeasure = () => ((fold = Infinity), (measured = ""), m.redraw());
    document.addEventListener("mousedown", outside);
    window.addEventListener("resize", remeasure);
    const measure = (count: number) => {
        if (!root || fold != Infinity) return;
        const key = `${count}:${root.clientWidth}`;
        if (measured == key) return;
        measured = key;
        const limit =
            root.getBoundingClientRect().right -
            ((root.querySelector("[data-tb-mode]") as HTMLElement)?.offsetWidth ?? 0) -
            56;
        const els = Array.from(root.querySelectorAll<HTMLElement>("[data-tb-i]"));
        const first = els.find((el) => el.getBoundingClientRect().right > limit);
        const next = first ? Number(first.dataset.tbI) : Infinity;
        if (next != fold) ((fold = next), m.redraw());
    };

    const item = (it: TbItem, i: number) => {
        if (it == "|") return <span data-tb-sep data-tb-i={i} />;
        if (it.kind == "button")
            return (
                <button
                    type="button"
                    data-tb-i={i}
                    title={it.label}
                    aria-label={it.label}
                    aria-pressed={it.active ? "true" : undefined}
                    disabled={it.disabled}
                    class={it.cls}
                    onmousedown={(e: Event) => e.preventDefault()}
                    onclick={() => it.run()}
                >
                    {it.icon ? <i class={it.icon} /> : <span>{it.text}</span>}
                </button>
            );
        if (it.kind == "select")
            return (
                <div class="vp:relative" data-tb-i={i}>
                    <button
                        type="button"
                        data-tb-trigger
                        data-tb-select
                        title={it.label}
                        style={it.width ? `width:${it.width}` : undefined}
                        onclick={() => toggle(it.id)}
                    >
                        <span class="vp:truncate">
                            {it.options.find((o) => o.value == it.value)?.label ?? it.value}
                        </span>
                        <i class="vp:i-[solar--alt-arrow-down-linear]" />
                    </button>
                    {open == it.id && (
                        <ul data-tb-pop role="listbox">
                            {it.options.map((o) => (
                                <li role="option" aria-selected={o.value == it.value}>
                                    <button type="button" style={o.style} onclick={() => (close(), it.pick(o.value))}>
                                        {o.label}
                                    </button>
                                </li>
                            ))}
                        </ul>
                    )}
                </div>
            );
        if (it.kind == "size")
            return (
                <div data-tb-size data-tb-i={i} title={it.label}>
                    <button
                        type="button"
                        aria-label={$L.l4616}
                        onmousedown={(e: Event) => e.preventDefault()}
                        onclick={() => it.value && it.set(Math.max(1, it.value - 1))}
                    >
                        <i class="vp:i-[solar--minus-square-linear]" />
                    </button>
                    <input
                        aria-label={it.label}
                        value={it.value ?? ""}
                        onkeydown={(e: KeyboardEvent) => {
                            if (e.key == "Enter") {
                                const n = Number((e.target as HTMLInputElement).value);
                                if (n > 0 && n < 400) it.set(n);
                            }
                        }}
                    />
                    <button
                        type="button"
                        aria-label={$L.l4617}
                        onmousedown={(e: Event) => e.preventDefault()}
                        onclick={() => it.value && it.set(it.value + 1)}
                    >
                        <i class="vp:i-[solar--add-square-linear]" />
                    </button>
                </div>
            );
        if (it.kind == "color")
            return (
                <div class="vp:relative" data-tb-i={i}>
                    <button
                        type="button"
                        data-tb-trigger
                        data-tb-color
                        title={it.label}
                        aria-label={it.label}
                        onclick={() => toggle(it.id)}
                    >
                        {it.text ? (
                            <b class="vp:font-serif vp:text-[15px] vp:leading-none">{it.text}</b>
                        ) : (
                            <i class={it.icon} />
                        )}
                        <span style={`background:${it.swatch ? "#" + it.swatch.replace("#", "") : "transparent"}`} />
                    </button>
                    {open == it.id && (
                        <div data-tb-pop data-tb-palette>
                            <button type="button" data-none onclick={() => (close(), it.pick(null))}>
                                {$L.l4618}
                            </button>
                            <div>
                                {it.colors.filter(Boolean).map((c) => (
                                    <button
                                        type="button"
                                        title={`#${c}`}
                                        style={`background:#${c}`}
                                        onclick={() => (close(), it.pick(c))}
                                    />
                                ))}
                            </div>
                        </div>
                    )}
                </div>
            );
        return (
            <div class="vp:relative" data-tb-i={i}>
                <button
                    type="button"
                    data-tb-trigger
                    title={it.label}
                    aria-label={it.label}
                    onclick={() => toggle(it.id)}
                >
                    {it.icon ? <i class={it.icon} /> : <span>{it.text}</span>}
                    <i class="vp:i-[solar--alt-arrow-down-linear] vp:text-xs" />
                </button>
                {open == it.id && (
                    <ul data-tb-pop>
                        {it.items.map((x) => (
                            <li>
                                <button type="button" onclick={() => (close(), x.run())}>
                                    {x.icon && <i class={x.icon} />}
                                    {x.label}
                                </button>
                            </li>
                        ))}
                    </ul>
                )}
            </div>
        );
    };

    return {
        oncreate: ({ dom, attrs }) => ((root = dom as HTMLElement), measure(attrs.items.length)),
        onupdate: ({ dom, attrs }) => ((root = dom as HTMLElement), measure(attrs.items.length)),
        onremove: () => (
            document.removeEventListener("mousedown", outside),
            window.removeEventListener("resize", remeasure)
        ),
        view: ({ attrs }) => {
            // a different set of controls (another selection, another file type): measure again
            if (measured && !measured.startsWith(`${attrs.items.length}:`)) fold = Infinity;
            const shown = attrs.items.slice(0, fold);
            const folded = attrs.items.slice(fold).filter((x, i, a) => !(x == "|" && (i == 0 || a[i - 1] == "|")));
            return (
                <div data-doc-toolbar role="toolbar" aria-label={$L.l4615}>
                    {attrs.search}
                    {shown.map(item)}
                    {folded.length > 0 && (
                        <div class="vp:relative">
                            <button
                                type="button"
                                data-tb-trigger
                                title={$L.l4668}
                                aria-label={$L.l4668}
                                onclick={() => ((more = !more), (open = ""))}
                            >
                                <i class="vp:i-[solar--menu-dots-bold] vp:rotate-90" />
                            </button>
                            {more && (
                                <div data-tb-pop data-tb-more>
                                    {folded.map((x, i) => item(x, fold + i))}
                                </div>
                            )}
                        </div>
                    )}
                    {attrs.mode &&
                        (attrs.mode.options?.length ? (
                            <div class="vp:relative vp:ml-auto" data-tb-mode-wrap>
                                <button type="button" data-tb-trigger data-tb-mode onclick={() => toggle("mode")}>
                                    <i class={attrs.mode.icon} />
                                    {attrs.mode.label}
                                    <i class="vp:i-[solar--alt-arrow-down-linear] vp:text-xs" />
                                </button>
                                {open == "mode" && (
                                    <ul data-tb-pop data-tb-modes>
                                        {attrs.mode.options.map((o) => (
                                            <li aria-selected={o.value == attrs.mode!.value}>
                                                <button
                                                    type="button"
                                                    onclick={() => (close(), attrs.mode!.pick?.(o.value))}
                                                >
                                                    <span class="vp:grid">
                                                        <b>{o.label}</b>
                                                        {o.sub && <small>{o.sub}</small>}
                                                    </span>
                                                </button>
                                            </li>
                                        ))}
                                    </ul>
                                )}
                            </div>
                        ) : (
                            <span data-tb-mode>
                                <i class={attrs.mode.icon} />
                                {attrs.mode.label}
                            </span>
                        ))}
                </div>
            );
        },
    };
};
