/**
 * Ships the user guide (Markdown + docs.json + images) with the web app, so Help shows the docs of the installed
 * version and works offline (self-hosted installs).
 *
 * Source: VP_GUIDE_DIR, else ../guide (a sibling of this folder: web-spa-client-prod/ in the workspace, frontend/ in the
 * repository). The Docker build passes the repository's guide/ as an extra build context (deploy/docker/web.Dockerfile).
 * Output: public/guide/ (git-ignored), served at /guide/…:
 *   index.json   navigation (tabs › groups › page ids) + every page's title and description
 *   search.json  plain text per page for the in-app search (loaded on first search)
 *   <id>.md      the pages, unchanged;  images/…  the screenshots
 * Not /help/: that's the app route, and Caddy's try_files would find the folder instead of falling back to the SPA.
 */
import { cpSync, existsSync, mkdirSync, readFileSync, rmSync, watch, writeFileSync, readdirSync, statSync } from "fs";
import { createHash } from "crypto";
import { dirname, join, relative, resolve, sep } from "path";
import type { Plugin } from "vite";

type Nav = { tabs: Array<{ tab: string; groups: Array<{ group: string; pages: Array<string> }> }> };

const OUT = resolve(__dirname, "public/guide");

const guideDir = () => {
    const dir = process.env.VP_GUIDE_DIR ? resolve(process.env.VP_GUIDE_DIR) : resolve(__dirname, "../guide");
    return existsSync(join(dir, "docs.json")) ? dir : null;
};

/** title/description from the YAML front matter (one-line values, quoted or not) */
const frontMatter = (md: string) => {
    const fm = /^---\r?\n([\s\S]*?)\r?\n---/.exec(md)?.[1] ?? "";
    const value = (key: string) => {
        const raw = new RegExp(`^${key}:\\s*(.*)$`, "m").exec(fm)?.[1]?.trim() ?? "";
        return raw.replace(/^(["'])(.*)\1$/, "$2").replace(/\\"/g, '"');
    };
    return { title: value("title"), description: value("description") };
};

/** Markdown → searchable plain text: no front matter, comments, link targets or formatting characters */
const plainText = (md: string) =>
    md
        .replace(/^---[\s\S]*?\n---/, "")
        .replace(/^\[\/\/\]: #.*$/gm, "")
        .replace(/!\[([^\]]*)\]\([^)]*\)/g, "$1")
        .replace(/\[([^\]]*)\]\([^)]*\)/g, "$1")
        .replace(/^```.*$/gm, "")
        .replace(/^\s*[-+]\s+/gm, "")
        .replace(/[#>*_`|]+/g, " ")
        .replace(/-{3,}/g, " ")
        .replace(/\s+/g, " ")
        .trim();

const mdFiles = (dir: string, base = dir): Array<string> =>
    readdirSync(dir).flatMap((name) => {
        const path = join(dir, name);
        // README.md is about writing the guide, not part of it
        if (name.startsWith(".") || name == "node_modules" || name == "images" || name == "README.md") return [];
        if (statSync(path).isDirectory()) return mdFiles(path, base);
        return name.endsWith(".md") ? [relative(base, path).split(sep).join("/").replace(/\.md$/, "")] : [];
    });

export const syncGuide = (log = (_: string) => {}) => {
    rmSync(OUT, { recursive: true, force: true });
    mkdirSync(OUT, { recursive: true });
    const dir = guideDir();
    if (!dir) {
        writeFileSync(join(OUT, "index.json"), JSON.stringify({ missing: true, tabs: [], pages: {} }));
        log("guide: no guide folder found (set VP_GUIDE_DIR); Help will say the guide isn't included");
        return;
    }
    const docs = JSON.parse(readFileSync(join(dir, "docs.json"), "utf8"));
    const nav: Nav = docs.navigation ?? { tabs: [] };
    const pages: Record<string, { title: string; description: string }> = {};
    const search: Array<{ id: string; title: string; description: string; headings: string; text: string }> = [];
    const hash = createHash("sha1");
    for (const id of mdFiles(dir)) {
        const md = readFileSync(join(dir, `${id}.md`), "utf8");
        hash.update(id).update(md);
        const { title, description } = frontMatter(md);
        pages[id] = { title: title || id, description };
        search.push({
            id,
            title: pages[id].title,
            description,
            headings: [...md.matchAll(/^#{2,3}\s+(.*)$/gm)].map((x) => x[1]).join(" · "),
            text: plainText(md),
        });
        mkdirSync(dirname(join(OUT, `${id}.md`)), { recursive: true });
        writeFileSync(join(OUT, `${id}.md`), md);
    }
    if (existsSync(join(dir, "images"))) cpSync(join(dir, "images"), join(OUT, "images"), { recursive: true });
    const tabs = nav.tabs.map((t) => ({
        tab: t.tab,
        groups: t.groups.map((g) => ({ group: g.group, pages: g.pages.filter((p) => pages[p]) })),
    }));
    writeFileSync(
        join(OUT, "index.json"),
        JSON.stringify({ name: docs.name ?? "valuepulse", version: hash.digest("hex").slice(0, 12), tabs, pages }),
    );
    writeFileSync(join(OUT, "search.json"), JSON.stringify(search));
    log(`guide: ${Object.keys(pages).length} pages from ${dir} → public/guide`);
};

export const guidePlugin = (): Plugin => ({
    name: "vp-guide",
    // early, before Vite serves or copies public/ (dev and build alike)
    configResolved: (config) => syncGuide((s) => config.logger.info(s)),
    configureServer: (server) => {
        const dir = guideDir();
        if (!dir) return;
        // edits to the guide show up on the next page open in Help (pages are fetched, not bundled)
        let timer: ReturnType<typeof setTimeout> | undefined;
        const watcher = watch(dir, { recursive: true }, () => {
            clearTimeout(timer);
            timer = setTimeout(() => syncGuide(), 300);
        });
        server.httpServer?.on("close", () => watcher.close());
    },
});
