import m from "mithril";
import { $U } from "@core/utilities";
import { $V } from "@core/values";
import {
    computePosition,
    flip,
    shift,
    hide,
    offset,
    arrow,
    size,
    autoUpdate,
    type Placement,
    type Middleware,
} from "@floating-ui/dom";

interface FloatingItem {
    /** ID (Permanent property)*/
    id: string;
    /**
     * Modes
     * =====
     * dropdown: fallback
     * tooltip: for side information
     * toggle: close only by toggling
     */
    mode?: "dropdown" | "tooltip" | "toggle"; //defaults to "dropdown"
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
    /** Set component specific fields. */
    [key: string]: any;
}

interface FloatingComponent extends FloatingItem {
    referenceDOM: HTMLElement;
    close: () => void;
    onMount?: (floatingDOM: Element) => void;
    onUnmount?: () => void;
}

const floatings = $V.floatings.list,
    marginFallback = 0.625,
    marginNoArrow = 0.125,
    /** Honor original placement; only when cropped, flip to opposite, then to the perpendicular axis. */
    flipMiddleware = flip({ fallbackAxisSideDirection: "start", crossAxis: "alignment" }),
    shiftMiddleware = shift({ padding: 8 }),
    hideMiddleware = hide({ padding: 5 }),
    sides = {
        top: "bottom",
        right: "left",
        bottom: "top",
        left: "right",
    },
    rotations = {
        top: "45deg",
        right: "135deg",
        bottom: "-135deg",
        left: "-45deg",
    };

const FloatingComponent: m.ClosureComponent<FloatingComponent> = ({ attrs }) => {
    let arrowDOM: undefined | HTMLElement,
        positionClean = () => {},
        positionUpdate = () => {},
        rafId = 0;
    return {
        onupdate: () => {
            if (attrs.mode == "tooltip" || attrs.trigger == "hover") return;
            rafId ||
                (rafId = requestAnimationFrame(() => {
                    rafId = 0;
                    positionUpdate();
                }));
        },
        onremove: ({ dom }) => {
            positionClean();
            rafId && cancelAnimationFrame(rafId);
            dom.removeEventListener("pointerover", $U.events.nobubble);
            attrs.onUnmount?.();
        },
        view: () => {
            const content = attrs.content,
                isTooltip = attrs.mode == "tooltip",
                hasArrow = isTooltip || attrs.arrow,
                margin = $U.convert.remToPx(attrs.margin || (hasArrow ? marginFallback : marginNoArrow)),
                frame = $U.convert.remToPx(attrs.frame || 0) || margin;
            return (
                <div
                    key={attrs.key}
                    class="FloatingPopper"
                    style={`--frame:${frame + "px"}`}
                    data-theme={$V.storage.theme_dark || isTooltip ? "dark" : "light"}
                >
                    {hasArrow && <mark data-floating-arrow oncreate={({ dom }) => (arrowDOM = dom as HTMLElement)} />}
                    {/** Three types of content nodes. */}
                    {typeof content == "function" ? ( //Function
                        content(attrs.close, attrs.referenceDOM)
                    ) : typeof content == "string" ? ( //String
                        <div>{m.trust(content)}</div>
                    ) : (
                        content //Children
                    )}
                </div>
            );
        },
        oncreate: ({ dom }) => {
            if (!attrs.content) return;
            const { mode = "dropdown", referenceDOM, onMount } = attrs,
                isTooltip = mode == "tooltip",
                hasArrow = isTooltip || attrs.arrow,
                floatingDOM = dom as HTMLElement,
                contentDOM = dom.querySelector("& > :last-child:not([data-floating-arrow])") as HTMLElement | null;
            if (contentDOM) {
                isTooltip && floatingDOM.addEventListener("pointerover", $U.events.nobubble);
                onMount?.(floatingDOM);
                floatingDOM.popover = "manual";
                floatingDOM.setAttribute("data-floating-mode", mode);
                contentDOM.setAttribute("data-floating-content", "");
                floatingDOM.showPopover();
                const sizeMw = size({
                    padding: 8,
                    apply({ availableHeight }) {
                        Object.assign(contentDOM.style, {
                            maxHeight: `${Math.max(0, availableHeight)}px`,
                        });
                    },
                });
                /** Build middleware once: autoUpdate calls positionUpdate every frame. */
                const middleware: Middleware[] = [
                    offset(() =>
                        $U.convert.remToPx(attrs.margin || (isTooltip || attrs.arrow ? marginFallback : marginNoArrow)),
                    ),
                    flipMiddleware,
                    shiftMiddleware,
                    /** Derivable: arrowDOM is assigned after this oncreate, so read it live. */
                    ...(hasArrow ? [arrow(() => ({ element: arrowDOM as HTMLElement, padding: 16 }))] : []),
                    sizeMw,
                    hideMiddleware,
                ];
                positionUpdate = () =>
                    computePosition(referenceDOM, floatingDOM, {
                        placement: attrs.placement || (isTooltip ? "top" : "bottom"),
                        strategy: "absolute",
                        middleware,
                    }).then(({ x, y, placement, middlewareData }) => {
                        const placementFinal = placement.split("-")[0],
                            staticSide = sides[placementFinal as keyof typeof sides];
                        floatingDOM.style.setProperty("--position", staticSide);
                        Object.assign(floatingDOM.style, {
                            left: `${x}px`,
                            top: `${y}px`,
                            display:
                                attrs.hideOverflow !== false && middlewareData.hide?.referenceHidden ? "none" : "block",
                        });
                        if (arrowDOM) {
                            const arrowX = middlewareData.arrow?.x,
                                arrowY = middlewareData.arrow?.y;
                            Object.assign(arrowDOM.style, {
                                left: arrowX != null ? `${arrowX}px` : "",
                                top: arrowY != null ? `${arrowY}px` : "",
                                right: "",
                                bottom: "",
                                [staticSide]: "-6px",
                                rotate: rotations[placementFinal as keyof typeof rotations],
                            });
                        }
                    });
                positionClean = autoUpdate(referenceDOM, floatingDOM, positionUpdate);
            }
        },
    };
};

interface FloatingPopper {
    anchor: m.Children;
    items?: Array<FloatingItem | null | undefined | false>;
    /**Shortcuts for a single item. */
    content?: FloatingItem["content"];
    options?: Partial<FloatingItem>;
}

const NOOB = {},
    floatsWeakMap = new WeakMap() as WeakMap<object, string>,
    floatsParentMap = new Map<string, string>(),
    updateAnchor = (referenceDOM: HTMLElement, nonTooltipIDs: Set<string>) =>
        referenceDOM[nonTooltipIDs.size ? "setAttribute" : "removeAttribute"]("data-floating-active", ""),
    isDescendant = (parent: string, target?: string) => {
        if (!target || parent === target) return false;
        for (let c = floatsParentMap.get(target); c; c = floatsParentMap.get(c)) if (c === parent) return true;
        return false;
    },
    manageItems = (
        { items, content, options }: FloatingPopper,
        allIDs: Set<string>,
        nonTooltipIDs: Set<string>,
        floatingID: string,
        eventsStore: VPTypeApp.EventsStore,
        referenceDOM: HTMLElement,
        isInExpandedPanel: boolean,
    ) => {
        const incomingItems = items || [],
            incomingIDs = new Set<string>(),
            lostOpened = [];
        content && incomingItems.unshift(Object.assign({ id: "single", content }, options));

        for (const item of incomingItems) if (item) incomingIDs.add(floatingID + item.id);

        let skipRemoval = allIDs.size === incomingIDs.size;
        if (skipRemoval) for (const id of allIDs) if (!incomingIDs.has(id)) skipRemoval = false;

        /** Remove lost ones. */
        if (!skipRemoval) {
            for (const id of allIDs) {
                if (incomingIDs.has(id)) continue;
                allIDs.delete(id);
                nonTooltipIDs.delete(id);
                $U.events.remove(["click", "pointerenter"], eventsStore, id);
                $U.events.remove(["click", "pointerover"], $V.events, id);
                if (floatings.get(id)) {
                    lostOpened.push(id);
                    floatings.delete(id);
                }
            }
        }

        /** Update or Register. */
        for (const item of incomingItems) {
            if (item && item.content) {
                const id = floatingID + item.id,
                    openedFloating = floatings.get(id);

                /** Do not hide items in expanded panel */
                isInExpandedPanel && (item.hideOverflow = false);

                /** Update latest ones. */
                if (openedFloating) {
                    Object.assign(openedFloating.attributes, item);
                    continue;
                }

                /** Register new ones. */
                if (!allIDs.has(id)) {
                    let opened = item.opened || false,
                        floatingDOM: undefined | HTMLElement,
                        self = undefined as undefined | VPTypeApp.MapValue<typeof floatings>,
                        parent = undefined as undefined | null | VPTypeApp.MapValue<typeof floatings>;
                    const { mode, trigger } = item,
                        isHover = trigger == "hover",
                        isTooltip = mode == "tooltip",
                        isToggle = mode == "toggle",
                        isPropagate = item.propagate !== false,
                        open = (event?: Event) => {
                            item.beforeOpen?.();
                            if (event && (event as PointerEvent).pointerType != "mouse") return;
                            floatings.set(
                                id,
                                (self = { component: FloatingComponent, attributes: item, children: new Set() }),
                            );
                            isPropagate || document.body.click();
                        },
                        toggle = () => (opened ? close() : open()),
                        close = async () => {
                            /**
                             * Wait for next frame.
                             * Prevents lost descendant race.
                             * i.e event propagagation to root document (mostly click case).
                             */
                            await $U.dom.nextFrame();
                            floatings.delete(id);
                        },
                        closeSelf = async (event: Event) => {
                            const target = event.target as Element;
                            if (
                                referenceDOM.contains(target) ||
                                floatingDOM?.contains(target) ||
                                isDescendant(id, floatsWeakMap.get(target.closest("[data-floating-mode]") || NOOB))
                            ) {
                                return;
                            }
                            close();
                        };
                    allIDs.add(id);
                    /** Set fields for component specific attributes. */
                    item.key = id;
                    item.close = close;
                    item.referenceDOM = referenceDOM;
                    item.onMount = (floatingElement: HTMLElement) => {
                        floatingDOM = floatingElement;
                        floatsWeakMap.set(floatingDOM, id);
                        const parentID = floatsWeakMap.get(referenceDOM.closest("[data-floating-mode]") || NOOB) || "";
                        parent = floatings.get(parentID);
                        parent && parent.children.add(id);
                        parentID && floatsParentMap.set(id, parentID);
                        opened = true;
                        isTooltip || nonTooltipIDs.add(id);
                        updateAnchor(referenceDOM, nonTooltipIDs);
                        item.afterOpen?.();
                        if (isToggle) return;
                        $U.events.set(["click"], $V.events, closeSelf, id);
                        (isHover || isTooltip) && $U.events.set(["pointerover"], $V.events, closeSelf, id);
                    };
                    item.onUnmount = () => {
                        opened = false;
                        $U.events.remove(["click", "pointerover"], $V.events, id);
                        parent?.children.delete(id);
                        floatsParentMap.delete(id);
                        floatingDOM && floatsWeakMap.delete(floatingDOM);
                        floatingDOM = undefined;
                        nonTooltipIDs.delete(id);
                        updateAnchor(referenceDOM, nonTooltipIDs);
                        /** Clear any descendant */
                        for (const child of (self as VPTypeApp.MapValue<typeof floatings>).children) {
                            self?.children.delete(child);
                            floatings.delete(child);
                        }
                        item.afterClose?.();
                    };

                    /** Set and attach user action listener events. */
                    (isHover || isTooltip) && $U.events.set(["pointerenter"], eventsStore, open, id);
                    $U.events.set(["click"], eventsStore, toggle, id, isPropagate).attach();

                    /** Open if it should be opened initially. */
                    opened && open();
                }
            }
        }

        /** Redraw at least one lost is opened. */
        lostOpened.length && m.redraw();
    };

export const FloatingPopper: m.ClosureComponent<FloatingPopper> = () => {
    let referenceDOM = null as unknown as HTMLElement,
        isInExpandedPanel = false;
    const floatingID = $U.random.id(),
        allIDs: Set<string> = new Set(),
        nonTooltipIDs: Set<string> = new Set(),
        eventsStore: VPTypeApp.EventsStore = { element: referenceDOM, types: {} };
    return {
        view: ({ attrs }) => attrs.anchor,
        oncreate: ({ dom, attrs }) => {
            eventsStore.element = referenceDOM = dom as HTMLElement;
            isInExpandedPanel = !!referenceDOM.closest("[data-expander-full]");
            manageItems(attrs, allIDs, nonTooltipIDs, floatingID, eventsStore, referenceDOM, isInExpandedPanel);
        },
        onbeforeupdate: ({ attrs }) =>
            manageItems(attrs, allIDs, nonTooltipIDs, floatingID, eventsStore, referenceDOM, isInExpandedPanel),
        onremove: () => {
            $U.events.detach(eventsStore);
            /** Close any still-open floatings, else they orphan in the portal after the anchor is gone. */
            let lostOpened = false;
            for (const id of allIDs) {
                $U.events.remove(["click", "pointerover"], $V.events, id);
                floatings.delete(id) && (lostOpened = true);
            }
            lostOpened && m.redraw();
        },
    };
};
