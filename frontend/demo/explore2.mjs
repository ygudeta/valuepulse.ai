// open a path, click a label, scroll a text into view, screenshot
import { open } from "./harness.mjs";
const [tok, out, path, click, find] = process.argv.slice(2);
const BASE = "https://azure.valuepulse.ai";
const { browser, page } = await open({ base: BASE, tokenFile: tok, width: 1440, height: 810 });
await page.goto(BASE + path, { waitUntil: "domcontentloaded" });
await page.waitForTimeout(6000);
if (click) { await page.getByRole("button", { name: click, exact: true }).first().click().catch((e) => console.log("no click", String(e).slice(0, 80))); await page.waitForTimeout(2500); }
if (find) { const f = page.getByText(find, { exact: false }).first(); console.log("found", await f.count()); await f.scrollIntoViewIfNeeded().catch(() => {}); await page.waitForTimeout(800); }
await page.screenshot({ path: out });
await browser.close(); process.exit(0);
