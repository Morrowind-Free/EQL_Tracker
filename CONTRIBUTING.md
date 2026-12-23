# Contributing to EQL Tracker / 参与贡献

Thank you for your interest in contributing to **EQL Tracker**!  
感谢你关注并愿意参与 **EQL Tracker** 的开发与完善！

---

## Development Environment / 开发环境

- **OS**: Windows 10 / 11 (x64)
- **SDK**: [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)
- **IDE**: Visual Studio 2022, JetBrains Rider, or VS Code

```powershell
dotnet build EQL_Tracker.sln -c Release
dotnet test EQL_Tracker.sln -c Release
```

## Architecture Guidelines / 架构规范

1. **Core vs. App Separation (`EQLTracker.Core` vs `EQLTracker.App`)**:
   - Keep `EQLTracker.Core` strictly framework-free (`net8.0`, no WPF or WinForms references) so all memory parsing, tracking math, map parsing, game-data parsing/ranking, localization, and settings logic remain unit-testable.
   - Keep Win32 P/Invoke, WPF windows, and tray/audio integration inside `EQLTracker.App`.
2. **Strictly Read-Only Rule / 严格只读红线**:
   - Never add memory-writing, DLL-injection, packet-spoofing, or input-simulation features. All process handles must remain `PROCESS_VM_READ | PROCESS_QUERY_INFORMATION` only.
3. **Bilingual UI / 中英双语要求**:
   - All user-facing strings and tooltips belong in `src/EQLTracker.Core/Localization/Strings.cs` with both `zh-CN` and `en-US` translations.

## Verification Checklist / 提交前验证清单

Before opening a Pull Request, please run:

```powershell
# 1. All unit tests must pass
dotnet test EQL_Tracker.sln -c Release

# 2. Headless WPF smoke test (verifies Dark/Light theme & accent swap, MainWindow, MiniMapWindow, SettingsWindow, GuideWindow, and DonateWindow)
src\EQLTracker.App\bin\Release\net8.0-windows\EQL_Tracker.exe --smoke-test
```

If your PR changes the UI layout or adds visual features, regenerate all 14 bilingual documentation screenshots:

```powershell
pwsh -File scripts/generate-screenshots.ps1
```
