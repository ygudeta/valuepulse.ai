import m from "mithril";
import { $V } from "@core/values";

/** Public placement tokens → CSS `position-area`. */
type Placement =
    | "top"
    | "top-start"
    | "top-end"
    | "right"
    | "right-start"
    | "right-end"
    | "bottom"
    | "bottom-start"
    | "bottom-end"
    | "left"
    | "left-start"
    | "left-end";

interface AnchoredItem {
    /** ID (Permanent property)*/
    id: string;
    /**
     * Modes
     * =====
     * dropdown: fallback
     * tooltip: for side information
     * toggle: close only by toggling
     */
    mode?: "dropdown" | "tooltip" | "toggle";
    /** Trigger (Permanent property)*/
    trigger?: "click" | "hover";
    /** Content (Updatable property)*/
    content?: m.Children | ((close: () => void, anchor: HTMLElement) => m.Children);
    /** Margin in rems */
    margin?: number;
    /** Frame in rems */
    frame?: number;
    /** Show arrow */
    arrow?: boolean;
    opened?: boolean;
    placement?: Placement;
    hideOverflow?: boolean;
    beforeOpen?: () => void;
    afterOpen?: () => void;
    afterClose?: () => void;
    /** Propagate event */
    propagate?: boolean;
    [key: string]: any;
}

interface PanelAttrs extends AnchoredItem {
    referenceDOM: HTMLElement;
    anchorName: string;
    close: () => void;
}

interface AnchoredContainer {
    anchor: m.Children;
    items?: Array<AnchoredItem | null | undefined | false>;
    /** Shortcuts for a single item. */
    content?: AnchoredItem["content"];
    options?: Partial<AnchoredItem>;
}

/** Per-instance bag — factory allocates only this. */
interface Host {
    root: string;
    name: string;
    anchor: HTMLElement;
    keep: boolean;
    /** id → latest item. */
    items: Map<string, AnchoredItem>;
    /** Scratch set reused by sync (no per-redraw Set alloc). */
    next: Set<string>;
    /** Non-tooltip opens on this anchor. */
    active: number;
    /** Hover/tooltip item count — gates pointerenter. */
    hover: number;
    ac: AbortController | null;
}

const floatings = $V.floatings.list,
    AREA: Record<Placement, string> = {
        top: "top",
        "top-start": "top span-right",
        "top-end": "top span-left",
        bottom: "bottom",
        "bottom-start": "bottom span-right",
        "bottom-end": "bottom span-left",
        left: "left",
        "left-start": "left span-bottom",
        "left-end": "left span-top",
        right: "right",
        "right-start": "right span-bottom",
        "right-end": "right span-top",
    },
    panelIds = new WeakMap<Element, string>(),
    parents = new Map<string, string>(),
    hosts = new WeakMap<HTMLElement, Host>(),
    docRefs: HTMLElement[] = [],
    docDrop: string[] = [];

let seq = 0,
    /** Open hover/tooltip panels — gates document pointerover. */
    hoverOpen = 0;

const uid = () => `ac${++seq}`,
    isHover = (item?: AnchoredItem | null) => !!item && (item.trigger === "hover" || item.mode === "tooltip"),
    under = (root: string, id?: string) => {
        for (let p = id && parents.get(id); p; p = parents.get(p)) if (p === root) return true;
        return false;
    },
    mark = (host: Host) => host.anchor[host.active ? "setAttribute" : "removeAttribute"]("data-floating-active", ""),
    remove = (id: string) => {
        const node = floatings.get(id);
        if (!node) return;
        const a = node.attributes as PanelAttrs,
            host = hosts.get(a.referenceDOM);
        for (const child of [...node.children]) remove(child);
        isHover(a) && hoverOpen--;
        if (host && a.mode !== "tooltip" && host.active > 0) host.active--;
        parents.delete(id);
        floatings.delete(id);
        return host;
    },
    close = (id: string) =>
        requestAnimationFrame(() => {
            if (!floatings.has(id)) return;
            const host = remove(id);
            host && mark(host);
            m.redraw();
        }),
    open = (host: Host, id: string, item: AnchoredItem, event?: Event) => {
        item.beforeOpen?.();
        if (event && (event as PointerEvent).pointerType != "mouse") return;
        if (floatings.has(id)) return;
        item.key = id;
        item.referenceDOM = host.anchor;
        item.anchorName = host.name;
        item.hideOverflow = host.keep ? false : item.hideOverflow;
        /** One thin wrapper per open — preserved across sync redraws. */
        item.close = () => close(id);
        floatings.set(id, { component: Panel, attributes: item, children: new Set() });
        isHover(item) && hoverOpen++;
        item.mode !== "tooltip" && host.active++;
        mark(host);
        item.propagate === false && document.body.click();
        m.redraw();
    },
    onClick = (event: Event) => {
        const host = hosts.get(event.currentTarget as HTMLElement);
        if (!host) return;
        for (const [id, item] of host.items) {
            item.propagate === false && event.stopPropagation();
            floatings.has(id) ? close(id) : open(host, id, item);
        }
    },
    onEnter = (event: Event) => {
        const host = hosts.get(event.currentTarget as HTMLElement);
        if (!host?.hover) return;
        for (const [id, item] of host.items) isHover(item) && open(host, id, item, event);
    },
    ensureBound = (host: Host) => {
        if (host.ac) return;
        host.ac = new AbortController();
        const { signal } = host.ac;
        host.anchor.addEventListener("click", onClick, { signal });
        host.hover && host.anchor.addEventListener("pointerenter", onEnter, { signal });
    },
    sync = (host: Host, { items, content, options }: AnchoredContainer) => {
        const { root, items: map, next, keep, name, anchor } = host;
        let hover = 0;
        next.clear();

        if (content) next.add(root + "single");
        if (items) for (const item of items) item && item.content && next.add(root + item.id);

        for (const id of map.keys()) {
            if (next.has(id)) continue;
            map.delete(id);
            remove(id);
        }

        const apply = (item: AnchoredItem) => {
            const id = root + item.id,
                known = map.has(id),
                live = floatings.get(id);
            keep && (item.hideOverflow = false);
            isHover(item) && hover++;
            map.set(id, item);
            if (live) {
                const prev = live.attributes as PanelAttrs,
                    done = prev.close;
                Object.assign(prev, item, {
                    key: id,
                    anchorName: name,
                    referenceDOM: anchor,
                    close: done,
                });
                return;
            }
            !known && item.opened && open(host, id, item);
        };

        if (content) apply(Object.assign({ id: "single", content }, options) as AnchoredItem);
        if (items) for (const item of items) item && item.content && apply(item);

        const hadHover = host.hover;
        host.hover = hover;
        ensureBound(host);
        if (hover && !hadHover && host.ac)
            host.anchor.addEventListener("pointerenter", onEnter, { signal: host.ac.signal });

        mark(host);
    },
    teardown = (host: Host) => {
        let dirty = false;
        host.ac?.abort();
        for (const id of host.items.keys()) {
            floatings.has(id) && (dirty = true);
            remove(id);
        }
        host.items.clear();
        hosts.delete(host.anchor);
        host.anchor.style.removeProperty("anchor-name");
        dirty && m.redraw();
    },
    onDoc = (event: Event) => {
        if (!floatings.size) return;
        const over = event.type === "pointerover";
        if (over && !hoverOpen) return;
        const target = event.target as Element,
            hit = panelIds.get(target.closest("[data-floating-mode]") as Element);
        docDrop.length = 0;
        for (const [id, node] of floatings) {
            const a = node.attributes as PanelAttrs,
                hover = isHover(a);
            if (a.mode === "toggle" || (over ? !hover : hover)) continue;
            if (a.referenceDOM.contains(target) || hit === id || under(id, hit)) continue;
            docDrop.push(id);
        }
        if (!docDrop.length) return;
        docRefs.length = 0;
        for (const id of docDrop) {
            const host = remove(id);
            host && docRefs.indexOf(host.anchor) < 0 && docRefs.push(host.anchor);
        }
        for (let i = 0; i < docRefs.length; i++) {
            const host = hosts.get(docRefs[i]);
            host && mark(host);
        }
        m.redraw();
    };

document.addEventListener("click", onDoc);
document.addEventListener("pointerover", onDoc);

/**
 * Anchored container queries — injected at runtime because Tailwind/LightningCSS
 * cannot parse `@container anchored(...)`.
 */
{
    const sheet = new CSSStyleSheet();
    sheet.replaceSync(`@container anchored(fallback: flip-block) {
  .AnchoredContainer[data-placement^="top"] > [data-floating-content] { --position: top; }
  .AnchoredContainer[data-placement^="bottom"] > [data-floating-content] { --position: bottom; }
  .AnchoredContainer[data-placement^="top"] > [data-floating-arrow] { top: -0.375rem; bottom: auto; rotate: -135deg; }
  .AnchoredContainer[data-placement^="bottom"] > [data-floating-arrow] { bottom: -0.375rem; top: auto; rotate: 45deg; }
  .AnchoredContainer[data-placement="left-start"] > [data-floating-arrow],
  .AnchoredContainer[data-placement="right-start"] > [data-floating-arrow] { top: auto; bottom: 1rem; }
  .AnchoredContainer[data-placement="left-end"] > [data-floating-arrow],
  .AnchoredContainer[data-placement="right-end"] > [data-floating-arrow] { bottom: auto; top: 1rem; }
}
@container anchored(fallback: flip-inline) {
  .AnchoredContainer[data-placement^="left"] > [data-floating-content] { --position: left; }
  .AnchoredContainer[data-placement^="right"] > [data-floating-content] { --position: right; }
  .AnchoredContainer[data-placement^="left"] > [data-floating-arrow] { left: -0.375rem; right: auto; rotate: 135deg; }
  .AnchoredContainer[data-placement^="right"] > [data-floating-arrow] { right: -0.375rem; left: auto; rotate: -45deg; }
  .AnchoredContainer[data-placement="top-start"] > [data-floating-arrow],
  .AnchoredContainer[data-placement="bottom-start"] > [data-floating-arrow] { left: auto; right: 1rem; }
  .AnchoredContainer[data-placement="top-end"] > [data-floating-arrow],
  .AnchoredContainer[data-placement="bottom-end"] > [data-floating-arrow] { right: auto; left: 1rem; }
}
@container anchored(fallback: flip-block flip-inline) {
  .AnchoredContainer[data-placement^="top"] > [data-floating-content] { --position: top; }
  .AnchoredContainer[data-placement^="bottom"] > [data-floating-content] { --position: bottom; }
  .AnchoredContainer[data-placement^="left"] > [data-floating-content] { --position: left; }
  .AnchoredContainer[data-placement^="right"] > [data-floating-content] { --position: right; }
  .AnchoredContainer[data-placement^="top"] > [data-floating-arrow] { top: -0.375rem; bottom: auto; rotate: -135deg; }
  .AnchoredContainer[data-placement^="bottom"] > [data-floating-arrow] { bottom: -0.375rem; top: auto; rotate: 45deg; }
  .AnchoredContainer[data-placement^="left"] > [data-floating-arrow] { left: -0.375rem; right: auto; rotate: 135deg; }
  .AnchoredContainer[data-placement^="right"] > [data-floating-arrow] { right: -0.375rem; left: auto; rotate: -45deg; }
  .AnchoredContainer[data-placement="top-start"] > [data-floating-arrow],
  .AnchoredContainer[data-placement="bottom-start"] > [data-floating-arrow] { left: auto; right: 1rem; }
  .AnchoredContainer[data-placement="top-end"] > [data-floating-arrow],
  .AnchoredContainer[data-placement="bottom-end"] > [data-floating-arrow] { right: auto; left: 1rem; }
  .AnchoredContainer[data-placement="left-start"] > [data-floating-arrow],
  .AnchoredContainer[data-placement="right-start"] > [data-floating-arrow] { top: auto; bottom: 1rem; }
  .AnchoredContainer[data-placement="left-end"] > [data-floating-arrow],
  .AnchoredContainer[data-placement="right-end"] > [data-floating-arrow] { bottom: auto; top: 1rem; }
}`);
    document.adoptedStyleSheets = [...document.adoptedStyleSheets, sheet];
}

/** Plain component — no ClosureComponent factory per open panel. */
const Panel: m.Component<PanelAttrs> = {
    onremove: ({ attrs }) => {
        attrs._dom && panelIds.delete(attrs._dom);
        const pid = parents.get(attrs.key);
        pid && floatings.get(pid)?.children.delete(attrs.key);
        parents.delete(attrs.key);
        attrs.afterClose?.();
    },
    view: ({ attrs }) => {
        const { mode = "dropdown", content, placement, arrow, margin, frame, hideOverflow, close: done, referenceDOM, anchorName } =
                attrs,
            tip = mode === "tooltip",
            gap = margin || (tip || arrow ? 0.625 : 0.125),
            place = (placement || (tip ? "top" : "bottom")) as Placement,
            body = typeof content === "function" ? content(done, referenceDOM) : content;
        return (
            <div
                class="AnchoredContainer"
                data-floating-mode={mode}
                data-placement={place}
                data-keep={hideOverflow === false ? "" : undefined}
                data-theme={$V.storage.theme_dark || tip ? "dark" : "light"}
                style={`--frame:${(frame || gap) + "rem"};--margin:${gap}rem;position-anchor:${anchorName};position-area:${AREA[place]}`}
            >
                {(tip || arrow) && <mark data-floating-arrow />}
                {typeof body === "string" ? <div>{m.trust(body)}</div> : body}
            </div>
        );
    },
    oncreate: ({ dom, attrs }) => {
        const el = (attrs._dom = dom as HTMLElement);
        panelIds.set(el, attrs.key);
        el.querySelector(":scope > :last-child:not([data-floating-arrow])")?.setAttribute("data-floating-content", "");
        el.popover = "manual";
        el.showPopover();
        const parent = panelIds.get(attrs.referenceDOM.closest("[data-floating-mode]") as Element);
        if (parent) {
            parents.set(attrs.key, parent);
            floatings.get(parent)?.children.add(attrs.key);
        }
        attrs.afterOpen?.();
    },
};

export const AnchoredContainer: m.ClosureComponent<AnchoredContainer> = () => {
    const root = uid(),
        host: Host = {
            root,
            name: `--${root}`,
            anchor: null as unknown as HTMLElement,
            keep: false,
            items: new Map(),
            next: new Set(),
            active: 0,
            hover: 0,
            ac: null,
        };
    return {
        view: ({ attrs }) => attrs.anchor,
        oncreate: ({ dom, attrs }) => {
            host.anchor = dom as HTMLElement;
            host.keep = !!host.anchor.closest("[data-expander-full]");
            host.anchor.style.setProperty("anchor-name", host.name);
            hosts.set(host.anchor, host);
            sync(host, attrs);
        },
        onbeforeupdate: ({ attrs }) => sync(host, attrs),
        onremove: () => teardown(host),
    };
};
