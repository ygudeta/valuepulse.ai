/**
 * Serves the drawing editor's fonts from this app (/excalidraw/fonts/…), so editing a drawing asks no outside host and
 * works on self-hosted installs. Copied from the installed package into public/excalidraw/ (git-ignored).
 */
import { cpSync, rmSync } from "fs";
import { resolve } from "path";
import type { Plugin } from "vite";

export const excalidrawAssets = (): Plugin => ({
    name: "vp-excalidraw-assets",
    buildStart() {
        const out = resolve(__dirname, "public/excalidraw");
        rmSync(out, { recursive: true, force: true });
        cpSync(resolve(__dirname, "node_modules/@excalidraw/excalidraw/dist/prod/fonts"), resolve(out, "fonts"), {
            recursive: true,
        });
    },
});
