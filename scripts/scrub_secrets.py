"""Replaces secret values in the imported tree with placeholders, then fails if anything secret-looking is left."""
import json, os, re, sys

repo = sys.argv[1]
PH = "__SET_VIA_ENV_OR_USER_SECRETS__"
SKIP_DIRS = {".git", "node_modules", "bin", "obj", ".venv"}

SECRET_KEY = re.compile(r"(?i)(password|pwd|secret|clientsecret|apikey|api_key|token|accesstoken|personalaccesstoken|privatekey|key|connectionstring|sas|sastoken)$")

def scrub_json_settings(path):
    """appsettings*.json (may hold comments): secret-named values and connection-string passwords become placeholders."""
    t = open(path, encoding="utf-8-sig").read()
    def val(m):
        k, v = m.group(2), m.group(4)
        if SECRET_KEY.search(k) and v and not v.startswith("__") and "ChangeMe" not in v and not v.startswith("YOUR"):
            return m.group(1) + PH + m.group(5)
        return m.group(0)
    t = re.sub(r'("([A-Za-z0-9_]+)"\s*:\s*)(")([^"]*)(")', lambda m: m.group(1) + m.group(3) + (PH if (SECRET_KEY.search(m.group(2)) and m.group(4) and not m.group(4).startswith("__") and "ChangeMe" not in m.group(4) and not m.group(4).startswith("YOUR")) else m.group(4)) + m.group(5), t)
    t = re.sub(r"(?i)((?:password|pwd)=)[^;\"]*", r"\1" + PH, t)
    # the owner's sign-in apps and hosts stay out of the public repo: each install registers its own Google /
    # Microsoft / GitHub OAuth clients (setup.sh or env vars) and serves its own domain
    t = re.sub(r'("ClientId"\s*:\s*")[^"]+(")', r"\1\2", t)
    t = re.sub(r'("(?:AllowedReturnUrlHosts|PlatformOrigins|EmailOrigins)"\s*:\s*)\[[^\]]*\]', r"\1[]", t)
    t = re.sub(r'("DefaultReturnUrl"\s*:\s*")[^"]*(")', r"\1/\2", t)
    t = "\n".join(l for l in t.split("\n") if not (l.lstrip().startswith("//") and "valuepulse.ai" in l))
    open(path, "w", encoding="utf-8").write(t)

# Only these files hold real secrets as literals; everything else is copied untouched.
TARGETS = {
    "backend/ValuePulse.Backend.TestConsole/Program.cs",
    "backend/ValuePulse.Backend/Utility/AzureKeyVaultService.cs",
    "frontend/public/proto/data/connections.collection.json",
}
INLINE = [
    # Password=... inside a connection-string literal (not code assignments)
    (re.compile(r"(?i)((?:password|pwd)=)(?![{$])[^;\"'\s]+"), r"\1" + PH),
    (re.compile(r'(PersonalAccessToken\s*=\s*")[^"]+(")'), r"\1" + PH + r"\2"),
    (re.compile(r"dapi[0-9a-f]{32}"), PH),
    (re.compile(r"GOCSPX-[A-Za-z0-9_-]{20,}"), PH),
    (re.compile(r"[A-Za-z0-9_~.-]{3}8Q~[A-Za-z0-9_~.-]{30,}"), PH),
    (re.compile(r"sk-ant-[A-Za-z0-9_-]{20,}"), PH),
]
# Applied to every text file (not only TARGETS): credentials with an unmistakable shape.
GLOBAL = [
    (re.compile(r"(AccountKey=)[A-Za-z0-9+/]{40,}={0,2}"), r"\1" + PH),          # Azure Storage account key
    (re.compile(r"(SharedAccessKey=)[A-Za-z0-9+/]{30,}={0,2}"), r"\1" + PH),     # Service Bus / Event Hubs
    (re.compile(r"([?&]sig=)[A-Za-z0-9%+/]{30,}={0,2}"), r"\1" + PH),            # SAS signature
    (re.compile(r"sk-(?:proj|svcacct|admin)-[A-Za-z0-9_-]{20,}"), PH),            # OpenAI
    (re.compile(r"sk-ant-[A-Za-z0-9_-]{20,}"), PH),                                # Anthropic
    (re.compile(r"xox[baprs]-[A-Za-z0-9-]{10,}"), PH),                             # Slack
    (re.compile(r"AIza[0-9A-Za-z_-]{35}"), PH),                                    # Google API key
]
LEFT = [r"AccountKey=[A-Za-z0-9+/]{40,}", r"SharedAccessKey=[A-Za-z0-9+/]{30,}", r"[?&]sig=[A-Za-z0-9%+/]{30,}",
        r"sk-(?:proj|svcacct|admin)-[A-Za-z0-9_-]{20,}", r"xox[baprs]-[A-Za-z0-9-]{10,}", r"AIza[0-9A-Za-z_-]{35}",
        r"-----BEGIN [A-Z ]*PRIVATE KEY-----\s*\n[A-Za-z0-9+/]", r"dapi[0-9a-f]{32}", r"GOCSPX-[A-Za-z0-9_-]{20,}",
        r"[A-Za-z0-9_~.-]{3}8Q~[A-Za-z0-9_~.-]{30,}", r"sk-ant-[A-Za-z0-9_-]{20,}", r"AKIA[0-9A-Z]{16}", r"gh[pousr]_[A-Za-z0-9]{30,}"]

changed, left = [], []
for d, ds, fs in os.walk(repo):
    ds[:] = [x for x in ds if x not in SKIP_DIRS]
    for f in fs:
        p = os.path.join(d, f)
        rel = os.path.relpath(p, repo)
        if rel.startswith("scripts/"): continue
        if os.path.getsize(p) > 5_000_000: continue
        try: t = open(p, encoding="utf-8").read()
        except Exception: continue
        if re.fullmatch(r"appsettings(\.[A-Za-z]+)?\.json", f):
            scrub_json_settings(p); t2 = open(p, encoding="utf-8").read()
            if t2 != t: changed.append(rel)
            t = t2
        elif rel in TARGETS:
            t2 = t
            for r, s in INLINE: t2 = r.sub(s, t2)
            if rel.startswith("frontend/public/proto/"):
                t2 = re.sub(r'("(?:token|secret|password)"\s*:\s*")(?!\*+")[^"]{6,}(")', r"\1" + PH + r"\2", t2)
            if t2 != t:
                open(p, "w", encoding="utf-8").write(t2); changed.append(rel); t = t2
        t2 = t
        for r, sub in GLOBAL: t2 = r.sub(sub, t2)
        if t2 != t:
            open(p, "w", encoding="utf-8").write(t2); changed.append(rel); t = t2
        for r in LEFT:
            if re.search(r, t): left.append(f"{rel}: {r[:20]}")

print("scrubbed:", *changed, sep="\n  ")
if left:
    print("SECRET-LOOKING VALUES REMAIN:", *left, sep="\n  "); sys.exit(1)
print("no secret-looking values left")
