import { chromium } from "playwright";
import fs from "fs";
const [tokFile, out, question, theme = "dark"] = process.argv.slice(2);
const token = fs.readFileSync(tokFile, "utf8").trim();
const b = await chromium.launch({ channel: "chrome" });
const ctx = await b.newContext({ viewport: { width: 1440, height: 900 }, ignoreHTTPSErrors: true, colorScheme: theme });
await ctx.route(/\/local-api\//, (r) => r.continue({ headers: { ...r.request().headers(), authorization: `Bearer ${token}` } }));
await ctx.addInitScript(({ token, theme }) => {
    try { const st = JSON.parse(localStorage.getItem("vp") || "{}"); localStorage.setItem("vp", JSON.stringify({ ...st, theme_dark: theme == "dark", theme_system: false })); } catch {}
    const WS = window.WebSocket;
    window.WebSocket = function (url, p) { const u = new URL(url, location.href); if (u.pathname.includes("/hubs/")) u.searchParams.set("access_token", token); return new WS(u.toString(), p); };
    window.WebSocket.prototype = WS.prototype; Object.assign(window.WebSocket, { CONNECTING: 0, OPEN: 1, CLOSING: 2, CLOSED: 3 });
}, { token, theme });
const p = await ctx.newPage();
p.on("console", (m) => { if (m.type() === "error" && !/WebSocket|transport/.test(m.text())) console.log("console:", m.text().slice(0, 160)); });
await p.goto("https://localhost:7771/", { waitUntil: "load" });
await p.waitForTimeout(5000);
const box = p.locator("textarea").first();
await box.click(); await box.fill(question); await p.keyboard.press("Enter");
const t0 = Date.now(); let saw = false, n = 0;
for (let i = 0; i < 80; i++) {
    await p.waitForTimeout(1500);
    const g = await p.$("[data-onto-path]");
    if (g && !saw) { saw = true; console.log("graph at", Math.round((Date.now() - t0) / 1000), "s"); await p.waitForTimeout(1500); await p.screenshot({ path: `${out}/thinking-graph.png` }); }
    const done = await p.evaluate(() => !/Working/.test(document.querySelector("textarea")?.placeholder || "") && !document.querySelector(".ThoughtBox[data-thinking-active=true]"));
    if (done) break;
}
console.log("finished at", Math.round((Date.now() - t0) / 1000), "s; graph seen:", saw);
const tb = p.locator(".ThoughtBox button").last();
if (await tb.count()) { await tb.click(); await p.waitForTimeout(1200); }
console.log("graph in expanded panel after answer:", await p.locator("[data-onto-path]").count());
const fig = p.locator("[data-onto-path]").last();
if (await fig.count()) { await fig.scrollIntoViewIfNeeded(); await p.waitForTimeout(600); await fig.screenshot({ path: `${out}/graph-${theme}.png` }); }
const titles = await p.$$eval("[data-thought-steps] > li b", (bs) => bs.map((x) => x.innerText.trim()).filter(Boolean));
console.log("steps:", JSON.stringify(titles));
await p.screenshot({ path: `${out}/final.png` });
await b.close();
