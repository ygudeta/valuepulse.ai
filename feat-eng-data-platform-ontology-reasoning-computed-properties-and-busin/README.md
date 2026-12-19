# Ontology reasoning: computed properties and business rules that explain themselves

Pull request: https://github.com/ygudeta/valuepulse.ai/pull/92

## After (on the branch)

![after journey](after/journey.gif)

Steps:

1. Open the ontology and the Account entity
2. Add a computed property and describe it in plain words
3. Edit the draft: the loan status, the threshold, and a condition added and removed
4. Preview the matches and check them against a direct count
5. A count compared with a word is refused, naming the rule, the property and the expected type
6. Save the property
7. A rule that depends on itself through another is refused, naming both
8. The property is a column in the Data tab; its true rows equal the preview count
9. Ask why: every condition, the object's own values and the path followed
10. Ask PulseIQ how many accounts are at risk
11. Ask PulseIQ why one account is at risk
12. Use the property as an automation condition and test it
13. Restrict the Loan type to owners, for the user-13 check

Full recording: [MP4 (download)](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/feat-eng-data-platform-ontology-reasoning-computed-properties-and-busin-after.mp4) · [full-length GIF](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/feat-eng-data-platform-ontology-reasoning-computed-properties-and-busin-after.gif) (GitHub doesn't play videos stored in a repository)

Screenshots:

![01-data-tab.png](after/01-data-tab.png)
![02-drafted.png](after/02-drafted.png)
![03-edited.png](after/03-edited.png)
![04-preview-and-check.png](after/04-preview-and-check.png)
![05-type-error.png](after/05-type-error.png)
![07-cycle-error.png](after/07-cycle-error.png)
![08-data-column.png](after/08-data-column.png)
![09-why-match.png](after/09-why-match.png)
![09-why-no-match.png](after/09-why-no-match.png)
![10-pulseiq-count.png](after/10-pulseiq-count.png)
![11-pulseiq-why.png](after/11-pulseiq-why.png)
![12-automation-preview.png](after/12-automation-preview.png)
![failure.png](after/failure.png)
