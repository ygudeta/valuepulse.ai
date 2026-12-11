import m from "mithril";

/** Mithril component slot used by test render helpers (attrs vary per component). */
export type TestComponent = m.ComponentTypes<any, any>;

/** Mount a Mithril component into happy-dom and return the root element. */
export function renderComponent(
    component: TestComponent,
    attrs: Record<string, unknown> = {},
    root = document.createElement("div"),
) {
    document.body.appendChild(root);
    m.render(root, m(component, attrs));
    return root;
}

/** Tear down a rendered component tree. */
export function cleanupComponent(root: HTMLElement) {
    try {
        m.render(root, null);
    } catch {
        // Some modules (Monaco, etc.) may throw during teardown with mocks.
    }
    root.remove();
}

/** Flush Mithril redraws and one microtask turn (async HTTP in tests). */
export async function flushRedraw() {
    await new Promise((resolve) => setTimeout(resolve, 0));
    m.redraw();
    await new Promise((resolve) => setTimeout(resolve, 0));
}

/** Mount a Mithril component; optionally wait one tick for async oninit/http. */
export async function renderComponentAsync(
    component: TestComponent,
    attrs: Record<string, unknown> = {},
    root = document.createElement("div"),
) {
    document.body.appendChild(root);
    m.render(root, m(component, attrs));
    await flushRedraw();
    return root;
}
