# Rulings and open gaps: agent hiring and fleets

## Rulings
- Ruling: `main` is not merged into this branch · the unattended session's permission mode refused `git merge`, and working
  around it was not an option · cost if wrong: conflicts (about 50 commits) must be resolved, and every check rerun,
  before this can merge.
- Ruling: parts (b), (c) and (d) are built on this one branch · the owner asked for the whole acceptance list; the spec
  recommends four PRs · cost if wrong: one large auth and access review instead of four small ones.
- Ruling: skill profiles, company roles and company limits live in the document store · no database migration · cost if
  wrong: add relational tables and move the data.
- Ruling: fleet changes refuse every service-account token, including integrations that hold role management · the spec
  says so · cost if wrong: an outside sync that used one must run as a signed-in person.
- Ruling: statement rows are worked out from the recorded AI usage when read, with amount 0 in the CSV · no second charge,
  no change to closed statements · cost if wrong: a renamed or deleted agent reads differently in an old month.
- Ruling: a `Dept` table row that names no bot applies to every bot of that department (its team name when no row gives it
  a department); a row no bot takes is listed in the result · the responsibilities table is per department · cost if
  wrong: an agent shows another group's "Can" and "Cannot" text (descriptive only, it grants nothing).

## Not done or not verified
- A tool listed on a profile is not marked "no access" when the agent role does not permit it.
- The import is tested on made-up files only. It was not run on the real organization folder, so how it reads that
  folder's tables is unverified. A bot's department comes from a `Dept` column; without one it is the team name.
- No automated test for company-role isolation (A31); no journey step closes a month to show statement rows (A13).
- Deleting an agent's account on the Users screen still removes it outright (QA finding, not an acceptance item).
- A model with no catalog price still counts as $0 against budgets.
