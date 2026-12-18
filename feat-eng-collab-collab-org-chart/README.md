# Org chart view in CollabIQ for people and AI agents

Pull request: https://github.com/ygudeta/valuepulse.ai/pull/64

## After (on the branch)

![after journey](after/journey.gif)

Steps:

1. Org chart in the CollabIQ rail: opens with the entry marked, condensed
2. Show reports level by level: owner, then Atlas, then a node per department
3. Toolbar: zoom in, zoom out and fit
4. Expand all shows everyone; Collapse all returns to the top
5. Search: the path opens and the found card is centred and marked
6. Search with no match: a clear message and a way back
7. Filter by people or AI agents: the others fade, lines stay
8. Team filter, combined with type filter and search
9. A team card opens no profile; a picture opens the agent's profile card
10. Team mini view: click a teammate to open their card
11. Your own profile card has no Message button
12. Keyboard: open the card with Enter, focus stays inside, Escape returns it
13. View in org chart from the card (with the keyboard)
14. Keyboard on the chart: Tab to a reports toggle and to a name, Enter works
15. Focus mode: reporting chain, up arrow to the manager, back to company
16. Open a person from a link; an unknown id is ignored
17. Export the view shown, as PNG and PDF, with the two options
18. A failed export shows a plain message (failure forced by the test)
19. Reduced motion: expanding moves the view at once
20. Chat: the org chart command posts a compact card
21. Profile card from a chat name and from a channel member
22. Card in chat: pick a specific person with the keyboard
23. Card in chat: Open in Org chart
24. Message the agent from its profile card: a direct message opens
25. Dark theme: chart and profile card
26. Phone width: toolbar wraps, drag to pan, pinch to zoom, card fits

Full recording: [MP4 (download)](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/feat-eng-collab-collab-org-chart-after.mp4) · [full-length GIF](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/feat-eng-collab-collab-org-chart-after.gif) (GitHub doesn't play videos stored in a repository)

Screenshots:

![01-01-condensed.png](after/01-01-condensed.png)
![01-collab-home.png](after/01-collab-home.png)
![01-condensed.png](after/01-condensed.png)
![02-02-management.png](after/02-02-management.png)
![02-atlas-departments.png](after/02-atlas-departments.png)
![02-engineering-column.png](after/02-engineering-column.png)
![02-management.png](after/02-management.png)
![02-org-chart.png](after/02-org-chart.png)
![02-owner-reports.png](after/02-owner-reports.png)
![03-03-owner-reports.png](after/03-03-owner-reports.png)
![03-filter-agents.png](after/03-filter-agents.png)
![03-fit.png](after/03-fit.png)
![03-zoomed-in.png](after/03-zoomed-in.png)
![04-04-atlas-departments.png](after/04-04-atlas-departments.png)
![04-collapse-all.png](after/04-collapse-all.png)
![04-expand-all.png](after/04-expand-all.png)
![04-panned.png](after/04-panned.png)
![04-search-synapse.png](after/04-search-synapse.png)
![05-05-engineering.png](after/05-05-engineering.png)
![05-found-agent-card.png](after/05-found-agent-card.png)
![05-profile-card.png](after/05-profile-card.png)
![06-06-agent-card.png](after/06-06-agent-card.png)
![06-07-agent-profile.png](after/06-07-agent-profile.png)
![06-direct-message.png](after/06-direct-message.png)
![06-empty-state.png](after/06-empty-state.png)
![07-08-focus-trapped-yes.png](after/07-08-focus-trapped-yes.png)
![07-filter-agents.png](after/07-filter-agents.png)
![07-filter-all.png](after/07-filter-all.png)
![07-filter-people.png](after/07-filter-people.png)
![08-09-phone.png](after/08-09-phone.png)
![08-combined-filters.png](after/08-combined-filters.png)
![08-team-filter.png](after/08-team-filter.png)
![09-agent-profile.png](after/09-agent-profile.png)
![10-large-team-more.png](after/10-large-team-more.png)
![10-teammate-profile.png](after/10-teammate-profile.png)
![11-own-profile.png](after/11-own-profile.png)
![12-focus-returned.png](after/12-focus-returned.png)
![12-keyboard-in-card.png](after/12-keyboard-in-card.png)
![13-view-in-org-chart.png](after/13-view-in-org-chart.png)
![14-keyboard-name.png](after/14-keyboard-name.png)
![14-keyboard-toggle.png](after/14-keyboard-toggle.png)
![15-company-view.png](after/15-company-view.png)
![15-focus-mode.png](after/15-focus-mode.png)
![15-top-person-no-up-arrow.png](after/15-top-person-no-up-arrow.png)
![15-up-to-manager.png](after/15-up-to-manager.png)
![16-deep-link.png](after/16-deep-link.png)
![16-unknown-link.png](after/16-unknown-link.png)
![17-export-options.png](after/17-export-options.png)
![17-export-panel.png](after/17-export-panel.png)
![18-export-failed.png](after/18-export-failed.png)
![19-reduced-motion.png](after/19-reduced-motion.png)
![20-orgchart-card.png](after/20-orgchart-card.png)
![21-profile-from-channel-member.png](after/21-profile-from-channel-member.png)
![21-profile-from-chat-name.png](after/21-profile-from-chat-name.png)
![22-card-person-picker.png](after/22-card-person-picker.png)
![22-picked-person.png](after/22-picked-person.png)
![23-opened-from-card.png](after/23-opened-from-card.png)
![24-direct-message.png](after/24-direct-message.png)
![24-profile-from-dm-header.png](after/24-profile-from-dm-header.png)
![25-dark-chart.png](after/25-dark-chart.png)
![25-dark-profile.png](after/25-dark-profile.png)
![26-phone-chart.png](after/26-phone-chart.png)
![26-phone-panned.png](after/26-phone-panned.png)
![26-phone-pinched.png](after/26-phone-pinched.png)
![26-phone-profile.png](after/26-phone-profile.png)
![failure.png](after/failure.png)
