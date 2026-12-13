# Meet with AI agents (agents-in-meetings)

## User need
The owner of a company where people and AI agents work side by side wants to invite agents to a CollabIQ meeting like colleagues, hear what each is working on, and ask them questions. Agents are accounts of kind service named "... (AI agent)", hold "Agent · ..." roles and act through their own credentials.

## Scope of this slice (owner request 2026-12-11)
Works before the voice work: calendar invite, automatic acceptance, joining the room, chat status updates, chat Q&A. Later slices: "Standup with agents" started from a project, agents taking turns by voice, agent screen-sharing a tracker board, spoken questions via open-source speech-to-text.

## Journey
1. Open CollabIQ Calendar, New event "Standup with agents", tomorrow 9:00.
2. In the guest picker type a name: Atlas, Relay and Tempo appear with avatar and an "AI agent" badge, next to people. Add all three, save.
3. Open the event: each agent shows Accepted. Each agent's own calendar lists the event.
4. At the start time, open the meeting room: the agents are participants with name and picture and each posts a short status in the meeting chat about its open work items and recent activity.
5. Type "@Relay what is left on the org chart?" in the meeting chat. Relay answers in chat from its own work items.
Expected at the end: three agents Accepted, three status messages, one answer from Relay labelled "(AI agent)".

## How this beats the market
1. An agent is a named participant with its own picture and label, not a hidden note-taker.
2. Several agents with their own credentials and roles in one meeting, invited from the normal calendar picker.
3. Status comes from real work items and recent activity, so updates are about actual work.
4. Questions typed in chat are answered by the agent within its own role, never beyond it.
5. Every join, update and answer is audited under the agent's own account, always labelled "(AI agent)".

## Acceptance criteria
Mirrors `.factory/acceptance.json`: A1 picker lists agents with badge; A2 auto-accept; A3 agent's calendar; A4 agents join; A5 status updates; A6 Q&A reply; A7 permission to invite; A8 agents cannot invite; A9 role limits; A10 audit; A11 spoken updates fallback; A12 regression for people.

## Metric
Share of meetings with an agent invited that show all agents Accepted and a status message within 2 minutes of the start; questions answered per meeting.

## Out of scope
Project-started standups, turn-taking by voice, agent screen share, spoken questions, agents inviting others, external (non-company) agents.

## Risk
Touches access policy (agent actions limited to their role), audit log and probably a migration for agent meeting participation: owner approval needed.
