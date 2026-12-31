$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8

$root = Split-Path -Parent $PSScriptRoot
& (Join-Path $PSScriptRoot 'build.ps1')
if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath (Join-Path $root 'build\test-classes\com\jerrycraft\skinagent\tests\AllTests.class'))) {
    throw 'Build did not produce test classes.'
}

$candidates = @()
if ($env:SKINAGENT_JDK) { $candidates += $env:SKINAGENT_JDK }
$candidates += 'D:\Program\Java JDK\8'
if ($env:JAVA_HOME) { $candidates += $env:JAVA_HOME }
$javacOnPath = Get-Command javac -ErrorAction SilentlyContinue
if ($javacOnPath) { $candidates += (Split-Path -Parent (Split-Path -Parent $javacOnPath.Source)) }
$jdk = $null
foreach ($candidate in $candidates) {
    if ($candidate -and (Test-Path -LiteralPath (Join-Path $candidate 'bin\java.exe'))) { $jdk = $candidate; break }
}
if (-not $jdk) { throw 'No Java runtime found for tests.' }
$java = Join-Path $jdk 'bin\java.exe'
$sep = [System.IO.Path]::PathSeparator
$cp = "$(Join-Path $root 'build\classes')$sep$(Join-Path $root 'build\test-classes')$sep$(Join-Path $root 'lib\asm-9.9.jar')"
Write-Host "Running tests with $java"
$javaArgs = @('-Dfile.encoding=UTF-8', '-Djava.awt.headless=true', '-cp', $cp, 'com.jerrycraft.skinagent.tests.AllTests')
$ErrorActionPreference = 'Continue'
& $java @javaArgs 2>&1 | ForEach-Object { "$_" }
exit $LASTEXITCODE
