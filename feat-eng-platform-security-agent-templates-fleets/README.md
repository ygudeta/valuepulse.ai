# Hire agents like employees: skill profiles, a role catalog for every department, and each company's agent fleet

Pull request: https://github.com/ygudeta/valuepulse.ai/pull/48

## After (on the branch)

![after journey](after/journey.gif)

Steps:

1. Open Access management, Agents
2. Hire an agent: skills, person, manager, department, budget, then review everything
3. The list shows status, person, budget, month spend; last activity is Never
4. The agent asks for a token: last activity now shows a date
5. The agent page shows the manager and skill level chosen while hiring
6. Hire a second agent who reports to the first
7. Org chart: responsible person, manager and reports, by department
8. A manager that would make a loop is refused
9. Change the daily budget and responsible person, then reload
10. A $0 daily budget shows Budget reached
11. Pause the agent
12. Paused: new token refused (401), earlier token refused (401)
13. Resume the agent
14. Resumed: a token request succeeds again (200)
15. Retire asks to confirm, then the agent reads Retired with no Resume
16. Retired: token refused (401), reactivation refused (400)
17. Integrations does not list the agents
18. Audit log: each change and who made it
19. Hire one more agent and find it by full name in CollabIQ
20. Clean up: retire that test agent
21. Role catalog: 23 built-in roles by department, with seniority, skills, levels and daily budget
22. Copy a built-in role, change a skill level, save it as a company role
23. Hire an agent from the company role
24. Edit the company role afterwards: the agent hired from it does not change
25. Profile: edit a skill, save, reload and see it kept
26. Profile shows the charter
27. Back office: set the agent limit and monthly agent spend limit for the organisation
28. Agents shows both limits with current use; the Review page shows what is left
29. At the agent limit, Hire is refused and names the limit
30. Back office, Statements: close the last ended month and open a statement
31. Import a copy of the factory files with the import script
32. Agents list shows the imported factory, one agent each for Atlas and Velocity
33. Org chart of the imported agents
34. Profile of Bastion
35. Profile of Aria
36. Profile of Keystone
37. Profile of Canvas
38. Profile of Guardian
39. Profile of Atlas
40. Profile of Velocity

Full recording: [MP4 (download)](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/feat-eng-platform-security-agent-templates-fleets-after.mp4) · [full-length GIF](https://github.com/ygudeta/valuepulse.ai/releases/download/pr-evidence/feat-eng-platform-security-agent-templates-fleets-after.gif) (GitHub doesn't play videos stored in a repository)

Screenshots:

![01-agents.png](after/01-agents.png)
![02-hire-access.png](after/02-hire-access.png)
![02-hire-place.png](after/02-hire-place.png)
![02-hire-review-permissions.png](after/02-hire-review-permissions.png)
![02-hire-review-skills.png](after/02-hire-review-skills.png)
![02-hire-review.png](after/02-hire-review.png)
![02-hire-skills.png](after/02-hire-skills.png)
![02-secret-shown-once.png](after/02-secret-shown-once.png)
![03-list-never-active.png](after/03-list-never-active.png)
![04-list-last-activity.png](after/04-list-last-activity.png)
![05-hired-manager.png](after/05-hired-manager.png)
![05-hired-skill-level.png](after/05-hired-skill-level.png)
![06-hire-access.png](after/06-hire-access.png)
![06-hire-place.png](after/06-hire-place.png)
![06-hire-review.png](after/06-hire-review.png)
![06-hire-skills.png](after/06-hire-skills.png)
![07-org-chart.png](after/07-org-chart.png)
![08-agent-profile.png](after/08-agent-profile.png)
![08-loop-refused.png](after/08-loop-refused.png)
![09-changes-kept.png](after/09-changes-kept.png)
![10-budget-reached.png](after/10-budget-reached.png)
![12-paused.png](after/12-paused.png)
![14-resumed.png](after/14-resumed.png)
![15-retired.png](after/15-retired.png)
![17-integrations.png](after/17-integrations.png)
![18-audit-log-earlier.png](after/18-audit-log-earlier.png)
![18-audit-log-oldest.png](after/18-audit-log-oldest.png)
![18-audit-log.png](after/18-audit-log.png)
![19-hire-access.png](after/19-hire-access.png)
![19-hire-place.png](after/19-hire-place.png)
![19-hire-review.png](after/19-hire-review.png)
![19-hire-skills.png](after/19-hire-skills.png)
![19-people-picker.png](after/19-people-picker.png)
![21-role-catalog-01.png](after/21-role-catalog-01.png)
![21-role-catalog-02.png](after/21-role-catalog-02.png)
![21-role-catalog-03.png](after/21-role-catalog-03.png)
![21-role-catalog-04.png](after/21-role-catalog-04.png)
![21-role-catalog-05.png](after/21-role-catalog-05.png)
![21-role-catalog-06.png](after/21-role-catalog-06.png)
![21-role-catalog-07.png](after/21-role-catalog-07.png)
![21-role-catalog-08.png](after/21-role-catalog-08.png)
![21-role-catalog-09.png](after/21-role-catalog-09.png)
![21-role-catalog-10.png](after/21-role-catalog-10.png)
![21-role-catalog-11.png](after/21-role-catalog-11.png)
![21-role-catalog-12.png](after/21-role-catalog-12.png)
![21-role-catalog-13.png](after/21-role-catalog-13.png)
![21-role-catalog-14.png](after/21-role-catalog-14.png)
![21-role-catalog-15.png](after/21-role-catalog-15.png)
![21-role-catalog-16.png](after/21-role-catalog-16.png)
![22-company-role.png](after/22-company-role.png)
![23-hire-access.png](after/23-hire-access.png)
![23-hire-place.png](after/23-hire-place.png)
![23-hire-review.png](after/23-hire-review.png)
![23-hire-skills.png](after/23-hire-skills.png)
![24-agent-keeps-skills.png](after/24-agent-keeps-skills.png)
![24-company-role-edit.png](after/24-company-role-edit.png)
![24-company-role-edited.png](after/24-company-role-edited.png)
![25-hire-access.png](after/25-hire-access.png)
![25-hire-place.png](after/25-hire-place.png)
![25-hire-review.png](after/25-hire-review.png)
![25-hire-skills.png](after/25-hire-skills.png)
![25-profile-after-reload.png](after/25-profile-after-reload.png)
![26-profile-charter.png](after/26-profile-charter.png)
![27-company-limits.png](after/27-company-limits.png)
![28-limits-on-agents.png](after/28-limits-on-agents.png)
![28-review-remaining-limit.png](after/28-review-remaining-limit.png)
![29-hire-refused-at-limit.png](after/29-hire-refused-at-limit.png)
![30-statements.png](after/30-statements.png)
![32-imported-list-velocity.png](after/32-imported-list-velocity.png)
![32-imported-list.png](after/32-imported-list.png)
![33-imported-org-chart.png](after/33-imported-org-chart.png)
![34-profile-Bastion-seniority.png](after/34-profile-Bastion-seniority.png)
![34-profile-Bastion-skills.png](after/34-profile-Bastion-skills.png)
![34-profile-Bastion-source.png](after/34-profile-Bastion-source.png)
![34-profile-Bastion.png](after/34-profile-Bastion.png)
![35-profile-Aria-limits.png](after/35-profile-Aria-limits.png)
![35-profile-Aria-seniority.png](after/35-profile-Aria-seniority.png)
![35-profile-Aria-skills.png](after/35-profile-Aria-skills.png)
![35-profile-Aria.png](after/35-profile-Aria.png)
![36-profile-Keystone-seniority.png](after/36-profile-Keystone-seniority.png)
![36-profile-Keystone-skills.png](after/36-profile-Keystone-skills.png)
![36-profile-Keystone.png](after/36-profile-Keystone.png)
![37-profile-Canvas-owns.png](after/37-profile-Canvas-owns.png)
![37-profile-Canvas.png](after/37-profile-Canvas.png)
![38-profile-Guardian-owns.png](after/38-profile-Guardian-owns.png)
![38-profile-Guardian.png](after/38-profile-Guardian.png)
![39-profile-Atlas-also.png](after/39-profile-Atlas-also.png)
![39-profile-Atlas.png](after/39-profile-Atlas.png)
![40-profile-Velocity-also.png](after/40-profile-Velocity-also.png)
![40-profile-Velocity.png](after/40-profile-Velocity.png)
![failure.png](after/failure.png)
