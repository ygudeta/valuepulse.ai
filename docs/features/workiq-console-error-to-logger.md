# WorkIQ failures go to the app logger, not Console.Error (S01011)

## User need
The on-call engineer and the company's admins watch the application log (levels, structured fields, the sinks ops monitor). Four WorkIQ failures bypass it and print to the process's standard error instead, so they cannot be filtered, alerted on or found by file or user. Some of them also hide something the user feels: a file whose in-file comments cannot be read opens with no comments and no trace, and a failed team lookup quietly falls back to cached team keys. People using WorkIQ must see no change; the people running it must be able to see why.

## Journey (reproduces the bug)
1. Sign in to a local app slot and open WorkIQ (Work files). Use a file named `factory-test ...` that the test user can open.
2. Make the in-file comments of that file unreadable (the test does this by making the comments read throw; on the slot, a file whose stored comments cannot be read).
3. Open the file. It opens as before, showing the file with no comments.
4. Look at the slot's backend output and application log.
5. Today (bug): the failure is a plain line on stderr (`WorkIQ: in-file comments of <id>: ...`), with no log level and no fields, and nothing in the application log.
6. After the fix: the file view is identical, stderr has no `WorkIQ:` line, and the application log holds a Warning entry with the file id as a field and the exception attached.

## Behaviour after the fix
Each of these five `Console.Error.WriteLine` calls becomes `LogWarning` with a message template, ids as named fields and the exception passed as the exception argument (not interpolated into the text):
- `WorkIqService.cs:395`, team lookup failed in `TeamKeysAsync`. Fields: company id, user id. Fallback unchanged: return the cached keys, or an empty list; access is never widened. Use the existing `ILogger<WorkIqService>` (already used near lines 796 and 802).
- `WorkIqComments.cs:125`, in-file comments of a file cannot be read. Field: file id. The read still returns no comments and the file still opens. `WorkIqComments` gets an `ILogger<WorkIqComments>`.
- `WorkIqMentionScan.cs:52`, mention scan failed. Field: file id. The class is static: it takes an `ILogger` parameter (the caller at `WorkIqService.cs:933`, `Queue`, passes its own logger). The scan still runs in the background and never blocks the save.
- `WorkIqController.cs:769`, access request not sent. Fields: file id, user id, and the reason text returned by the notifier. `WorkIqController.cs:771`, access request failed. Fields: file id, user id; exception attached. The response to the requester (`sent = true`, rate limit, silent return) is unchanged. The logger is resolved from the request's services before the background task starts (the task must not use the request-scoped controller after it returns).
- Never log file contents, comment text, mention text, the access-request message, names or emails. Only ids and the reason/exception.

## Acceptance criteria
Mirrors `.factory/acceptance.json`.
- A1 Test first (fails on main): in backend/ValuePulse.Backend.IntegrationTests, make the team lookup throw (the access team service registered in the service's provider throws), call `TeamKeysAsync`, with a test logger capturing entries and `Console.Error` redirected. Assert one Warning entry with the exception attached and the user id in its fields, and that `Console.Error` received nothing.
- A2 In the same test the person gets no team keys (empty list on a cold cache, cached keys on a warm cache), and a file shared only with a team they belong to is still not readable by them: access is not widened.
- A3 A second test makes the in-file comments read throw: a Warning with the file id is captured, nothing on `Console.Error`, and the call returns an empty comment list instead of throwing.
- A4 A third test runs the mention scan with a failing dependency: a Warning with the file id is captured through the logger passed in, nothing on `Console.Error`.
- A5 A fourth test covers the access request: when the notifier reports it could not send, or throws, a Warning with file id and user id is captured, nothing on `Console.Error`, and the HTTP response is still `sent = true`.
- A6 In none of the captured entries or the console does a marker placed in the file's name, comment text, mention text and request message (`factory-test-marker-...`) appear.
- A7 No `Console.Error` or `Console.Write*` call remains in the four files above.
- A8 UI (recording, same before and after): on a local slot, open a `factory-test` WorkIQ file whose comments cannot be read. It opens, its content is shown, and the comments pane shows no comments and no error, in both recordings. Before: a `WorkIQ: in-file comments` line on stderr; after: none there, a Warning in the log (noted in build.json).
- A9 Nearby behaviour intact: a file with readable comments still lists them; a normal access request still records and notifies; a normal mention still notifies; existing WorkIQ tests and the backend build pass unchanged.

## Metric
Count of WorkIQ failures written to stderr: from 4 kinds (5 call sites) to 0. The same failures appear as Warning entries searchable by file id and user id.

## Out of scope
- Other `Console.*` calls elsewhere in the backend.
- Changing the fallback rules, access checks, cache time, rate limits or notification content.
- Retrying failed lookups or telling the user that comments could not be read (a possible later ticket).
- Any UI change.

## Risk
Low. No auth rule, access policy, secrets, settings, migrations, CI or deletes change; team-key fallback behaviour is kept and tested (A2). Touches a security-adjacent method (`TeamKeysAsync`) only in its log call. Backend-only: four source files plus one test file.
