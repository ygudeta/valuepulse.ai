import m from "mithril";
import { $L } from "@core/locales";

interface ResizePanels {
    orientation?: "horizontal" | "vertical";
    target?: "previous" | "next";
    minimum?: number;
    /** remember the first panel's size under this key (a drag is kept; double-click forgets it) */
    persist?: string;
    /** double-click on the handle: the panels go back to their own sizing */
    onReset?: () => void;
}

export const ResizePanels: m.ClosureComponent<ResizePanels> = ({
    attrs: { orientation = "vertical", minimum = 48, target, persist, onReset },
}) => {
    let resizeHandle: HTMLElement,
        previousPanel: null | Element,
        nextPanel: null | Element,
        pointerStartX: number,
        pointerStartY: number,
        previousStartSize: number,
        nextStartSize: number,
        previousAppliedSize = NaN,
        nextAppliedSize = NaN,
        framePending = false,
        isResizing = false;
    const isVertical = orientation == "vertical",
        sizeAxis = isVertical ? "height" : "width",
        panelSize = (panel: Element) => {
            const { width, height } = panel.getBoundingClientRect();
            return isVertical ? height : width;
        },
        pinOuterPanels = () => {
            if (!target) return;
            const row = resizeHandle.parentElement;
            if (!row) return;
            for (const child of row.children) {
                if (child === resizeHandle || child === previousPanel || child === nextPanel) continue;
                (child as HTMLElement).style.flexShrink = "0";
            }
        },
        applySize = (panel: Element, size: number) => {
            const element = panel as HTMLElement;
            element.style.flexShrink = "0";
            element.style[sizeAxis] = `${size}px`;
        },
        boundedSize = (size: number, panel: "previous" | "next", panelStart: number, neighborStart: number) =>
            target == panel ? Math.min(size, panelStart + neighborStart - minimum) : size,
        commitSize = (panel: Element, size: number, applied: number) => {
            size = Math.max(minimum, size);
            if (size === applied) return applied;
            applySize(panel, size);
            return size;
        },
        startResize = (event: PointerEvent) => {
            if (event.button !== 0) return;
            isResizing = true;
            previousAppliedSize = nextAppliedSize = NaN;
            pointerStartX = event.pageX;
            pointerStartY = event.pageY;
            resizeHandle.setAttribute("data-resize-active", "");
            document.body.style.userSelect = "none";
            previousPanel = resizeHandle.previousElementSibling;
            nextPanel = resizeHandle.nextElementSibling;
            pinOuterPanels();
            previousPanel && (previousStartSize = panelSize(previousPanel));
            nextPanel && (nextStartSize = panelSize(nextPanel));
            resizeHandle.setPointerCapture(event.pointerId);
        },
        stopResize = (event?: PointerEvent) => {
            if (!isResizing) return;
            isResizing = false;
            if (persist && Number.isFinite(previousAppliedSize))
                try {
                    localStorage.setItem(persist, String(Math.round(previousAppliedSize)));
                } catch {
                    /* the size still applies */
                }
            resizeHandle.removeAttribute("data-resize-active");
            document.body.style.userSelect = "auto";
            event?.pointerId != null &&
                resizeHandle.hasPointerCapture(event.pointerId) &&
                resizeHandle.releasePointerCapture(event.pointerId);
            previousPanel = nextPanel = null;
        },
        dragResize = (event: PointerEvent) => {
            if (!isResizing || framePending) return;
            const capturedPreviousPanel = previousPanel,
                capturedNextPanel = nextPanel;
            if (!target && !(capturedPreviousPanel && capturedNextPanel)) return;
            if (target == "previous" && !capturedPreviousPanel) return;
            if (target == "next" && !capturedNextPanel) return;
            framePending = true;
            requestAnimationFrame(() => {
                framePending = false;
                if (!isResizing) return;
                const delta = isVertical ? event.pageY - pointerStartY : event.pageX - pointerStartX;
                if ((!target || target == "previous") && capturedPreviousPanel) {
                    previousAppliedSize = commitSize(
                        capturedPreviousPanel,
                        boundedSize(previousStartSize + delta, "previous", previousStartSize, nextStartSize),
                        previousAppliedSize,
                    );
                }
                if ((!target || target == "next") && capturedNextPanel) {
                    nextAppliedSize = commitSize(
                        capturedNextPanel,
                        boundedSize(nextStartSize - delta, "next", nextStartSize, previousStartSize),
                        nextAppliedSize,
                    );
                }
            });
        };
    /** double-click: forget the dragged size, the panels size themselves again */
    const reset = () => {
        try {
            persist && localStorage.removeItem(persist);
        } catch {
            /* nothing kept */
        }
        for (const panel of [
            resizeHandle.previousElementSibling,
            resizeHandle.nextElementSibling,
        ] as Array<HTMLElement | null>) {
            if (!panel) continue;
            panel.style.removeProperty(sizeAxis);
            panel.style.removeProperty("flex-shrink");
        }
        onReset?.();
    };
    return {
        view: () => <div data-resize-panels={orientation} title={persist ? $L.l3169 : undefined}></div>,
        oncreate: ({ dom }) => {
            resizeHandle = dom as HTMLElement;
            resizeHandle.addEventListener("pointerdown", startResize);
            resizeHandle.addEventListener("pointermove", dragResize);
            resizeHandle.addEventListener("pointerup", stopResize);
            resizeHandle.addEventListener("pointercancel", stopResize);
            resizeHandle.addEventListener("dblclick", reset);
        },
        onremove: () => {
            stopResize();
            resizeHandle.removeEventListener("pointerdown", startResize);
            resizeHandle.removeEventListener("pointermove", dragResize);
            resizeHandle.removeEventListener("pointerup", stopResize);
            resizeHandle.removeEventListener("pointercancel", stopResize);
            resizeHandle.removeEventListener("dblclick", reset);
        },
    };
};
