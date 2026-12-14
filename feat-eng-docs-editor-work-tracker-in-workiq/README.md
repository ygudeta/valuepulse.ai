# Work moves into WorkIQ and becomes a board people enjoy using: compact cards, drag, search, detail panel

Pull request: https://github.com/ygudeta/valuepulse.ai/pull/54

## After (on the branch)

![after journey](after/journey.gif)

Steps:

1. A1: WorkIQ, then Work in the side menu, then Agent factory (no Work entry in the top navigation)
2. A15: edit every field in the panel, add a link, a cover picture and a comment
3. A14 and A15: reload the panel's own address; the edits stayed; history names the actor
4. A14: a card opens beside the board; Escape closes it and focus returns to the card
5. A3, A4, A5: compact cards with cover, chips, AI badge, overdue date and epic progress
6. A6: add an item at the bottom of In review; collapse Done and reload
7. A7: drag to reorder inside a column, then drag to another column; reload keeps both
8. A8: keyboard only. Space picks up, arrows move, Escape cancels
9. A8: Space, arrows within and across columns, Space drops; kept after reload
10. A16: blocked needs a reason; card and panel show reason, who can unblock and since when
11. A10: search by key, title word, description word, comment word; then no match
12. A11: each quick filter, with column counts matching the cards
13. A12: swimlanes by assignee and by epic; a lane collapses
14. A13: Board, List, Table (sorted) and Calendar show the same filtered items
15. A17: select with a click and with X, then set status and assignee for all
16. A17: one selected item was removed elsewhere meanwhile; it is named as not changed
17. A18: work profiles of an AI agent and of Ana
18. A2: the old /work address opens the same item inside WorkIQ
19. A20: Cmd+K from the home page, by item key and by a comment word
20. A21: the WorkIQ search box finds the item by key and by comment word, and opens it
21. A22: Ask PulseIQ beside the board: what is blocked? Card, name and Show on board
22. A23: PulseIQ: who is working on the org chart?
23. A24: what is Relay doing? It matches Relay's work profile
24. A24: what did Forge finish this week? It matches Forge's work profile
25. A25: 'which items need me?' equals the Needs me filter, for the owner
26. A25: the same as Ana (user 15)
27. A9 and A5: a read-only viewer (user 13): no add, drag or bulk controls, no cover
28. A9: a status change sent as the viewer is refused (403); the card has not moved
29. A19: dark theme, board and panel
30. A19: phone width (390px), board and panel, light and dark

Full recording: [MP4 (download)](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/feat-eng-docs-editor-work-tracker-in-workiq-after.mp4) · [full-length GIF](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/feat-eng-docs-editor-work-tracker-in-workiq-after.gif) (GitHub doesn't play videos stored in a repository)

Screenshots:

![01-01-board.png](after/01-01-board.png)
![01-02-epic-half-done.png](after/01-02-epic-half-done.png)
![02-02-panel-edited.png](after/02-02-panel-edited.png)
![03-03-panel-after-reload.png](after/03-03-panel-after-reload.png)
![03-04-history.png](after/03-04-history.png)
![04-05-panel-over-board.png](after/04-05-panel-over-board.png)
![04-06-focus-back.png](after/04-06-focus-back.png)
![05-07-card-cover.png](after/05-07-card-cover.png)
![05-08-cards-comment-count.png](after/05-08-cards-comment-count.png)
![05-09-epic-progress.png](after/05-09-epic-progress.png)
![06-10-added-in-column.png](after/06-10-added-in-column.png)
![06-11-collapsed-after-reload.png](after/06-11-collapsed-after-reload.png)
![07-12-reordered.png](after/07-12-reordered.png)
![07-13-dragged-after-reload.png](after/07-13-dragged-after-reload.png)
![08-14-keyboard-picked-up.png](after/08-14-keyboard-picked-up.png)
![08-15-keyboard-cancelled.png](after/08-15-keyboard-cancelled.png)
![09-16-keyboard-dropped.png](after/09-16-keyboard-dropped.png)
![09-17-status-change-in-history.png](after/09-17-status-change-in-history.png)
![10-18-reason-required.png](after/10-18-reason-required.png)
![10-19-panel-blocked.png](after/10-19-panel-blocked.png)
![10-20-unblocked.png](after/10-20-unblocked.png)
![10-21-done-clears-blocked.png](after/10-21-done-clears-blocked.png)
![10-22-blocked-history.png](after/10-22-blocked-history.png)
![10-23-card-blocked.png](after/10-23-card-blocked.png)
![11-24-search-comment.png](after/11-24-search-comment.png)
![11-24-search-description.png](after/11-24-search-description.png)
![11-24-search-key.png](after/11-24-search-key.png)
![11-24-search-title.png](after/11-24-search-title.png)
![11-25-search-empty.png](after/11-25-search-empty.png)
![12-26-filter-agents.png](after/12-26-filter-agents.png)
![12-26-filter-blocked.png](after/12-26-filter-blocked.png)
![12-26-filter-mine.png](after/12-26-filter-mine.png)
![12-26-filter-needsMe.png](after/12-26-filter-needsMe.png)
![12-26-filter-recent.png](after/12-26-filter-recent.png)
![12-27-filters-combined-after-reload.png](after/12-27-filters-combined-after-reload.png)
![13-28-by-assignee.png](after/13-28-by-assignee.png)
![13-29-lane-collapsed.png](after/13-29-lane-collapsed.png)
![13-30-unassigned-lane.png](after/13-30-unassigned-lane.png)
![13-31-by-epic.png](after/13-31-by-epic.png)
![13-32-no-epic-lane.png](after/13-32-no-epic-lane.png)
![14-33-board-filtered.png](after/14-33-board-filtered.png)
![14-34-list.png](after/14-34-list.png)
![14-34-table.png](after/14-34-table.png)
![14-35-calendar.png](after/14-35-calendar.png)
![15-36-two-selected.png](after/15-36-two-selected.png)
![15-37-bulk-status.png](after/15-37-bulk-status.png)
![15-38-bulk-assignee.png](after/15-38-bulk-assignee.png)
![16-39-bulk-refused-named.png](after/16-39-bulk-refused-named.png)
![17-40-profile-agent.png](after/17-40-profile-agent.png)
![17-40-profile-ana.png](after/17-40-profile-ana.png)
![18-41-old-address.png](after/18-41-old-address.png)
![19-42-cmdk-key.png](after/19-42-cmdk-key.png)
![19-43-cmdk-comment.png](after/19-43-cmdk-comment.png)
![19-44-cmdk-opens-panel.png](after/19-44-cmdk-opens-panel.png)
![20-45-workiq-search-comment.png](after/20-45-workiq-search-comment.png)
![20-45-workiq-search-key.png](after/20-45-workiq-search-key.png)
![20-46-workiq-search-opens-panel.png](after/20-46-workiq-search-opens-panel.png)
![21-47-answer-blocked.png](after/21-47-answer-blocked.png)
![21-48-answer-card-opens-panel.png](after/21-48-answer-card-opens-panel.png)
![21-49-show-on-board.png](after/21-49-show-on-board.png)
![21-50-name-opens-profile.png](after/21-50-name-opens-profile.png)
![21-failed-here.png](after/21-failed-here.png)
![22-51-working-on.png](after/22-51-working-on.png)
![23-52-relay-doing.png](after/23-52-relay-doing.png)
![23-53-relay-profile.png](after/23-53-relay-profile.png)
![24-54-forge-finished.png](after/24-54-forge-finished.png)
![24-55-forge-profile.png](after/24-55-forge-profile.png)
![25-56-needs-me-chip-owner.png](after/25-56-needs-me-chip-owner.png)
![25-57-needs-me-search-owner.png](after/25-57-needs-me-search-owner.png)
![25-58-needs-me-pulseiq-owner.png](after/25-58-needs-me-pulseiq-owner.png)
![25-failed-here.png](after/25-failed-here.png)
![26-56-needs-me-chip-ana.png](after/26-56-needs-me-chip-ana.png)
![26-57-needs-me-search-ana.png](after/26-57-needs-me-search-ana.png)
![26-58-needs-me-pulseiq-ana.png](after/26-58-needs-me-pulseiq-ana.png)
![27-59-viewer-board-no-cover.png](after/27-59-viewer-board-no-cover.png)
![28-60-viewer-card-unchanged.png](after/28-60-viewer-card-unchanged.png)
![28-61-viewer-panel-read-only.png](after/28-61-viewer-panel-read-only.png)
![29-62-dark-board.png](after/29-62-dark-board.png)
![29-63-dark-panel.png](after/29-63-dark-panel.png)
![30-64-phone-board-dark.png](after/30-64-phone-board-dark.png)
![30-64-phone-board-light.png](after/30-64-phone-board-light.png)
![30-65-phone-panel-dark.png](after/30-65-phone-panel-dark.png)
![30-65-phone-panel-light.png](after/30-65-phone-panel-light.png)
![failure.png](after/failure.png)
