# Agents write their documents, decks and wiki pages in WorkIQ

Pull request: https://github.com/ygudeta/valuepulse.ai/pull/31

## After (on the branch)

![after journey](after/journey.gif)

Steps:

1. The ticket asks for a write-up: no documents on it yet
2. Tempo (AI agent) creates the wiki page and a two-slide deck, linked to this ticket
3. The wiki card opens the page in Agent · Product, written by Tempo
4. The owner edits the page and saves: no sharing step needed
5. Tempo tries to update from the old version: refused, the owner's text stays
6. Tempo updates from the current version, linking the ticket again: still two cards, same message
7. The deck card opens the two-slide deck
8. The owner edits the deck's title in the editor and it saves: no sharing step needed
9. WorkIQ, Shared with me: the Agent · Product folder holds the deck, owner Tempo
10. Tempo writes a document, then updates it: two versions, both by Tempo
11. Tempo sends two updates from the same version at once: one is saved, the other refused, and the document shows the saved text
12. Through MCP: Tempo's create_wiki_page returns a link that opens the page
13. Access management, Audit log: Tempo's creates, update, links and the refusals
14. The deck's Share dialog: restricted, no public link (wiki pages have no Share dialog)
15. The owner removes another agent from the team folder
16. The removed agent tries to create a document: refused, and its access stays removed
17. The audit log records the refusal under that agent
18. Six documents and pages are linked to one ticket at the same moment: all six cards are there
19. A business user can read the agent's wiki page, with no Edit button
20. The same business user opens the team's deck: refused

Full recording: [MP4 (download)](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/feat-eng-docs-editor-agents-create-documents-after.mp4) · [full-length GIF](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/feat-eng-docs-editor-agents-create-documents-after.gif) (GitHub doesn't play videos stored in a repository)

Screenshots:

![01-integrations.png](after/01-integrations.png)
![01-ticket-before.png](after/01-ticket-before.png)
![02-detail.png](after/02-detail.png)
![02-ticket-two-cards.png](after/02-ticket-two-cards.png)
![03-picture-on-row.png](after/03-picture-on-row.png)
![03-wiki-page.png](after/03-wiki-page.png)
![04-channel.png](after/04-channel.png)
![04-wiki-owner-edit.png](after/04-wiki-owner-edit.png)
![05-picture-in-collabiq.png](after/05-picture-in-collabiq.png)
![05-wiki-after-refused-update.png](after/05-wiki-after-refused-update.png)
![06-deck.png](after/06-deck.png)
![06-removed.png](after/06-removed.png)
![06-ticket-still-two-cards.png](after/06-ticket-still-two-cards.png)
![06-wiki-after-tempo-update.png](after/06-wiki-after-tempo-update.png)
![07-deck-owner-edit.png](after/07-deck-owner-edit.png)
![07-deck.png](after/07-deck.png)
![07-team-folder.png](after/07-team-folder.png)
![08-deck-owner-edit.png](after/08-deck-owner-edit.png)
![08-document-versions.png](after/08-document-versions.png)
![08-document.png](after/08-document.png)
![08-team-folder.png](after/08-team-folder.png)
![09-document-versions.png](after/09-document-versions.png)
![09-document.png](after/09-document.png)
![09-mcp-page.png](after/09-mcp-page.png)
![09-team-folder.png](after/09-team-folder.png)
![10-audit-log-more.png](after/10-audit-log-more.png)
![10-audit-log.png](after/10-audit-log.png)
![10-document-versions.png](after/10-document-versions.png)
![10-document.png](after/10-document.png)
![10-mcp-page.png](after/10-mcp-page.png)
![11-audit-log-more.png](after/11-audit-log-more.png)
![11-audit-log.png](after/11-audit-log.png)
![11-document-after-concurrent-updates.png](after/11-document-after-concurrent-updates.png)
![11-mcp-page.png](after/11-mcp-page.png)
![11-share-deck.png](after/11-share-deck.png)
![12-audit-log-more.png](after/12-audit-log-more.png)
![12-audit-log.png](after/12-audit-log.png)
![12-mcp-page.png](after/12-mcp-page.png)
![12-share-deck.png](after/12-share-deck.png)
![13-audit-create.png](after/13-audit-create.png)
![13-audit-link.png](after/13-audit-link.png)
![13-audit-log-more.png](after/13-audit-log-more.png)
![13-audit-log.png](after/13-audit-log.png)
![13-folder-agent-removed.png](after/13-folder-agent-removed.png)
![13-folder-shared-with-agent.png](after/13-folder-shared-with-agent.png)
![13-share-deck.png](after/13-share-deck.png)
![14-folder-agent-removed.png](after/14-folder-agent-removed.png)
![14-folder-shared-with-agent.png](after/14-folder-shared-with-agent.png)
![14-folder-still-removed.png](after/14-folder-still-removed.png)
![14-share-deck.png](after/14-share-deck.png)
![15-audit-removed-agent.png](after/15-audit-removed-agent.png)
![15-folder-agent-removed.png](after/15-folder-agent-removed.png)
![15-folder-shared-with-agent.png](after/15-folder-shared-with-agent.png)
![15-folder-still-removed.png](after/15-folder-still-removed.png)
![16-audit-removed-agent.png](after/16-audit-removed-agent.png)
![16-folder-still-removed.png](after/16-folder-still-removed.png)
![17-audit-removed-agent.png](after/17-audit-removed-agent.png)
![18-ticket-six-cards.png](after/18-ticket-six-cards.png)
![19-viewer-reads-page.png](after/19-viewer-reads-page.png)
![20-viewer-deck-refused.png](after/20-viewer-deck-refused.png)
![failure.png](after/failure.png)
