import m from "mithril";

interface ResizePanels {
    orientation?: "horizontal" | "vertical";
    target?: "previous" | "next";
    minimum?: number;
}

export const ResizePanels: m.ClosureComponent<ResizePanels> = ({
    attrs: { orientation = "vertical", minimum = 48, target },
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
                        boundedSize(
                            previousStartSize + delta,
                            "previous",
                            previousStartSize,
                            nextStartSize,
                        ),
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
    return {
        view: () => <div data-resize-panels={orientation}></div>,
        oncreate: ({ dom }) => {
            resizeHandle = dom as HTMLElement;
            resizeHandle.addEventListener("pointerdown", startResize);
            resizeHandle.addEventListener("pointermove", dragResize);
            resizeHandle.addEventListener("pointerup", stopResize);
            resizeHandle.addEventListener("pointercancel", stopResize);
        },
        onremove: () => {
            stopResize();
            resizeHandle.removeEventListener("pointerdown", startResize);
            resizeHandle.removeEventListener("pointermove", dragResize);
            resizeHandle.removeEventListener("pointerup", stopResize);
            resizeHandle.removeEventListener("pointercancel", stopResize);
        },
    };
};
