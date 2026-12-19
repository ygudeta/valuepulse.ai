// Repeatable load measurement for a PRODUCTION build (A40).
//
// Build for production first (npm run build, from frontend/), on a quiet slot (nothing else running). measure() serves
// ./dist over https (vite preview, proxying /local-api to the slot's API) and drives a browser through the journey:
//   1. home page, cold (empty cache); 2-6. Products, Work board, Audit log, Chat (threads), Jobs: open inside the app,
//   scroll to the end.
// Same throttling every run: slow-4G network (1.6 Mbit/s down, 750 kbit/s up, 150 ms round trip), 4x CPU slowdown.
// Per step it reports: script bytes (raw and gzip, as a web server would send them), every API GET (URL, skip/limit,
// rows returned, duration), the slowest calls, API list calls without a limit, and how many row-like elements are drawn.
// Time to interactive = end of the last long task (> 50 ms) before the first 3 s window with no long task, after first
// paint (an approximation of the Lighthouse definition, the same every run).
//
// Two ways to run it:
//   * as a factory journey (tools/record.mjs --journey): default export, options in journey.mjs
//   * node scripts/measure-load.mjs --web https://localhost:7831 --serve-api http://localhost:5330 --label main --commit <sha> --out <file.json>
import fs from "node:fs";
import path from "node:path";
import zlib from "node:zlib";
import { createRequire } from "node:module";
import { fileURLToPath } from "node:url";

const SCREENS = [
    { id: "products", path: "/products" },
    { id: "work-board", path: "/workiq/work" },
    { id: "audit-log", path: "/access/audit" },
    { id: "chat", path: "/threads" },
    { id: "jobs", path: "/jobs" },
];
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));

/** opts: { web, serveApi, label, commit, out, page?, ctx?, token? } (page+ctx given when a browser is already open). */
export async function measure(opts) {
    const web = (opts.web || "https://localhost:7831").replace(/\/$/, "");
    let server = null;
    if (opts.serveApi) {
        const { preview } = await import("vite");
        server = await preview({
            root: path.resolve(path.dirname(fileURLToPath(import.meta.url)), ".."),
            preview: {
                port: Number(new URL(web).port), strictPort: true, host: "localhost",
                proxy: { "/local-api": { target: opts.serveApi, changeOrigin: true, ws: true, rewrite: (p) => p.replace(/^\/local-api/, "") } },
            },
        });
    }
    let browser = null, ctx = opts.ctx, page = opts.page;
    if (!page) {
        const require = createRequire(import.meta.url);
        let chromium;
        try { ({ chromium } = require("playwright")); } catch { ({ chromium } = require("@playwright/test")); }
        browser = await chromium.launch();
        ctx = await browser.newContext({ viewport: { width: 1440, height: 900 }, ignoreHTTPSErrors: true });
        const token = opts.token || "";
        if (token) {
            await ctx.route(/\/local-api\//, (r) => r.continue({ headers: { ...r.request().headers(), authorization: "Bearer " + token } }));
            await ctx.addInitScript((t) => {
                const WS = window.WebSocket;
                window.WebSocket = function (url, p) { const u = new URL(url, location.href); if (u.pathname.includes("/hub")) u.searchParams.set("access_token", t); return new WS(u.toString(), p); };
                window.WebSocket.prototype = WS.prototype; Object.assign(window.WebSocket, { CONNECTING: 0, OPEN: 1, CLOSING: 2, CLOSED: 3 });
            }, token);
        }
        page = await ctx.newPage();
    }
    await ctx.addInitScript(() => {
        window.__longTasks = [];
        try { new PerformanceObserver((l) => { for (const e of l.getEntries()) window.__longTasks.push([e.startTime, e.startTime + e.duration]); }).observe({ type: "longtask", buffered: true }); } catch {}
    });
    // a fresh page so the init script above applies to every document
    const work = await ctx.newPage();
    const cdp = await ctx.newCDPSession(work);
    await cdp.send("Network.enable");
    await cdp.send("Network.emulateNetworkConditions", { offline: false, latency: 150, downloadThroughput: (1.6 * 1024 * 1024) / 8, uploadThroughput: (750 * 1024) / 8 });
    await cdp.send("Emulation.setCPUThrottlingRate", { rate: 4 });

    let step = null, inflight = 0, lastActivity = 0;
    const reqs = new Map(), scripts = [], apiInfo = [];
    cdp.on("Network.requestWillBeSent", (e) => { inflight++; lastActivity = Date.now(); reqs.set(e.requestId, { url: e.request.url, method: e.request.method, start: e.timestamp, step }); });
    cdp.on("Network.responseReceived", (e) => { const r = reqs.get(e.requestId); if (r) r.status = e.response.status; });
    cdp.on("Network.loadingFinished", (e) => { inflight--; lastActivity = Date.now(); const r = reqs.get(e.requestId); if (r) r.end = e.timestamp; });
    cdp.on("Network.loadingFailed", () => { inflight--; lastActivity = Date.now(); });
    const at = step0 => step0;
    work.on("response", async (res) => {
        const u = res.url(), s = step;
        try {
            if (res.request().resourceType() === "script" && /\.js(\?|$)/.test(u)) { const b = await res.body(); scripts.push({ url: u, step: s, size: b.length, gz: zlib.gzipSync(b).length }); }
            else if (u.includes("/local-api/") && res.request().method() === "GET") {
                const b = await res.body().catch(() => Buffer.alloc(0));
                let rows = null, total = null;
                try { const j = JSON.parse(b.toString("utf8")); const arr = Array.isArray(j) ? j : Array.isArray(j?.data) ? j.data : Array.isArray(j?.items) ? j.items : null; rows = arr ? arr.length : null; total = j?.total ?? j?.count ?? j?.totalCount ?? null; } catch {}
                apiInfo.push({ url: u, step: s, rows, total, bytes: b.length });
            }
        } catch {}
    });
    const settle = async (quietMs = 1500, maxMs = 45000) => {
        const t0 = Date.now();
        while (Date.now() - t0 < maxMs) { if (inflight <= 0 && Date.now() - lastActivity > quietMs) return; await sleep(200); }
    };
    const finish = (id) => {
        const mine = [...reqs.values()].filter((r) => r.step === id);
        const sc = scripts.filter((b) => b.step === id);
        const api = mine.filter((r) => r.url.includes("/local-api/") && r.method === "GET").map((r) => {
            const u = new URL(r.url), info = apiInfo.find((a) => a.url === r.url && a.step === id) || {};
            const q = new Map([...u.searchParams].map(([k, v]) => [k.toLowerCase(), v]));
            const limit = q.get("limit") ?? q.get("take") ?? q.get("pagesize") ?? q.get("top") ?? (q.has("page") ? "page" : null);
            return { url: u.pathname + u.search, status: r.status, limit: limit == null ? null : limit === "page" ? "page" : Number(limit), skip: q.get("skip") ?? null, rows: info.rows ?? null, total: info.total ?? null, bytes: info.bytes ?? null, ms: r.end ? Math.round((r.end - r.start) * 1000) : null };
        });
        return {
            scriptFiles: sc.length,
            scriptBytes: sc.reduce((a, b) => a + b.size, 0),
            scriptGzipBytes: sc.reduce((a, b) => a + b.gz, 0),
            largestScripts: sc.slice().sort((a, b) => b.gz - a.gz).slice(0, 8).map((b) => ({ file: b.url.split("/").pop(), gzipBytes: b.gz })),
            api,
            serverErrors: api.filter((a) => a.status >= 500).length, // a run with server errors is not valid: run it again
            slowestApi: api.slice().sort((a, b) => (b.ms || 0) - (a.ms || 0)).slice(0, 3),
            listRequestsWithoutLimit: api.filter((a) => a.limit == null && (a.rows ?? 0) > 1).length,
        };
    };

    const result = { label: opts.label || "run", commit: opts.commit || "", web, when: new Date().toISOString(), throttle: { network: "1.6 Mbit/s down, 750 kbit/s up, 150 ms RTT", cpu: "4x slowdown" }, steps: {} };
    // ---- step 1: home page, cold ----
    step = "home";
    const navStart = Date.now();
    await work.goto(web + "/", { waitUntil: "commit" });
    await settle(3000, 120000);
    await sleep(500);
    result.home = await work.evaluate(() => {
        const fcp = performance.getEntriesByName("first-contentful-paint")[0]?.startTime ?? null;
        const lt = window.__longTasks.slice().sort((a, b) => a[0] - b[0]);
        let tti = fcp ?? 0;
        for (const [s, e] of lt) { if (fcp != null && e < fcp) continue; if (s - tti > 3000) break; tti = Math.max(tti, e); }
        const nav = performance.getEntriesByType("navigation")[0];
        return { fcp, tti, domContentLoaded: nav?.domContentLoadedEventEnd ?? null, load: nav?.loadEventEnd ?? null, longTasks: lt.length, longTaskMs: Math.round(lt.reduce((a, [s, e]) => a + (e - s), 0)), finalPath: location.pathname };
    });
    result.home.wallMs = Date.now() - navStart;
    result.steps.home = finish("home");
    // ---- steps 2-6 ----
    for (const s of opts.onlyHome ? [] : SCREENS) {
        step = s.id;
        await work.evaluate((p) => { window.m.route.set(p); }, s.path);
        await settle(1500, 45000);
        for (let i = 0; i < 6; i++) { await work.mouse.move(720, 500); await work.mouse.wheel(0, 2500); await sleep(400); }
        await work.keyboard.press("End");
        await settle(1500, 30000);
        const dom = await work.evaluate(() => ({
            path: location.pathname,
            rowLikeElements: document.querySelectorAll("tr, li, [role=row], [role=listitem], [role=option]").length,
            allElements: document.getElementsByTagName("*").length,
        }));
        result.steps[s.id] = { ...finish(s.id), ...dom };
    }
    await work.close();
    await browser?.close();
    await server?.close();
    if (opts.out) { fs.mkdirSync(path.dirname(path.resolve(opts.out)), { recursive: true }); fs.writeFileSync(opts.out, JSON.stringify(result, null, 2)); }
    return result;
}

export function summary(result) {
    const h = result.steps.home;
    const bad = Object.values(result.steps).reduce((a, s) => a + s.serverErrors, 0);
    const lines = bad ? [`INVALID RUN: ${bad} server errors (5xx); run it again on a healthy slot`] : [];
    lines.push(`${result.label}: home page ${h.scriptFiles} script files, ${(h.scriptGzipBytes / 1024).toFixed(0)} KiB gzip (${(h.scriptBytes / 1024).toFixed(0)} KiB raw), time to interactive ${Math.round(result.home.tti)} ms`);
    for (const s of SCREENS) { const r = result.steps[s.id]; if (!r) continue; lines.push(`  ${s.id}: ${r.api.length} API calls, ${r.listRequestsWithoutLimit} without a limit, ${r.rowLikeElements} row-like elements, slowest ${r.slowestApi[0]?.ms ?? "-"} ms`); }
    return lines.join("\n");
}

// node scripts/measure-load.mjs ...
if (process.argv[1] && fileURLToPath(import.meta.url) === path.resolve(process.argv[1])) {
    const arg = (n, d) => { const i = process.argv.indexOf("--" + n); return i > -1 ? process.argv[i + 1] : d; };
    const tokenFile = arg("token", path.join(process.env.HOME, "Documents/valuepulse/valuepulse-agentic-org/.token"));
    const result = await measure({ web: arg("web"), serveApi: arg("serve-api", ""), label: arg("label", "run"), commit: arg("commit", ""), out: arg("out", "measure.json"), token: fs.existsSync(tokenFile) ? fs.readFileSync(tokenFile, "utf8").trim() : "" });
    console.log(summary(result));
}
