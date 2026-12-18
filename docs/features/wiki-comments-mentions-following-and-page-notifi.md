# Wiki comments, mentions, following and page notifications

User flow and screen grabs: `.factory/cuj/cuj.md`, `.factory/diagrams/user-flow.png`.

## User need
A space member reading a wiki page wants to discuss a specific passage (or the whole page) with colleagues, pull someone in with @name, and be told when something happens on pages they care about. Today wiki pages have no discussion at all.

## Journey
1. Open a wiki page at `/workiq/wiki` (any person who can read the space, including viewers).
2. Select a passage and choose Comment (toolbar button, or keyboard shortcut). The Comments panel opens with a composer. A page-level comment is added from the panel without a selection.
3. Type `@` and a name. The picker lists only people who can read this space. Pick Ana Analyst; post.
4. The passage is highlighted; the thread shows in the panel's Open tab with the quoted text. The author now follows the page.
5. Ana sees one in-app notification ("mentioned you"), opens it; the page opens scrolled to the highlighted passage with the thread focused.
6. Ana replies, adds a reaction, and resolves. The thread moves to the Resolved tab; Reopen puts it back. The author gets a reply notification.
7. Authors edit and delete their own comments. Page owners/space owners may delete any comment.
8. If the quoted passage is later edited away, the thread stays Open with its quoted text and the label "Original passage changed".
9. Follow / Unfollow in the page header. Followers get one notification when someone else saves a new version of the page.
Expected at the end: a resolved thread, notifications for the right people only, none for the actor's own actions.

## Design
- Reuse: the WorkIQ comments panel (`WorkIqComments.tsx`, Open/Resolved filters, `Composer` with @ suggestions, `AgentReceipts`), the mention parsing and `NotifyAsync` pattern from the Work tracker (`WorkPersonal.cs`) and its notification inbox. No change to existing tables.
- New tables only (additive migration): `WikiComments` (page, thread, parent, author, text, anchor quote and position, resolved state, edited/deleted), `WikiCommentReactions`, `WikiFollows`, `WikiNotifications`. A mention is parsed server-side and kept as ids, never trusted from the client.
- Read access to a page is the one gate for every endpoint (list, post, react, resolve, follow). Reading the space is enough to comment; editing the page is not required.
- Mention and notification recipients are filtered on the server to people who can read the space (company space = company users, restricted = members and role groups). Mentioning someone else is rejected with a clear message and nothing is stored for them.
- Anchoring: the highlight is stored as quote text plus context and offset. On each save the server re-checks it; if the quote is not found the thread is flagged "anchor lost" but stays open.
- Notifications are grouped per page (and per thread for replies), carry a link to the page and comment, and are never created for the actor's own action. Followers' "page updated" notifications collapse repeated saves into one unread entry.
- Accessibility: panel is a labelled region; tabs, threads, reply, resolve, react and the @ picker (listbox, `aria-activedescendant`) are keyboard operable; new replies and resolved state announced through a polite live region; highlight has a non-colour marker.

## How this beats the market
1. Never silently resolved: when the passage is edited away the thread stays open with its quoted text and an "Original passage changed" label.
2. Access-aware mentions: the @ picker only offers people who can read the space, and the server refuses others, so nobody is promised a notification they can never get.
3. Calm notifications: authors, commenters and mentioned people follow automatically, with a clear Unfollow; updates are grouped per page and thread and never fire for your own actions.
4. One shared comments experience across files and wiki pages, so people learn it once.
5. Fully keyboard and screen-reader operable, with live announcements for replies and resolved state.

## Acceptance criteria
See `.factory/acceptance.json` (mirrors this list).

## Metric
Share of wiki pages with at least one comment thread within 30 days; share of threads resolved within 7 days; mention notifications opened within a day.

## Out of scope
Email digests or emails of any kind, page-level permissions, comments in the editor draft before saving, mentioning agents (follow-up ticket), assignment of comments to people, notification settings beyond Follow/Unfollow.

## Risk
Database migration (additive: four new tables only, checked by `tools/migration-check.py`). No auth, access-policy or settings changes; the new endpoints reuse the existing wiki read check. Needs `WikiController` routes under `wiki/pages/{id}/comments`, `wiki/pages/{id}/follow` and `wiki/notifications`.

## Test notes
Slot harness: owner posts and mentions user 15 (Ana); `--session --as 15` sees the notification and resolves; `--as 13` (Bea) with no space access is refused by the API and absent from the picker. Test data is named "factory-test ..." and deleted afterwards. Use a restricted space created for the test so Bea has no access.
