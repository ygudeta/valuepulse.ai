# Drawings in WorkIQ: flow and architecture diagrams people and agents can edit

Pull request: https://github.com/ygudeta/valuepulse.ai/pull/56

## After (on the branch)

![after journey](after/journey.gif)

Steps:

1. New > Drawing > Blank drawing creates and opens an empty drawing
2. New > Drawing > From Mermaid text: a Gantt chart is refused and nothing is created
3. A flowchart becomes a drawing with separate boxes and arrows
4. The new drawings are listed in WorkIQ with the drawing icon
5. Pressing ? opens no help window with links to other sites
6. The owner gives Tom Team lead edit rights
7. Tom drags the Agent registry box: its arrows follow and a new version is saved
8. The owner reloads: the box stays where Tom put it; History shows Tom's new version above the creator's
9. Restore the version from before the move: the box goes back, listed as a new version
10. An agent redraws with one more node: the hand-moved box keeps its place
11. Leaving with an unsaved change keeps it: move a box, press Back at once, open again
12. A non-breaking space in a box is saved, pictures included
13. Mermaid written to call another site draws nothing from there
14. A class diagram and a flowchart with a group become shapes
15. Mermaid pasted onto the canvas stays as text, and no other site is called
16. The text description names every box and connection
17. Export > PNG and Export > SVG download the pictures, using the keyboard
18. The owner shares the drawing with Bea Business as viewer
19. The owner gives Ana Analyst comment rights
20. Signed in as Bea (viewer): the drawing is read-only
21. Bea cannot open a drawing that was not shared with them
22. Signed in as Ana (commenter): Ana adds a comment
23. The owner sees Ana's comment and replies; both remain after reload
24. Insert > Drawing into a copy of a PRD document
25. Open drawing, in the document's panel, goes to the drawing
26. The drawing changes: the document says Out of date; Cancel changes nothing
27. Review and refresh again, then Replace image, using the keyboard
28. Access management, Audit log: the drawing's actions and who did them
29. Keyboard only: New > Drawing > Blank drawing

Full recording: [MP4 (download)](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/feat-eng-docs-editor-workiq-drawings-v2-after.mp4) · [full-length GIF](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/feat-eng-docs-editor-workiq-drawings-v2-after.gif) (GitHub doesn't play videos stored in a repository)

Screenshots:

![00-at-failure.png](after/00-at-failure.png)
![01-blank.png](after/01-blank.png)
![01-integrations.png](after/01-integrations.png)
![02-detail.png](after/02-detail.png)
![02-listed.png](after/02-listed.png)
![02-refused.png](after/02-refused.png)
![03-at-failure.png](after/03-at-failure.png)
![03-drawn.png](after/03-drawn.png)
![03-picture-on-row.png](after/03-picture-on-row.png)
![03-selected.png](after/03-selected.png)
![04-audit.png](after/04-audit.png)
![04-channel.png](after/04-channel.png)
![04-listed.png](after/04-listed.png)
![05-no-help.png](after/05-no-help.png)
![05-open.png](after/05-open.png)
![05-picture-in-collabiq.png](after/05-picture-in-collabiq.png)
![06-moved.png](after/06-moved.png)
![06-removed.png](after/06-removed.png)
![06-share-editor.png](after/06-share-editor.png)
![07-history.png](after/07-history.png)
![07-moved.png](after/07-moved.png)
![08-history.png](after/08-history.png)
![08-restored.png](after/08-restored.png)
![09-at-failure.png](after/09-at-failure.png)
![09-redrawn.png](after/09-redrawn.png)
![09-restored.png](after/09-restored.png)
![10-description.png](after/10-description.png)
![10-redrawn.png](after/10-redrawn.png)
![11-description.png](after/11-description.png)
![11-export-menu.png](after/11-export-menu.png)
![11-left-and-reopened.png](after/11-left-and-reopened.png)
![12-export-menu.png](after/12-export-menu.png)
![12-non-breaking-space.png](after/12-non-breaking-space.png)
![12-share-viewer.png](after/12-share-viewer.png)
![13-outside-refused-1.png](after/13-outside-refused-1.png)
![13-outside-refused-2.png](after/13-outside-refused-2.png)
![13-share-commenter.png](after/13-share-commenter.png)
![13-share-viewer.png](after/13-share-viewer.png)
![14-description.png](after/14-description.png)
![14-diagram-type-1.png](after/14-diagram-type-1.png)
![14-diagram-type-2.png](after/14-diagram-type-2.png)
![14-share-commenter.png](after/14-share-commenter.png)
![14-viewer.png](after/14-viewer.png)
![15-export-menu.png](after/15-export-menu.png)
![15-pasted-as-text.png](after/15-pasted-as-text.png)
![15-refused-viewer.png](after/15-refused-viewer.png)
![15-viewer.png](after/15-viewer.png)
![16-comment.png](after/16-comment.png)
![16-description.png](after/16-description.png)
![16-refused-viewer.png](after/16-refused-viewer.png)
![16-share-viewer.png](after/16-share-viewer.png)
![17-at-failure.png](after/17-at-failure.png)
![17-comment.png](after/17-comment.png)
![17-export-menu.png](after/17-export-menu.png)
![17-reply-after-reload.png](after/17-reply-after-reload.png)
![17-share-commenter.png](after/17-share-commenter.png)
![18-at-failure.png](after/18-at-failure.png)
![18-inserted.png](after/18-inserted.png)
![18-picker.png](after/18-picker.png)
![18-reply-after-reload.png](after/18-reply-after-reload.png)
![18-share-viewer.png](after/18-share-viewer.png)
![18-viewer.png](after/18-viewer.png)
![19-inserted.png](after/19-inserted.png)
![19-open-drawing-stays.png](after/19-open-drawing-stays.png)
![19-open-drawing.png](after/19-open-drawing.png)
![19-picker.png](after/19-picker.png)
![19-refused-viewer.png](after/19-refused-viewer.png)
![19-share-commenter.png](after/19-share-commenter.png)
![20-comment.png](after/20-comment.png)
![20-open-drawing.png](after/20-open-drawing.png)
![20-out-of-date.png](after/20-out-of-date.png)
![20-review.png](after/20-review.png)
![20-viewer.png](after/20-viewer.png)
![21-out-of-date.png](after/21-out-of-date.png)
![21-refused-viewer.png](after/21-refused-viewer.png)
![21-replaced.png](after/21-replaced.png)
![21-reply-after-reload.png](after/21-reply-after-reload.png)
![21-review.png](after/21-review.png)
![22-audit-earlier.png](after/22-audit-earlier.png)
![22-audit.png](after/22-audit.png)
![22-comment.png](after/22-comment.png)
![22-inserted.png](after/22-inserted.png)
![22-picker.png](after/22-picker.png)
![22-replaced.png](after/22-replaced.png)
![23-audit-earlier.png](after/23-audit-earlier.png)
![23-audit.png](after/23-audit.png)
![23-keyboard-blank.png](after/23-keyboard-blank.png)
![23-keyboard-new.png](after/23-keyboard-new.png)
![23-open-drawing.png](after/23-open-drawing.png)
![23-reply-after-reload.png](after/23-reply-after-reload.png)
![24-at-failure.png](after/24-at-failure.png)
![24-inserted.png](after/24-inserted.png)
![24-keyboard-blank.png](after/24-keyboard-blank.png)
![24-keyboard-new-unreachable.png](after/24-keyboard-new-unreachable.png)
![24-keyboard-new.png](after/24-keyboard-new.png)
![24-out-of-date.png](after/24-out-of-date.png)
![24-picker.png](after/24-picker.png)
![24-review.png](after/24-review.png)
![25-open-drawing.png](after/25-open-drawing.png)
![25-replaced.png](after/25-replaced.png)
![26-audit-earlier.png](after/26-audit-earlier.png)
![26-audit.png](after/26-audit.png)
![26-out-of-date.png](after/26-out-of-date.png)
![26-review.png](after/26-review.png)
![27-keyboard-blank.png](after/27-keyboard-blank.png)
![27-keyboard-new.png](after/27-keyboard-new.png)
![27-replaced.png](after/27-replaced.png)
![28-audit-earlier.png](after/28-audit-earlier.png)
![28-audit.png](after/28-audit.png)
![29-keyboard-blank.png](after/29-keyboard-blank.png)
![29-keyboard-new.png](after/29-keyboard-new.png)
![failure.png](after/failure.png)
