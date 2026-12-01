// Demo recording harness: signs the app in with a bearer token (API calls get the header, hub WebSockets get
// ?access_token=, which the API accepts for /hubs), records video, and draws a visible cursor + caption bar.
import { chromium } from "playwright";
import fs from "fs";

export async function open({ base, tokenFile, video, width = 1440, height = 900, headless = true, theme = "dark" }) {
    const token = fs.readFileSync(tokenFile, "utf8").trim();
    const browser = await chromium.launch({ channel: "chrome", headless });
    const ctx = await browser.newContext({
        viewport: { width, height },
        deviceScaleFactor: 1,
        colorScheme: theme,
        ...(video ? { recordVideo: { dir: video, size: { width, height } } } : {}),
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
        addEventListener("DOMContentLoaded", () => {
            const c = document.createElement("div");
            c.id = "demo-cursor";
            c.style.cssText = "position:fixed;z-index:2147483647;width:22px;height:22px;border-radius:50%;background:rgba(167,139,250,.35);border:2px solid #c4b5fd;pointer-events:none;transform:translate(-50%,-50%);transition:left .35s ease,top .35s ease;left:-50px;top:-50px";
            document.body.appendChild(c);
            addEventListener("mousemove", (e) => { c.style.left = e.clientX + "px"; c.style.top = e.clientY + "px"; }, true);
            const cap = document.createElement("div");
            cap.id = "demo-caption";
            cap.style.cssText = "position:fixed;z-index:2147483646;left:50%;bottom:28px;transform:translateX(-50%);max-width:70%;padding:10px 18px;border-radius:12px;background:rgba(17,17,27,.86);color:#fff;font:600 18px/1.35 system-ui,sans-serif;box-shadow:0 8px 30px rgba(0,0,0,.25);opacity:0;transition:opacity .4s";
            document.body.appendChild(cap);
        });
    }, { token, theme });
    const page = await ctx.newPage();
    const started = Date.now();
    // timeline of the recording: sections to speed up in the edit ({ from, to, speed } in seconds)
    const segments = [];
    const fast = async (speed, fn) => { const from = (Date.now() - started) / 1000; try { return await fn(); } finally { segments.push({ from, to: (Date.now() - started) / 1000, speed }); } };
    return { browser, ctx, page, started, segments, fast };
}

export async function caption(page, text, ms = 0) {
    await page.evaluate((t) => { const c = document.getElementById("demo-caption"); if (!c) return; c.textContent = t; c.style.opacity = t ? "1" : "0"; }, text);
    if (ms) await page.waitForTimeout(ms);
}

/** move the visible cursor to an element, then click it */
export async function click(page, locator, pause = 400) {
    const el = typeof locator === "string" ? page.locator(locator).first() : locator;
    const box = await el.boundingBox();
    if (box) await page.mouse.move(box.x + box.width / 2, box.y + box.height / 2, { steps: 18 });
    await page.waitForTimeout(pause);
    await el.click();
}

/** type like a person */
export async function type(page, locator, text, delay = 38) {
    const el = typeof locator === "string" ? page.locator(locator).first() : locator;
    await click(page, el, 250);
    await el.pressSequentially(text, { delay });
}
