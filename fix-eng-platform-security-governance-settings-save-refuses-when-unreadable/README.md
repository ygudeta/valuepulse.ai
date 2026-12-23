# Governance settings: saving the access default, sign-in, directory or MFA settings while the store is unreadable must not wipe the other settings

Pull request: https://github.com/ygudeta/valuepulse.ai/pull/127

## Before (the problem, on the unchanged code)

![before journey](before/journey.gif)

Steps:

1. Governance page (context only)
2. Running the unreadable-settings tests against main (before the fix)
3. Bug: the saves write over the empty stand-in (Certified sources only, sign-in tenants, directory and MFA settings lost)

Full recording: [MP4 (download)](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-platform-security-governance-settings-save-refuses-when-unreadable-before.mp4) · [full-length GIF](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-platform-security-governance-settings-save-refuses-when-unreadable-before.gif) (GitHub doesn't play videos stored in a repository)

Screenshots:

![01-governance.png](before/01-governance.png)
![03-tests-fail-on-main.png](before/03-tests-fail-on-main.png)

## After (on the branch)

![after journey](after/journey.gif)

Steps:

1. Open Access management → Data access
2. Set Certified sources only to On (the control that must survive)
3. Change the access default to Restricted
4. Reload the page
5. Put the settings back (Certified sources only Off, access default as before)

Full recording: [MP4 (download)](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-platform-security-governance-settings-save-refuses-when-unreadable-after.mp4) · [full-length GIF](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/fix-eng-platform-security-governance-settings-save-refuses-when-unreadable-after.gif) (GitHub doesn't play videos stored in a repository)

Screenshots:

![02-certified-on.png](after/02-certified-on.png)
![03-access-changed.png](after/03-access-changed.png)
![04-after-reload.png](after/04-after-reload.png)
![05-restored.png](after/05-restored.png)
