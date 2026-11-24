# `auth-demo` — BFF login (static)

Vanilla **HTML + CSS + JavaScript**. The browser navigates to **`GET /bff/login/{provider}?returnUrl=...`** on the API; OAuth completes on the server; the session is an **httpOnly cookie** on the API host.

## How to run

1. Serve via the ASP.NET API (`UseStaticFiles`): `https://localhost:<port>/auth-demo/index.html`.
2. Do **not** open `index.html` via `file://`.
3. Edit **`app.js`** → **`CONFIG.API_BASE`**: usually `""` when the demo is on the same origin as the API; otherwise set the full API origin (no trailing slash), e.g. `https://api.yourdomain.com`.
4. **IdP apps**: register **callback URLs on the API**, not on this static path, for example:
   - `https://<api-host>/signin-google`
   - `https://<api-host>/signin-microsoft`
   - `https://<api-host>/signin-github`
5. **Secrets**: set **`Authentication:Bff:*`** `ClientId` / `ClientSecret` in user secrets or Key Vault (never in the SPA).
6. **CORS**: `Cors:PlatformOrigins` must include the exact origin of this page; use **`fetch(..., { credentials: 'include' })`** for API calls after login.
7. **CSRF**: for cookie-authenticated **POST/PUT/PATCH/DELETE**, obtain a token from **`GET /bff/antiforgery`** and send it in the header name returned (default **`X-XSRF-TOKEN`**). See `docs/AUTH_SETUP_AND_UI.md`.
8. **Return URL allowlist**: `Authentication:Bff:AllowedReturnUrlHosts`, `DefaultReturnUrl`, and/or `Cors:PlatformOrigins` (hosts are merged into the allowlist).

## Optional URL override

`?api=https://your-api-host` sets `CONFIG.API_BASE` without editing files.

## Files

| File         | Purpose                |
|-------------|------------------------|
| `index.html`| Buttons + session check|
| `styles.css`| Layout                 |
| `app.js`    | **`CONFIG` + logic**   |
