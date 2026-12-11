import { open } from "./harness.mjs";
const [tokFile, out, question] = process.argv.slice(2);
const { browser, page } = await open({ base: "https://azure.valuepulse.ai", tokenFile: tokFile });
await page.goto("https://azure.valuepulse.ai/", { waitUntil: "load" });
await page.waitForTimeout(4000);
const box = page.locator("textarea").first();
await box.click(); await box.fill(question); await page.keyboard.press("Enter");
const t0 = Date.now();
let shot = 0;
for (let i = 0; i < 40; i++) {
    await page.waitForTimeout(4000);
    if (i % 2 == 1 && shot < 4) await page.screenshot({ path: `${out}/map-think-${shot++}.png` });
    const done = await page.evaluate(() => !!document.querySelector("[data-chunk-tabs]") && !document.querySelector("textarea[disabled]") && !/Working/.test(document.querySelector("textarea")?.placeholder || ""));
    if (done) break;
}
console.log("seconds", Math.round((Date.now() - t0) / 1000));
const tabs = await page.$$eval("[data-chunk-tabs] nav button", (bs) => bs.map((b) => b.innerText.trim()));
console.log("tabs", JSON.stringify(tabs));
const mapTab = page.locator("[data-chunk-tabs] nav button", { hasText: "Map" }).first();
if (await mapTab.count()) { await mapTab.click(); await page.waitForTimeout(3500); }
await page.screenshot({ path: `${out}/map-final.png` });
console.log((await page.evaluate(() => document.body.innerText)).split("Answered from")[1]?.slice(0, 900));
await browser.close();
