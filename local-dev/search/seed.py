"""Uploads the search regression documents (seed/*.md) to WorkIQ: six for user 13, the confidential one for user 8 (unshared).
Run once; ISO_TOKENS = folder with token_13.txt and token_8.txt."""
import json, os, urllib.request, uuid
HERE = os.path.dirname(os.path.abspath(__file__)); TOK = os.environ.get("ISO_TOKENS", os.path.join(HERE, "tok"))
def upload(user, path):
    b = "----vp" + uuid.uuid4().hex; name = os.path.basename(path)
    body = (f'--{b}\r\nContent-Disposition: form-data; name="files"; filename="{name}"\r\nContent-Type: text/markdown\r\n\r\n').encode() + open(path, "rb").read() + f"\r\n--{b}--\r\n".encode()
    r = urllib.request.Request("http://localhost:5276/workiq/files/upload", method="POST", data=body,
                               headers={"authorization": "Bearer " + open(f"{TOK}/token_{user}.txt").read().strip(), "content-type": f"multipart/form-data; boundary={b}"})
    with urllib.request.urlopen(r, timeout=120) as x: return x.status
for f in sorted(os.listdir(os.path.join(HERE, "seed"))):
    print(f, upload(8 if "confidential" in f else 13, os.path.join(HERE, "seed", f)))
