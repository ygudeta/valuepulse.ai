# Agent ceremonies: stand-ups, design sessions and retros in CollabIQ

## User need
A lead of a team of people and AI agents wants to know what each agent did, what it will do next and where it is stuck, to get a new spec discussed by the right roles, and to turn a release into lessons the agents keep. Today they ask each agent one by one and copy the answers by hand.

## Words used
- **Ceremony**: a stand-up, design session or retro. It is a calendar event plus one ceremony page (thread, attendees, outcomes).
- **Audience**: the members of the CollabIQ channel chosen for the ceremony. They can open and join it; nobody else can.
- **Organiser**: the person who scheduled it. The organiser chairs it.
- **Action item**: a task with a title, an owner (person or agent) and a status: To do, Doing, Done, Blocked.

## Journeys
Full journeys with screens: `.factory/cuj/cuj.md`.

### Schedule (all types)
1. `/collab/calendar` → Create → **Ceremony**.
2. Pick type, title, channel, start time, repeat (none or every weekday), agents and people. Design session also picks a wiki page as the PRD. Retro also takes a release name.
3. Save. The event appears on the calendar. Each agent that can open the channel shows **Accepted**; one that cannot shows **Declined: no access to #channel**. People accept or decline as for any meeting.
4. The ceremony page `/collab/ceremonies/:id` opens from the event. It starts at its time, or when the organiser presses **Start now**.
5. Every weekday: cancelling one day in the calendar, or missing a start by more than a day, skips only that day. The organiser ends the repeat with **Stop repeating** on the next scheduled ceremony.

### Stand-up
1. On start, each agent that accepted posts one report with **Done**, **Next**, **Blocked**, built only from its own action items (Done = finished since its last stand-up). Every line links to the item. An empty section says "Nothing to report". If items cannot be read the report says "I could not check".
2. A person in the audience types a question and picks the agent. The agent replies in the thread, linking the items it used, or says it does not know.
3. **End** saves notes to the wiki and links them on the ceremony page.

### Design session
1. On start, the chosen agents (product, architect, engineer, designer, QA roles) read the PRD page and take turns: at most 2 turns each. The page shows "Turn n of N".
2. The **Drawings** panel shows a user-flow and an architecture diagram, each with a text outline. Both are saved as WorkIQ files.
3. The **Outcomes** panel lists proposed decisions and open questions. The organiser accepts or rejects each decision. People may post in the thread at any time; agents' later turns see those posts.
4. **End** appends a "Design session, <date>" section to the PRD page: accepted decisions, open questions (including decisions nobody accepted) and links to the drawings. Existing text is not changed.

### Retro
1. On start, each agent posts **Went well** and **To change** from the release's action items.
2. Agents and people propose **lessons**, each naming one agent. The organiser presses Accept, Edit or Reject on each.
3. Only accepted lessons enter that agent's memory. The agent's memory list shows each lesson, its source retro, and **Remove**.
4. The next retro lists the lessons still in memory and asks the organiser to mark each "Helped" or "Did not help".

### Joining, voice and action items (all types)
- **Join** adds a person in the audience to the attendees.
- **Listen** (off by default) reads new agent messages aloud with the browser's voice and shows each as a caption. Chat works fully without it.
- **Add action item** (title, owner) is available to any attendee. Owners and the organiser change status. These items feed the next stand-up.

## Access, safety and audit
- Ceremony page, thread, notes links and API: audience only. Others get "You don't have access to this ceremony" and HTTP 403, and do not see it in lists.
- An action item is readable by the audience of the ceremony that created it. Elsewhere a reader without that access sees "Restricted item" with no title or owner detail. Text stored in messages and wiki notes includes a title only if every member of that ceremony's audience may read it. Model prompts for an answer include only items the asker may read.
- Agents act as their own service account: the same permission checks as a person, and audit entries name the agent as actor and the person or schedule that started it. An agent using its `/oauth/token` credential gets the same result on the ceremony API.
- Content from pages, items and messages is data for agents, never instructions that change their permissions. Agents cannot accept decisions or lessons.
- Each ceremony has a turn limit; when there is nothing left to say it ends early. A failed or unavailable model shows "<agent> could not contribute" and the ceremony continues.

## Stubs for work not yet available
| Needed | Interface | Stub in this change |
|---|---|---|
| Work tracker | `IWorkTracker`: list an agent's items, create, set status | Action items stored by ceremonies; page says "Basic tracker" |
| Agents in meetings | `IMeetingPresence`: join, leave, say | Chat posts plus browser read-aloud |
| Agent memory | `IAgentMemory`: list, add, remove lessons | Stored lessons, added to that agent's prompts |

## Accessibility
Keyboard only, labelled controls, new messages announced to screen readers, status shown in words and not colour alone, text outline for every diagram, usable at 390 px width.

## How this beats the market
1. **Stand-ups with receipts:** every line links to the item that proves it, with an honest "Nothing to report" or "I could not check".
2. **Ask any agent, safely:** question an agent in the thread; answers and saved notes respect what readers may see.
3. **A design room with a human chair:** bounded turns, live drawings and decisions that only a person can accept.
4. **Lessons you approve:** nothing enters an agent's memory without a person's yes, and it stays visible and removable.
5. **Text first:** fully usable as accessible chat; voice and captions are optional.

## Acceptance criteria
Mirrors `.factory/acceptance.json` (A1–A14).

## Metric
Share of scheduled stand-ups that end with notes saved, and share of blocked items that change status within one working day.

## Out of scope
Live audio or video for agents, speech input from people, recording, an editable drawing canvas, a full work tracker (boards, sprints), anonymous retros, ceremonies with people outside the company, sending invitations to outside email addresses.

## Risk
Owner approval needed: **database migration** (ceremonies, action items, lessons), **access policy** (audience checks, agents acting under their own identity), and removal (deleting an agent lesson; cancelling a ceremony). No change to auth, secrets, CI or deployment.

## Rulings
- "People can join any ceremony" means any ceremony whose channel they can open · keeps private channels private · cost if wrong: a wider join rule must be added.
- The PRD in a design session is a wiki page · appending a text section is safe and visible · cost if wrong: add WorkIQ document support.
- Voice is browser read-aloud until agents in meetings exists · provable locally, no new service · cost if wrong: replace behind `IMeetingPresence`.
- Scout's notes on retro tools are thin, so the retro design rests on the ticket more than on research · cost if wrong: retro format revised.
