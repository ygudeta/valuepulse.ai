import { open } from "./harness.mjs";
const [tokFile, out, question] = process.argv.slice(2);
const { browser, page } = await open({ base: "https://azure.valuepulse.ai", tokenFile: tokFile });
await page.goto("https://azure.valuepulse.ai/", { waitUntil: "load" });
await page.waitForTimeout(4000);
const box = page.locator("textarea").first();
await box.click(); await box.fill(question); await page.keyboard.press("Enter");
const t0 = Date.now();
let last = "";
for (let i = 0; i < 60; i++) {
    await page.waitForTimeout(5000);
    const txt = await page.evaluate(() => document.querySelector("main, [data-chat], body").innerText);
    if (i % 3 === 2) await page.screenshot({ path: `${out}/chat-${i}.png` });
    const busy = await page.$("[data-busy], .vp\\:skeleton, [aria-busy=true]");
    if (txt === last && !busy && i > 3) break;
    last = txt;
}
console.log("seconds", Math.round((Date.now() - t0) / 1000));
await page.screenshot({ path: `${out}/chat-final.png`, fullPage: false });
console.log(last.slice(-1800));
await browser.close();
