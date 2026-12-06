"""Removes projects that aren't published (the scratch TestConsole) from the imported solution files."""
import glob, re, sys

for sln in glob.glob(sys.argv[1] + "/backend/*.sln"):
    t = open(sln, encoding="utf-8-sig").read()
    m = re.search(r'Project\("\{[^}]+\}"\) = "ValuePulse\.Backend\.TestConsole", "[^"]+", "\{([0-9A-Fa-f-]+)\}"\r?\nEndProject\r?\n', t)
    if not m:
        continue
    t = t.replace(m.group(0), "")
    t = "".join(l for l in t.splitlines(True) if m.group(1).upper() not in l.upper())
    open(sln, "w", encoding="utf-8").write(t)
