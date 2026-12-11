#!/usr/bin/env bash
# Fill the README's <!-- video: NAME --> markers with GitHub attachment links (they play inline on github.com).
# Usage: scripts/readme-videos.sh links.txt   (each line: NAME https://github.com/user-attachments/assets/…)
set -e; cd "$(dirname "$0")/.."
while read -r name url; do [ -z "$name" ] && continue
  python3 - "$name" "$url" <<'PY'
import sys,re; n,u=sys.argv[1],sys.argv[2]; p='README.md'; s=open(p).read()
s=re.sub(r'<!-- video: '+re.escape(n)+r' -->(\n'+r'https://github\.com/user-attachments/assets/\S+)?', f'<!-- video: {n} -->\n{u}', s)
open(p,'w').write(s)
PY
done < "$1"; grep -c 'user-attachments' README.md
