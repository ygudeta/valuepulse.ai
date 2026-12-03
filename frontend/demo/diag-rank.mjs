import { chromium } from "playwright";
import fs from "fs";
const [tokFile, question, outFile] = process.argv.slice(2);
const token = fs.readFileSync(tokFile, "utf8").trim();
const b = await chromium.launch({ channel: "chrome" });
const ctx = await b.newContext({ ignoreHTTPSErrors: true, viewport: { width: 1440, height: 900 } });
await ctx.route(/(local-api|:5276)/, (r) => r.continue({ headers: { ...r.request().headers(), authorization: `Bearer ${token}` } }));
await ctx.exposeBinding("vpDump", (_s, t) => { if (t.includes('"ranking":{')) fs.writeFileSync(outFile, t); });
await ctx.addInitScript(({ token }) => {
  const WS = window.WebSocket;
  window.WebSocket = function (url, p) { const u = new URL(url, location.href); if (u.pathname.includes("/hubs/")) u.searchParams.set("access_token", token);
    const ws = new WS(u.toString(), p); ws.addEventListener("message", (e) => window.vpDump(String(e.data))); return ws; };
  window.WebSocket.prototype = WS.prototype; Object.assign(window.WebSocket, { CONNECTING: 0, OPEN: 1, CLOSING: 2, CLOSED: 3 });
  const ES = window.EventSource;
  if (ES) { window.EventSource = function (url, o) { const es = new ES(url, o); es.addEventListener("message", (e) => window.vpDump(String(e.data))); return es; }; window.EventSource.prototype = ES.prototype; }
}, { token });
const p = await ctx.newPage();
await p.goto("https://localhost:7771/", { waitUntil: "load" });
await p.waitForTimeout(4000);
const box = p.locator("textarea").first(); await box.click(); await box.fill(question); await p.keyboard.press("Enter");
for (let i = 0; i < 60; i++) { await p.waitForTimeout(3000); if (fs.existsSync(outFile)) break; }
await p.waitForTimeout(1000); await b.close();
