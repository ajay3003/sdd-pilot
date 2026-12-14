<#
.SYNOPSIS
  Runs one of BirkNext's own test projects (xUnit v3) with `dotnet test`, and with `dotnet <assembly>.dll` when `dotnet test` cannot start it.
.DESCRIPTION
  BirkNext.Api.Tests, BirkNext.Web.Tests and BirkNext.Web.PlaywrightTests are xUnit v3 projects (missing things 3.10): each builds an executable,
  and `dotnet test` (VSTest, xunit.runner.visualstudio) starts that .exe. Where a machine policy refuses to start executables from the build
  folder, `dotnet test` reports "An error occurred trying to start process '...\<project>.exe'" and runs nothing. The same tests then run with
  `dotnet <project>.dll` (xUnit's in-process runner), which takes the same VSTest filter (-filterVSTest), writes a TRX (-result-trx) and lists
  tests (-list tests). Nothing else changes: same build, same filter text, same TRX location, same exit code meaning (0 = all passed).
  Output is written to the pipeline (so `$x = Invoke-BirkNextDotnetTest ...` captures it, as `& dotnet test ... 2>&1` did) and, with -LogPath,
  to that file instead. $LASTEXITCODE is set to the run's exit code.
#>

function Invoke-BirkNextDotnetTest {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string]$Project,
        [string]$Configuration,
        [string]$Filter,
        [switch]$ListTests,
        [switch]$NoBuild,
        [string]$ArtifactsPath,
        [string]$ResultsDirectory,
        [string]$TrxFileName,
        [switch]$Trx,
        [string[]]$Properties = @(),
        [string]$LogPath
    )
    $a = @('test', $Project)
    if ($Configuration) { $a += @('-c', $Configuration) }
    if ($NoBuild) { $a += '--no-build' }
    if ($ArtifactsPath) { $a += @('--artifacts-path', $ArtifactsPath) }
    foreach ($p in $Properties) { $a += "-p:$p" }
    if ($ListTests) { $a += '--list-tests' }
    if ($Filter) { $a += @('--filter', $Filter) }
    if ($TrxFileName) { $a += @('--logger', "trx;LogFileName=$TrxFileName") } elseif ($Trx) { $a += @('--logger', 'trx') }
    if ($ResultsDirectory) { $a += @('--results-directory', $ResultsDirectory) }

    # Windows PowerShell turns a native tool's stderr into error records; with ErrorActionPreference Stop that would end the caller's script.
    $previous = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    try {
        $lines = New-Object System.Collections.Generic.List[string]
        & dotnet @a 2>&1 | ForEach-Object { $line = "$_"; $lines.Add($line); Write-BirkNextTestLine $line $LogPath }
        $code = $LASTEXITCODE
        $blocked = $lines | Where-Object { $_ -match "An error occurred trying to start process '.+\.exe'" } | Select-Object -First 1
        if (-not $blocked) { $global:LASTEXITCODE = $code; return }

        # dotnet test built (unless -NoBuild) and named the assembly: "Test run for C:\...\X.dll (.NETCoreApp,Version=v8.0)".
        $dll = $lines | ForEach-Object { if ($_ -match '^Test run for (.+\.dll) \(') { $Matches[1] } } | Select-Object -First 1
        if (-not $dll -or -not (Test-Path -LiteralPath $dll)) {
            Write-BirkNextTestLine "The test executable could not be started and its assembly was not found in the dotnet test output." $LogPath
            $global:LASTEXITCODE = if ($code -ne 0) { $code } else { 1 }
            return
        }
        Write-BirkNextTestLine "dotnet test could not start $([IO.Path]::ChangeExtension($dll, '.exe')) on this machine; running the same tests with dotnet $([IO.Path]::GetFileName($dll))." $LogPath
        $x = @($dll, '-noLogo', '-noColor')
        if ($ListTests) { $x += @('-list', 'tests') }
        if ($Filter) { $x += @('-filterVSTest', $Filter) }
        if ($Trx -and -not $TrxFileName) { $TrxFileName = '{0}_{1:yyyy-MM-dd_HH_mm_ss}.trx' -f [IO.Path]::GetFileNameWithoutExtension($dll), (Get-Date) }
        if ($TrxFileName -and -not $ListTests) {
            $dir = if ($ResultsDirectory) { $ResultsDirectory } else { Join-Path (Get-Location) 'TestResults' }
            New-Item -ItemType Directory -Force $dir | Out-Null
            $x += @('-result-trx', (Join-Path $dir $TrxFileName))
        }
        # VSTest runs a test process in its output folder; so does this.
        Push-Location (Split-Path -Parent $dll)
        try {
            if ($ListTests) { Write-BirkNextTestLine 'The following Tests are available:' $LogPath }
            & dotnet @x 2>&1 | ForEach-Object {
                $line = "$_"
                # The VSTest list indents each test; callers count those lines.
                if ($ListTests -and $line.Trim()) { $line = "    $line" }
                Write-BirkNextTestLine $line $LogPath
            }
            $global:LASTEXITCODE = $LASTEXITCODE
        }
        finally { Pop-Location }
    }
    finally { $ErrorActionPreference = $previous }
}

function Write-BirkNextTestLine([string]$Line, [string]$LogPath) {
    if ($LogPath) { Add-Content -LiteralPath $LogPath -Value $Line -Encoding UTF8 } else { Write-Output $Line }
}

Export-ModuleMember -Function Invoke-BirkNextDotnetTest
