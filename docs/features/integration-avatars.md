# Integration avatars

## User need
An administrator who manages integrations (connected apps, CI jobs, MCP clients, AI agents) wants to give each one a profile picture, so people can tell agents apart from each other and from colleagues at a glance in CollabIQ and in lists. Today integrations show only initials, and `PUT /users/{id}` refuses service accounts ("Change integrations under Access management → Integrations") while the Integrations API has no image field.

## Design (for the builder)
- Dedicated endpoints under the integration, kept separate from the JSON `PATCH` so file validation is simple:
  - `PUT /access/integrations/{id}/avatar` — body `{ "image": "<base64 or data URL>" }`. Replaces the picture.
  - `DELETE /access/integrations/{id}/avatar` — removes it (blob deleted, `Image` set to null).
- Stored the same way as person pictures: blob in the main container, file name in `Users.Image`, URL resolved with the same helper that `UsersController` uses. No new table and no migration.
- Validation is on the decoded bytes, not on the declared type: PNG or JPEG magic bytes, at most 256 KB (262,144 bytes) decoded. SVG, GIF, WebP, HTML, empty or undecodable input is rejected with 400 and a plain message. The stored file name gets the extension for the detected type (never from user input).
- Same permission and scoping as the other integration changes: `roles:roleUpdate` (`CanEdit`); the target must be a non-deleted `Kind == "service"` user of the caller's company, otherwise 404.
- Audit: `AccessEventLog` events `sp.avatar.set` and `sp.avatar.remove` (target `ServicePrincipal`, no image data in the detail).
- `RowAsync` returns `image` (resolved URL or null) on every integration row, so the Integrations list and the PATCH/PUT responses carry it.
- Everywhere a person's image is returned today (user lists, Access management lists, CollabIQ member lists and message authors) an integration's image is returned the same way, since it is the same `Users.Image` column. Where CollabIQ currently renders initials only for a member or author that has an image, it renders the picture (initials stay as the fallback when there is no image or it fails to load).

## Journey
1. Sign in as the owner. Open Access management → Integrations.
2. Open an AI agent integration (for example the one that posts in #ai-factory).
3. Choose "Add picture", pick a PNG or JPEG under 256 KB. The picture appears on the integration row immediately.
4. Open CollabIQ → #ai-factory.
5. Expected at the end: the agent's messages show the new picture next to the author name; the member list shows it too. Back in Integrations, "Remove picture" returns it to initials.

## Acceptance criteria
Mirrors `.factory/acceptance.json`.
- A1 Set a PNG picture via the Integrations screen; the row shows it.
- A2 `PUT /access/integrations/{id}/avatar` with a valid JPEG returns 200 and the row has an `image` URL.
- A3 A file over 256 KB is rejected (400).
- A4 SVG, GIF, WebP and non-image data are rejected (400), including an SVG sent with a PNG name or content type.
- A5 A caller without role-update permission gets 403 and nothing changes.
- A6 An integration of another company, a person's id, or a deleted integration gets 404.
- A7 `DELETE .../avatar` removes the picture; the row and CollabIQ fall back to initials.
- A8 Replacing a picture deletes the previous blob.
- A9 Set and remove each write an audit event with actor and target, and no image data.
- A10 The picture shows next to the agent's messages and in member lists in CollabIQ #ai-factory.
- A11 The picture shows in Access management lists where the integration appears.
- A12 `PUT /users/{id}` for a service account still refuses; person picture behaviour is unchanged.
- A13 No migration, and nothing else on the existing integration endpoints changes (name, role, status, secrets).

## Metric
Share of AI agent integrations with a picture set (target: all agents posting in CollabIQ within a week of release), and zero uploads accepted that are not PNG/JPEG.

## Out of scope
- Cropping or resizing in the browser or server; people upload a ready image.
- Pictures for roles, departments or other entity kinds.
- Changing how person pictures are uploaded or limited.
- Image moderation beyond type and size checks.

## Risk
Touches access management (integration changes by role permission) and adds an audit event type. No auth policy change, no secrets, no migration, no deletion of data beyond the replaced image blob. Treat as owner-approval because it is on the access/integration path: **list: IntegrationsController (access)**.
