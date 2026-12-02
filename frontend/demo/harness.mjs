// Demo recording harness: signs the app in with a bearer token (API calls get the header, hub WebSockets get
// ?access_token=, which the API accepts for /hubs), records video, and draws a visible cursor + caption bar.
import { chromium } from "playwright";
import fs from "fs";

export async function open({ base, tokenFile, video, width = 1440, height = 900, headless = true, theme = "dark", scale = 2 }) {
    const token = fs.readFileSync(tokenFile, "utf8").trim();
    const browser = await chromium.launch({ headless });  // Playwright's Chromium: installed Chrome's new headless crops its screen capture
    // no recordVideo: its real-time 1 Mbit VP8 makes text shimmer. Chrome's own frames are captured instead (screencast),
    // at twice the pixel density, and encoded at a steady frame rate afterwards (finish()).
    const ctx = await browser.newContext({
        viewport: { width, height },
        deviceScaleFactor: scale,
        colorScheme: theme,
    });
    await ctx.route(`${base}/api/**`, (r) => r.continue({ headers: { ...r.request().headers(), authorization: `Bearer ${token}` } }));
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
            if (u.pathname.includes("/hubs/") || u.pathname.includes("/hub/")) u.searchParams.set("access_token", token);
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
    // the screencast: every repaint arrives as a JPEG with its time; nothing arrives while the page is still
    const frames = [];
    let cdp = null;
    if (video) {
        fs.mkdirSync(`${video}/frames`, { recursive: true });
        cdp = await ctx.newCDPSession(page);
        cdp.on("Page.screencastFrame", async ({ data, metadata, sessionId }) => {
            const file = `${video}/frames/${String(frames.length).padStart(6, "0")}.jpg`;
            frames.push({ file, t: metadata.timestamp ? metadata.timestamp - started / 1000 : (Date.now() - started) / 1000 });
            fs.writeFile(file, Buffer.from(data, "base64"), () => {});
            cdp.send("Page.screencastFrameAck", { sessionId }).catch(() => {});
        });
        await cdp.send("Page.startScreencast", { format: "jpeg", quality: 94, maxWidth: 1920, maxHeight: 1080, everyNthFrame: 1 });
    }
    /** stop capturing and write <video>/raw.mp4: each frame held until the next one, 30 fps, sharp 1920-wide */
    const finish = async (ffmpeg) => {
        if (!cdp) return null;
        await cdp.send("Page.stopScreencast").catch(() => {});
        await new Promise((r) => setTimeout(r, 1500));
        const end = (Date.now() - started) / 1000;
        const list = frames.filter((f) => fs.existsSync(f.file)).sort((a, b) => a.t - b.t);
        let txt = "";
        list.forEach((f, i) => {
            const from = i == 0 ? 0 : f.t;
            const to = i + 1 < list.length ? list[i + 1].t : end;
            txt += `file '${f.file}'\nduration ${Math.max(0.001, to - from).toFixed(4)}\n`;
        });
        txt += `file '${list[list.length - 1].file}'\n`;
        fs.writeFileSync(`${video}/frames.txt`, txt);
        const { execFileSync } = await import("child_process");
        execFileSync(ffmpeg, ["-y", "-v", "error", "-f", "concat", "-safe", "0", "-i", `${video}/frames.txt`,
            "-vf", "scale=1920:-2:flags=lanczos,fps=30", "-c:v", "libx264", "-preset", "medium", "-crf", "14", "-pix_fmt", "yuv420p", `${video}/raw.mp4`]);
        return `${video}/raw.mp4`;
    };
    // timeline of the recording: sections to speed up in the edit ({ from, to, speed } in seconds)
    const segments = [];
    const fast = async (speed, fn) => { const from = (Date.now() - started) / 1000; try { return await fn(); } finally { segments.push({ from, to: (Date.now() - started) / 1000, speed }); } };
    const captions = [];
    const say = async (text, ms = 0) => {
        const t = (Date.now() - started) / 1000;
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

/** move the visible cursor to an element (from below, so it never sweeps the top menu and opens its tooltips), then click it */
export async function click(page, locator, pause = 400, { escape = false } = {}) {
    const el = typeof locator === "string" ? page.locator(locator).first() : locator;
    await el.scrollIntoViewIfNeeded().catch(() => {});
    const box = await el.boundingBox();
    if (box) {
        const x = box.x + box.width / 2, y = box.y + box.height / 2;
        await page.mouse.move(x, Math.min(y + 140, (page.viewportSize()?.height ?? 800) - 20), { steps: 24 });
        // Escape closes a stray tooltip, but it also clears selections (WorkIQ): only when asked
        if (escape) await page.keyboard.press("Escape").catch(() => {});
        await page.mouse.move(x, y, { steps: 22 });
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

/** scroll the element under (x, y) smoothly: many small wheel steps */
export async function glide(page, x, y, total, step = 36, delay = 28) {
    await page.mouse.move(x, y, { steps: 20 });
    for (let d = 0; d < Math.abs(total); d += step) { await page.mouse.wheel(0, Math.sign(total) * step); await page.waitForTimeout(delay); }
}

/** zoom the page smoothly onto an element (crisp: the page is rendered at 2x); zoom(page, null) zooms back out */
export async function zoom(page, locator, factor = 1.7, ms = 900) {
    if (!locator) {
        await page.evaluate((ms) => { const h = document.documentElement; h.style.transition = `transform ${ms}ms cubic-bezier(.4,0,.2,1)`; h.style.transform = ""; }, ms);
        return page.waitForTimeout(ms + 100);
    }
    const el = typeof locator === "string" ? page.locator(locator).first() : locator;
    const b = await el.boundingBox();
    if (!b) return;
    const vw = page.viewportSize().width, vh = page.viewportSize().height;
    // keep the zoomed area inside the window: aim at the element's centre, clamped so no empty edge shows
    const cx = b.x + b.width / 2, cy = b.y + b.height / 2;
    const tx = Math.min(0, Math.max(vw - vw * factor, vw / 2 - cx * factor));
    const ty = Math.min(0, Math.max(vh - vh * factor, vh / 2 - cy * factor));
    await page.evaluate(({ tx, ty, factor, ms }) => {
        const h = document.documentElement;
        h.style.transformOrigin = "0 0";
        h.style.transition = `transform ${ms}ms cubic-bezier(.4,0,.2,1)`;
        h.style.transform = `translate(${tx}px, ${ty}px) scale(${factor})`;
        const c = document.getElementById("demo-cursor"); if (c) c.style.opacity = "0";
    }, { tx, ty, factor, ms });
    await page.waitForTimeout(ms + 100);
}
