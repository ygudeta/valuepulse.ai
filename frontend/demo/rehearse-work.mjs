import { open } from "./harness.mjs";
const [tokFile, out, prompt] = process.argv.slice(2);
const { browser, page } = await open({ base: "https://azure.valuepulse.ai", tokenFile: tokFile });
await page.goto("https://azure.valuepulse.ai/", { waitUntil: "load" });
await page.waitForTimeout(4000);
await page.locator("button").filter({ hasText: /^\s*Work\s*$/ }).first().click();
await page.waitForTimeout(1500);
await page.screenshot({ path: `${out}/work-0.png` });
const box = page.locator("textarea").first();
await box.click(); await box.fill(prompt); await page.keyboard.press("Enter");
const t0 = Date.now(); let n = 1;
for (let i = 0; i < 60; i++) {
  await page.waitForTimeout(5000);
  if (i % 4 == 3) await page.screenshot({ path: `${out}/work-${n++}.png` });
  const done = await page.evaluate(() => !/Working|Writing/.test(document.querySelector("textarea")?.placeholder || "") && !!document.querySelector("[data-work-file], .WorkFileCard, [data-doc-card]"));
  if (done && i > 2) break;
}
console.log("seconds", Math.round((Date.now() - t0) / 1000));
await page.screenshot({ path: `${out}/work-final.png` });
console.log((await page.evaluate(() => document.body.innerText)).slice(-1200));
await browser.close();
