# WorkIQ Trash: restoring a file whose folder is also trashed

Ticket S12191 · bug fix · fast-lane-sized (about 5 lines of code) but specced because it changes what "Restore" promises.

## User need
A WorkIQ user who trashed a file and later its folder opens Trash, clicks **Restore** on the file and expects to find it again. Today the file disappears from Trash but is shown nowhere: its folder is still in the trash, so My files and the folder listing hide it. It comes back only after the folder is restored, and nothing tells the user that.

## Journey (reproduces the bug)
Use local sample data only; name test items `factory-test ...` and delete them at the end.
1. Open WorkIQ, My files. Create folder `factory-test F` and put file `factory-test A` in it.
2. Move `factory-test A` to the trash (Trash view shows A).
3. Go up and move the parent folder `factory-test F` to the trash (Trash view shows both).
4. Open Trash, click **Restore** on `factory-test A`.
5. Open My files.

Today: A leaves the Trash list, a success toast shows, but A is nowhere in My files (and not in F, which is trashed).
Expected after the fix: A is listed in My files (top level, no folder), and the response/toast says it was restored to My files because its folder is still in the trash. `factory-test F` stays in the Trash.

## Behaviour after the fix
- Restoring a file or folder whose parent chain is not trashed: unchanged (keeps its folder).
- Restoring an item while an ancestor is still trashed: the item's parent is set to none (My files), TrashedAt is cleared, and the response says so.
- Restoring a folder keeps its own parent, as today (a folder with a trashed ancestor is hidden with it, which is consistent). Its children are untouched.
- Later restoring `F` does not bring A back into F (A already lives in My files). This is stated in the message.
- Only owners can restore (existing 403 rule unchanged); the drawing restore audit entry still fires.

## Acceptance criteria
Mirrors `.factory/acceptance.json`. Items A1-A6.

## Metric
Count of "restore" calls that took the My files fallback (visible in the response text); expected to be rare and never followed by a support question about a missing file.

## Out of scope
- Redesigning Trash, auto-restoring the parent folder, or a "restore to..." picker.
- Changing how trashed folders hide their children, or purge/empty-trash.
- Restoring folders to My files.

## Risk
None: no auth, access policy, migration, CI or settings paths. It does change a file's parent on restore, which is reversible by moving the file back; no data is deleted.
