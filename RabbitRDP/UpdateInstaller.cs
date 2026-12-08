using System.Diagnostics;
using System.Globalization;
using System.Text;
using RabbitRDP.Updates;

namespace RabbitRDP;

/// <summary>
/// Launches a detached helper that waits for this process to exit, replaces the
/// application files and optionally starts the new version.
/// </summary>
internal static class UpdateInstaller
{
    private const string WindowsScript = """
param(
    [int]$ProcessId,
    [string]$Source,
    [string]$Target,
    [string]$Exe,
    [int]$Restart,
    [string]$Log
)
$ErrorActionPreference = 'Stop'
function Write-UpdateLog([string]$message) {
    try { Add-Content -LiteralPath $Log -Value ("[{0}] {1}" -f (Get-Date).ToString('s'), $message) } catch { }
}
try {
    Write-UpdateLog 'waiting for RabbitRDP to exit'
    try {
        $process = Get-Process -Id $ProcessId -ErrorAction SilentlyContinue
        if ($process) { $process.WaitForExit(120000) | Out-Null }
    } catch { }
    Write-UpdateLog 'copying update'
    $copied = $false
    for ($attempt = 1; $attempt -le 5; $attempt++) {
        try {
            $result = Start-Process -FilePath 'robocopy.exe' -ArgumentList @("`"$Source`"", "`"$Target`"", '/E', '/XF', 'config.json', '/R:3', '/W:1', '/NFL', '/NDL', '/NJH', '/NJS', '/NP') -Wait -PassThru -WindowStyle Hidden
            if ($result.ExitCode -lt 8) { $copied = $true; break }
            throw "robocopy exit code $($result.ExitCode)"
        } catch {
            Write-UpdateLog ("copy attempt {0} failed: {1}" -f $attempt, $_.Exception.Message)
            Start-Sleep -Seconds 1
        }
    }
    if (-not $copied) { throw 'could not copy the update' }
    Write-UpdateLog 'copy complete'
    if ($Restart -eq 1) {
        $exePath = Join-Path $Target $Exe
        Write-UpdateLog "starting $exePath"
        Start-Process -FilePath $exePath -WorkingDirectory $Target
    }
    try { Remove-Item -LiteralPath $Source -Recurse -Force -ErrorAction SilentlyContinue } catch { }
    Write-UpdateLog 'done'
} catch {
    Write-UpdateLog ("failed: " + $_.Exception.Message)
}
""";

    private const string LinuxDirectoryScript = """
#!/bin/sh
pid="$1"
src="$2"
dst="$3"
exe="$4"
restart="$5"
log="$6"
logmsg() { printf '%s %s\n' "$(date -u +%Y-%m-%dT%H:%M:%SZ)" "$*" >> "$log" 2>/dev/null || true; }
i=0
while kill -0 "$pid" 2>/dev/null; do
    i=$((i + 1))
    [ "$i" -gt 1200 ] && break
    sleep 0.1
done
rm -f "$src/config.json"
ok=0
for attempt in 1 2 3 4 5; do
    if cp -a "$src"/. "$dst"/ >> "$log" 2>&1; then ok=1; break; fi
    sleep 1
done
if [ "$ok" != "1" ]; then logmsg "copy failed"; exit 1; fi
chmod +x "$dst/$exe" "$dst/RabbitRDP" "$dst/rabbitrdp" 2>/dev/null || true
if [ "$restart" = "1" ]; then
    ( cd "$dst" && nohup "./$exe" >/dev/null 2>&1 & )
fi
rm -rf "$src"
logmsg "done"
rm -f "$0"
""";

    private const string LinuxAppImageScript = """
#!/bin/sh
pid="$1"
src="$2"
dst="$3"
restart="$4"
log="$5"
logmsg() { printf '%s %s\n' "$(date -u +%Y-%m-%dT%H:%M:%SZ)" "$*" >> "$log" 2>/dev/null || true; }
i=0
while kill -0 "$pid" 2>/dev/null; do
    i=$((i + 1))
    [ "$i" -gt 1200 ] && break
    sleep 0.1
done
tmp="$dst.new.$$"
if ! cp "$src" "$tmp"; then logmsg "copy failed"; exit 1; fi
chmod +x "$tmp" || true
if ! mv -f "$tmp" "$dst"; then logmsg "replace failed"; rm -f "$tmp"; exit 1; fi
rm -f "$src"
if [ "$restart" = "1" ]; then
    nohup "$dst" >/dev/null 2>&1 &
fi
logmsg "done"
rm -f "$0"
""";

    public static bool CanWrite(string directory)
    {
        try
        {
            if (!Directory.Exists(directory))
                return false;
            var probe = Path.Combine(directory, ".rabbitrdp-write-test-" + Guid.NewGuid().ToString("N"));
            using (File.Create(probe))
            {
            }
            File.Delete(probe);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static bool TryStart(
        ReadyPackage ready,
        string installDirectory,
        string? appImagePath,
        bool restart,
        string logPath,
        out string error)
    {
        error = "";
        try
        {
            if (ready.IsFile)
            {
                if (!File.Exists(ready.SourcePath))
                {
                    error = "The staged update file is missing.";
                    return false;
                }
            }
            else if (!Directory.Exists(ready.SourcePath))
            {
                error = "The staged update directory is missing.";
                return false;
            }
            else
            {
                // Never let a package overwrite portable user settings.
                var stagedConfig = Path.Combine(ready.SourcePath, "config.json");
                try
                {
                    if (File.Exists(stagedConfig))
                        File.Delete(stagedConfig);
                }
                catch
                {
                    // The copy step below still leaves an existing config in place
                    // on Windows because robocopy /E does not delete extra files.
                }
            }

            Directory.CreateDirectory(Path.GetDirectoryName(logPath) ?? ".");
            var scriptPath = Path.Combine(
                Path.GetTempPath(), $"rabbitrdp-update-{Guid.NewGuid():N}" +
                (OperatingSystem.IsWindows() ? ".ps1" : ".sh"));
            File.WriteAllText(scriptPath, ScriptFor(ready.Platform), new UTF8Encoding(false));

            if (OperatingSystem.IsWindows())
                return StartWindows(ready, installDirectory, restart, logPath, scriptPath, out error);

            var exeName = ready.Platform == UpdatePlatform.LinuxX64TarGz
                ? (File.Exists(Path.Combine(installDirectory, "rabbitrdp")) ? "rabbitrdp" : "RabbitRDP")
                : "RabbitRDP";

            return StartLinux(
                ready, installDirectory, appImagePath, restart, logPath, scriptPath, exeName, out error);
        }
        catch (Exception exception)
        {
            error = exception.Message;
            return false;
        }
    }

    private static string ScriptFor(UpdatePlatform platform) => platform switch
    {
        UpdatePlatform.WindowsX64 => WindowsScript,
        UpdatePlatform.LinuxX64TarGz => LinuxDirectoryScript,
        UpdatePlatform.LinuxX64AppImage => LinuxAppImageScript,
        _ => throw new InvalidOperationException($"Unsupported update platform {platform}."),
    };

    private static bool StartWindows(
        ReadyPackage ready,
        string installDirectory,
        bool restart,
        string logPath,
        string scriptPath,
        out string error)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = "powershell.exe",
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = Path.GetTempPath(),
        };
        startInfo.ArgumentList.Add("-NoProfile");
        startInfo.ArgumentList.Add("-NonInteractive");
        startInfo.ArgumentList.Add("-ExecutionPolicy");
        startInfo.ArgumentList.Add("Bypass");
        startInfo.ArgumentList.Add("-WindowStyle");
        startInfo.ArgumentList.Add("Hidden");
        startInfo.ArgumentList.Add("-File");
        startInfo.ArgumentList.Add(scriptPath);
        startInfo.ArgumentList.Add("-ProcessId");
        startInfo.ArgumentList.Add(Environment.ProcessId.ToString(CultureInfo.InvariantCulture));
        startInfo.ArgumentList.Add("-Source");
        startInfo.ArgumentList.Add(ready.SourcePath);
        startInfo.ArgumentList.Add("-Target");
        startInfo.ArgumentList.Add(installDirectory);
        startInfo.ArgumentList.Add("-Exe");
        startInfo.ArgumentList.Add("RabbitRDP.exe");
        startInfo.ArgumentList.Add("-Restart");
        startInfo.ArgumentList.Add(restart ? "1" : "0");
        startInfo.ArgumentList.Add("-Log");
        startInfo.ArgumentList.Add(logPath);

        return StartProcess(startInfo, out error);
    }

    private static bool StartLinux(
        ReadyPackage ready,
        string installDirectory,
        string? appImagePath,
        bool restart,
        string logPath,
        string scriptPath,
        string exeName,
        out string error)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = "/bin/sh",
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = Path.GetTempPath(),
        };
        startInfo.ArgumentList.Add(scriptPath);
        startInfo.ArgumentList.Add(Environment.ProcessId.ToString(CultureInfo.InvariantCulture));

        if (ready.Platform == UpdatePlatform.LinuxX64AppImage)
        {
            if (string.IsNullOrWhiteSpace(appImagePath))
            {
                error = "The AppImage path is unknown.";
                return false;
            }

            startInfo.ArgumentList.Add(ready.SourcePath);
            startInfo.ArgumentList.Add(appImagePath);
            startInfo.ArgumentList.Add(restart ? "1" : "0");
            startInfo.ArgumentList.Add(logPath);
        }
        else
        {
            startInfo.ArgumentList.Add(ready.SourcePath);
            startInfo.ArgumentList.Add(installDirectory);
            startInfo.ArgumentList.Add(exeName);
            startInfo.ArgumentList.Add(restart ? "1" : "0");
            startInfo.ArgumentList.Add(logPath);
        }

        return StartProcess(startInfo, out error);
    }

    private static bool StartProcess(ProcessStartInfo startInfo, out string error)
    {
        try
        {
            var process = Process.Start(startInfo);
            if (process is null)
            {
                error = "The update helper could not be started.";
                return false;
            }

            error = "";
            return true;
        }
        catch (Exception exception)
        {
            error = exception.Message;
            return false;
        }
    }
}
