# Ontology versions and branches: draft, compare, propose, merge, restore

Pull request: https://github.com/ygudeta/valuepulse.ai/pull/110

## After (on the branch)

![after journey](after/journey.gif)

Steps:

1. The owner opens the certified ontology and starts a branch
2. On the branch the owner renames Molecule; the certified version is untouched
3. Questions and MCP still use the old certified model
4. Compare shows the change in plain words, certified left and branch right
5. The owner proposes the branch for review and cannot approve their own proposal
6. A second branch from the certified version edits the same entity
7. Bea has no manage rights: she can read the proposal but not approve or merge
8. Ana opens the proposal, reads Compare and asks for a change
9. Ana approves and merges the second branch: the certified version number goes up
10. The owner sees the comment, the branch is editable again, and proposes it once more
11. Ana approves; the certified version changed meanwhile, so only the conflicting item is listed
12. Ana keeps the branch's version; nothing uses the renamed item, so the impact list says so
13. The version list shows every version; Ana restores the first one with a reason

Full recording: [MP4 (download)](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/feat-eng-data-platform-ontology-versions-and-branches-draft-compare-pro-after.mp4) · [full-length GIF](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/feat-eng-data-platform-ontology-versions-and-branches-draft-compare-pro-after.gif) (GitHub doesn't play videos stored in a repository)

Screenshots:

![01-branch-banner.png](after/01-branch-banner.png)
![01-certified-ontology.png](after/01-certified-ontology.png)
![01-start-branch.png](after/01-start-branch.png)
![02-renamed-on-branch.png](after/02-renamed-on-branch.png)
![04-compare.png](after/04-compare.png)
![05-proposed.png](after/05-proposed.png)
![06-start-branch.png](after/06-start-branch.png)
![07-no-manage-rights.png](after/07-no-manage-rights.png)
![08-changes-requested.png](after/08-changes-requested.png)
![08-manager-compare.png](after/08-manager-compare.png)
![09-after-first-merge.png](after/09-after-first-merge.png)
![09-merge-clean.png](after/09-merge-clean.png)
![10-comment-visible.png](after/10-comment-visible.png)
![11-conflict.png](after/11-conflict.png)
![12-merge-ready.png](after/12-merge-ready.png)
![12-merged.png](after/12-merged.png)
![13-restore.png](after/13-restore.png)
![13-restored.png](after/13-restored.png)
![13-version-list.png](after/13-version-list.png)
