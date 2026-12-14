# Dashboards of the work agents and people completed

Pull request: https://github.com/ygudeta/valuepulse.ai/pull/51

## After (on the branch)

![after journey](after/journey.gif)

Steps:

1. Access management, Agents: choose View work on Synapse to open the profile
2. Completed items: who asked, did and reviewed each one, when, and how long it took
3. In progress lists only the items in progress or in review, none that are done
4. Documents, recordings and pull requests: merged with date and recorder, or merge not recorded
5. Recent activity: newest first, at most 20 entries
6. The document Synapse created opens in WorkIQ
7. PulseBI: open the pinned Agent work dashboard: five tiles, weekly chart and tables
8. Table view of the weekly chart, with both teams
9. Filter Team to Agent · Engineering: the other team's item leaves tiles, chart and tables
10. After a reload the URL keeps the filter. One of two passed review first time; cost recorded for 1 of 2
11. Choose the Items completed number: exactly those items are listed
12. Choose a listed item: it opens in Work
13. People only: no per-person table or filter, and with no recorded cost it reads Not recorded
14. A person's id in the address does not filter the dashboard: it is dropped and the totals stay whole
15. A person's id has no agent profile: Agent not found
16. Signed in as Bea: the document shared only with the owner is neither listed nor counted on Synapse's profile

Full recording: [MP4 (download)](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/feat-eng-bi-viz-agent-work-dashboards-after.mp4) · [full-length GIF](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/feat-eng-bi-viz-agent-work-dashboards-after.gif) (GitHub doesn't play videos stored in a repository)

Screenshots:

![01-access-agents.png](after/01-access-agents.png)
![01-integrations.png](after/01-integrations.png)
![01-profile.png](after/01-profile.png)
![02-completed.png](after/02-completed.png)
![02-detail.png](after/02-detail.png)
![03-in-progress.png](after/03-in-progress.png)
![03-picture-on-row.png](after/03-picture-on-row.png)
![04-channel.png](after/04-channel.png)
![04-outputs.png](after/04-outputs.png)
![05-activity.png](after/05-activity.png)
![05-picture-in-collabiq.png](after/05-picture-in-collabiq.png)
![06-document.png](after/06-document.png)
![06-removed.png](after/06-removed.png)
![07-dashboard.png](after/07-dashboard.png)
![08-table-view.png](after/08-table-view.png)
![09-filtered.png](after/09-filtered.png)
![10-after-reload.png](after/10-after-reload.png)
![11-items.png](after/11-items.png)
![12-item-in-work.png](after/12-item-in-work.png)
![13-people-no-cost.png](after/13-people-no-cost.png)
![14-not-found.png](after/14-not-found.png)
![14-person-id-ignored.png](after/14-person-id-ignored.png)
![15-not-found.png](after/15-not-found.png)
![16-bea-documents.png](after/16-bea-documents.png)
![failure.png](after/failure.png)
