# Security Policy / 安全政策

## Strictly Read-Only Architecture / 严格只读架构

**EQL Tracker** is designed as a passive, strictly read-only overlay companion for *EverQuest Legends*:

- **Process Access**: Opens `eqgame.exe` exclusively with `PROCESS_VM_READ | PROCESS_QUERY_INFORMATION` (`0x0410`).
- **No Modification**: Never calls `WriteProcessMemory`, never allocates remote memory, never injects DLLs, and never sends simulated keyboard/mouse input.
- **Minimal Read-Only Network Activity**: Only performs polite, rate-limited HTTPS `GET` requests to `https://eqlegendstools.com` and `https://eqlwiki.com/api.php` for optional local EPIC/Race/BiS/Wiki cache synchronization (which can be disabled via **Settings → Background cache sync**), and optional read-only release checks against `https://api.github.com/repos/Morrowind-Free/EQL_Tracker/releases/latest` (which can be disabled via **Settings → Check for updates on startup**; downloaded update archives—whether direct or via an optional HTTPS mirror—always undergo mandatory dual SHA-256 checksum verification before applying). External browser links strictly enforce HTTPS allowlists (`https://eqlwiki.com`, `https://morrowind-free.github.io/eql-epic-atlas/`, `https://github.com/Morrowind-Free/EQL_Tracker`, and `https://afdian.com/a/morrowind-free`). Zero telemetry, zero analytics, and zero game-server traffic.
- **Local Data Only**: Stores settings, per-build offset cache, optional GZip game-data cache (`cache/`), and crash logs solely in `%LOCALAPPDATA%\EQL_Tracker\`.

## Verifying Downloads / 验证下载文件

Official release archives include `SHA256SUMS.txt` and `.sha256` checksum files. You can verify a downloaded file in PowerShell:

```powershell
Get-FileHash .\EQL_Tracker-vX.Y.Z-win-x64.zip -Algorithm SHA256
```

## Reporting a Vulnerability / 报告安全问题

If you discover a security issue (for example, unsafe path handling, map/config parsing bugs, or privilege escalation concerns), please **do not** open a public issue with exploit details. Instead, use GitHub's **Private Vulnerability Reporting** ("Security" tab → "Report a vulnerability") or contact the maintainers privately so a fix can be prepared before disclosure.
