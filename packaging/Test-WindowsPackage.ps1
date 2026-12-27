[CmdletBinding()]
param(
    [Parameter(Mandatory=$true)][string]$Zip,
    [string]$CompareWith
)

# Runs on Windows PowerShell 5.1 without the SDK. Only use a trusted ScreenLingo release.
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression.FileSystem
if (![Environment]::Is64BitProcess) { throw 'Run in 64-bit PowerShell.' }
$zip = (Resolve-Path -LiteralPath $Zip).Path
$expectedHash = (Get-Content -LiteralPath "$zip.sha256" -Raw -Encoding ASCII).Trim().Split(' ')[0]
if ($expectedHash -notmatch '^[a-f0-9]{64}$' -or (Get-FileHash -LiteralPath $zip).Hash -ne $expectedHash) {
    throw 'Archive SHA-256 mismatch. No application was started.'
}

function Test-UnpackedApp($folder, $trace, $expectedExit = 0) {
    $start = [Diagnostics.ProcessStartInfo]::new((Join-Path $folder 'ScreenLingo.exe'), '--check-package')
    $start.UseShellExecute = $false
    $start.WindowStyle = 'Hidden'
    $start.CreateNoWindow = $true
    $start.WorkingDirectory = $temp
    foreach ($key in @($start.EnvironmentVariables.Keys)) {
        if ($key -match '^(DOTNET_|COREHOST_|CORECLR_|COMPLUS_|NUGET_|MSBUILD)') {
            $start.EnvironmentVariables.Remove($key)
        }
    }
    $start.EnvironmentVariables['TEMP'] = $temp
    $start.EnvironmentVariables['TMP'] = $temp
    $start.EnvironmentVariables['PATH'] = "$env:SystemRoot\System32;$env:SystemRoot"
    $start.EnvironmentVariables['DOTNET_ROOT'] = Join-Path $folder 'no-global-runtime'
    $start.EnvironmentVariables['DOTNET_ROOT_X64'] = $start.EnvironmentVariables['DOTNET_ROOT']
    $start.EnvironmentVariables['DOTNET_MULTILEVEL_LOOKUP'] = '0'
    $start.EnvironmentVariables['DOTNET_HOST_TRACE'] = '1'
    $start.EnvironmentVariables['DOTNET_HOST_TRACEFILE'] = $trace
    $process = [Diagnostics.Process]::Start($start)
    try {
        if (!$process.WaitForExit(30000)) {
            $process.Kill()
            $process.WaitForExit()
            throw 'Package check timed out'
        }
        if ($process.ExitCode -ne $expectedExit) { throw "Package check returned $($process.ExitCode), expected $expectedExit" }
    } finally { $process.Dispose() }
    if ($expectedExit -ne 0) { return }
    $log = [IO.File]::ReadAllText($trace)
    foreach ($line in 'is_framework_dependent=0','System.Private.CoreLib.dll found in bundle','PresentationFramework.dll found in bundle') {
        if (!$log.Contains($line)) { throw "Unverified local runtime: $line" }
    }
    Write-Host 'PASS bundled runtime, WPF, GlassBackdrop, SQLite, preferences, UI and study book recovery'
}

$parent = [IO.Path]::GetFullPath([IO.Path]::GetTempPath())
$id = 'ScreenLingo-Verify-' + [guid]::NewGuid().ToString('N')
$temp = (New-Item -ItemType Directory -Path (Join-Path $parent $id)).FullName
try {
    $testPath = Join-Path $temp '译读 解压验证'
    [IO.Compression.ZipFile]::ExtractToDirectory($zip, $testPath, [Text.Encoding]::UTF8)
    $copy = Join-Path $testPath 'ScreenLingo'
    $exe = Get-Item -LiteralPath (Join-Path $copy 'ScreenLingo.exe')
    $version = $exe.VersionInfo
    if ($version.FileMajorPart -eq 0 -and ($version.FileMinorPart -lt 5 -or
        ($version.FileMinorPart -eq 5 -and $version.FileBuildPart -lt 5))) { throw 'Requires ScreenLingo 0.5.5 or later' }
    Write-Host "Testing $($version.ProductVersion) on $([Environment]::OSVersion.VersionString), PowerShell $($PSVersionTable.PSVersion)"
    if ($CompareWith) {
        $stage = (Resolve-Path -LiteralPath $CompareWith).Path
        $files = Get-ChildItem -LiteralPath $stage -Recurse -File -Force
        if ((Get-ChildItem -LiteralPath $testPath -Recurse -File -Force).Count -ne $files.Count) { throw 'ZIP file count mismatch' }
        foreach ($file in $files) {
            $target = Join-Path $copy $file.FullName.Substring($stage.Length + 1)
            if ((Get-FileHash -LiteralPath $file.FullName).Hash -ne (Get-FileHash -LiteralPath $target).Hash) {
                throw "ZIP content mismatch: $target"
            }
        }
    }
    $before = @(Get-ChildItem -LiteralPath $copy -File -Recurse -Force | Get-FileHash | Select-Object Path,Hash)
    # A broken payload must not be mistaken for a successful GUI process.
    foreach ($case in @(@('GlassBackdrop.dll',12), @('e_sqlite3.dll',13))) {
        $dll = Join-Path $copy $case[0]
        Move-Item -LiteralPath $dll -Destination "$dll.disabled"
        try { Test-UnpackedApp $copy (Join-Path $temp "negative-$($case[1]).log") $case[1] }
        finally { Move-Item -LiteralPath "$dll.disabled" -Destination $dll }
        Write-Host "PASS missing $($case[0]) detected at stage $($case[1])"
    }
    Test-UnpackedApp $copy (Join-Path $temp 'first.log')
    Test-UnpackedApp $copy (Join-Path $temp 'repeat.log')
    $after = @(Get-ChildItem -LiteralPath $copy -File -Recurse -Force | Get-FileHash | Select-Object Path,Hash)
    if (Compare-Object $before $after -Property Path,Hash) { throw 'Check changed the application folder' }
    if (Get-ChildItem -LiteralPath $temp -Filter 'ScreenLingo-Check-*') { throw 'Temporary profile left behind' }
    Write-Host 'PASS SHA-256, Unicode path, independent working directory, two clean runs and unchanged program files'
} finally {
    if ($temp -eq (Join-Path $parent $id) -and !(Get-Item -LiteralPath $temp -Force).Attributes.HasFlag([IO.FileAttributes]::ReparsePoint)) {
        Remove-Item -LiteralPath $temp -Recurse -Force
    }
}
