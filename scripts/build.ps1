$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8

$root = Split-Path -Parent $PSScriptRoot
$asmJar = Join-Path $root 'lib\asm-9.9.jar'
$versionSource = Join-Path $root 'src\main\java\com\jerrycraft\skinagent\agent\AgentVersion.java'
if (-not (Test-Path -LiteralPath $versionSource)) { throw "Version source not found: $versionSource" }
$versionMatch = Select-String -LiteralPath $versionSource -Pattern 'VERSION\s*=\s*"([^"]+)"' | Select-Object -First 1
if (-not $versionMatch) { throw "Could not read VERSION from $versionSource" }
$agentVersion = $versionMatch.Matches[0].Groups[1].Value

function Resolve-Jdk {
    $candidates = @()
    if ($env:SKINAGENT_JDK) { $candidates += $env:SKINAGENT_JDK }
    $candidates += 'D:\Program\Java JDK\8'
    if ($env:JAVA_HOME) { $candidates += $env:JAVA_HOME }
    $javacOnPath = Get-Command javac -ErrorAction SilentlyContinue
    if ($javacOnPath) { $candidates += (Split-Path -Parent (Split-Path -Parent $javacOnPath.Source)) }
    foreach ($candidate in $candidates) {
        if ($candidate -and (Test-Path -LiteralPath (Join-Path $candidate 'bin\javac.exe'))) {
            return $candidate
        }
    }
    throw 'No JDK found. Set SKINAGENT_JDK or JAVA_HOME to a JDK installation.'
}

$jdk = Resolve-Jdk
$javac = Join-Path $jdk 'bin\javac.exe'
$jarTool = Join-Path $jdk 'bin\jar.exe'
$versionText = 'unknown'
$releaseFile = Join-Path $jdk 'release'
if (Test-Path -LiteralPath $releaseFile) {
    $match = Select-String -LiteralPath $releaseFile -Pattern 'JAVA_VERSION="([^"]+)"' | Select-Object -First 1
    if ($match) { $versionText = $match.Matches[0].Groups[1].Value }
}
$jdk8 = $versionText -like '1.8*'
$compatFlags = if ($jdk8) { @('-source', '1.8', '-target', '1.8') } else { @('--release', '8') }
Write-Host "Building with JDK $versionText ($jdk)"
# javac on newer JDKs writes option deprecation warnings to stderr; do not
# let Windows PowerShell turn native stderr into a terminating error.
$ErrorActionPreference = 'Continue'

$build = Join-Path $root 'build'
if (Test-Path -LiteralPath $build) { Remove-Item -LiteralPath $build -Recurse -Force }
$classes = Join-Path $build 'classes'
$testClasses = Join-Path $build 'test-classes'
$stage = Join-Path $build 'jar-stage'
$asmStage = Join-Path $build 'asm-stage'
$dist = Join-Path $root 'dist'
New-Item -ItemType Directory -Force -Path $classes, $testClasses, $stage, $asmStage, $dist | Out-Null

$mainFiles = @(Get-ChildItem -LiteralPath (Join-Path $root 'src\main\java') -Recurse -Filter '*.java' | ForEach-Object { $_.FullName })
Write-Host "Compiling $($mainFiles.Count) main source files..."
& $javac -encoding UTF-8 @compatFlags -Xlint:all,-options -cp $asmJar -d $classes @mainFiles 2>&1 | ForEach-Object { "$_" }
if ($LASTEXITCODE -ne 0) { throw 'Main compilation failed.' }

$testFiles = @(Get-ChildItem -LiteralPath (Join-Path $root 'src\test\java') -Recurse -Filter '*.java' | ForEach-Object { $_.FullName })
$sep = [System.IO.Path]::PathSeparator
$testCompileCp = "$classes$sep$asmJar"
Write-Host "Compiling $($testFiles.Count) test source files..."
& $javac -encoding UTF-8 @compatFlags -Xlint:all,-options -cp $testCompileCp -d $testClasses @testFiles 2>&1 | ForEach-Object { "$_" }
if ($LASTEXITCODE -ne 0) { throw 'Test compilation failed.' }

Write-Host 'Packaging single JAR (main classes + bundled ASM 9.9, excluding module-info)...'
Add-Type -AssemblyName System.IO.Compression.FileSystem
[System.IO.Compression.ZipFile]::ExtractToDirectory($asmJar, $asmStage)
Copy-Item -LiteralPath (Join-Path $asmStage 'org') -Destination $stage -Recurse -Force
Copy-Item -Path (Join-Path $classes '*') -Destination $stage -Recurse -Force

$manifestPath = Join-Path $build 'MANIFEST.MF'
$manifest = @(
    'Manifest-Version: 1.0',
    'Main-Class: com.jerrycraft.skinagent.agent.AgentMain',
    'Premain-Class: com.jerrycraft.skinagent.agent.SkinAgent',
    'Can-Redefine-Classes: false',
    'Can-Retransform-Classes: false',
    'Implementation-Title: Jerry Craft Skin Agent',
    "Implementation-Version: $agentVersion",
    ''
) -join "`r`n"
[System.IO.File]::WriteAllText($manifestPath, $manifest + "`r`n", (New-Object System.Text.UTF8Encoding($false)))

$outJar = Join-Path $dist 'skin-agent.jar'
if (Test-Path -LiteralPath $outJar) { Remove-Item -LiteralPath $outJar -Force }
& $jarTool cfm $outJar $manifestPath -C $stage .
if ($LASTEXITCODE -ne 0) { throw 'JAR packaging failed.' }

$hash = (Get-FileHash -LiteralPath $outJar -Algorithm SHA256).Hash.ToLowerInvariant()
$size = (Get-Item -LiteralPath $outJar).Length
Write-Host "Built: $outJar ($size bytes)"
Write-Host "SHA-256: $hash"
