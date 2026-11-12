/**
 * ValuePulse BFF auth test harness.
 * Login: top-level navigation only. Session/logout: fetch with credentials.
 */

const STORAGE_KEY = "bffAuthTestApiBase";

const CONFIG = {
  get API_BASE() {
    const saved = sessionStorage.getItem(STORAGE_KEY);
    return saved != null ? saved.trim() : "";
  },
  set API_BASE(value) {
    const v = (value || "").trim();
    if (v) sessionStorage.setItem(STORAGE_KEY, v);
    else sessionStorage.removeItem(STORAGE_KEY);
  },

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
  el.className = "status status--" + kind;
  el.textContent = message;
}

function renderResolvedUrls() {
  const el = document.getElementById("resolvedUrls");
  const base = CONFIG.API_BASE || "(same origin)";
  el.textContent =
    "Login: " +
    base +
    "/bff/login/google?returnUrl=… · Session: " +
    base +
    "/bff/session · Antiforgery: " +
    base +
    "/bff/antiforgery";
}

function bffLogin(provider) {
  const q = new URLSearchParams({ returnUrl: CONFIG.RETURN_URL });
  window.location.href = apiUrl("/bff/login/" + provider) + "?" + q.toString();
}

async function checkSession() {
  showStatus("muted", "Calling GET /bff/session…");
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
    if (res.status === 401) {
      showStatus("muted", "Not signed in (401). Use a provider above, or sign out cleared.");
      elOut.innerHTML = "<pre>" + escapeHtml(text || "{}") + "</pre>";
      return;
    }
    if (!res.ok) {
      showStatus("error", (data && data.message) || res.status + " " + res.statusText);
      elOut.innerHTML = "<pre>" + escapeHtml(JSON.stringify(data, null, 2)) + "</pre>";
      return;
    }
    showStatus("ok", "Authenticated — session cookie is valid.");
    elOut.innerHTML = "<pre>" + escapeHtml(JSON.stringify(data, null, 2)) + "</pre>";
  } catch (e) {
    showStatus("error", String(e.message || e));
  }
}

function escapeHtml(s) {
  const d = document.createElement("div");
  d.textContent = s;
  return d.innerHTML;
}

async function fetchAntiforgery() {
  const res = await fetch(apiUrl("/bff/antiforgery"), {
    credentials: "include",
    headers: { Accept: "application/json" },
  });
  const data = await res.json().catch(() => ({}));
  if (!res.ok) {
    throw new Error(data.message || res.status + " " + res.statusText);
  }
  const headerName = data.headerName || "X-XSRF-TOKEN";
  const token = data.token;
  if (!token) throw new Error("No antiforgery token in response");
  return { headerName, token };
}

async function logout() {
  showStatus("muted", "Signing out…");
  try {
    const { headerName, token } = await fetchAntiforgery();
    const res = await fetch(apiUrl("/bff/logout"), {
      method: "POST",
      credentials: "include",
      headers: {
        Accept: "application/json",
        "Content-Type": "application/json",
        [headerName]: token,
      },
    });
    const text = await res.text();
    let data = {};
    try {
      data = text ? JSON.parse(text) : {};
    } catch {
      data = { raw: text };
    }
    if (!res.ok) {
      showStatus("error", (data && data.message) || text || res.statusText);
      return;
    }
    showStatus("ok", "Signed out.");
    document.getElementById("result").innerHTML = "";
    await checkSession();
  } catch (e) {
    showStatus("error", String(e.message || e));
  }
}

function bind() {
  document.getElementById("btnGoogle").addEventListener("click", () => bffLogin("google"));
  document.getElementById("btnGithub").addEventListener("click", () => bffLogin("github"));
  document.getElementById("btnMicrosoft").addEventListener("click", () => bffLogin("microsoft"));
  document.getElementById("btnSession").addEventListener("click", () => checkSession());
  document.getElementById("btnLogout").addEventListener("click", () => logout());

  const input = document.getElementById("apiBase");
  input.value = CONFIG.API_BASE;
  document.getElementById("btnSaveApi").addEventListener("click", () => {
    CONFIG.API_BASE = input.value;
    input.value = CONFIG.API_BASE;
    renderResolvedUrls();
    showStatus("ok", "API base saved.");
  });

  const qApi = new URLSearchParams(window.location.search).get("api");
  if (qApi) {
    CONFIG.API_BASE = decodeURIComponent(qApi);
    input.value = CONFIG.API_BASE;
  }

  renderResolvedUrls();
  checkSession();
}

document.addEventListener("DOMContentLoaded", bind);
