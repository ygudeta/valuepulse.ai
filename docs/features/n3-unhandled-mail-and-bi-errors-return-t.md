# Safe error responses for mail and dashboard failures (N3)

## User need
Someone reading mail or opening a dashboard needs a short, plain message when something fails. An error response must never expose their sign-in token, request headers, stack traces or server paths.

## The bug
- When the mail server drops the connection, `GET /collab/mail/folders` returns 500 with an 11.8 KB developer error page. It contains the stack trace, server paths and the caller's `Authorization: Bearer` token.
- `GET /bi/{id}` for a dashboard that does not exist returns the same page instead of 404.
- Causes: mail protocol errors are not mapped (`CollabController.Run`), the dashboard lookup throws instead of returning nothing (`ArangoGraphService.GetBoardByIdAsync`), and there is no global error handler, so Development serves the developer page.

## Journey
Setup on the local slot: the signed-in user has a CollabIQ mailbox. For the failure, point `Collab:ImapHost` / `Collab:ImapPort` at a local listener that accepts each connection and closes it at once (a small script in `.factory/`). A closed port is not enough: that path is already handled.

1. Open the Mail screen (`/collab/mail`).
2. The screen shows "The mail server isn't reachable." and no stack trace, path or token.
3. Open `/bi/factory-test-missing`.
4. The screen shows a short error message; the request answers 404.
5. Restore the mail settings. Mail folders and messages load, and an existing dashboard opens.

Before the fix, record steps 1-4 to show the failure (the response status and content type in the step notes; never put a token or the error page text in evidence).

## What to build
1. **Mail endpoints** (`/collab/mail/*`): a dropped connection, protocol error, not-connected, I/O error or timeout answers **503**, `application/problem+json`, with `message` = "The mail server isn't reachable.". Log a warning. This includes the attachment download, which does not go through `Run` today. Keep the existing mappings (refused sign-in 502, unreachable socket 502, missing folder 404, `CollabException` statuses).
2. **Global handler**: any other unhandled exception, anywhere, answers **500** `application/problem+json` with a generic title and a `traceId`. No exception type or message, stack, path or header. The full exception is logged on the server under that trace id, without request headers.
3. **Developer error page**: never served, in any environment.
4. **Missing dashboard**: `GetBoardByIdAsync` returns null for "document not found" only; other database errors still throw. Check every caller handles null (including the dashboard background jobs).

## Rulings
- No configuration switch to turn the developer page back on · the owner's security rule says never echo headers or paths in any environment · developers read the server log by trace id instead.
- I/O errors and timeouts map to the mail message only on mail endpoints · chat and recording endpoints use the same controller and would be mislabelled · those fall to the generic 500.
- No `UseStatusCodePages` · it would change the bodies of existing empty 401, 403 and 404 responses and is not needed for this bug · some empty error bodies stay empty.
- Mail errors are problem+json that also carries `message` · the app already reads `message` · none expected.

## Acceptance criteria
See `.factory/acceptance.json` (A1-A9).

## How this beats the market
No market research file exists for this ticket, so no market comparison is claimed. The goals are: plain messages on screen, nothing sensitive in any error, and a trace id that links a generic error to the server log.

## User flow
```mermaid
flowchart TD
  A[Open Mail] --> B{Mail server answers?}
  B -- yes --> C[Folders and messages]
  B -- no --> D[The mail server isn't reachable]
  E[Open a dashboard link] --> F{Dashboard exists?}
  F -- yes --> G[Dashboard]
  F -- no --> H[Short error message, 404]
```

## Metric
No error response in the server's use contains `Bearer `, `HEADERS` or a stack frame; repeating the QA sweep finds none.

## Out of scope
- Retrying or queueing mail while the server is down.
- Redesigning the Mail or dashboard error states.
- Changing how other endpoints report errors they already handle.

## Risk
Touches `Program.cs` (the request pipeline) and security behaviour of error responses: **owner approval needed**. No migrations, settings files, CI or deletes. If F3 (same missing global handler) has merged first, extend its handler instead of adding a second one.
