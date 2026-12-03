import { chromium } from "playwright";
import fs from "fs";
const [tokFile, out, question, theme = "dark"] = process.argv.slice(2);
const token = fs.readFileSync(tokFile, "utf8").trim();
const b = await chromium.launch({ channel: "chrome" });
const ctx = await b.newContext({ ignoreHTTPSErrors: true, viewport: { width: 1440, height: 900 }, colorScheme: theme });
await ctx.route(/(local-api|:5276)/, (r) => r.continue({ headers: { ...r.request().headers(), authorization: `Bearer ${token}` } }));
await ctx.addInitScript(({ token, theme }) => {
  try { sessionStorage.setItem("vp_mfa_reminded", "1"); const st = JSON.parse(localStorage.getItem("vp") || "{}"); localStorage.setItem("vp", JSON.stringify({ ...st, theme_dark: theme == "dark", theme_system: false })); } catch {}
  const WS = window.WebSocket;
  window.WebSocket = function (url, p) { const u = new URL(url, location.href); if (u.pathname.includes("/hubs/")) u.searchParams.set("access_token", token); return new WS(u.toString(), p); };
  window.WebSocket.prototype = WS.prototype; Object.assign(window.WebSocket, { CONNECTING: 0, OPEN: 1, CLOSING: 2, CLOSED: 3 });
}, { token, theme });
const p = await ctx.newPage();
await p.goto("https://localhost:7771/", { waitUntil: "load" });
await p.waitForTimeout(4000);
const box = p.locator("textarea").first(); await box.click(); await box.fill(question); await p.keyboard.press("Enter");
const t0 = Date.now();
for (let i = 0; i < 80; i++) { await p.waitForTimeout(3000); if (await p.$("[data-ranking]")) break; }
await p.waitForTimeout(4000);
console.log("ranking at", Math.round((Date.now() - t0) / 1000), "s; view:", await p.getAttribute("[data-ranking]", "data-ranking-view").catch(() => null), "; markers:", await p.$$eval(".leaflet-interactive, .leaflet-marker-icon", (e) => e.length));
const sec = p.locator("[data-ranking]").first();
await sec.scrollIntoViewIfNeeded(); await p.waitForTimeout(1500);
await p.screenshot({ path: `${out}/rank-map-${theme}.png` });
const listBtn = p.locator("[data-ranking-toggle] button").first();
if (await listBtn.count()) { await listBtn.click(); await p.waitForTimeout(800); await p.screenshot({ path: `${out}/rank-list-${theme}.png` }); }
await b.close();
