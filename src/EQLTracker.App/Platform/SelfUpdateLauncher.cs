using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text;
using EQLTracker.Core.Config;
using EQLTracker.Core.Localization;
using EQLTracker.Core.Updates;

namespace EQLTracker.App.Platform;

public static class SelfUpdateLauncher
{
    public static Version GetCurrentVersion()
    {
        var asm = typeof(App).Assembly;
        var infoAttr = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>();
        if (infoAttr is not null && AppUpdateService.TryParseVersion(infoAttr.InformationalVersion, out var parsedInfo))
            return parsedInfo;

        var v = asm.GetName().Version;
        if (v is not null && AppUpdateService.TryParseVersion(v.ToString(), out var parsedAsm))
            return parsedAsm;

        return new Version(1, 0, 0, 0);
    }

    public static string? GetCurrentExecutablePath() => Environment.ProcessPath;

    public static bool IsDirectoryWritable(string dir)
    {
        try
        {
            if (!Directory.Exists(dir)) return false;
            string probe = Path.Combine(dir, $".write_test_{Guid.NewGuid():N}.tmp");
            using (File.Create(probe)) { }
            File.Delete(probe);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static void CleanupPreviousUpdateArtifacts()
    {
        try
        {
            string? exePath = GetCurrentExecutablePath();
            if (!string.IsNullOrWhiteSpace(exePath))
            {
                string oldPath = exePath + ".old";
                if (File.Exists(oldPath))
                {
                    try { File.Delete(oldPath); } catch { }
                }
            }

            string updatesDir = Path.Combine(
                Path.GetDirectoryName(FileStorage.GetDefaultPath("settings.json"))!,
                "updates");
            if (Directory.Exists(updatesDir))
            {
                try { Directory.Delete(updatesDir, recursive: true); } catch { }
            }
        }
        catch
        {
            // Best-effort cleanup
        }
    }

    public static bool LaunchSelfUpdate(PreparedUpdate prepared, string lang, out string? errorMessage)
    {
        errorMessage = null;
        string? exePath = GetCurrentExecutablePath();
        if (string.IsNullOrWhiteSpace(exePath) || !File.Exists(exePath))
        {
            errorMessage = Strings.Get("UpdateDevRunNotice", lang);
            return false;
        }

        string exeName = Path.GetFileName(exePath);
        if (exeName.Equals("dotnet.exe", StringComparison.OrdinalIgnoreCase) ||
            !exeName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            errorMessage = Strings.Get("UpdateDevRunNotice", lang);
            return false;
        }

        string targetDir = Path.GetDirectoryName(exePath)!;
        string updatesDir = Path.Combine(
            Path.GetDirectoryName(FileStorage.GetDefaultPath("settings.json"))!,
            "updates");
        Directory.CreateDirectory(updatesDir);

        string scriptPath = Path.Combine(updatesDir, "apply-update.ps1");
        string scriptContent = """
            param(
                [int]$TargetPid,
                [string]$PayloadDir,
                [string]$TargetDir,
                [string]$ExeName,
                [string]$SourceExe
            )
            $ErrorActionPreference = 'Stop'

            for ($i = 0; $i -lt 80; $i++) {
                $proc = Get-Process -Id $TargetPid -ErrorAction SilentlyContinue
                if (-not $proc) { break }
                Start-Sleep -Milliseconds 250
            }

            $targetExe = Join-Path $TargetDir $ExeName
            $backupExe = $targetExe + '.old'
            $newExe = if (-not [string]::IsNullOrWhiteSpace($SourceExe)) { $SourceExe } else { Join-Path $PayloadDir 'EQL_Tracker.exe' }

            if (-not (Test-Path -LiteralPath $newExe)) { exit 2 }

            $moved = $false
            for ($i = 0; $i -lt 40; $i++) {
                try {
                    if (Test-Path -LiteralPath $backupExe) {
                        Remove-Item -LiteralPath $backupExe -Force -ErrorAction SilentlyContinue
                    }
                    if (Test-Path -LiteralPath $targetExe) {
                        Move-Item -LiteralPath $targetExe -Destination $backupExe -Force
                    }
                    $moved = $true
                    break
                } catch {
                    Start-Sleep -Milliseconds 250
                }
            }
            if (-not $moved) { exit 3 }

            try {
                Copy-Item -LiteralPath $newExe -Destination $targetExe -Force
            } catch {
                if (Test-Path -LiteralPath $backupExe) {
                    try { Move-Item -LiteralPath $backupExe -Destination $targetExe -Force } catch {}
                }
                exit 4
            }

            foreach ($docName in @('README.txt', 'LICENSE', 'CHANGELOG.md', 'User_Guide.html', ([char]0x4F7F + [char]0x7528 + [char]0x8BF4 + [char]0x660E + [char]0x4E66 + '.html'))) {
                $srcDoc = Join-Path $PayloadDir $docName
                if (Test-Path -LiteralPath $srcDoc) {
                    try { Copy-Item -LiteralPath $srcDoc -Destination (Join-Path $TargetDir $docName) -Force } catch {}
                }
            }
            $srcDocsDir = Join-Path $PayloadDir 'docs'
            if (Test-Path -LiteralPath $srcDocsDir) {
                try { Copy-Item -LiteralPath $srcDocsDir -Destination $TargetDir -Recurse -Force } catch {}
            }

            Start-Process -FilePath $targetExe -WorkingDirectory $TargetDir
            """;

        File.WriteAllText(scriptPath, scriptContent, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));

        bool needElevation = !IsDirectoryWritable(targetDir);
        string psExe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), @"WindowsPowerShell\v1.0\powershell.exe");
        if (!File.Exists(psExe)) psExe = "powershell.exe";

        var psi = new ProcessStartInfo
        {
            FileName = psExe,
            UseShellExecute = needElevation,
            CreateNoWindow = !needElevation,
            WindowStyle = ProcessWindowStyle.Hidden,
        };
        if (needElevation)
            psi.Verb = "runas";

        psi.ArgumentList.Add("-NoProfile");
        psi.ArgumentList.Add("-NonInteractive");
        psi.ArgumentList.Add("-ExecutionPolicy");
        psi.ArgumentList.Add("Bypass");
        psi.ArgumentList.Add("-WindowStyle");
        psi.ArgumentList.Add("Hidden");
        psi.ArgumentList.Add("-File");
        psi.ArgumentList.Add(scriptPath);
        psi.ArgumentList.Add("-TargetPid");
        psi.ArgumentList.Add(Environment.ProcessId.ToString());
        psi.ArgumentList.Add("-PayloadDir");
        psi.ArgumentList.Add(prepared.PayloadDir);
        psi.ArgumentList.Add("-TargetDir");
        psi.ArgumentList.Add(targetDir);
        psi.ArgumentList.Add("-ExeName");
        psi.ArgumentList.Add(exeName);
        psi.ArgumentList.Add("-SourceExe");
        psi.ArgumentList.Add(prepared.ExePath);

        try
        {
            Process.Start(psi);
            return true;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            errorMessage = Strings.Get("UpdateCancelled", lang);
            return false;
        }
        catch (Exception ex)
        {
            errorMessage = string.Format(Strings.Get("UpdateFailedFmt", lang), ex.Message);
            return false;
        }
    }

    public static void OpenExternalReleaseUrl(string? url)
    {
        string target = AppUpdateService.IsAllowedApiOrReleaseUrl(url) ? url! : AppUpdateService.ReleasesPageUrl;
        try
        {
            Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
        }
        catch
        {
            // Ignore shell launch error
        }
    }
}
