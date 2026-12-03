// Open a page signed in as the demo persona, optionally click through labels, screenshot, list visible buttons.
//   node demo/explore.mjs <token> <out.png> <path> [click text]...
import { open } from "./harness.mjs";
const [tok, out, path, ...clicks] = process.argv.slice(2);
const BASE = "https://azure.valuepulse.ai";
const { browser, page } = await open({ base: BASE, tokenFile: tok, width: 1440, height: 810 });
page.on("pageerror", (e) => console.log("pageerror:", String(e).slice(0, 200)));
await page.goto(BASE + path, { waitUntil: "domcontentloaded" });
await page.waitForTimeout(6000);
for (const c of clicks) {
    const el = c.startsWith("css=") ? page.locator(c.slice(4)).first() : page.getByText(c, { exact: false }).first();
    try { await el.click({ timeout: 8000 }); console.log("clicked", c); } catch (e) { console.log("no", c); }
    await page.waitForTimeout(3500);
}
await page.screenshot({ path: out });
const labels = await page.evaluate(() => [...document.querySelectorAll("button, a, [role=tab]")].filter((b) => b.offsetParent && b.textContent.trim()).map((b) => b.textContent.trim().replace(/\s+/g, " ").slice(0, 40)));
console.log("labels:", [...new Set(labels)].slice(0, 70).join(" | "));
await browser.close(); process.exit(0);
