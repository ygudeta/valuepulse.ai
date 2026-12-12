Ruling: W10 build stops at the database migration; the owner decides · the factory guard blocks builders from adding or editing migrations (including the model snapshot), and W10 needs two new tables (AgentProfiles, AgentEvents) · cost if wrong: one more build round

## DO NOT MERGE OR RUN THIS BRANCH AS IT IS
Chat (posting with @mentions, the people list), mail send, meeting create/update and comment assignment now read the
new tables. Without the migration those existing features would fail on a real database.

## What the owner needs to do (either one)
1. Let the W10 builder add the migration (lift the guard for this ticket), or
2. Add it yourself in this worktree, then apply it to the ticket's database (not the dev database):
   dotnet ef migrations add AgentTriggers --project backend/ValuePulse.Backend/ValuePulse.Backend.API.csproj --context AppDbContext
   dotnet ef database update --project backend/ValuePulse.Backend/ValuePulse.Backend.API.csproj --context AppDbContext --connection "<slot database from .factory/db>"

The builder session was also refused `dotnet ef migrations add`, so it needs that permission as well for option 1.
The model and indexes are already in AppDbContext.

## State
- Written and compiling: model, trigger service, agent API, admin API, webhook endpoint, schedule worker, hooks in
  chat, mail, meetings and comments, receipts API.
- Not written: any frontend (agent page, receipts, pickers), new tests.
- Not done: recordings. No trigger has ever been run. All acceptance items remain passes:false.
- tools/verify.sh: api build PASS, agent tests PASS (160), integration tests PASS (243). These are existing tests only.
