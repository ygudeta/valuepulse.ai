import json, urllib.request, urllib.parse, base64, time, os, sys
"""Integration (service principal) lifecycle: create, token, permissions, rotation, revocation, disable, throttle, delete."""
B="http://localhost:5276"; TOK=os.environ.get("ISO_TOKENS", os.path.join(os.path.dirname(os.path.abspath(__file__)), "tok"))
tok=lambda u: open(f"{TOK}/token_{u}.txt").read().strip()
fails=[]
def ok(c,m): print(("PASS " if c else "FAIL ")+m); c or fails.append(m)
def call(method, path, body=None, bearer=None, form=None, headers=None):
    h={"content-type":"application/json"}
    data=None if body is None else json.dumps(body).encode()
    if form is not None: data=urllib.parse.urlencode(form).encode(); h["content-type"]="application/x-www-form-urlencoded"
    if bearer: h["authorization"]="Bearer "+bearer
    h.update(headers or {})
    r=urllib.request.Request(B+path, method=method, data=data, headers=h)
    try:
        with urllib.request.urlopen(r, timeout=60) as x: t=x.read(); return x.status, (json.loads(t) if t else {})
    except urllib.error.HTTPError as e:
        t=e.read()
        try: return e.code, json.loads(t)
        except: return e.code, {"raw":t[:120].decode("utf-8","ignore")}
A=tok(2)
st,b=call("POST","/access/integrations",{"name":"CI reader (test)","description":"lifecycle test","roleId":4},bearer=A)
ok(st==200 and b.get("secret","").startswith("vps_"), f"admin creates integration, secret shown once ({st})")
sp=b["integration"]; cid=sp["clientId"]; secret=b["secret"]; spid=sp["id"]
st,b=call("GET","/access/integrations",bearer=A); row=[i for i in b["integrations"] if i["id"]==spid][0]
ok("secret" not in json.dumps(row) or secret not in json.dumps(b), "secret never returned again (list shows only a hint)")
ok(row["secrets"][0]["hint"]=="…"+secret[-4:], "list shows the last 4 characters")
st,b=call("POST","/access/integrations",{"name":"x","roleId":4},bearer=tok(13)); ok(st==403, f"non-admin can't create integrations ({st})")
st,b=call("POST","/access/integrations",{"name":"x","roleId":11},bearer=A); ok(st==400, f"another company's role refused ({st})")
# token
st,b=call("POST","/oauth/token",form={"grant_type":"client_credentials","client_id":cid,"client_secret":secret})
ok(st==200 and b.get("token_type")=="Bearer" and b.get("expires_in",0)>0, f"token via form ({st})"); T=b.get("access_token")
basic=base64.b64encode(f"{cid}:{secret}".encode()).decode()
st,b=call("POST","/oauth/token",form={"grant_type":"client_credentials"},headers={"authorization":"Basic "+basic}); ok(st==200, f"token via HTTP Basic ({st})")
st,b=call("POST","/oauth/token",form={"grant_type":"client_credentials","client_id":cid,"client_secret":secret+"x"}); ok(st==401 and b.get("error")=="invalid_client", f"wrong secret -> invalid_client ({st})")
st,b=call("POST","/oauth/token",form={"grant_type":"password","client_id":cid,"client_secret":secret}); ok(st==400 and b.get("error")=="unsupported_grant_type", f"other grant types refused ({st})")
# use it
st,b=call("GET","/products?limit=5",bearer=T); ok(st==200, f"integration lists products with its role ({st})")
st,b=call("GET","/products/214/semantics",bearer=T); ok(st==200, f"integration reads a product model it may read ({st})")
st,b=call("PUT","/access/mfa/policy",{"policy":"off"},bearer=T); ok(st==403, f"integration can't change admin settings ({st})")
st,b=call("POST","/access/integrations",{"name":"y","roleId":4},bearer=T); ok(st==403, f"integration can't create integrations ({st})")
st,b=call("GET","/users/me",bearer=T); ok(st==200, f"/users/me works for the integration ({st})")
# MCP
st,b=call("POST","/mcp",{"jsonrpc":"2.0","id":1,"method":"tools/list"},bearer=T,headers={"accept":"application/json, text/event-stream"}); ok(st==200 and "tools" in json.dumps(b), f"MCP tools/list with the integration's token ({st})")
# not a person
st,b=call("GET","/users?limit=200",bearer=A); rows=b.get("data",b) if isinstance(b,dict) else b
ok(not any(str(u.get("id"))==spid for u in rows), "not in the people list")
st,b=call("GET","/access/users",bearer=A); ok(spid not in json.dumps(b), "not in Access management people")
st,b=call("GET",f"/access/users/{spid}",bearer=A); txt=json.dumps(b).lower()
ok(st!=200 or "everyone at" not in txt, f"doesn't inherit the Everyone team ({st})")
st,b=call("PUT",f"/users/{spid}",{"role":{"id":"1"}},bearer=A); ok(st==403, f"people editor can't change an integration ({st})")
# rotation and revocation
st,b=call("POST",f"/access/integrations/{spid}/secrets",{"label":"rotation","days":30},bearer=A); s2=b.get("secret"); ok(st==200 and s2 and s2!=secret, f"second secret for rotation ({st})")
st,b=call("POST","/oauth/token",form={"grant_type":"client_credentials","client_id":cid,"client_secret":s2}); T2=b.get("access_token"); ok(st==200, "new secret works")
row=[i for i in call("GET","/access/integrations",bearer=A)[1]["integrations"] if i["id"]==spid][0]
old=[s for s in row["secrets"] if s["label"]=="First secret"][0]["id"]
st,b=call("DELETE",f"/access/integrations/{spid}/secrets/{old}",bearer=A); ok(st==200, f"revoke the old secret ({st})")
st,b=call("GET","/products?limit=1",bearer=T); ok(st==401, f"token from the revoked secret stops at once ({st})")
st,b=call("GET","/products?limit=1",bearer=T2); ok(st==200, f"token from the new secret keeps working ({st})")
st,b=call("POST","/oauth/token",form={"grant_type":"client_credentials","client_id":cid,"client_secret":secret}); ok(st==401, f"revoked secret can't get tokens ({st})")
# disable / enable
st,b=call("PATCH",f"/access/integrations/{spid}",{"status":"inactive"},bearer=A); ok(st==200, f"disable ({st})")
st,b=call("GET","/products?limit=1",bearer=T2); ok(st==401, f"disabled integration's token refused at once ({st})")
st,b=call("POST","/oauth/token",form={"grant_type":"client_credentials","client_id":cid,"client_secret":s2}); ok(st==401, f"disabled integration can't get tokens ({st})")
st,b=call("PATCH",f"/access/integrations/{spid}",{"status":"active"},bearer=A)
st,b=call("GET","/products?limit=1",bearer=T2); ok(st==200, f"re-enabled ({st})")
# audit
# throttle
for _ in range(10): call("POST","/oauth/token",form={"grant_type":"client_credentials","client_id":cid,"client_secret":"vps_wrong"})
st,b=call("POST","/oauth/token",form={"grant_type":"client_credentials","client_id":cid,"client_secret":s2}); ok(st==401 and "Too many" in b.get("error_description",""), f"throttled after 10 wrong secrets ({st})")
# delete
st,b=call("DELETE",f"/access/integrations/{spid}",bearer=A); ok(st==204, f"delete ({st})")
st,b=call("GET","/products?limit=1",bearer=T2); ok(st==401, f"deleted integration's token refused ({st})")
print(f"\n{len(fails)} failure(s)" if fails else "\nALL PASSED")
