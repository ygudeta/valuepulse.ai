// board ⋯ → Download PowerPoint: save the deck, list its slides (no video)
import { open } from "./harness.mjs";
import fs from "node:fs";
const [tok, out, url] = process.argv.slice(2);
const { browser, page } = await open({ base: "https://azure.valuepulse.ai", tokenFile: tok, width: 1440, height: 810 });
const at = async (xy) => { await page.mouse.move(xy[0], xy[1]); await page.mouse.down(); await page.mouse.up(); };
await page.goto(url, { waitUntil: "domcontentloaded" }); await page.waitForTimeout(10000);
const dots = await page.evaluate(() => { const b = [...document.querySelectorAll("button")].filter((x) => x.offsetParent && !x.textContent.trim() && x.getBoundingClientRect().top < 90 && x.getBoundingClientRect().left > 1300).pop(); const r = b.getBoundingClientRect(); return [r.x + r.width / 2, r.y + r.height / 2]; });
await at(dots); await page.waitForTimeout(2000);
const item = await page.evaluate(() => { const e = [...document.querySelectorAll("*")].filter((e) => /^Download PowerPoint/.test(e.textContent.trim()) && e.offsetParent && e.children.length < 3).pop(); const r = e?.getBoundingClientRect(); return r ? [r.x + r.width / 2, r.y + r.height / 2] : null; });
console.log("item", item);
const t0 = Date.now();
const dl = page.waitForEvent("download", { timeout: 240000 });
await at(item);
await page.waitForTimeout(3000); await page.screenshot({ path: `${out}/p-0-busy.png` });
const d = await dl; const file = `${out}/${d.suggestedFilename()}`; await d.saveAs(file);
console.log("deck", file, fs.statSync(file).size, "bytes in", ((Date.now() - t0) / 1000).toFixed(0), "s");
await browser.close(); process.exit(0);
