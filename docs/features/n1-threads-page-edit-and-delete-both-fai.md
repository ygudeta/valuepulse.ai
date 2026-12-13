# Threads page: Edit and Delete work and persist

## User need
Someone who keeps their AI conversations in Threads needs to name them, describe them and remove the ones they no longer want, so they can find the right answer again. Today both actions fail with "Something went wrong."

## Cause (checked in the code)
| Action | Page sends | Server has |
|---|---|---|
| Edit > Save | `PUT /threads/{id}` `{name, note}` | only `PATCH /threads/{id}`, which has no `note` field |
| Delete (drawer or row menu) | `DELETE /threads` `{threads:[id]}` | only `DELETE /threads/{id}` |
| Delete selected (toolbar) | `DELETE /products` `{threads:[...]}` | wrong address |

Also found: the row menu on `/threads` is given no refresh callback, so the list would not update after a successful Edit or Delete.

## Journey (reproduces the bug today, must pass after)
1. Open `/threads` and open one of your threads.
2. In the drawer: `...` > **Edit**, change Name and Description, **Save**.
3. Reload the page and open the thread again.
4. `...` > **Delete** > **Delete**.
5. Reload the page.

Expected: the new name and description are there after step 3; the thread is gone after step 5; no error message comes from Edit or Delete.

## Required behaviour
- Edit saves with `PATCH /threads/{id}`. It accepts a name, a description, or both. A pin-only update still works.
- The page sends the description only when the person changed it, so renaming never rewrites a long generated description.
- A description can be cleared. Over 4,000 characters is refused (400), never silently cut.
- A blank name is refused (400) and nothing is saved, including the description sent with it.
- One delete address serves the menu and the toolbar: `DELETE /threads` `{threads:[...]}`. It checks every thread first and deletes all or none: empty list 400, unknown id 404, any thread that is not yours 403. `DELETE /threads/{id}` stays as it is (the PulseIQ sidebar uses it).
- Only the owner can edit or delete a thread, in every path. No one gains access.
- After success, the list and the open drawer show the result without a reload, and the success message uses the new name.

## How this beats the market
Market research (`.factory/intel-n1-market.md`) was not available, so these are our own quality bars for this fix, not a comparison.
1. What you see is what is saved: the change shows at once and is still there after a reload.
2. Renaming never damages the description of an AI conversation.
3. Deleting several threads is all or nothing, so you are never left guessing what was removed.
4. Ownership is enforced by the server, not only by hiding buttons.

## Acceptance criteria
Mirrors `.factory/acceptance.json`.

| Id | Check |
|---|---|
| A1 | Drawer Edit of the name: success message with the new name; drawer title and list show it without reload; still there after reload |
| A2 | Drawer Edit of the description: still there after reload and reopening Edit; clearing it also persists |
| A3 | Renaming only leaves the description exactly as it was |
| A4 | Row menu Edit updates the list row without reload |
| A5 | Drawer Delete: drawer closes, thread leaves the list, still gone after reload |
| A6 | Row menu Delete removes the row without reload |
| A7 | Ticking two of your threads and using the toolbar Delete removes both; the request goes to `/threads`, not `/products` |
| A8 | Another user (15) is refused (403) when editing or deleting the owner's thread; it is unchanged |
| A9 | Bulk delete mixing your thread with someone else's, or with an unknown id, deletes nothing |
| A10 | Blank name and over-long description are refused; nothing changes |
| A11 | PulseIQ sidebar rename, pin and delete still work |

## Test data
Use disposable threads: ask a short question in PulseIQ, rename the thread to "factory-test ...", and delete it at the end. Never edit or delete the existing demo threads.

## Metric
`PATCH /threads/{id}` and `DELETE /threads` requests from the Threads page answered with 405: zero. Success rate of Edit and Delete for owners: 100% apart from deliberate refusals.

## Out of scope
- Letting admins edit or delete other people's threads. The admin list may still offer the buttons; the server refuses.
- The Share item in this menu, and any redesign of the page or dialogs.
- Seen while testing, not part of this ticket: opening a thread on a local test copy can show "Something went wrong." several times before any action, because a data lineage request fails there (`graph 'MetadataGraph' not found`). Judge Edit and Delete by their own request and result.

## Risk
Owner approval needed: **yes**. The change adds a server path that deletes data (bulk delete of threads). No auth settings, secrets, migrations or CI are touched.

## Rulings
- Description limit 4,000 characters, refused rather than cut, and sent only when changed · a 1,000 cap with cutting could destroy generated descriptions · a very long hand-written description must be shortened.
- Bulk delete is all or nothing · predictable and matches the single confirm dialog · one refused thread blocks the rest of the selection.
