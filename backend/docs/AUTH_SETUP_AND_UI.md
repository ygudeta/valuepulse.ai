# ValuePulse authentication: provider setup and SPA UI guide

This document explains how to register **Google**, **GitHub**, and **Microsoft (Entra ID)** applications, configure the **ValuePulse API** (BFF-style **server OAuth** plus **cookie session**), and wire a **frontend** that uses **`credentials: 'include'`** for API calls. It is written so you (or an LLM) can follow it end-to-end.

---

## Part A: How the auth flow works (mental model)

1. The SPA performs a **top-level navigation** (or `window.location`) to the API:
   - `GET /bff/login/google?returnUrl=<encoded SPA URL>`
   - `GET /bff/login/microsoft?returnUrl=...`
   - `GET /bff/login/github?returnUrl=...`
2. The API returns **302** to the IdP; the user signs in at Google / Microsoft / GitHub. **`client_secret`** values stay on the server.
3. The IdP redirects back to **callback URLs on the API host**, e.g. `https://api.example.com/signin-google` (exact paths are fixed in `Program.cs` / auth configuration).
4. The API exchanges the code, **links** the external identity to `UserDB` / `UserExternalLogin` (same rules as before: email match, optional auto-provision), and creates an **httpOnly cookie** session (`Authentication:Bff:Cookie:CookieName`, default `ValuePulse.Auth`).
5. The API **302** redirects the browser to **`returnUrl`** (allowlisted host + optional path rules under `Authentication:Bff`).
6. The SPA calls the API with **`fetch(url, { credentials: 'include' })`** so the session cookie is sent (requires **correct CORS**: explicit origins + `AllowCredentials`).
7. **CSRF**: for cookie-authenticated **unsafe** HTTP methods (POST, PUT, PATCH, DELETE), the SPA must obtain a token from **`GET /bff/antiforgery`** and send it in the header the API returns (default **`X-XSRF-TOKEN`**).
8. **Bearer JWT**: `Authorization: Bearer` is still supported for non-browser clients; the default authentication scheme picks Bearer when the header is present, otherwise cookie.
9. **SignalR**: with cookie auth, the browser sends the session cookie on negotiate/WebSocket when the cookie is **same-site** eligible with the API host. You can still pass **`?access_token=`** for Bearer during migration.

**Legacy:** `POST /auth/google|microsoft|github` now returns **410 Gone**; use the BFF login routes above.

---

## Part B: Prerequisites

- A **fixed SPA origin** in development (e.g. `http://localhost:5173` for Vite, `http://localhost:3000` for CRA/Next dev). You will register this exact URL with each provider.
- **HTTPS** in production for the SPA and API (OAuth providers expect secure redirect URIs in production).
- A **User** row in your database whose **email** matches the account you will use to sign in (unless you enable **auto-provision** in `Authentication:Provisioning`).

---

## Part C: Google — BFF (OAuth code via Web client)

### C1. Create a Google Cloud project

1. Go to [Google Cloud Console](https://console.cloud.google.com/).
2. Create a project (or pick an existing one).
3. **APIs & Services → OAuth consent screen**
   - Choose **External** (unless you use Google Workspace only).
   - Fill app name, user support email, developer contact.
   - Add scopes if the consent screen asks; for basic sign-in, openid/email/profile style scopes are typical.
4. **APIs & Services → Credentials → Create credentials → OAuth client ID**
   - Application type: **Web application**.
   - **Authorized JavaScript origins**: your SPA origins, e.g. `http://localhost:5173`, and production `https://app.yourdomain.com`.
   - **Authorized redirect URIs**: only needed if you use redirect-based OAuth in the SPA (depends on library). Many Google web flows use popup/one-tap and still benefit from correct JS origins.
5. Copy the **Client ID** (ends with `.apps.googleusercontent.com`).

### C2. Configure the API (BFF)

Use a **Web** OAuth client. **Authorized redirect URIs** must include your API callback, e.g. `https://<api-host>/signin-google` (and local dev HTTPS URL).

Store **Client ID** and **Client secret** under **`Authentication:Bff:Google`** (use User Secrets in development):

```json
"Authentication": {
  "Bff": {
    "Google": {
      "ClientId": "YOUR_CLIENT_ID.apps.googleusercontent.com",
      "ClientSecret": "YOUR_SECRET"
    }
  }
}
```

For token validation of **legacy** mobile/CLI paths you can still maintain `Authentication:Google:ClientIds` if needed.

### C3. SPA checklist (Google)

- Trigger login with **`GET /bff/login/google?returnUrl=<SPA URL>`** (top-level navigation).
- You **do not** need GIS on the SPA for the BFF path; you may still use a public Google client id for other features.

---

## Part D: GitHub — BFF (OAuth code, confidential client)

### D1. Create a GitHub OAuth App

1. GitHub → **Settings** (your account or organization) → **Developer settings** → **OAuth Apps** → **New OAuth App**.
2. **Application name**: e.g. `ValuePulse (Dev)`.
3. **Homepage URL**: your SPA URL, e.g. `http://localhost:5173`.
4. **Authorization callback URL**: **`https://<api-host>/signin-github`** (exact path the API uses).
5. Register the app → copy **Client ID** and **Client secret** → store under **`Authentication:Bff:GitHub`** (never ship secrets to a browser bundle).

### D2. Scopes (GitHub)

The BFF flow requests **`read:user`** and **`user:email`** server-side. Without a verified email, linking to `UserDB` may fail.

### D3. Configure the API

```json
"Authentication": {
  "GitHub": {
    "UserAgent": "YourProductName/1.0"
  },
  "Bff": {
    "GitHub": {
      "ClientId": "YOUR_CLIENT_ID",
      "ClientSecret": "YOUR_CLIENT_SECRET"
    }
  }
}
```

### D4. SPA flow (GitHub)

1. Navigate to **`GET /bff/login/github?returnUrl=...`** on the API.
2. No GitHub **client_secret** in the SPA; code exchange runs on the API.

---

## Part E: Microsoft Entra ID (Azure AD) — BFF (OpenID Connect)

### E1. App registration

1. Go to [Azure Portal](https://portal.azure.com/) → **Microsoft Entra ID** → **App registrations** → **New registration**.
2. **Name**: e.g. `ValuePulse API (BFF)`.
3. **Supported account types**:
   - **Accounts in any organizational directory and personal Microsoft accounts** → maps to tenant `common`.
   - Or restrict to single tenant and use that tenant’s GUID in **`Authentication:Bff:Microsoft:TenantId`**.
4. **Redirect URI**: **Web** → e.g. `https://<api-host>/signin-microsoft` (local dev: your API HTTPS base + `/signin-microsoft`).
5. Create a **client secret** in **Certificates & secrets** and store it in **`Authentication:Bff:Microsoft:ClientSecret`**.

### E2. API (OpenIdConnect)

The API uses the v2.0 authority `https://login.microsoftonline.com/<tenant>/v2.0` with scopes `openid profile email`.

### E3. Configure the API

```json
"Authentication": {
  "Microsoft": {
    "TenantId": "common",
    "ClientIds": []
  },
  "Bff": {
    "Microsoft": {
      "ClientId": "YOUR_APPLICATION_CLIENT_ID",
      "ClientSecret": "YOUR_CLIENT_SECRET",
      "TenantId": "common"
    }
  }
}
```

### E4. SPA (Microsoft)

- Navigate to **`GET /bff/login/microsoft?returnUrl=...`**.
- You **do not** need MSAL in the SPA for this primary flow.

## Part F: ValuePulse API configuration (all providers)

### F1. JWT signing (first-party API tokens)

```json
"Jwt": {
  "Issuer": "ValuePulse.Backend",
  "Audience": "ValuePulse.Api",
  "SigningKey": "USE_A_LONG_RANDOM_SECRET_AT_LEAST_32_CHARACTERS",
  "AccessTokenExpirationMinutes": 60
}
```

- **Never** commit production secrets. Use **User Secrets**, **Key Vault**, or environment variables.
- `ApiJwtOptions` is validated at startup (`ValidateOnStart`).

### F2. Provisioning (optional)

```json
"Authentication": {
  "Provisioning": {
    "AutoProvisionUsers": false,
    "DefaultCompanyId": null,
    "DefaultRoleId": null,
    "BlockedUserStatuses": [ "inactive", "disabled" ]
  }
}
```

- If `AutoProvisionUsers` is `true`, set **both** `DefaultCompanyId` and `DefaultRoleId` to valid database IDs.

### F3. CORS + Origin gate

```json
"Cors": {
  "PlatformOrigins": [ "https://app.yourdomain.com", "http://localhost:5173" ],
  "EmailOrigins": [ "https://valuepulse.ai" ]
}
```

- Default policy uses **explicit origins** + **`AllowCredentials`** (required for cookie sessions from a cross-origin SPA).
- **`OriginGate`** enforces the same allowlist for browser `Origin` headers on API traffic. OAuth callbacks and `/bff/*` are exempt via `OriginGate:ExemptPathPrefixes` (see `appsettings.json`).

### F4. Database

- Apply EF migrations so `UserExternalLogin` exists.
- Ensure a **`UserDB`** row exists with the same **email** you will use to sign in, **or** enable auto-provision.

### F5. BFF return URL allowlist + CSRF

`Authentication:Bff` controls cookie name/expiry and per-provider OAuth credentials. Important keys:

- **`AllowedReturnUrlHosts`**: host[:port] values allowed for absolute `returnUrl` (e.g. `localhost:5173`, `app.example.com`).
- **`DefaultReturnUrl`**: used when `returnUrl` is missing or invalid.
- **`AllowedReturnUrlPathPrefixes`**: optional path guard for relative `returnUrl` values.
- Hosts derived from **`Cors:PlatformOrigins`** are also accepted for return URLs when resolving relative paths.

For mutating HTTP methods while using the session cookie, call **`GET /bff/antiforgery`** first and echo the returned token in **`X-XSRF-TOKEN`** (see `Program.cs` antiforgery configuration).

### F6. Operational notes

- **Hangfire** `/hangfire` uses HTTP Basic auth when `HangfireDashboard:User` / `Password` are set; in **Development**, the dashboard is allowed without basic credentials if those are empty (configure credentials for production).
- **SignalR** hubs require an authenticated user; prefer same-site cookie layout with the API or pass `access_token` for Bearer.

## Part G: Prompt for an LLM to build the authentication UI

Copy everything inside the block below into your LLM chat as the **system or user specification**. Adjust stack names (React/Vue/Svelte) and paths as needed.

```text
You are building the authentication experience for a product called ValuePulse. The backend is already implemented.

## Product context
- Users sign in with Google, Microsoft (Entra), and/or GitHub via **server-hosted OAuth** on the ValuePulse API (BFF).
- SPA triggers **top-level navigation** to:
  - GET /bff/login/google?returnUrl=<url-encoded SPA landing URL>
  - GET /bff/login/microsoft?returnUrl=...
  - GET /bff/login/github?returnUrl=...
- After redirect back from the IdP, the API sets an **httpOnly cookie** on the **API host** and redirects to `returnUrl` (allowlisted).
- All subsequent browser API calls must use **fetch(..., { credentials: 'include' })** so cookies are sent; CORS must list the SPA origin and allow credentials.
- For cookie-authenticated **POST/PUT/PATCH/DELETE**, call **GET /bff/antiforgery** first and send the returned token in header **X-XSRF-TOKEN** (name echoed in JSON).
- Optional: non-browser clients can still use **Authorization: Bearer** JWTs issued by internal tooling (`IAccessTokenIssuer`); the API accepts Bearer **or** cookie based on the presence of the Authorization header.
- **SignalR**: cookie auth when same-site; otherwise support `?access_token=` during migration.

## Visual and UX goals (non-negotiable)
- Beautiful, modern, distinctive UI—not generic “AI slop” aesthetics. Choose a cohesive art direction (typography, color, spacing, motion) and stick to it.
- Creative but restrained: subtle micro-interactions (e.g. button press, success checkmark), tasteful gradients or depth, optional dark/light toggle if it fits the design system.
- Fully responsive: mobile-first layouts, comfortable tap targets, readable line lengths.
- Accessible: WCAG 2.1 AA-minded contrast, visible focus states, semantic HTML, labels for inputs, keyboard navigable modals, aria-live for async errors.
- Robust: explicit loading, empty, and error states; retry where safe; never leave the user stuck after a failed redirect.
- Secure:
  - Session is an **httpOnly cookie** on the API host; do **not** invent parallel token storage unless security review approves.
  - Never log session cookies, provider secrets, or antiforgery tokens to console in production builds.
  - Use HTTPS in production; enforce strict Content Security Policy headers on the hosting side where possible.
  - Implement **logout** via **`POST /bff/logout`** with antiforgery header + credentials; guard routes so dashboard pages require a valid session.

## Pages / flows to implement
1. **Landing or app shell** with clear “Sign in” entry.
2. **Sign-in** with three actions: **navigate** the browser (full page) to `GET {API}/bff/login/google|microsoft|github?returnUrl=<encoded return>` — not XHR (OAuth needs top-level redirect).
3. **Return handling**: on the post-login page, assume the session cookie is already set; optionally verify via **`GET {API}/bff/session`** with credentials.
4. **Authenticated data fetching**: global `fetch`/`axios` wrapper with **`credentials: 'include'`**; for mutating calls, refresh antiforgery from **`GET /bff/antiforgery`** and send **X-XSRF-TOKEN**.
5. **Logout**: **`POST /bff/logout`** with credentials + antiforgery token; then clear any SPA client state.

## Engineering constraints
- Use the SPA framework already chosen for the repo (state: ___). If none, use React + TypeScript + Vite.
- Type-safe wrappers for **BFF login URLs**, **`/bff/session`**, **`/bff/antiforgery`**, **`/bff/logout`**.
- Environment-based configuration only (no hard-coded production URLs).

## Deliverables
- Source code with README section documenting local dev: provider app IDs, redirect URIs, env vars, and how to run against the API.
- Minimal automated tests or manual test checklist for the three providers and logout.

Make the UI feel premium, fast, and trustworthy for enterprise data users.
```

---

## Part H: Quick reference — API endpoints and config keys

| Provider   | Browser login entry                         | Callback on API (IdP config)     | Secrets / config |
|-----------|---------------------------------------------|-----------------------------------|------------------|
| Google    | `GET /bff/login/google?returnUrl=…`         | `https://<api>/signin-google`    | `Authentication:Bff:Google:ClientId`, `ClientSecret` (optional legacy `Authentication:Google:ClientIds` for Bearer validators) |
| Microsoft | `GET /bff/login/microsoft?returnUrl=…`     | `https://<api>/signin-microsoft`  | `Authentication:Bff:Microsoft:ClientId`, `ClientSecret`, `TenantId` |
| GitHub    | `GET /bff/login/github?returnUrl=…`         | `https://<api>/signin-github`      | `Authentication:Bff:GitHub:ClientId`, `ClientSecret`; `Authentication:GitHub:UserAgent` for API calls |

Shared: `Jwt` (Bearer), `Authentication:Provisioning`, `Authentication:Bff` (cookie + return URL rules), `Cors:PlatformOrigins`, `OriginGate:ExemptPathPrefixes`.

**Legacy (removed):** `POST /auth/*` → **410 Gone**.

---

## Part I: Security checklist before production

- [ ] Strong random `Jwt:SigningKey` in a secret store; rotate policy defined.
- [ ] `Cors:PlatformOrigins` lists only real frontends; never `*` with credentials.
- [ ] OAuth redirect URIs on each IdP match the API callback paths (`/signin-*`).
- [ ] `Authentication:Bff` secrets only in secret store; not in SPA bundles.
- [ ] Hangfire dashboard protected in production (`HangfireDashboard` user/password).
- [ ] TLS everywhere; HSTS on API host.
- [ ] Cookie-authenticated mutating routes covered by antiforgery (SPA sends **X-XSRF-TOKEN**).

---

## Part J: Troubleshooting

| Symptom | Things to check |
|--------|-------------------|
| `400` on `/bff/login` “No allowlisted return URL” | `Authentication:Bff:AllowedReturnUrlHosts`, `DefaultReturnUrl`, and/or `Cors:PlatformOrigins`. |
| Microsoft login fails / no email claim | Ensure app registration is **Web** with redirect to `/signin-microsoft`; scopes include `email`; user has a mailbox / UPN. |
| GitHub login fails “verified email” | OAuth app must request `user:email`; user must have a verified email on GitHub. |
| `403` on POST after login | Missing or stale **X-XSRF-TOKEN**; call **`GET /bff/antiforgery`** again. |
| CORS errors | `Cors:PlatformOrigins` includes your SPA origin; use `credentials: 'include'`. |
| “No ValuePulse user linked” | Create `UserDB` with matching email or enable auto-provision with defaults. |

---

## Related documentation

- [GOVERNANCE_PERMISSION_CATALOG.md](./GOVERNANCE_PERMISSION_CATALOG.md) — scopes and permission keys exposed at **`GET /enums/permissions`**, how **`RoleDB.Scopes`** maps to **`scope`** claims on the session / JWT.

---

*This file lives in the repo at `docs/AUTH_SETUP_AND_UI.md`. Update redirect URLs and secrets as your environments change.*
