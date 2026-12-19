# Ask PulseIQ about your company's work: tasks, epics, blockers and agents

## User need
A team lead or member wants to ask PulseIQ plain questions about work ("what is blocked in my team", "what did Ana finish last week", "which epics are at risk", "what did agents do yesterday and what did it cost") and get a counted, linked answer instead of reading the board.

## What already exists (reuse it, do not rebuild)
- `WorkTrackerService.ParseQuestion` / `IsWorkQuestionAsync` / `AskAsync` (`backend/ValuePulse.Backend/Services/WorkTracker/WorkAnswers.cs`) already answers five wordings: blocked, needs me, who is working on X, what is X doing, what did X finish this week. It runs the permission-checked board queries as the asker, groups cards by person, caps at 20 with a "more" count, handles "no access", unknown name, and "more than one matches".
- `SearchHub.WorkTrackerAnswerAsync` routes those questions before the model; the chat stores only the question and the cards are read when shown, as the viewer (`FormatWorkDto`, `frontend/src/modules/work/WorkAnswer.tsx`).
- `ItemFilter` already has Blocked, Mine, NeedsMe, Agents, Recent, Assignee, Status, Type. Cost comes from `WorkRecorded.CostsAsync`. Epics come from `WorkItemEpics`.
- Tests: `PulseIqWorkAnswerTests.cs`.

This ticket extends that route ("work") with the missing questions, dates, cost, filters shown in words and follow-ups. Counting and picking cards stays in C# queries; the model never produces a count or a card.

## Journey
1. In PulseIQ, type "what is blocked in my team". Expected: summary with the exact count, a line "Filter used: ..." in plain words, a table of cards (each card links to /workiq/work), and chips for follow-ups.
2. Type "what did Ana finish last week". With two Anas, PulseIQ asks which one and offers both as choices; picking one gives the cards moved to Done in the stated date range (Monday to Sunday of last week, in the asker's time zone).
3. Type "which epics are at risk". Expected: the rule used ("a child card is blocked or overdue"), the count of epics, and per epic the blocked and overdue child cards.
4. Type "what did agents do yesterday and what did it cost". Expected: cards finished by AI agents yesterday, per agent counts, the summed recorded cost, and how many cards have no cost recorded.
5. Follow up with "only mine" or "by person". Expected: the previous filter is kept, the new part is added, and the filter line says so.
6. Also supported: "what is overdue" (due date before today, not Done).
7. Sign in as a user with less access (13 Bea Business). The same questions show only what the Work page shows that person.

## How this beats the market
1. Every answer states the exact count from a structured board query and the filter in plain words, so a person can check it against the board.
2. One question covers people and AI agents together, with the recorded agent cost next to the work and a clear note when a card has no cost.
3. Every row is a card linking to /workiq/work, and answers follow the same visibility rules as the Work page, so chat never shows more than the board.
4. Follow-ups keep the filters ("only mine", "by person"); an unknown or ambiguous name gets a clarifying question, never a guess.
5. Read-only by design: chat answers and links, and never creates or edits cards, so answers are safe to trust and audit.

## Acceptance criteria
Mirrors `.factory/acceptance.json`. CUJs with screens: `.factory/cuj/cuj.md`.

## Metric
Share of PulseIQ work questions answered from the board route with a count and filter line (target: all matching questions), and how often a person opens a card from an answer. Wrong counts reported against the board: zero.

## Out of scope
- Creating, editing, moving or assigning cards from chat.
- Free-form questions the route cannot parse into a filter (they go to normal PulseIQ routing; the route never guesses).
- New cost tracking: only the cost already recorded on cards is shown.
- Changes to the Work page itself.

## Risk
None. No auth, access policy, settings, migrations, CI or deletes. Visibility reuses the existing Work access checks and must not widen them.
