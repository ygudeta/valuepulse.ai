// Turns a raw recording into the demo cut: the logged waiting sections (segments.json) play faster, the rest at
// normal speed; H.264 MP4 for GitHub.   node demo/edit.mjs <video.webm> <segments.json> <out.mp4> <ffmpeg> <ffprobe>
import { execFileSync } from "child_process";
import fs from "fs";
const [src, segFile, dst, ffmpeg, ffprobe] = process.argv.slice(2);
const duration = parseFloat(execFileSync(ffprobe, ["-v", "error", "-show_entries", "format=duration", "-of", "csv=p=0", src]).toString());
const fast = JSON.parse(fs.readFileSync(segFile, "utf8")).sort((a, b) => a.from - b.from);
// the whole timeline as consecutive pieces: [from, to, speed]
const pieces = [];
let t = 0;
for (const s of fast) {
    if (s.from > t + 0.05) pieces.push([t, s.from, 1]);
    pieces.push([Math.max(s.from, t), Math.min(s.to, duration), s.speed]);
    t = Math.min(s.to, duration);
}
if (t < duration - 0.05) pieces.push([t, duration, 1]);
const parts = pieces.filter(([a, b]) => b - a > 0.05);
const filter = parts
    .map(([a, b, sp], i) => `[0:v]trim=start=${a.toFixed(3)}:end=${b.toFixed(3)},setpts=(PTS-STARTPTS)/${sp}[v${i}]`)
    .join(";") + ";" + parts.map((_, i) => `[v${i}]`).join("") + `concat=n=${parts.length}:v=1:a=0,fps=30,format=yuv420p[out]`;
execFileSync(ffmpeg, ["-y", "-v", "error", "-i", src, "-filter_complex", filter, "-map", "[out]", "-c:v", "libx264", "-preset", "slow", "-crf", "20", "-movflags", "+faststart", dst], { stdio: "inherit" });
const outDur = parseFloat(execFileSync(ffprobe, ["-v", "error", "-show_entries", "format=duration", "-of", "csv=p=0", dst]).toString());
console.log(`raw ${duration.toFixed(0)} s → cut ${outDur.toFixed(0)} s (${parts.length} pieces)`);
