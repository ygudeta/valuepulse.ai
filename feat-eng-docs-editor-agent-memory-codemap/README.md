# Agent memory and a live code map in WorkIQ

Pull request: https://github.com/ygudeta/valuepulse.ai/pull/55

## After (on the branch)

![after journey](after/journey.gif)

Steps:

1. WorkIQ has Agent memory and Code maps
2. The agent saves a memory with its own sign-in; its owner sees it
3. The owner edits the note and saves
4. The agent's later change is only a suggestion, with Accept and Dismiss
5. Delete asks first
6. Restore under Deleted brings it back
7. Before a task the agent recalls; Reads shows the task, time and note
8. The note with a secret was refused and is not listed
9. An address that is not HTTPS is refused
10. An address on a private network is refused
11. Connect the repository: ValuePulse builds the map
12. Each page lists its source files and the commit
13. The Architecture diagram has a text description and opens as a drawing
14. The Main flows diagram has a text description and opens as a drawing
15. The owner adds the AI agent to the people who can see the map
16. A second person, not on the list: none of the agents are listed
17. For them the map is not listed; map and drawing are not found, pages do not open
18. The owner adds the second person as a viewer
19. Now the second person reads the map, with no refresh or sharing controls
20. A person edits a map page
21. The main branch changes; Refresh now lists what changed
22. The person's text stayed; the new version is a suggestion
23. The note linked to the changed file needs checking; Confirm clears it
24. When the repository can't be reached the refresh shows Failed and pages stay
25. The agent's record shows its memory being saved and recalled
26. The owner's user record shows the edit and the delete
27. A new commit is picked up with no click (within 6 minutes)

Full recording: [MP4 (download)](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/feat-eng-docs-editor-agent-memory-codemap-after.mp4) · [full-length GIF](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/feat-eng-docs-editor-agent-memory-codemap-after.gif) (GitHub doesn't play videos stored in a repository)

Screenshots:

![01-integrations.png](after/01-integrations.png)
![01-rail.png](after/01-rail.png)
![02-detail.png](after/02-detail.png)
![02-note.png](after/02-note.png)
![03-edited.png](after/03-edited.png)
![03-picture-on-row.png](after/03-picture-on-row.png)
![04-channel.png](after/04-channel.png)
![04-suggestion.png](after/04-suggestion.png)
![05-confirm-delete.png](after/05-confirm-delete.png)
![05-deleted.png](after/05-deleted.png)
![05-picture-in-collabiq.png](after/05-picture-in-collabiq.png)
![06-deleted-tab.png](after/06-deleted-tab.png)
![06-removed.png](after/06-removed.png)
![06-restored.png](after/06-restored.png)
![07-read-opened.png](after/07-read-opened.png)
![07-reads.png](after/07-reads.png)
![08-no-secret.png](after/08-no-secret.png)
![09-refused-not-https.png](after/09-refused-not-https.png)
![10-refused-address.png](after/10-refused-address.png)
![11-map.png](after/11-map.png)
![11-owner-wiki-spaces.png](after/11-owner-wiki-spaces.png)
![12-architecture-page.png](after/12-architecture-page.png)
![13-architecture-drawing.png](after/13-architecture-drawing.png)
![13-flows-page.png](after/13-flows-page.png)
![14-flows-drawing.png](after/14-flows-drawing.png)
![14-module-page.png](after/14-module-page.png)
![15-agent-added.png](after/15-agent-added.png)
![16-other-memory.png](after/16-other-memory.png)
![16-other-note-not-found.png](after/16-other-note-not-found.png)
![17-other-drawing-not-found.png](after/17-other-drawing-not-found.png)
![17-other-map-not-found.png](after/17-other-map-not-found.png)
![17-other-maps.png](after/17-other-maps.png)
![17-other-page-not-found.png](after/17-other-page-not-found.png)
![17-other-page-shows-space-list.png](after/17-other-page-shows-space-list.png)
![17-other-wiki-spaces.png](after/17-other-wiki-spaces.png)
![18-shared.png](after/18-shared.png)
![19-viewer-map.png](after/19-viewer-map.png)
![19-viewer-page.png](after/19-viewer-page.png)
![20-person-edit.png](after/20-person-edit.png)
![21-before-after.png](after/21-before-after.png)
![21-last-refresh.png](after/21-last-refresh.png)
![21-unchanged.png](after/21-unchanged.png)
![22-accepted.png](after/22-accepted.png)
![22-page-suggestion.png](after/22-page-suggestion.png)
![23-confirmed.png](after/23-confirmed.png)
![23-needs-checking-list.png](after/23-needs-checking-list.png)
![23-needs-checking.png](after/23-needs-checking.png)
![24-automatic.png](after/24-automatic.png)
![24-failed.png](after/24-failed.png)
![24-pages-unchanged.png](after/24-pages-unchanged.png)
![25-agent-history-recall.png](after/25-agent-history-recall.png)
![25-agent-history-save.png](after/25-agent-history-save.png)
![25-failed.png](after/25-failed.png)
![25-pages-unchanged.png](after/25-pages-unchanged.png)
![26-agent-history.png](after/26-agent-history.png)
![26-owner-history-delete.png](after/26-owner-history-delete.png)
![26-owner-history-edit.png](after/26-owner-history-edit.png)
![26-user-details.png](after/26-user-details.png)
![26-users-list.png](after/26-users-list.png)
![27-automatic.png](after/27-automatic.png)
![27-owner-history.png](after/27-owner-history.png)
![failure.png](after/failure.png)
