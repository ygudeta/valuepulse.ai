Ruling: W10 still stops at the database migration; the owner decides · the factory guard blocks builders from adding migrations (tried once in round 2 and was refused), and W10 needs two new tables · cost if wrong: one more build round

## DO NOT MERGE OR RUN THIS BRANCH AS IT IS
Chat (posting with @mentions, the people list), the document people list, chat edit/delete, meeting cancel and comment
edit/delete read the new tables. Without the migration those existing features fail on a real database. The
in-memory tests cannot show this.

## What the owner needs to do, in this order
1. Merge main into this branch, or allow `git merge` for the builder. Main now has its own agent screens and rules
   (see "to_do_when_main_is_merged" in build.json).
2. Allow `dotnet ef` for this ticket, or run it in this worktree after the merge:
   dotnet ef migrations add AgentTriggers --project backend/ValuePulse.Backend/ValuePulse.Backend.API.csproj --context AppDbContext
   Commit it. Apply it to the ticket's own database (name in .factory/db.log), not the dev database.

Then a build round fits the branch to main's agent rules, updates and runs .factory/journey.mjs (never run so far)
and A1-A17 can be recorded.

## Other rulings made in round 2
- A signed webhook body already seen makes no second event, whatever its delivery id · the id header is not signed ·
  cost if wrong: a sender that repeats an identical body on purpose gets one event.
- Mail the system writes (notices, reports, meeting notes) wakes no agent · it caused double wake-ups · cost if wrong:
  an automation that mails an agent is ignored.
- An agent's chat posts never add members · injected text must not change who can read · cost if wrong: add by hand.
- For agent actions that are not a reply, the loop step follows the furthest-along event of the last 10 minutes ·
  a chain must not restart itself · cost if wrong: a loop stop earlier than needed.
- New UI text is plain English, not locale keys (as the integration picture buttons are) · cost if wrong: a follow-up.
