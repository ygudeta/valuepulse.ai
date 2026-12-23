# Audit log: searching for % or _ matches the wrong events (LIKE wildcards in the search box are not escaped)

Pull request: https://github.com/ygudeta/valuepulse.ai/pull/126

## Before (the problem, on the unchanged code)

![before journey](before/journey.gif)

Steps:

1. Open Access management → Audit log
2. Type "_" in the search box (only rows containing an underscore)
3. FAILED: "_": 36 of 50 rows (of 50 unfiltered) do not contain it

Full recording: [MP4 (download)](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-platform-security-audit-log-search-escape-like-wildcards-before.mp4) · [full-length GIF](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-platform-security-audit-log-search-escape-like-wildcards-before.gif) (GitHub doesn't play videos stored in a repository)

Screenshots:

![01-audit-log-all.png](before/01-audit-log-all.png)
![02-search-x.png](before/02-search-x.png)
![failure.png](before/failure.png)

## After (on the branch)

![after journey](after/journey.gif)

Steps:

1. Open Access management → Audit log
2. Type "_" in the search box (only events containing an underscore)
3. Type "%" in the search box (only events containing a percent sign, or none)
4. Clear the box: the list is back

Full recording: [MP4 (download)](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-platform-security-audit-log-search-escape-like-wildcards-after.mp4) · [full-length GIF](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-platform-security-audit-log-search-escape-like-wildcards-after.gif) (GitHub doesn't play videos stored in a repository)

Screenshots:

![01-audit-log-all.png](after/01-audit-log-all.png)
![02-search-underscore.png](after/02-search-underscore.png)
![02-search-x.png](after/02-search-x.png)
![03-search-percent.png](after/03-search-percent.png)
![04-cleared.png](after/04-cleared.png)
![failure.png](after/failure.png)
