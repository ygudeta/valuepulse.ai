import { open } from "./harness.mjs";
const [tokFile, out, question] = process.argv.slice(2);
const { browser, page } = await open({ base: "https://azure.valuepulse.ai", tokenFile: tokFile });
await page.goto("https://azure.valuepulse.ai/", { waitUntil: "load" });
await page.waitForTimeout(4000);
const box = page.locator("textarea").first();
await box.click(); await box.fill(question); await page.keyboard.press("Enter");
const t0 = Date.now(); let graphAt = null;
for (let i = 0; i < 45; i++) {
    await page.waitForTimeout(2000);
    if (!graphAt && await page.$("[data-onto-node]")) { graphAt = Math.round((Date.now() - t0) / 1000); await page.waitForTimeout(1500); await page.screenshot({ path: `${out}/azure-onto-graph.png` }); }
    const done = await page.evaluate(() => !!document.querySelector("[data-chunk-tabs], [data-investigation]") && !/Working/.test(document.querySelector("textarea")?.placeholder || ""));
    if (done) break;
}
console.log("graph at", graphAt, "s; answer at", Math.round((Date.now() - t0) / 1000), "s");
await page.screenshot({ path: `${out}/azure-onto-answer.png` });
await browser.close();
