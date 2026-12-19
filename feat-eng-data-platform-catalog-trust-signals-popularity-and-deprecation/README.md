# Catalog trust signals: popularity and deprecation with a replacement

Pull request: https://github.com/ygudeta/valuepulse.ai/pull/81

## After (on the branch)

![after journey](after/journey.gif)

Steps:

1. Two factory-test tables are queried, the busier one is certified
2. Explorer search: certified and much-used first, usage as counts
3. Steward opens Deprecate on the legacy table and sees what still uses it
4. Enter the reason, a retire date and the replacement, then confirm
5. The list and the asset page show Deprecated with reason, date and Use this instead
6. Explorer autocomplete lists the deprecated table last, marked, and warns when picked
7. PulseIQ: typing @ lists the certified asset first and marks the deprecated one
8. PulseIQ answers about the deprecated table with the warning and the replacement
9. Steward restores it: badges, warnings and the replacement link disappear
10. The test data is removed

Full recording: [MP4 (download)](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/feat-eng-data-platform-catalog-trust-signals-popularity-and-deprecation-after.mp4) · [full-length GIF](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/feat-eng-data-platform-catalog-trust-signals-popularity-and-deprecation-after.gif) (GitHub doesn't play videos stored in a repository)

Screenshots:

![02-explorer-search-ranked.png](after/02-explorer-search-ranked.png)
![03-deprecate-dialog-blocked.png](after/03-deprecate-dialog-blocked.png)
![04-deprecate-dialog-filled.png](after/04-deprecate-dialog-filled.png)
![05-asset-page-banner.png](after/05-asset-page-banner.png)
![05-products-deprecated.png](after/05-products-deprecated.png)
![05-replacement-opened.png](after/05-replacement-opened.png)
![06-explorer-deprecated-last.png](after/06-explorer-deprecated-last.png)
![06-explorer-deprecated-warning.png](after/06-explorer-deprecated-warning.png)
![07-pulseiq-mention-list.png](after/07-pulseiq-mention-list.png)
![08-pulseiq-answer-warning.png](after/08-pulseiq-answer-warning.png)
![09-explorer-restored.png](after/09-explorer-restored.png)
![09-products-restored.png](after/09-products-restored.png)
![10-cleaned-up.png](after/10-cleaned-up.png)
![failure.png](after/failure.png)
