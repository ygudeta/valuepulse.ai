import m from "mithril";
import { afterEach, describe, expect, test, vi } from "vitest";
import { workIqFileRoute } from "@modules/workiq/workiqRoute";

const frame = () => new Promise((r) => setTimeout(r, 40));

describe("The WorkIQ file screen's route", () => {
    let root: HTMLElement;
    afterEach(() => {
        m.mount(root, null);
        root.remove();
    });

    test("going from one file to another on the same route opens the other file", async () => {
        const loaded: string[] = [];
        // like WorkIqEditor: it reads the file once, when the screen is created
        const Screen: m.ClosureComponent = () => {
            const id = m.route.param("id");
            loaded.push(id);
            return { view: () => m("p", id) };
        };
        root = document.body.appendChild(document.createElement("div"));
        m.route.prefix = "#!";
        window.location.hash = "#!/workiq/file/document";
        m.route(root, "/workiq/file/document", { "/workiq/file/:id": workIqFileRoute(Screen) });
        const shows = (text: string) => vi.waitFor(() => expect(root.textContent).toBe(text), { timeout: 3000 });
        await shows("document");

        // the test DOM doesn't move the address on pushState, so it is moved as a browser would report it
        const go = (path: string) => {
            window.location.hash = "#!" + path;
            window.dispatchEvent(new Event("popstate"));
            window.dispatchEvent(new Event("hashchange"));
        };
        go("/workiq/file/drawing");
        await shows("drawing");

        // another parameter on the same file keeps the screen (and its unsaved work)
        go("/workiq/file/drawing?comment=7");
        await vi.waitFor(() => expect(m.route.param("comment")).toBe("7"), { timeout: 3000 });
        await frame();
        expect(loaded).toEqual(["document", "drawing"]);
    });
});
