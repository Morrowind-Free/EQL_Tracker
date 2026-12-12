# Security Policy / 安全政策

## Strictly Read-Only Architecture / 严格只读架构

**EQL Tracker** is designed as a passive, strictly read-only overlay companion for *EverQuest Legends*:

- **Process Access**: Opens `eqgame.exe` exclusively with `PROCESS_VM_READ | PROCESS_QUERY_INFORMATION` (`0x0410`).
- **No Modification**: Never calls `WriteProcessMemory`, never allocates remote memory, never injects DLLs, and never sends simulated keyboard/mouse input.
- **No Network Activity**: Makes zero outbound network requests and collects zero telemetry.
- **Local Data Only**: Stores settings, per-build offset cache, and crash logs solely in `%LOCALAPPDATA%\EQL_Tracker\`.

## Verifying Downloads / 验证下载文件

Official release archives include `SHA256SUMS.txt` and `.sha256` checksum files. You can verify a downloaded file in PowerShell:

```powershell
Get-FileHash .\EQL_Tracker-v1.0.0-win-x64.zip -Algorithm SHA256
```

## Reporting a Vulnerability / 报告安全问题

If you discover a security issue (for example, unsafe path handling, map/config parsing bugs, or privilege escalation concerns), please **do not** open a public issue with exploit details. Instead, use GitHub's **Private Vulnerability Reporting** ("Security" tab → "Report a vulnerability") or contact the maintainers privately so a fix can be prepared before disclosure.
