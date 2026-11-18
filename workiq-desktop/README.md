# WorkIQ for desktop (`workiq-sync`)

Keeps a folder on a computer in two-way sync with its WorkIQ folder (WorkIQ › Computers).

```
dotnet publish -c Release -r osx-arm64 --self-contained -p:PublishSingleFile=true   # or win-x64, linux-x64
workiq-sync pair --server https://<host>/api --code ABCD-EFGH --folder ~/WorkIQ [--name "My laptop"]
workiq-sync run [--interval 30] [--once]
workiq-sync status | unlink
```

- Get the pairing code in WorkIQ › Computers › Add a computer (one use, valid 10 minutes).
- The device token is kept in `~/.workiq-sync/config.json` (mode 600). Only its hash is stored server-side. Revoke it from WorkIQ › Computers.
- Changed on both sides: both copies are kept, and the local one is renamed `name (conflict <date> <computer>).ext`.
- Deleted locally: the file goes to WorkIQ Trash. Deleted in WorkIQ: the file moves to `<folder>/.workiq-trash/<date>/`.
- Office lock and temp files (`~$*`, `.~lock*`, `*.tmp`, `.DS_Store`) are ignored.
