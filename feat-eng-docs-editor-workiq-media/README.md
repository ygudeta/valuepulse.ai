# WorkIQ shows and plays images, video, GIFs and audio

Pull request: https://github.com/ygudeta/valuepulse.ai/pull/26

## After (on the branch)

![after journey](after/journey.gif)

Steps:

1. Upload journey.mp4, journey.gif, a WAV, a PNG and an MKV to WorkIQ
2. The video's row shows a poster frame taken from the video
3. A video whose picture cannot be read (the broken MKV) shows the video icon, not the plain file icon
4. Open the animated GIF: it animates
5. Open the PNG
6. Open the JPEG and the WebP: shown inline with the name and a Download button
7. Open an SVG that contains a script: the picture shows and the script does not run
8. Open the MP4 and press Play: the time advances
9. Seek to the middle: a Range request that does not start at byte 0, and playback continues
10. Set the speed to 2x
11. Keyboard only: Space pauses, Right seeks 5 s, Up raises the volume, ? shows the shortcuts
12. Full screen: F opens it with the theme's background, F again leaves it
13. Tab reaches every control, each with a name
14. Open the WAV: an audio player (no full screen) that plays
15. A dropped connection says the file couldn't be loaded; Try again plays the video
16. Open an MKV the browser can't play: a clear message and a working Download button
17. Narrow screen: the controls wrap instead of overflowing
18. Upload a document that links to the video and the WAV (what Insert > Video or audio writes)
19. Open the document: the video and the audio play beside it, no copy was uploaded
20. Reload the document: the players are still there and the video plays again
21. Share the document (and only the document) with Bea, who has no access to the video
22. Agent upload through the file API: the video is listed with its poster, and a document uploaded the same way plays it
23. Unchanged: a Word, an Excel and a PowerPoint file and a PDF still open in their own viewers
24. Clean up the factory-test files that the next recording does not need

Full recording: [MP4 (download)](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/feat-eng-docs-editor-workiq-media-after.mp4) · [full-length GIF](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/feat-eng-docs-editor-workiq-media-after.gif) (GitHub doesn't play videos stored in a repository)

Screenshots:

![01-uploaded-list-with-poster.png](after/01-uploaded-list-with-poster.png)
![02-poster.png](after/02-poster.png)
![03-poster-fallback.png](after/03-poster-fallback.png)
![04-gif-a.png](after/04-gif-a.png)
![04-gif-b.png](after/04-gif-b.png)
![05-png.png](after/05-png.png)
![06-jpg.png](after/06-jpg.png)
![06-webp.png](after/06-webp.png)
![07-svg.png](after/07-svg.png)
![08-video-opened.png](after/08-video-opened.png)
![08-video-playing.png](after/08-video-playing.png)
![09-video-seeked.png](after/09-video-seeked.png)
![10-speed.png](after/10-speed.png)
![11-keyboard.png](after/11-keyboard.png)
![12-fullscreen.png](after/12-fullscreen.png)
![13-tab-focus.png](after/13-tab-focus.png)
![14-audio.png](after/14-audio.png)
![15-connection-lost.png](after/15-connection-lost.png)
![15-plays-after-retry.png](after/15-plays-after-retry.png)
![16-unsupported.png](after/16-unsupported.png)
![17-narrow.png](after/17-narrow.png)
![18-document-uploaded.png](after/18-document-uploaded.png)
![19-document-with-players.png](after/19-document-with-players.png)
![20-document-after-reload.png](after/20-document-after-reload.png)
![21-shared.png](after/21-shared.png)
![22-agent-embed-playing.png](after/22-agent-embed-playing.png)
![22-agent-upload-listed.png](after/22-agent-upload-listed.png)
![23-office-document.png](after/23-office-document.png)
![23-office-pdf.png](after/23-office-pdf.png)
![23-office-presentation.png](after/23-office-presentation.png)
![23-office-spreadsheet.png](after/23-office-spreadsheet.png)
![24-cleaned.png](after/24-cleaned.png)
