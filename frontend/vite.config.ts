import { resolve } from "path";
import { defineConfig, loadEnv, type Plugin } from "vite";
import basicSsl from "@vitejs/plugin-basic-ssl";
import tailwindcss from "@tailwindcss/vite";
import tsconfig from "./tsconfig.json";
import { guidePlugin } from "./guide.plugin";
import { excalidrawAssets } from "./excalidraw-assets.plugin";

function tailwindcssWithViteCssHmr() {
    return tailwindcss().map((plugin) => {
        if (plugin.name !== "@tailwindcss/vite:generate:serve") return plugin;
        const { hotUpdate: _fullReloadOnTailwindCss, ...rest } = plugin;
        return rest as Plugin;
    });
}

export default defineConfig(({ mode }) => {
    const env = loadEnv(mode, process.cwd(), "");
    return {
        plugins: [basicSsl(), ...tailwindcssWithViteCssHmr(), guidePlugin(), excalidrawAssets()],
        server: {
            port: Number(env.VITE_SERVER_PORT),
            host: env.VITE_SERVER_HOST,
            hmr: { overlay: true },
            /** Local dev only: when VITE_API_PROXY_TARGET is set (see .env.local), requests to
             *  /local-api/* are forwarded to the backend so auth cookies stay same-site. */
            proxy: env.VITE_API_PROXY_TARGET
                ? {
                      "/local-api": {
                          target: env.VITE_API_PROXY_TARGET,
                          changeOrigin: true,
                          ws: true,
                          rewrite: (p) => p.replace(/^\/local-api/, ""),
                      },
                  }
                : undefined,
            watch: {
                usePolling: false,
            },
        },
        preview: {
            port: Number(env.VITE_PREVIEW_PORT),
            host: env.VITE_SERVER_HOST,
        },
        oxc: {
            jsx: {
                runtime: "classic",
                pragma: "m",
                pragmaFrag: "m.Fragment",
                development: false,
            },
        },
        resolve: {
            /** Avoid two copies of Mithril in dev (breaks vnode/component identity → `state.view` undefined). */
            dedupe: ["mithril"],
            alias: Object.fromEntries(
                Object.entries(tsconfig.compilerOptions.paths).map(([alias, paths]) => [
                    alias.replace("/*", ""),
                    resolve(__dirname, paths[0].replace("/*", "")),
                ]),
            ),
        },
        optimizeDeps: {
            include: [
                "monaco-editor/esm/vs/editor/editor.api",
                "monaco-sql-languages",
                "mithril",
                // the drawing editor is imported on demand: pre-bundled so dev doesn't reload the page when it first loads
                "react",
                "react-dom/client",
                "@excalidraw/excalidraw",
                "@excalidraw/mermaid-to-excalidraw",
            ],
        },
        build: {
            rolldownOptions: {
                // the second page renders Mermaid text under its own Content-Security-Policy (mermaidSandbox.ts)
                input: { index: resolve(__dirname, "index.html"), mermaid: resolve(__dirname, "mermaid-frame.html") },
                output: {
                    codeSplitting: {
                        groups: [
                            { name: "charts", test: /node_modules[\\/]echarts/ },
                            { name: "cronstrue", test: /node_modules[\\/]cronstrue/ },
                            // Vite's dynamic-import helper is used by the first script: keep it out of the code editor's chunk
                            { name: "preload", test: /vite[\\/]preload-helper/, priority: 20 },
                            {
                                name: "coder",
                                test: /node_modules[\\/](monaco-editor|monaco-sql-languages)/,
                            },
                            { name: "floating", test: /node_modules[\\/]@floating-ui[\\/]dom/ },
                            { name: "graph", test: /node_modules[\\/]@dagrejs[\\/]dagre/ },
                            { name: "grids", test: /node_modules[\\/]gridstack/ },
                            { name: "htmltoimage", test: /node_modules[\\/]html-to-image/ },
                            { name: "marked", test: /node_modules[\\/]marked/ },
                            { name: "mithril", test: /node_modules[\\/]mithril/ },
                            { name: "tiptap", test: /node_modules[\\/]@tiptap[\\/]/ },
                            { name: "signalr", test: /node_modules[\\/]@microsoft[\\/]signalr/ },
                        ],
                    },
                },
                onwarn(warning, warn) {
                    //SignalR warning
                    if (warning.message.includes("/*#__PURE__*/")) return;
                    //All warning
                    warn(warning);
                },
            },
        },
    };
});
