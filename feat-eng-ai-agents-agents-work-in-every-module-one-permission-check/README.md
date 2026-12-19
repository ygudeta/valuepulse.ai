# Agents work in every module: one permission-checked tool set over MCP and REST

Pull request: https://github.com/ygudeta/valuepulse.ai/pull/73

## After (on the branch)

![after journey](after/journey.gif)

Steps:

1. Developer connects the agent: initialize and list the tools
2. The agent finds data: glossary, KPIs, lineage and certification
3. The agent queries the data read-only; a long result is cut and says so
4. The agent reads dashboard tiles
5. The agent writes a document and reads it back
6. The agent reports to a channel it belongs to; another channel refuses it
7. Admin opens the agent page and its Tools panel
8. Admin opens the audit log: one row per call, refusals with their reason
9. The API reference page, generated from the same catalogue
10. The document is in WorkIQ
11. The agent's post is in CollabIQ, with the agent badge

Full recording: [MP4 (download)](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/feat-eng-ai-agents-agents-work-in-every-module-one-permission-check-after.mp4) · [full-length GIF](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/feat-eng-ai-agents-agents-work-in-every-module-one-permission-check-after.gif) (GitHub doesn't play videos stored in a repository)

Screenshots:

![07-tools-panel.png](after/07-tools-panel.png)
![08-audit-log.png](after/08-audit-log.png)
![08-audit-refusal.png](after/08-audit-refusal.png)
![09-api-reference.png](after/09-api-reference.png)
![10-document.png](after/10-document.png)
![11-collab-channel.png](after/11-collab-channel.png)
![failure.png](after/failure.png)
