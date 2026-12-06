"""Small ValuePulse API client shared by the seed scripts (Python 3 standard library only).

Where:   VP_API_URL (setup.sh: <app>/api) or VP_URL; default http://localhost:5276 — the API, not the web app.
Who, first match wins:
  VP_TOKEN                          a bearer token
  VP_TOKEN_FILE                     a file holding one (re-read on every call)
  VP_CLIENT_ID + VP_CLIENT_SECRET   an integration (Access management → Integrations), OAuth client credentials
  VP_SIGNIN_URL                     setup.sh's one-time administrator sign-in link (./setup.sh signin-link): the link
                                    is opened once and the browser session it starts (cookies, ~10 KB in chunks) is
                                    used like a browser would, with the Origin of VP_APP_URL and the antiforgery token
"""
import http.cookiejar
import json
import os
import sys
import time
import urllib.error
import urllib.parse
import urllib.request

URL = (os.environ.get("VP_API_URL") or os.environ.get("VP_URL") or "http://localhost:5276").rstrip("/")
_cached = {"token": None, "until": 0.0}


class _AnyCookiePolicy(http.cookiejar.DefaultCookiePolicy):
    """Sends Secure cookies to http://localhost too (browsers treat localhost as a secure context; Python doesn't)."""
    def return_ok_secure(self, cookie, request):
        return True


class _NoRedirect(urllib.request.HTTPRedirectHandler):
    """The sign-in link answers with a redirect to the web app: the session cookies are in that answer already."""
    def redirect_request(self, req, fp, code, msg, headers, newurl):
        return None


class _Session:
    jar = http.cookiejar.CookieJar(policy=_AnyCookiePolicy())
    opener = urllib.request.build_opener(urllib.request.HTTPCookieProcessor(jar))
    signin = urllib.request.build_opener(urllib.request.HTTPCookieProcessor(jar), _NoRedirect())
    headers = None


class ApiError(Exception):
    def __init__(self, status, body, what):
        self.status, self.body = status, body
        msg = body.get("message") or body.get("error_description") or body.get("error") or body.get("raw") or body
        super().__init__(f"{what}: HTTP {status}: {str(msg)[:400]}")


def _send(req, timeout, opener=None):
    opener = opener or (_Session.opener if _Session.headers is not None else urllib.request.build_opener())
    try:
        with opener.open(req, timeout=timeout) as r:
            raw = r.read()
            try:
                return r.status, (json.loads(raw) if raw else {})
            except ValueError:
                return r.status, {"raw": raw[:500].decode("utf-8", "ignore")}
    except urllib.error.HTTPError as e:
        raw = e.read()
        try:
            return e.code, json.loads(raw) if raw else {}
        except ValueError:
            return e.code, {"raw": raw[:500].decode("utf-8", "ignore")}
    except urllib.error.URLError as e:
        raise ApiError(0, {"message": str(e.reason)}, f"{req.get_method()} {req.full_url}")


def _raw(method, path, body=None, token=None, ctype="application/json", timeout=600):
    headers = {"accept": "application/json", "content-type": ctype}
    if token:
        headers["authorization"] = "Bearer " + token
    elif _Session.headers:
        headers.update(_Session.headers)
    data = body if isinstance(body, (bytes, type(None))) else json.dumps(body).encode()
    return _send(urllib.request.Request(URL + path, method=method, data=data, headers=headers), timeout)


def _session_signin():
    link = os.environ["VP_SIGNIN_URL"]
    parts = urllib.parse.urlsplit(link)
    origin = (os.environ.get("VP_APP_URL") or f"{parts.scheme}://{parts.netloc}").rstrip("/")
    _Session.headers = {}  # from here on requests go through the cookie jar
    status, res = _send(urllib.request.Request(link, headers={"accept": "text/html"}), 120, _Session.signin)
    if status >= 400 and status not in (301, 302, 303, 307, 308) or not list(_Session.jar):
        sys.exit(f"seed: the sign-in link didn't start a session (HTTP {status}): {res.get('message') or res}")
    status, af = _send(urllib.request.Request(URL + "/bff/antiforgery", headers={"accept": "application/json"}), 60)
    _Session.headers = {"origin": origin, "referer": origin + "/"}
    if status == 200 and af.get("token"):
        _Session.headers[af.get("headerName") or "X-XSRF-TOKEN"] = af["token"]


def token():
    """A bearer token, or None when calls go through the signed-in session (VP_SIGNIN_URL)."""
    if os.environ.get("VP_TOKEN"):
        return os.environ["VP_TOKEN"].strip()
    if os.environ.get("VP_TOKEN_FILE"):
        path = os.environ["VP_TOKEN_FILE"]
        if not os.path.exists(path) or os.path.getsize(path) == 0:
            sys.exit(f"seed: no token in {path}")
        return open(path).read().strip()
    cid, secret = os.environ.get("VP_CLIENT_ID"), os.environ.get("VP_CLIENT_SECRET")
    if cid and secret:
        if _cached["token"] and time.time() < _cached["until"]:
            return _cached["token"]
        body = urllib.parse.urlencode({"grant_type": "client_credentials", "client_id": cid, "client_secret": secret}).encode()
        status, res = _raw("POST", "/oauth/token", body, ctype="application/x-www-form-urlencoded")
        if status != 200:
            raise ApiError(status, res, "sign-in with VP_CLIENT_ID/VP_CLIENT_SECRET")
        _cached.update(token=res["access_token"], until=time.time() + int(res.get("expires_in", 600)) - 60)
        return _cached["token"]
    if os.environ.get("VP_SIGNIN_URL"):
        if _Session.headers is None:
            _session_signin()
        return None
    sys.exit("seed: set VP_SIGNIN_URL, VP_TOKEN, VP_TOKEN_FILE or VP_CLIENT_ID + VP_CLIENT_SECRET (see seed/README.md)")


def call(method, path, body=None, ok=(200, 201, 202, 204), timeout=600, what=None):
    status, res = _raw(method, path, body, token(), timeout=timeout)
    if ok and status not in ok:
        raise ApiError(status, res if isinstance(res, dict) else {"raw": str(res)}, what or f"{method} {path}")
    return res


def data(res):
    """The payload of a {data: …} envelope (or the response itself)."""
    return res.get("data", res) if isinstance(res, dict) else res
