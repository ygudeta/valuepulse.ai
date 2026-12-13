# Integration tests run against the local test database

## User need
Developers and the factory's verify step rely on `backend/ValuePulse.Backend.IntegrationTests` to catch API regressions. About 40 tests start `WebApplicationFactory<Program>` (through `Infrastructure/TestWebFactory.cs`) and fail while the host starts, at `Program.cs:942` (`app.UseHangfireDashboard`). Two causes:
- The test configuration points at a staging Postgres host that no longer exists (DNS error), so Hangfire storage cannot connect.
- Hangfire has no test storage, so every host start tries to reach Postgres.

Those 40 tests say nothing about the code until the host can start on a machine with no cloud access.

## Journey
Reproduces the bug, then shows it gone.
1. From the repo root run `dotnet test backend/ValuePulse.Backend.IntegrationTests` and record the pass/fail/skip counts, and which tests fail at host start.
   Before the fix: about 40 tests fail with a host-start exception at `Program.cs:942` caused by a Postgres name-resolution error.
2. Change the test host only (`TestWebFactory` and other files under `backend/ValuePulse.Backend.IntegrationTests`):
   - Connection strings used by the test host (including `HangFireConnection`) point at the local development Postgres, or at a Testcontainers or in-memory replacement where a test allows it. The connection string is supplied through the factory's in-memory overrides or an environment variable, not by editing settings files.
   - Hangfire uses in-memory storage when running under the test host, so no Postgres connection is made for jobs. Recurring-job registration at startup must not throw.
   - If the host cannot be switched without a small seam in `Program.cs` (for example, skipping Postgres storage when the environment is `Testing`), that seam is allowed only if it changes nothing when the environment is not `Testing`. The builder records a Ruling saying so.
3. Run `dotnet test backend/ValuePulse.Backend.IntegrationTests` again.
4. Run the production host journey (`journey.mjs` on the app slot) and confirm the app still loads and the Hangfire dashboard path still requires authentication.
Expected at the end: no test fails with the old DNS error or at `Program.cs:942`. The number of the 40 that now pass is reported. Each one that still fails is listed with its real reason (for example a missing local database, a missing external service, or a genuine product bug). Tests that fail for reasons unrelated to this ticket are not fixed here.

## Acceptance criteria
Mirrors `.factory/acceptance.json`.
- A1 reproduce: before the change, the recorded run shows the host-start failure at `Program.cs:942` with the DNS error.
- A2 after the change no test fails with that DNS error or a Hangfire storage connection error at host start.
- A3 the test host does not use the staging host name in any connection string.
- A4 Hangfire runs on in-memory storage in the test host only.
- A5 production configuration is unchanged: no edits to `appsettings*.json`, deployment files, secrets or CI; any `Program.cs` change is inert outside the `Testing` environment.
- A6 no existing test is edited, deleted or weakened; new tests are allowed.
- A7 a new test proves the test host starts and returns a response from a simple endpoint.
- A8 the final report states how many of the 40 pass and gives a reason for each that still fails.
- A9 tests that passed before still pass (no regression nearby), and the backend and Agents test projects still build.
- A10 the app still loads in the production-style journey.

## Metric
Of the roughly 40 tests that failed at host start, the count that now pass, with a reason for each remaining failure. Target: every failure caused by configuration is gone.

## How this beats the market
- Tests run with no cloud access: a new developer or the factory can run the whole suite offline.
- One command, no setup steps beyond the local database already used for development.
- Test jobs run in memory, so tests cannot touch or pollute a shared job store.
- Failures name their real cause instead of a start-up error shared by dozens of tests.

## Out of scope
- Fixing tests that fail for reasons other than the dead host and missing Hangfire storage.
- Changing production connection strings, secrets, migrations, CI or deployment.
- Redesigning the job system or the test project layout.
- Adding a CI database service.

## Risk
Test-focused change under `backend/ValuePulse.Backend.IntegrationTests`. The only production-side exposure is an optional `Program.cs` seam, which must be inert outside the `Testing` environment. It touches none of: auth, access policy, secrets, migrations, CI, deployment, deletes. Settings files are off limits to builders (rule 3), so connection strings are supplied from code. No owner approval needed by path; if the builder finds a settings file must change, they write a Ruling and the owner decides.
