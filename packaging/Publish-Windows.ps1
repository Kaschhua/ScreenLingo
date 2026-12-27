[CmdletBinding()]
param([switch]$Offline)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression.FileSystem
$root = Split-Path -Parent $PSScriptRoot
$output = Join-Path $root 'artifacts'
$project = Join-Path $root 'src/ScreenLingo'
$work = [IO.Directory]::CreateDirectory((Join-Path $root '.work')).FullName
$id = 'package-' + [guid]::NewGuid().ToString('N')
$temp = (New-Item -ItemType Directory -Path (Join-Path $work $id)).FullName
$stage = Join-Path $temp 'ScreenLingo'
$name = 'ScreenLingo-latest-win-x64.zip'
$zip = Join-Path $temp $name

function Copy-RuntimeNotices($assets, $destination, $package, $prefix) {
    $dependency = $assets.project.frameworks.PSObject.Properties.Value.downloadDependencies |
        Where-Object { $_.name -eq $package }
    if ($dependency.version -notmatch '^\[([0-9.]+),') { throw "Unknown runtime pack: $package" }
    $version = $Matches[1]
    foreach ($folder in $assets.packageFolders.PSObject.Properties.Name) {
        $pack = Join-Path $folder "$package/$version"
        if (!(Test-Path -LiteralPath $pack)) { continue }
        $license = Get-ChildItem -LiteralPath $pack -File | Where-Object { $_.Name -in 'LICENSE','LICENSE.TXT' }
        if (!$license) { throw "Missing license for $pack" }
        Copy-Item -LiteralPath $license.FullName -Destination (Join-Path $destination "$prefix-LICENSE.txt")
        foreach ($notice in Get-ChildItem -LiteralPath $pack -File -Filter '*THIRD-PARTY-NOTICES*') {
            Copy-Item -LiteralPath $notice.FullName -Destination (Join-Path $destination "$prefix-NOTICES.txt")
        }
        return "$package $version"
    }
    throw "Runtime pack not found: $package"
}

function Test-UnpackedApp($folder, $trace, $expectedExit = 0) {
    $start = [Diagnostics.ProcessStartInfo]::new((Join-Path $folder 'ScreenLingo.exe'), '--check-package')
    $start.UseShellExecute = $false
    $start.WindowStyle = 'Hidden'
    $start.CreateNoWindow = $true
    $start.WorkingDirectory = $folder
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
    Write-Host 'PASS self-contained runtime, WPF, GlassBackdrop and SQLite read/write'
}

try {
    $options = @('-c','Release','-r','win-x64','--self-contained','true','-p:PublishProfile=Windows',
        '-p:UseSharedCompilation=false','-o',$stage)
    if ($Offline) { $options += @('--source',$root,'-p:NuGetAudit=false') }
    dotnet publish (Join-Path $project 'ScreenLingo.csproj') @options
    if ($LASTEXITCODE) { throw 'dotnet publish failed' }

    # Reject extra outputs including private settings, symbols and development files.
    $expected = @('ScreenLingo.exe','GlassBackdrop.dll','e_sqlite3.dll','D3DCompiler_47_cor3.dll',
        'PenImc_cor3.dll','PresentationNative_cor3.dll','vcruntime140_cor3.dll','wpfgfx_cor3.dll')
    $changes = Compare-Object $expected (Get-ChildItem -Force -LiteralPath $stage).Name
    if ($changes) { throw "Review changed publish files: $($changes.InputObject)" }
    $version = (Get-Item -LiteralPath (Join-Path $stage 'ScreenLingo.exe')).VersionInfo.ProductVersion
    $notices = [IO.Directory]::CreateDirectory((Join-Path $stage 'Notices')).FullName
    $assets = Get-Content -Raw -Encoding UTF8 (Join-Path $project 'obj/project.assets.json') | ConvertFrom-Json
    $runtime = Copy-RuntimeNotices $assets $notices 'Microsoft.NETCore.App.Runtime.win-x64' 'Runtime'
    $desktop = Copy-RuntimeNotices $assets $notices 'Microsoft.WindowsDesktop.App.Runtime.win-x64' 'Desktop'
    $libraries = $assets.libraries.PSObject.Properties.Name
    $sqlite = $libraries | Where-Object { $_ -like 'Microsoft.Data.Sqlite*/*' }
    $raw = $libraries | Where-Object { $_ -like 'SQLitePCLRaw.*/*' }
    if (!$sqlite -or !$raw) { throw 'SQLite dependency list missing' }
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'Apache-2.0.txt') -Destination $notices
    $docs = @('PRIVACY.md','SECURITY.md','THIRD-PARTY-NOTICES.md')
    foreach ($doc in $docs) {
        Copy-Item -LiteralPath (Join-Path $root $doc) -Destination $notices
    }
    $mit = [IO.File]::ReadAllText((Join-Path $notices 'Runtime-LICENSE.txt'))
    $text = @("ScreenLingo $version", '', "$runtime (Runtime-LICENSE.txt, Runtime-NOTICES.txt)",
        "$desktop (Desktop-LICENSE.txt)", '', ($sqlite -join ', '), 'Copyright (c) Microsoft Corporation. All rights reserved.',
        $mit, '', ($raw -join ', '), 'Copyright 2014-2024 SourceGear, LLC. Apache-2.0 (Apache-2.0.txt).',
        'SQLite: https://www.sqlite.org/copyright.html')
    [IO.File]::WriteAllLines((Join-Path $notices 'ThirdParty.txt'), [string[]]$text)
    Get-Content -Raw -Encoding UTF8 -LiteralPath (Join-Path $PSScriptRoot '快速开始.txt') |
        Set-Content -Encoding UTF8 -LiteralPath (Join-Path $stage '快速开始.txt')

    # Check the final folder too, including everything added after dotnet publish.
    $noticeNames = $docs + @('Apache-2.0.txt','Runtime-LICENSE.txt','Runtime-NOTICES.txt','Desktop-LICENSE.txt','ThirdParty.txt')
    $allowed = $expected + @('快速开始.txt','Notices') + @($noticeNames | ForEach-Object { "Notices\$_" })
    $entries = Get-ChildItem -LiteralPath $stage -Recurse -Force
    $actual = $entries | ForEach-Object { $_.FullName.Substring($stage.Length + 1) }
    $changes = Compare-Object -CaseSensitive $allowed $actual
    if ($changes) { throw "Unexpected package layout: $($changes.InputObject)" }
    foreach ($entry in $entries) {
        if (($entry.Attributes -band [IO.FileAttributes]::ReparsePoint) -or
            ($entry.PSIsContainer -ne ($entry.FullName -eq $notices)) -or
            (!$entry.PSIsContainer -and $entry.Length -eq 0)) { throw "Invalid package entry: $($entry.Name)" }
    }
    [IO.Compression.ZipFile]::CreateFromDirectory($stage, $zip, [IO.Compression.CompressionLevel]::Optimal, $true, [Text.Encoding]::UTF8)
    $testPath = Join-Path $temp '译读 解压验证'
    [IO.Compression.ZipFile]::ExtractToDirectory($zip, $testPath, [Text.Encoding]::UTF8)
    $copy = Join-Path $testPath 'ScreenLingo'
    $files = Get-ChildItem -LiteralPath $stage -Recurse -File -Force
    if ((Get-ChildItem -LiteralPath $testPath -Recurse -File -Force).Count -ne $files.Count) { throw 'ZIP file count mismatch' }
    foreach ($file in $files) {
        $target = Join-Path $copy $file.FullName.Substring($stage.Length + 1)
        if ((Get-FileHash -LiteralPath $file.FullName).Hash -ne (Get-FileHash -LiteralPath $target).Hash) {
            throw "ZIP content mismatch: $target"
        }
    }
    # A broken payload must not be mistaken for a successful GUI process.
    foreach ($case in @(@('GlassBackdrop.dll',12), @('e_sqlite3.dll',13))) {
        $dll = Join-Path $copy $case[0]
        Move-Item -LiteralPath $dll -Destination "$dll.disabled"
        try { Test-UnpackedApp $copy (Join-Path $temp "negative-$($case[1]).log") $case[1] }
        finally { Move-Item -LiteralPath "$dll.disabled" -Destination $dll }
        Write-Host "PASS missing $($case[0]) detected at stage $($case[1])"
    }
    Test-UnpackedApp $copy (Join-Path $temp 'host.log')
    $digest = (Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash.ToLowerInvariant()
    [void][IO.Directory]::CreateDirectory($output)
    Move-Item -LiteralPath $zip -Destination (Join-Path $output $name) -Force
    Set-Content -LiteralPath (Join-Path $output "$name.sha256") -Encoding ASCII -Value "$digest  $name"
    Write-Host "PASS $version · $($files.Count) files · $name · $digest"
} finally {
    # Only our unique staging folder, never the installed copy or the downloads folder.
    if ($temp -eq (Join-Path $work $id) -and (Split-Path -Parent $temp) -eq $work) {
        Remove-Item -LiteralPath $temp -Recurse -Force
    }
}
