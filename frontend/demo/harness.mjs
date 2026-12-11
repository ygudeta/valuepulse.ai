// Demo recording harness: signs the app in with a bearer token (API calls get the header, hub WebSockets get
// ?access_token=, which the API accepts for /hubs), records video, and draws a visible cursor + caption bar.
import { chromium } from "playwright";
import fs from "fs";

/** per page: the frame-exact animator while recording (scripted motion is rendered one video frame at a time) */
const recorders = new WeakMap();
const ease = (k) => (k < 0.5 ? 4 * k * k * k : 1 - Math.pow(-2 * k + 2, 3) / 2);
/** run fn(k) for k in (0, 1] once per video frame: frame-exact when recording, else at ~60 steps a second */
async function animate(page, ms, fn) {
    const r = recorders.get(page);
    if (r) return r.animate(ms, fn);
    const n = Math.max(6, Math.round(ms / 16));
    for (let i = 1; i <= n; i++) { await fn(i / n); await page.waitForTimeout(16); }
}

export async function open({ base, tokenFile, video, width = 1440, height = 900, headless = true, theme = "dark", scale = 2 }) {
    // no token file: a page that signs in by itself (e.g. another product in a comparison) gets no bearer header
    const token = tokenFile ? fs.readFileSync(tokenFile, "utf8").trim() : null;
    const browser = await chromium.launch({ headless });  // Playwright's Chromium: installed Chrome's new headless crops its screen capture
    // no recordVideo: its real-time 1 Mbit VP8 makes text shimmer. Chrome's own frames are captured instead (screencast),
    // at twice the pixel density, and encoded at a steady frame rate afterwards (finish()).
    const ctx = await browser.newContext({
        viewport: { width, height },
        deviceScaleFactor: scale,
        colorScheme: theme,
        ignoreHTTPSErrors: true, // local dev serves a self-signed certificate
    });
    if (token) await ctx.route(`${base}/api/**`, (r) => r.continue({ headers: { ...r.request().headers(), authorization: `Bearer ${token}` } }));
    await ctx.addInitScript(({ token, theme }) => {
        // no two-step-verification reminder toast in recordings (shown once per browser session)
        try { sessionStorage.setItem("vp_mfa_reminded", "1"); } catch {}
        // the app keeps its theme in localStorage "vp" (theme_dark / theme_system): set it before the app starts
        try {
            const st = JSON.parse(localStorage.getItem("vp") || "{}");
            localStorage.setItem("vp", JSON.stringify({ ...st, theme_dark: theme == "dark", theme_system: false }));
        } catch {}
        const WS = window.WebSocket;
        window.WebSocket = function (url, protocols) {
            const u = new URL(url, location.href);
            if (token && (u.pathname.includes("/hubs/") || u.pathname.includes("/hub/"))) u.searchParams.set("access_token", token);
            return new WS(u.toString(), protocols);
        };
        window.WebSocket.prototype = WS.prototype;
        Object.assign(window.WebSocket, { CONNECTING: 0, OPEN: 1, CLOSING: 2, CLOSED: 3 });
        // visible cursor and caption bar for the recording
        // on <html>, not <body>: the app mounts over the whole body and would remove them
        const overlay = () => {
            if (document.getElementById("demo-cursor")) return;
            const c = document.createElement("div");
            c.id = "demo-cursor";
            c.style.cssText = "position:fixed;z-index:2147483647;width:22px;height:22px;border-radius:50%;background:rgba(167,139,250,.35);border:2px solid #c4b5fd;pointer-events:none;transform:translate(-50%,-50%);left:-50px;top:-50px";
            document.documentElement.appendChild(c);
            addEventListener("mousemove", (e) => { c.style.left = e.clientX + "px"; c.style.top = e.clientY + "px"; c.style.opacity = "1"; }, true);
            addEventListener("keydown", () => { c.style.opacity = "0"; }, true);
            const cap = document.createElement("div");
            cap.id = "demo-caption";
            cap.style.cssText = "position:fixed;z-index:2147483646;left:50%;bottom:28px;transform:translateX(-50%);max-width:70%;padding:10px 18px;border-radius:12px;background:rgba(17,17,27,.86);color:#fff;font:600 18px/1.35 system-ui,sans-serif;box-shadow:0 8px 30px rgba(0,0,0,.25);opacity:0;transition:opacity .4s";
            document.documentElement.appendChild(cap);
            // the app's own styles must not reach the overlay
            const st = document.createElement("style");
            st.textContent = `#demo-caption{display:none!important;all:initial;position:fixed!important;z-index:2147483646!important;left:50%!important;bottom:28px!important;transform:translateX(-50%)!important;max-width:72%!important;padding:12px 22px!important;border-radius:14px!important;background:rgba(12,12,20,.92)!important;border:1px solid rgba(167,139,250,.45)!important;color:#fff!important;font:600 19px/1.35 system-ui,-apple-system,"Segoe UI",sans-serif!important;box-shadow:0 10px 34px rgba(0,0,0,.45)!important;transition:opacity .35s!important;text-align:center!important}
#demo-cursor{all:initial;position:fixed!important;z-index:2147483647!important;width:22px!important;height:22px!important;border-radius:50%!important;background:rgba(167,139,250,.35)!important;border:2px solid #c4b5fd!important;pointer-events:none!important;transform:translate(-50%,-50%)!important;display:block!important}`;
            document.documentElement.appendChild(st);
        };
        addEventListener("DOMContentLoaded", overlay);
        // re-add if anything removes them
        setInterval(overlay, 1000);
    }, { token, theme });
    const page = await ctx.newPage();
    const started = Date.now();
    // the recording's clock: wall time minus the time spent rendering scripted motion frame by frame
    let extra = 0, exact = false;
    const clock = () => (Date.now() - started) / 1000 - extra;
    // the screencast: every repaint arrives as a JPEG with its time; nothing arrives while the page is still
    const frames = [];
    let cdp = null;
    if (video) {
        fs.mkdirSync(`${video}/frames`, { recursive: true });
        cdp = await ctx.newCDPSession(page);
        cdp.on("Page.screencastFrame", async ({ data, metadata, sessionId }) => {
            // while motion is rendered frame by frame, the live frames are not used
            if (exact) return void cdp.send("Page.screencastFrameAck", { sessionId }).catch(() => {});
            const file = `${video}/frames/${String(frames.length).padStart(6, "0")}.jpg`;
            frames.push({ file, t: (metadata.timestamp ? metadata.timestamp - started / 1000 : (Date.now() - started) / 1000) - extra });
            fs.writeFile(file, Buffer.from(data, "base64"), () => {});
            cdp.send("Page.screencastFrameAck", { sessionId }).catch(() => {});
        });
        await cdp.send("Page.startScreencast", { format: "jpeg", quality: 94, maxWidth: 1920, maxHeight: 1080, everyNthFrame: 1 });
        // scripted motion (scroll, zoom, cursor): set each frame's state, wait for it to paint, capture it, stamp it
        // exactly 1/30 s after the last one, so motion is even however slow capturing is
        recorders.set(page, {
            animate: async (ms, fn) => {
                const n = Math.max(4, Math.round((ms / 1000) * 30));
                exact = true;
                const t0 = clock(), wall0 = Date.now();
                try {
                    for (let i = 1; i <= n; i++) {
                        await fn(i / n);
                        await Promise.race([page.evaluate(() => new Promise((r) => requestAnimationFrame(() => requestAnimationFrame(r)))), new Promise((r) => setTimeout(r, 1000))]);
                        // a screenshot that never returns must not hang the take: skip that frame after 5 s
                        const shot = await Promise.race([
                            cdp.send("Page.captureScreenshot", {
                                format: "jpeg", quality: 94, captureBeyondViewport: false,
                                clip: { x: 0, y: 0, width, height, scale: 1 },  // the same size as the live frames (viewport size, rendered at 2x)
                            }),
                            new Promise((r) => setTimeout(() => r(null), 5000)),
                        ]);
                        if (!shot) continue;
                        const { data } = shot;
                        const file = `${video}/frames/${String(frames.length).padStart(6, "0")}.jpg`;
                        fs.writeFileSync(file, Buffer.from(data, "base64"));
                        frames.push({ file, t: t0 + i / 30 });
                    }
                } finally {
                    extra += (Date.now() - wall0) / 1000 - n / 30;
                    exact = false;
                }
            },
        });
    }
    /** stop capturing and write <video>/raw.mp4: each frame held until the next one, a steady 30 fps */
    const finish = async (ffmpeg) => {
        if (!cdp) return null;
        await cdp.send("Page.stopScreencast").catch(() => {});
        await new Promise((r) => setTimeout(r, 1500));
        const end = clock();
        // every frame onto the exact 30 fps grid (slot = nearest 1/30 s), the last one per slot wins; each is held until
        // the next slot that has a new frame. Durations rounded to 4 decimals drifted and duplicated every 6th frame.
        const bySlot = new Map();
        await new Promise((r) => setTimeout(r, 1500)); // the last live frames are still being written
        for (const f of frames.filter((f) => fs.existsSync(f.file) && fs.statSync(f.file).size > 0).sort((a, b) => a.t - b.t)) bySlot.set(Math.max(0, Math.round(f.t * 30)), f);
        const slots = [...bySlot.keys()].sort((a, b) => a - b), endSlot = Math.max(Math.round(end * 30), (slots.at(-1) ?? 0) + 1);
        // one numbered image per video frame (a link to the frame showing then): ffmpeg's concat reader timed JPEGs at
        // 1/25 s, which repeated every 6th frame of a 30 fps video
        const seq = `${video}/seq`;
        fs.rmSync(seq, { recursive: true, force: true });
        fs.mkdirSync(seq);
        let j = 0;
        for (let k = 0; k < endSlot; k++) {
            while (j + 1 < slots.length && slots[j + 1] <= k) j++;
            fs.linkSync(bySlot.get(slots[j]).file, `${seq}/${String(k).padStart(6, "0")}.jpg`);
        }
        const { execFileSync } = await import("child_process");
        execFileSync(ffmpeg, ["-y", "-v", "error", "-framerate", "30", "-i", `${seq}/%06d.jpg`,
            "-vf", `scale=${width}:${height}:flags=lanczos`, "-c:v", "libx264", "-preset", "medium", "-crf", "14", "-pix_fmt", "yuv420p", "-r", "30", `${video}/raw.mp4`]);
        fs.rmSync(seq, { recursive: true, force: true });
        return `${video}/raw.mp4`;
    };
    // timeline of the recording: sections to speed up in the edit ({ from, to, speed } in seconds)
    const segments = [];
    // a long, heavily sped-up wait (an AI build): the live screencast of a page that repaints all the time (skeleton
    // shimmer) starved it and its live connection dropped. Stop it and take a still every 0.7 s instead: at x10+ that is
    // still 15+ frames a second of video.
    const sparse = async (fn) => {
        if (!cdp) return fn();
        await cdp.send("Page.stopScreencast").catch(() => {});
        let busy = false, stop = false;
        const grab = async () => {
            if (busy || stop) return;
            busy = true;
            try {
                const shot = await Promise.race([
                    cdp.send("Page.captureScreenshot", { format: "jpeg", quality: 90, captureBeyondViewport: false, clip: { x: 0, y: 0, width, height, scale: 1 } }),
                    new Promise((r) => setTimeout(() => r(null), 5000)),
                ]);
                if (shot && !stop) {
                    const file = `${video}/frames/${String(frames.length).padStart(6, "0")}.jpg`;
                    frames.push({ file, t: clock() });
                    fs.writeFileSync(file, Buffer.from(shot.data, "base64"));
                }
            } finally { busy = false; }
        };
        const timer = setInterval(grab, 700);
        try { return await fn(); } finally {
            stop = true; clearInterval(timer);
            await cdp.send("Page.startScreencast", { format: "jpeg", quality: 94, maxWidth: 1920, maxHeight: 1080, everyNthFrame: 1 }).catch(() => {});
        }
    };
    const fast = async (speed, fn) => { const from = clock(); try { return await (speed >= 10 ? sparse(fn) : fn()); } finally { segments.push({ from, to: clock(), speed }); } };
    const captions = [];
    const say = async (text, ms = 0) => {
        const t = clock();
        if (captions.length && captions[captions.length - 1].to == null) captions[captions.length - 1].to = t;
        if (text) captions.push({ from: t, to: null, text });
        if (ms) await page.waitForTimeout(ms);
    };
    return { browser, ctx, page, started, segments, fast, captions, say, finish };
}

export async function caption(page, text, ms = 0) {
    await page.evaluate((t) => { const c = document.getElementById("demo-caption"); if (!c) return; c.textContent = t; c.style.opacity = t ? "1" : "0"; }, text);
    if (ms) await page.waitForTimeout(ms);
}

/** move the mouse like a hand: eased, one step per video frame */
const cursorAt = new WeakMap();
export async function moveTo(page, x, y, ms = 650) {
    const from = cursorAt.get(page) ?? { x: x, y: Math.min(y + 140, (page.viewportSize()?.height ?? 800) - 20) };
    await animate(page, ms, (k) => page.mouse.move(from.x + (x - from.x) * ease(k), from.y + (y - from.y) * ease(k)));
    cursorAt.set(page, { x, y });
}

/** move the visible cursor to an element (from below, so it never sweeps the top menu and opens its tooltips), then click it */
export async function click(page, locator, pause = 400, { escape = false } = {}) {
    const el = typeof locator === "string" ? page.locator(locator).first() : locator;
    await el.scrollIntoViewIfNeeded().catch(() => {});
    const box = await el.boundingBox();
    if (box) {
        const x = box.x + box.width / 2, y = box.y + box.height / 2;
        // Escape closes a stray tooltip, but it also clears selections (WorkIQ): only when asked
        if (escape) { await moveTo(page, x, Math.min(y + 140, (page.viewportSize()?.height ?? 800) - 20), 450); await page.keyboard.press("Escape").catch(() => {}); }
        await moveTo(page, x, y);
    }
    await page.waitForTimeout(pause);
    // a floating tooltip can still cover the target: then click it directly
    try { await el.click({ timeout: 4000 }); } catch { await el.click({ force: true }); }
}

/** type like a person */
export async function type(page, locator, text, delay = 38) {
    const el = typeof locator === "string" ? page.locator(locator).first() : locator;
    await click(page, el, 250);
    await el.pressSequentially(text, { delay });
}

/** scroll the element under (x, y) by total px, eased, one step per video frame (wheel steps judder on video) */
export async function glide(page, x, y, total, ms = Math.min(2600, 700 + Math.abs(total) * 1.1)) {
    await moveTo(page, x, y, 500);
    const start = await page.evaluate(({ x, y }) => {
        document.querySelectorAll("[data-demo-scroll]").forEach((e) => e.removeAttribute("data-demo-scroll"));
        let el = document.elementFromPoint(x, y);
        while (el && !(el.scrollHeight > el.clientHeight + 2 && /(auto|scroll)/.test(getComputedStyle(el).overflowY))) el = el.parentElement;
        el = el || document.scrollingElement;
        el.setAttribute("data-demo-scroll", "");
        el.style.scrollBehavior = "auto";
        return el.scrollTop;
    }, { x, y });
    await animate(page, ms, (k) => page.evaluate((top) => { const el = document.querySelector("[data-demo-scroll]"); if (el) el.scrollTop = top; }, start + total * ease(k)));
    await page.waitForTimeout(150);
}

/** zoom the page smoothly onto an element (crisp: the page is rendered at 2x); zoom(page, null) zooms back out */
const zoomAt = new WeakMap();
export async function zoom(page, locator, factor = 1.7, ms = 900) {
    const from = zoomAt.get(page) ?? { tx: 0, ty: 0, f: 1 };
    let to = { tx: 0, ty: 0, f: 1 };
    if (locator) {
        const el = typeof locator === "string" ? page.locator(locator).first() : locator;
        const b = await el.boundingBox();
        if (!b) return;
        const vw = page.viewportSize().width, vh = page.viewportSize().height;
        // the box is measured in the zoomed page: back to page coordinates first
        const bx = (b.x - from.tx) / from.f, by = (b.y - from.ty) / from.f, bw = b.width / from.f, bh = b.height / from.f;
        // aim at the element's centre, clamped so no empty edge shows
        const cx = bx + bw / 2, cy = by + bh / 2;
        to = { f: factor, tx: Math.min(0, Math.max(vw - vw * factor, vw / 2 - cx * factor)), ty: Math.min(0, Math.max(vh - vh * factor, vh / 2 - cy * factor)) };
        await page.evaluate(() => { const c = document.getElementById("demo-cursor"); if (c) c.style.opacity = "0"; });
    }
    await page.evaluate(() => { const h = document.documentElement; h.style.transition = "none"; h.style.transformOrigin = "0 0"; });
    await animate(page, ms, (k) => {
        const e = ease(k), f = from.f + (to.f - from.f) * e, tx = from.tx + (to.tx - from.tx) * e, ty = from.ty + (to.ty - from.ty) * e;
        return page.evaluate(({ f, tx, ty }) => { document.documentElement.style.transform = f == 1 && !tx && !ty ? "" : `translate(${tx}px, ${ty}px) scale(${f})`; }, { f, tx, ty });
    });
    zoomAt.set(page, to);
    await page.waitForTimeout(100);
}

/** open a canvas grid column's menu: its header's right end (the grid publishes its column layout in data-grid-cols) */
export async function colMenu(page, name) {
    const at = await page.evaluate((name) => {
        const el = [...document.querySelectorAll("[data-grid-scroll]")].find((e) => e.getBoundingClientRect().height > 0);
        if (!el) return null;
        const [nw, cols] = JSON.parse(el.getAttribute("data-grid-cols") || "[0,[]]");
        const r = el.getBoundingClientRect();
        let x = r.left + nw - el.scrollLeft;
        for (const [n, w] of cols) {
            if (n == name) return { x: x + w - 11, y: r.top + 14 };
            x += w;
        }
        return null;
    }, name);
    if (!at) throw new Error(`no grid column ${name}`);
    await moveTo(page, at.x, at.y);
    await page.mouse.down();
    await page.mouse.up();
}

/** scroll the visible grid sideways by dx px, eased, one step per video frame */
export async function hglide(page, dx, ms = 1600) {
    const start = await page.evaluate(() => {
        const el = [...document.querySelectorAll("[data-grid-scroll]")].find((e) => e.getBoundingClientRect().height > 0);
        el?.setAttribute("data-demo-hscroll", "");
        return el ? el.scrollLeft : 0;
    });
    await animate(page, ms, (k) => page.evaluate((left) => { const el = document.querySelector("[data-demo-hscroll]"); if (el) el.scrollLeft = left; }, start + dx * ease(k)));
    await page.waitForTimeout(150);
}
