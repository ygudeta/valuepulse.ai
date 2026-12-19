/**
 * Excalidraw (MIT), loaded only when a drawing is opened: React, the editor, its styles and the Mermaid converter are
 * all behind dynamic imports, so none of it is in the app's main bundle. The editor gets its own React root inside the
 * element the drawing screen gives it.
 */
import {
    blockedDialog,
    blockedSidebar,
    cleanElements,
    cleanFiles,
    droppable,
    fetchesPictures,
    keepLayout,
    nameControls,
    pasteAsText,
    safeMermaid,
    svgText,
    withHandDrawn,
    type Scene,
} from "./drawingScene";
import { convertInFrame } from "./mermaidSandbox";

export type Pictures = { png?: string; svg?: string };

export type Editor = {
    /** what is on the canvas now, cleaned for saving */
    scene: () => Scene;
    /** changes when shapes or pictures do, not on selection or scrolling */
    version: () => number;
    pictures: () => Promise<Pictures>;
    /** draws Mermaid text onto the canvas, keeping the places people gave existing boxes; throws if it can't */
    drawMermaid: (text: string) => Promise<void>;
    theme: (dark: boolean) => void;
    unmount: () => void;
};

const load = async () => {
    // fonts and other assets come from this app (see excalidraw-assets.plugin.ts), never from a public CDN
    (window as any).EXCALIDRAW_ASSET_PATH = `${window.location.origin}/excalidraw/`;
    const [React, dom, lib] = await Promise.all([
        import("react"),
        import("react-dom/client"),
        import("@excalidraw/excalidraw") as Promise<any>,
        import("@excalidraw/excalidraw/index.css"),
    ]);
    return { React: (React as any).default ?? React, createRoot: (dom as any).createRoot ?? (dom as any).default.createRoot, lib };
};

/** Mermaid text as converter skeleton elements. Throws a readable error when the text can't be drawn. */
const parse = async (text: string) => {
    // the frame's policy is what keeps other hosts out; safeMermaid only drops what would be refused there anyway
    const { elements, files } = await convertInFrame(safeMermaid(text));
    // a diagram the converter can't turn into shapes comes back as one flat picture
    if (!elements.length || (elements.length == 1 && elements[0].type == "image"))
        throw new Error("This Mermaid text can't be turned into shapes.");
    return { elements, files: cleanFiles(files) };
};

/** Checks Mermaid text before anything is created from it. */
export const checkMermaid = async (text: string) => void (await parse(text));

const base64 = (blob: Blob) =>
    new Promise<string>((done, fail) => {
        const r = new FileReader();
        r.onload = () => done(String(r.result).split(",")[1] ?? "");
        r.onerror = () => fail(r.error);
        r.readAsDataURL(blob);
    });

export const mountEditor = async (
    host: HTMLElement,
    options: { scene: Partial<Scene>; name: string; readOnly: boolean; dark: boolean; changed: () => void },
): Promise<Editor> => {
    const { React, createRoot, lib } = await load();
    const h = React.createElement;
    const stored = { elements: cleanElements(options.scene.elements ?? []), files: cleanFiles(options.scene.files) };
    const restored = lib.restore(
        { elements: stored.elements, appState: options.scene.appState ?? {}, files: stored.files },
        null,
        null,
        { refreshDimensions: false, repairBindings: true },
    );
    let api: any;
    let closed = false;
    let dark = options.dark;
    const root = createRoot(host);
    let pointer: { x: number; y: number } | null = null;
    /** pasted text goes on the canvas as it was written, where the pointer is */
    const addText = (text: string) => {
        const state = api.getAppState();
        const at = pointer ?? {
            x: state.width / 2 / state.zoom.value - state.scrollX,
            y: state.height / 2 / state.zoom.value - state.scrollY,
        };
        const added = lib.convertToExcalidrawElements([{ type: "text", ...at, text: text.replace(/\r/g, "") }]);
        api.updateScene({
            elements: [...api.getSceneElementsIncludingDeleted(), ...added],
            appState: { selectedElementIds: Object.fromEntries(added.map((e: any) => [e.id, true])) },
            captureUpdate: lib.CaptureUpdateAction.IMMEDIATELY,
        });
    };
    await new Promise<void>((ready) => {
        const item = lib.MainMenu.DefaultItems;
        const render = () =>
            root.render(
                h(
                    lib.Excalidraw,
                    {
                        excalidrawAPI: (a: any) => ((api = a), ready()),
                        initialData: {
                            elements: restored.elements,
                            appState: { viewBackgroundColor: restored.appState.viewBackgroundColor ?? "#ffffff" },
                            files: stored.files,
                            scrollToContent: true,
                        },
                        name: options.name,
                        theme: dark ? "dark" : "light",
                        viewModeEnabled: options.readOnly,
                        autoFocus: true,
                        // no embedded pages and no links out of the workspace
                        validateEmbeddable: false,
                        onLinkOpen: (_: unknown, event: Event) => event.preventDefault(),
                        onChange: (_: unknown, state: any) => {
                            if (blockedDialog(state)) api?.updateScene({ appState: { openDialog: null } });
                            if (blockedSidebar(state)) api?.updateScene({ appState: { openSidebar: null } });
                            options.changed();
                        },
                        onPointerUpdate: (p: any) => (pointer = { x: p.pointer.x, y: p.pointer.y }),
                        onPaste: (data: any) => {
                            const text = pasteAsText(data);
                            if (text === null) return true;
                            if (!options.readOnly) addText(text);
                            return false;
                        },
                        aiEnabled: false,
                        UIOptions: {
                            canvasActions: {
                                loadScene: false,
                                export: false,
                                saveToActiveFile: false,
                                saveAsImage: false,
                                toggleTheme: false,
                            },
                        },
                    },
                    // our own menu replaces the default one, which links to outside sites
                    h(lib.MainMenu, null, h(item.ClearCanvas), h(item.ChangeCanvasBackground)),
                ),
            );
        render();
        (host as any).vpRender = render;
    });

    const used = (elements: any[]) => {
        const files = api.getFiles();
        return Object.fromEntries(elements.filter((e) => e.fileId && files[e.fileId]).map((e) => [e.fileId, files[e.fileId]]));
    };
    const scene = (): Scene => {
        const elements = cleanElements(api.getSceneElements());
        const state = api.getAppState();
        return {
            elements,
            appState: { viewBackgroundColor: state.viewBackgroundColor, gridSize: state.gridSize },
            files: cleanFiles(used(elements)),
        };
    };
    const show = () => {
        const elements = api.getSceneElements();
        if (elements.length) api.scrollToContent(elements, { fitToViewport: true, viewportZoomFactor: 0.8, maxZoom: 1 });
    };
    await document.fonts.ready;
    // the canvas has its size one frame after the editor reports ready
    requestAnimationFrame(() => requestAnimationFrame(show));

    // the ways in that don't ask onPaste first. Capturing on the window runs before any of the editor's listeners
    const paste = (event: ClipboardEvent) => {
        const target = document.activeElement as HTMLElement | null;
        if (!target || !host.contains(target) || target.closest("input, textarea, [contenteditable=true]")) return;
        if (!fetchesPictures(event.clipboardData?.getData("text/html") ?? "")) return;
        event.preventDefault();
        event.stopImmediatePropagation();
        const text = event.clipboardData?.getData("text/plain").trim();
        if (text && !options.readOnly) addText(text);
    };
    const drop = (event: DragEvent) => {
        if (!host.contains(event.target as Node) || droppable(event.dataTransfer?.files ?? [])) return;
        event.preventDefault();
        event.stopImmediatePropagation();
    };
    window.addEventListener("paste", paste, true);
    window.addEventListener("drop", drop, true);
    nameControls(host);
    const namer = new MutationObserver(() => nameControls(host));
    namer.observe(host, { childList: true, subtree: true, characterData: true });

    return {
        scene,
        version: () => lib.getSceneVersion(api.getSceneElements()),
        pictures: async () => {
            const s = scene();
            if (!s.elements.length) return {};
            const appState = { ...s.appState, exportBackground: true, viewBackgroundColor: "#ffffff", exportWithDarkMode: false };
            const blob: Blob = await lib.exportToBlob({
                elements: s.elements,
                files: s.files,
                appState,
                mimeType: "image/png",
                exportPadding: 16,
                // twice the size for sharpness, capped so a huge drawing still saves
                getDimensions: (width: number, height: number) => {
                    const scale = Math.min(2, 4000 / Math.max(width, height, 1));
                    return { width: Math.round(width * scale), height: Math.round(height * scale), scale };
                },
            });
            const svg: SVGElement = await lib.exportToSvg({ elements: s.elements, files: s.files, appState, exportPadding: 16 });
            return { png: await base64(blob), svg: svgText(svg) };
        },
        drawMermaid: async (text) => {
            const { elements, files } = await parse(text);
            // text measured before its font has arrived comes out too narrow and is drawn clipped
            await document.fonts.load("20px Excalifont", text).catch(() => []);
            if (closed) return; // the screen was left while the text was being converted
            const previous = api.getSceneElements();
            const drawn = lib.convertToExcalidrawElements(keepLayout(elements, previous), { regenerateIds: false });
            const next = lib.restoreElements(withHandDrawn(cleanElements(drawn), previous), null, { repairBindings: true });
            if (Object.keys(files).length) api.addFiles(Object.values(files));
            api.updateScene({ elements: next, captureUpdate: lib.CaptureUpdateAction.IMMEDIATELY });
            show();
        },
        theme: (value) => {
            if (value == dark) return;
            dark = value;
            (host as any).vpRender?.();
        },
        unmount: () => {
            closed = true;
            window.removeEventListener("paste", paste, true);
            window.removeEventListener("drop", drop, true);
            namer.disconnect();
            root.unmount();
        },
    };
};
