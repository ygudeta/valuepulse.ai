import m from "mithril";
import { $U } from "@core/utilities";
import { $V } from "@core/values";

/** Best works with [data-scroll-content] */

export interface ScrollThumb {
    orientation?: "horizontal" | "vertical";
    minimum?: number; //minimum size
    padding?: number;
    top?: number;
    bottom?: number;
    left?: number;
    right?: number;
    invisible?: boolean;
}

export const ScrollThumb: m.ClosureComponent<ScrollThumb> = ({
    attrs: { top = 0, bottom = 0, left = 0, right = 0, padding = 2, minimum = 24, orientation = "vertical", invisible },
}) => {
    let isVertical = orientation == "vertical",
        gutterStart = isVertical ? top : left,
        gutterTotal = gutterStart + (isVertical ? bottom : right),
        resizeObserver: ResizeObserver,
        thumb: HTMLElement,
        parent: HTMLElement,
        container: HTMLElement | null,
        isScrolling = false,
        ticking = false,
        startScrollLeft = 0,
        startScrollTop = 0,
        maxScroll = 0,
        maxTravel = 0,
        startY = 0,
        startX = 0,
        lastY = 0,
        lastX = 0,
        factor = 0,
        removed = false;

    const id = $U.random.id(),
        transformThumb = () => {
            ticking = false;
            if (maxScroll <= 0) return;
            const scrollPercent = (isVertical ? parent.scrollTop : parent.scrollLeft) / maxScroll,
                thumbPosition = Math.floor(scrollPercent * maxTravel + gutterStart);
            thumb.style.transform = isVertical ? `translateY(${thumbPosition}px)` : `translateX(${thumbPosition}px)`;
        },
        positionThumb = () => {
            if (isScrolling || ticking) return;
            ticking = true;
            requestAnimationFrame(transformThumb);
        },
        fixedContainer = () => {
            // position:fixed is relative to the nearest ancestor that creates a containing block.
            // Includes the individual transform properties (scale/rotate/translate) used by Tailwind v4.
            for (let node = thumb.parentElement; node; node = node.parentElement) {
                const style = getComputedStyle(node);
                if (
                    style.transform != "none" ||
                    style.scale != "none" ||
                    style.rotate != "none" ||
                    style.translate != "none" ||
                    style.perspective != "none" ||
                    style.filter != "none" ||
                    style.willChange.includes("transform")
                )
                    return node;
            }
            return null;
        },
        prepareThumb = () => {
            if (isScrolling) return;
            const rect = parent.getBoundingClientRect(),
                root = document.documentElement.getBoundingClientRect(),
                block = container?.getBoundingClientRect() ?? { top: 0, left: 0, right: root.width, bottom: root.height },
                clientSize = isVertical ? parent.clientHeight : parent.clientWidth,
                scrollSize = isVertical ? parent.scrollHeight : parent.scrollWidth,
                available = clientSize - gutterTotal,
                thumbSize = Math.floor(Math.max((clientSize / scrollSize) * available, minimum));
            maxScroll = scrollSize - clientSize;
            maxTravel = Math.max(available - thumbSize, 0);
            factor = maxTravel > 0 ? maxScroll / maxTravel : 0;
            thumb.style.cssText =
                `display:${scrollSize > clientSize ? "block" : "none"}; ` +
                (isVertical
                    ? `height:${thumbSize}px; top:${rect.top - block.top}px; right:${block.right - rect.right + padding}px;`
                    : `width:${thumbSize}px; left:${rect.left - block.left}px; bottom:${block.bottom - rect.bottom + padding}px;`);
            positionThumb();
        },
        // A scaling/animating containing block doesn't trigger ResizeObserver, so re-measure when it settles.
        settleThumb = (event: TransitionEvent) =>
            event.target == container && event.propertyName == "transform" && prepareThumb(),
        scrollParent = (event: PointerEvent) => {
            if (!isScrolling) return;
            lastY = event.pageY;
            lastX = event.pageX;
            if (ticking) return;
            ticking = true;
            requestAnimationFrame(() => {
                const delta = isVertical ? lastY - startY : lastX - startX,
                    newScroll = (isVertical ? startScrollTop : startScrollLeft) + delta * factor;
                isVertical ? (parent.scrollTop = newScroll) : (parent.scrollLeft = newScroll);
                transformThumb();
            });
        },
        prepareScrolling = (event: PointerEvent) => {
            isScrolling = true;
            startY = lastY = event.pageY;
            startX = lastX = event.pageX;
            startScrollTop = parent.scrollTop;
            startScrollLeft = parent.scrollLeft;
            thumb.setAttribute("data-scroll-active", "");
            document.body.style.userSelect = "none";
            // Track pointer globally only while actively dragging.
            $U.events.set(["pointermove"], $V.events, scrollParent as (event: Event) => void, id);
            $U.events.set(["pointerup"], $V.events, finishScrolling, id);
        },
        finishScrolling = () => {
            isScrolling = false;
            thumb.removeAttribute("data-scroll-active");
            document.body.style.userSelect = "auto";
            $U.events.remove(["pointermove", "pointerup"], $V.events, id);
        };
    return {
        onbeforeupdate: () => false,
        view: () => <div data-scroll-thumb={orientation} data-scroll-invisible={invisible}></div>,
        onremove: () => {
            removed = true;
            resizeObserver?.disconnect();
            container?.removeEventListener("transitionend", settleThumb);
            parent?.removeEventListener("scroll", positionThumb);
            thumb?.removeEventListener("pointerdown", prepareScrolling);
            $U.events.remove(["pointermove", "pointerup"], $V.events, id);
        },
        oncreate: async ({ dom }) => {
            await $U.dom.waitForAnimation(dom.closest("[data-dialog-mode]"));
            await $U.dom.waitForAnimation(dom.closest(".ExpanderPanel"));
            await $U.dom.nextFrame();
            if (removed || !dom.parentElement) return;
            thumb = dom as HTMLElement;
            parent = thumb.parentElement as HTMLElement;
            container = fixedContainer();
            container?.addEventListener("transitionend", settleThumb);
            parent.setAttribute("data-scroll-parent", "");
            parent.addEventListener("scroll", positionThumb);
            thumb.addEventListener("pointerdown", prepareScrolling);
            resizeObserver = new ResizeObserver(prepareThumb);
            resizeObserver.observe(parent);
            const content = parent.querySelector("[data-scroll-content]");
            content && resizeObserver.observe(content);
            prepareThumb();
        },
    };
};
