// Turns a raw recording into the demo cut: the logged waiting sections (segments.json) play faster, the rest at
// normal speed, at the recording's own 25 fps (no repeated frames); captions (captions.json) are drawn in a band under
// the app so they never cover the UI. H.264 MP4 for GitHub.
//   node demo/edit.mjs <video.webm> <segments.json> <captions.json> <out.mp4> <ffmpeg> <ffprobe> [music file]
// Music: only recordings you may use (e.g. public domain / CC0); it fades in and out under the whole cut.
import { execFileSync } from "child_process";
import fs from "fs";
import os from "os";
import path from "path";
const [src, segFile, capFile, dst, ffmpeg, ffprobe, music] = process.argv.slice(2);
const FONT = "/System/Library/Fonts/SFNS.ttf";
const probe = (args) => execFileSync(ffprobe, ["-v", "error", ...args]).toString().trim();
const duration = parseFloat(probe(["-show_entries", "format=duration", "-of", "csv=p=0", src]));
const [W, H] = probe(["-select_streams", "v", "-show_entries", "stream=width,height", "-of", "csv=p=0", src]).split(",").map(Number);
// the recording's own frame rate (no repeated or dropped frames); the caption band and text scale with the height
const [fn, fd] = probe(["-select_streams", "v", "-show_entries", "stream=r_frame_rate", "-of", "csv=p=0", src]).split("/").map(Number);
const FPS = Math.round(fn / (fd || 1)) || 25, BAND = Math.round(H * 0.114), FONT_SIZE = Math.round(H * 0.032);

// the whole timeline as consecutive pieces [from, to, speed]
const fast = JSON.parse(fs.readFileSync(segFile, "utf8")).sort((a, b) => a.from - b.from);
const pieces = [];
let t = 0;
for (const s of fast) {
    if (s.from > t + 0.05) pieces.push([t, s.from, 1]);
    pieces.push([Math.max(s.from, t), Math.min(s.to, duration), s.speed]);
    t = Math.min(s.to, duration);
}
if (t < duration - 0.05) pieces.push([t, duration, 1]);
// speed 0 marks a section cut out entirely (e.g. a list that shows real people's names)
const cuts = pieces.filter(([a, b, sp]) => sp === 0 && b - a > 0.05);
const parts = pieces.filter(([a, b, sp]) => b - a > 0.05 && sp !== 0);
// raw time → time in the cut
const mapTime = (x) => {
    let out = 0;
    for (const [a, b, sp] of pieces.filter(([a, b]) => b - a > 0.05)) {
        if (sp === 0) continue;
        if (x >= b) { out += (b - a) / sp; continue; }
        if (x > a) out += (x - a) / sp;
        break;
    }
    return out;
};

// captions: text files (no escaping trouble), drawn centred in the band, fading in and out
const tmp = fs.mkdtempSync(path.join(os.tmpdir(), "vp-cap-"));
const caps = (fs.existsSync(capFile) ? JSON.parse(fs.readFileSync(capFile, "utf8")) : [])
    .filter((c) => c.text && c.to != null)
    .map((c, i) => {
        const file = path.join(tmp, `c${i}.txt`);
        fs.writeFileSync(file, c.text.replace(/⏩\s*/g, "").trim());
        return { a: mapTime(c.from), b: mapTime(c.to), file, fast: /⏩/.test(c.text) };
    })
    .filter((c) => c.b - c.a > 0.3);

const chain = parts
    // sped-up parts blend the frames they skip (motion blur): picking every Nth frame strobes spinners and shimmer
    .map(([a, b, sp], i) => `[0:v]trim=start=${a.toFixed(3)}:end=${b.toFixed(3)},${sp >= 3 ? `tmix=frames=${Math.min(Math.round(sp), 16)},` : ""}setpts=(PTS-STARTPTS)/${sp},fps=${FPS}[v${i}]`)
    .join(";");
let filter = `${chain};${parts.map((_, i) => `[v${i}]`).join("")}concat=n=${parts.length}:v=1:a=0[cut];`
    + `[cut]pad=${W}:${H + BAND}:0:0:color=0x0b0b12,drawbox=x=0:y=${H}:w=${W}:h=2:color=0x7c3aed@0.55:t=fill`;
for (const c of caps) {
    const fade = `if(lt(t,${(c.a + 0.3).toFixed(2)}),(t-${c.a.toFixed(2)})/0.3,if(gt(t,${(c.b - 0.3).toFixed(2)}),(${c.b.toFixed(2)}-t)/0.3,1))`;
    filter += `,drawtext=fontfile='${FONT}':textfile='${c.file}':fontsize=${FONT_SIZE}:fontcolor=${c.fast ? "0xc4b5fd" : "white"}`
        + `:x=(w-text_w)/2:y=${H}+(${BAND}-(ascent-descent))/2:enable='between(t,${c.a.toFixed(2)},${c.b.toFixed(2)})':alpha='${fade}'`;
}
filter += ",format=yuv420p[out]";
// the cut's length decides the music fade-out
const cutLen = parts.reduce((n, [a, b, sp]) => n + (b - a) / sp, 0);
const inputs = ["-i", src], maps = ["-map", "[out]"];
if (music) {
    // the music runs end to end: a video longer than the piece plays it again, crossfaded (5 s) into itself
    const musicLen = parseFloat(probe(["-show_entries", "format=duration", "-of", "csv=p=0", music]));
    const copies = Math.max(1, Math.ceil((cutLen + 5) / Math.max(1, musicLen - 5)));
    for (let i = 0; i < copies; i++) inputs.push("-i", music);
    let chainA = "[1:a]";
    for (let i = 1; i < copies; i++) {
        filter += `;${chainA}[${i + 1}:a]acrossfade=d=5:c1=tri:c2=tri[m${i}]`;
        chainA = `[m${i}]`;
    }
    filter += `;${chainA}atrim=0:${cutLen.toFixed(2)},asetpts=PTS-STARTPTS,volume=0.55,afade=t=in:st=0:d=2.5,afade=t=out:st=${(cutLen - 4).toFixed(2)}:d=4[aud]`;
    maps.push("-map", "[aud]", "-c:a", "aac", "-b:a", "160k");
}
execFileSync(ffmpeg, ["-y", "-v", "error", ...inputs, "-filter_complex", filter, ...maps, "-r", String(FPS),
    "-c:v", "libx264", "-preset", "slow", "-crf", "18", "-movflags", "+faststart", "-shortest", dst], { stdio: "inherit" });
const outDur = parseFloat(probe(["-show_entries", "format=duration", "-of", "csv=p=0", dst]));
console.log(`raw ${duration.toFixed(0)} s → cut ${outDur.toFixed(0)} s at ${FPS} fps, ${caps.length} captions, ${W}x${H + BAND}`);
