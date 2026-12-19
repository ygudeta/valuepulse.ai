# WorkIQ rename: the file's type and content type follow its new extension

Ticket S12192 · bug fix, severity low · small code change (a few lines in `WorkIqService.UpdateAsync`), specced because the stored type drives which editor opens and how the file downloads.

## User need
A WorkIQ user uploads a file with no extension (for example `meeting-notes`) or with a wrong one, then renames it to `meeting-notes.docx` or `clip.mp4`. They expect it to behave like a document or a video from then on. Today the name changes but the stored Kind and ContentType stay as they were at upload (`other`, `application/octet-stream`). The file list shows the old type, the document editor and the video player do not open, and downloads are sent with the wrong content type.

## Journey (reproduces the bug)
Local sample data only; name test items `factory-test ...` and delete them at the end.
1. Open WorkIQ, My files. Upload a small real .docx file but with the name `factory-test notes` (no extension). It is listed as type "other" and has no editor.
2. Rename it to `factory-test notes.docx` (row menu, Rename).
3. Look at the row: type label and icon. Click the file.
4. Download it (or open its content) and look at the content type.

Today: the name shows `.docx`, but the type is still "other", the click opens the plain file view (no document editor), and the download is `application/octet-stream`.
Expected after the fix: the row shows a document, clicking opens the document editor with the file's text, and the download is `application/vnd.openxmlformats-officedocument.wordprocessingml.document`.

Second case: rename a small mp4 uploaded as `factory-test clip` to `factory-test clip.mp4`: it opens in the video player and downloads as `video/mp4`.

## Behaviour after the fix
- Renaming a non-folder file recomputes Kind and ContentType from the new name, using the same `KindOf` and `ContentTypeOf` rules as upload.
- Renaming to a name with no extension keeps the old extension (existing rule), so the type is unchanged in that case.
- Renaming to an unknown extension gives Kind `other` and the default content type, as an upload with that name would.
- Drawings (Kind `drawing`) and tabs keep their Kind and ContentType whatever the new name is. Folders are not touched.
- A rename that does not change the name (only star, move or trash) does not change Kind or ContentType.
- The search indexer is queued after a rename, as it already is.
- The file's bytes, share rows, owner and edit-access rule (editors and owners only; viewers get 403) are unchanged.

## Acceptance criteria
Mirrors `.factory/acceptance.json`. Items A1-A8.

## Metric
Support questions and sweeper reports of "renamed file opens as a plain file or downloads as octet-stream" drop to zero. Fewer files left with Kind `other` and a document, sheet, deck, PDF or video extension in their name.

## Out of scope
- Sniffing file bytes to guess the type; only the name decides, as at upload.
- Fixing files renamed before this change (no data migration or backfill; renaming them again fixes them).
- Converting a file's contents when its extension changes.
- Redesigning the rename dialog or the editor choice.

## Risk
None: no auth, access policy, migration, CI or settings paths, and nothing is deleted. Two stored text fields on the file row are updated on rename, and renaming back restores them.
