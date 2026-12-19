# PulseIQ checks its own numbers and asks when a question is ambiguous

Pull request: https://github.com/ygudeta/valuepulse.ai/pull/94

## After (on the branch)

![after journey](after/journey.gif)

Steps:

1. Open PulseIQ and pick the Superhero product
2. Ask which publishers have the highest total weight
3. Two readings give different leaders: the card asks
4. Pick the other reading: the answer reruns with it
5. Follow-up in the same thread uses the choice and does not ask again
6. A total over a join that fans out is flagged
7. A clean total is checked
8. A new thread asks again: choices are kept per thread
9. Edit an assumption chip: the answer reruns
10. A follow-up in the same thread keeps the edited assumption (190 cm)
11. A plain list gets no Checked badge

Full recording: [MP4 (download)](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/feat-eng-ai-agents-pulseiq-checks-its-own-numbers-and-asks-when-a-q-after.mp4) · [full-length GIF](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/feat-eng-ai-agents-pulseiq-checks-its-own-numbers-and-asks-when-a-q-after.gif) (GitHub doesn't play videos stored in a repository)

Screenshots:

![02-answer-shown-first.png](after/02-answer-shown-first.png)
![03-which-did-you-mean.png](after/03-which-did-you-mean.png)
![04-rerun-with-choice.png](after/04-rerun-with-choice.png)
![05-followup.png](after/05-followup.png)
![06-differs-by.png](after/06-differs-by.png)
![07-checked.png](after/07-checked.png)
![08-new-thread-asks-again.png](after/08-new-thread-asks-again.png)
![09-chip-edited-rerun.png](after/09-chip-edited-rerun.png)
![09-chips.png](after/09-chips.png)
![09-editing-a-chip.png](after/09-editing-a-chip.png)
![10-followup-keeps-chip-edit.png](after/10-followup-keeps-chip-edit.png)
![11-plain-list.png](after/11-plain-list.png)
![failure.png](after/failure.png)
