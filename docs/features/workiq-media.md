# WorkIQ shows and plays images, video, GIFs and audio

## User need
People and agents keep recordings, screen captures, voice notes and pictures in WorkIQ. Today a media file can only be downloaded, and a document cannot hold a player. They want to open a file and watch or listen right there, drop a video into a document, and see a thumbnail for each video in the file list. Agents need to upload a recording (for example the MP4 that proves a pull request) and embed it in a PRD or wiki page.

## What exists today (code check)
- `GET /workiq/files/{id}/content` returns the whole file with `File(stream, type, name)` and `Cache-Control: no-store`. It does not enable range requests, so a player must download everything before seeking. Access is checked in `WorkIqService.ReadAsync` (same company and user permission).
- Upload limit is 200 MB (`WorkIqService.MaxUploadBytes`).
- The file viewer is at `/workiq/file/:id` (`WorkIqPage.tsx`, `WorkIqEditor.tsx`); documents are edited in `WorkIqEditor.tsx`.
- Media in the viewer, media in documents and video posters: none yet.

## Journey
1. Open WorkIQ (`/workiq`) and upload `journey.mp4` and `journey.gif` (drag onto the file list or Upload). Both appear in the list; the MP4 shows a poster frame as its thumbnail.
2. Click `journey.gif`. The viewer shows the GIF animating, with a Download button and the file name, size and type.
3. Click `journey.mp4`. The viewer shows a player with Play/Pause, a seek bar, volume, speed (0.5x to 2x), full screen and Download.
4. Press Play, then drag the seek bar to the middle. Playback continues from there; the browser asks the server for a byte range only (206 response), not the whole file.
5. Focus the player and use the keyboard: Space plays or pauses, Left/Right seek 5 seconds, Up/Down change volume, F toggles full screen, `<` and `>` change speed.
6. Open a Word document in WorkIQ. In the editor choose Insert > Video or audio, then pick "Upload" or "From WorkIQ files" (choose `journey.mp4`), with an optional caption. At the insertion point the document gets a "Watch: journey.mp4" link and the video's poster picture (audio: the link only), and a player appears in the media strip beside the page.
7. Play the video in the media strip. Save and reload; the link and poster are still in the document and the player is still beside it.
8. Insert `journey.gif` with Insert > Image: it goes inside the document as a picture and keeps animating, also after save and reload. A "Pause GIFs" / "Play GIFs" button stops and restarts the animation; for someone whose system asks for reduced motion, GIFs start paused.

Design decision (owner, 2026-12-12): images and GIFs are pictures inside the document. Video and audio play in the media strip beside the page, not inside the document.

For A13 and A15 (and A14), "adds a player to the document" and "the embedded video" mean: the link and poster picture inside the document, with the player in the media strip beside the page. This replaces the "player inside the document" wording for video and audio only.
9. Export the document to Word. The video appears as its poster image with the text "Watch: journey.mp4" linked to the file in WorkIQ.
10. Open a file in an unsupported format (for example a `.mkv` the browser cannot decode). The viewer shows a plain message naming the format and the reason, with a Download button.

Expected at the end: media plays in the viewer and beside the document, pictures and GIFs show inside it, seeking is fast, the exported Word file keeps a poster with a link, and unsupported files explain themselves.

## How this beats the market
1. **Plain-language failures.** When a format cannot play, WorkIQ says which format it is and why (for example "this browser cannot decode the HEVC video in this file"), then offers Download and a hint to convert to MP4 (H.264) or WebM. Other tools say only "unplayable" or "preview unavailable".
2. **Seek without downloading.** Video and audio stream by byte range with the same access check as any file, so a long recording starts at once and a seek never pulls the whole file.
3. **Keyboard first.** Every control works from the keyboard, the shortcuts are listed in the player (press `?`), and controls have labels for screen readers.
4. **Export keeps the video reachable.** A document exported to Word keeps a poster image for each embedded video or audio with a working link back to the file, so the reader is not left with a blank box.
5. **Built for agents too.** Agents upload a recording and embed it in a PRD or wiki page through the same file API as people; the embed can carry a caption such as ticket, commit and step results. Embedding uses an existing WorkIQ file, so permissions follow the file.

## Acceptance criteria
Mirrors `.factory/acceptance.json`. All items are provable on the local slot with demo files (`factory-test-journey.mp4`, `factory-test-journey.gif`, an MP3 or WAV, a PNG, a JPEG, a WebP, an SVG with a script tag inside).

## Metric
- Share of media files opened that start playing within 2 seconds of pressing Play (from the viewer's own timing).
- Number of documents and wiki pages holding an embedded video or audio per week, including agent-made ones.
- Downloads of media files followed by no other action (should fall as inline playback rises).

## Out of scope
- Server-side transcoding or converting formats; captions and transcripts; timestamped comments on a video; hover scrub preview; embedding external video sites (YouTube, Vimeo); recording from the camera or screen inside WorkIQ; raising the 200 MB upload limit.
- Changing PowerPoint or Excel export.

## Risk
No auth, secrets, settings, migrations, CI or deployment changes are planned. The content endpoint and a new poster endpoint go through the existing access check, so a reviewer should confirm that range responses and posters do not widen access, and that SVG is never run as a script (served as an image only, or sanitised). Public share links (`public/{token}/content`) must keep their current rules. If a database field is needed for posters it would be a migration and needs owner approval; the plan is to build posters on demand and cache them in file storage instead.
