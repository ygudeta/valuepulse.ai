/**
 * ValuePulse BFF auth demo — top-level navigation to /bff/login/{provider}.
 *
 * Register IdP redirect/callback URLs on the API host, e.g. https://api.example.com/signin-google
 * (see docs/AUTH_SETUP_AND_UI.md).
 */

const CONFIG = {
  /** API origin (no trailing slash). Empty = same origin as this page. */
  API_BASE: "",

  /**
   * Where this demo expects the user to land after login (must be allowlisted).
   * Defaults to this page URL without hash/query.
   */
  get RETURN_URL() {
    const u = new URL(window.location.href);
    u.search = "";
    u.hash = "";
    return u.href;
  },
};

function apiUrl(path) {
  const base = CONFIG.API_BASE.replace(/\/$/, "");
  return base + path;
}

function showStatus(kind, message) {
  const el = document.getElementById("status");
  el.hidden = false;
  el.className = "status status--" + kind;
  el.textContent = message;
}

function bffLogin(provider) {
  const q = new URLSearchParams({ returnUrl: CONFIG.RETURN_URL });
  window.location.href = apiUrl("/bff/login/" + provider) + "?" + q.toString();
}

async function checkSession() {
  showStatus("pending", "Calling GET /bff/session…");
  const elOut = document.getElementById("result");
  elOut.innerHTML = "";
  try {
    const res = await fetch(apiUrl("/bff/session"), {
      credentials: "include",
      headers: { Accept: "application/json" },
    });
    const text = await res.text();
    let data = null;
    try {
      data = text ? JSON.parse(text) : null;
    } catch {
      data = { raw: text };
    }
    if (!res.ok) {
      showStatus("error", (data && data.message) || res.status + " " + res.statusText);
      return;
    }
    showStatus("ok", "Session cookie is valid.");
    elOut.innerHTML = "<pre class=\"result\">" + JSON.stringify(data, null, 2) + "</pre>";
  } catch (e) {
    showStatus("error", String(e.message || e));
  }
}

function bind() {
  document.getElementById("btnGoogle").addEventListener("click", () => bffLogin("google"));
  document.getElementById("btnMicrosoft").addEventListener("click", () => bffLogin("microsoft"));
  document.getElementById("btnGithub").addEventListener("click", () => bffLogin("github"));
  document.getElementById("btnSession").addEventListener("click", () => checkSession());

  const qApi = new URLSearchParams(window.location.search).get("api");
  if (qApi) {
    CONFIG.API_BASE = decodeURIComponent(qApi);
    showStatus("pending", 'Using API base from query: "' + CONFIG.API_BASE + '"');
  }
}

document.addEventListener("DOMContentLoaded", bind);
