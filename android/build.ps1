# Windows PowerShell 5.1. Run .\build.ps1 for release or .\build.ps1 -Fixture for offline testing.
[CmdletBinding()]
param(
    [switch]$Fixture,
    [string]$Sdk = "$env:LOCALAPPDATA\Android\Sdk",
    [string]$JavaHome = $env:JAVA_HOME,
    [string]$Platform = 'android-37.0',
    [string]$BuildTools = '36.0.0'
)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
if (-not $JavaHome) { $JavaHome = (Split-Path -Parent (Split-Path -Parent (Get-Command javac.exe -ErrorAction Stop).Source)) }

function Invoke-AndroidTool {
    param([string]$Executable)
    & $Executable @args
    if ($LASTEXITCODE -ne 0) {
        throw "$([IO.Path]::GetFileName($Executable)) failed with exit code $LASTEXITCODE."
    }
}

$android = Join-Path $Sdk "platforms\$Platform\android.jar"
$tools = Join-Path $Sdk "build-tools\$BuildTools"
$aapt = Join-Path $tools 'aapt2.exe'
$align = Join-Path $tools 'zipalign.exe'
$d8 = Join-Path $tools 'lib\d8.jar'
$signer = Join-Path $tools 'lib\apksigner.jar'
$java = Join-Path $JavaHome 'bin\java.exe'
$javac = Join-Path $JavaHome 'bin\javac.exe'
$jar = Join-Path $JavaHome 'bin\jar.exe'
$keytool = Join-Path $JavaHome 'bin\keytool.exe'
$manifest = Join-Path $PSScriptRoot 'AndroidManifest.xml'
$name = 'HUNAU-Android.apk'
if ($Fixture) {
    $manifest = Join-Path $PSScriptRoot 'test\AndroidManifest.xml'
    $name = 'Fixture.apk'
}
foreach ($file in @($android, $aapt, $align, $d8, $signer, $java, $javac, $jar, $keytool, $manifest)) {
    if (-not (Test-Path -LiteralPath $file -PathType Leaf)) { throw "Missing file $file" }
}

$parent = Split-Path -Parent $PSScriptRoot
$stage = Join-Path $parent 'android-stage'
$build = Join-Path $stage ([Guid]::NewGuid().ToString('N'))
$generated = Join-Path $build 'generated'
$classes = Join-Path $build 'classes'
$dex = Join-Path $build 'dex'
foreach ($folder in @($generated, $classes, $dex)) { [void][IO.Directory]::CreateDirectory($folder) }
$resources = Join-Path $build 'resources.zip'
$unsigned = Join-Path $build 'unsigned.apk'
$aligned = Join-Path $build 'aligned.apk'
$compiled = Join-Path $build 'classes.jar'
$signed = Join-Path $build $name
$result = Join-Path $stage $name

Invoke-AndroidTool $aapt compile --dir "$PSScriptRoot\res" -o $resources
Invoke-AndroidTool $aapt link -o $unsigned -I $android --manifest $manifest -A "$PSScriptRoot\assets" --java $generated --custom-package cn.hunauhelper.local --min-sdk-version 26 --target-sdk-version 35 $resources
$sources = @(Get-ChildItem -LiteralPath @("$PSScriptRoot\src", $generated) -Recurse -File -Filter '*.java' | Sort-Object FullName | ForEach-Object { $_.FullName })
if ($Fixture) { $sources += "$PSScriptRoot\test\FixtureActivity.java" }
Invoke-AndroidTool $javac -encoding UTF-8 --release 8 '-Xlint:-options' -classpath $android -d $classes @sources
Invoke-AndroidTool $jar --create --file $compiled -C $classes .
Invoke-AndroidTool $java -cp $d8 com.android.tools.r8.D8 --release --min-api 26 --lib $android --output $dex $compiled

# Append only the DEX files so the resource table retains its compression method.
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
$archive = [IO.Compression.ZipFile]::Open($unsigned, [IO.Compression.ZipArchiveMode]::Update)
try {
    if (-not (Test-Path -LiteralPath "$dex\classes.dex")) { throw 'No classes.dex produced.' }
    foreach ($entry in (Get-ChildItem -LiteralPath $dex -Filter 'classes*.dex' -File | Sort-Object Name)) {
        [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $entry.FullName, $entry.Name, [IO.Compression.CompressionLevel]::NoCompression)
    }
} finally { $archive.Dispose() }
Invoke-AndroidTool $align -f 4 $unsigned $aligned

# Keep the update identity outside the sources. DPAPI binds the password to this Windows user.
$signing = Join-Path $parent 'android-signing'
[void][IO.Directory]::CreateDirectory($signing)
$store = Join-Path $signing 'hunau.p12'
$passwordFile = Join-Path $signing 'hunau.dpapi'
$lock = [IO.File]::Open((Join-Path $signing 'sign.lock'), [IO.FileMode]::OpenOrCreate, [IO.FileAccess]::ReadWrite, [IO.FileShare]::None)
$previous = $env:HUNAU_BUILD_PASSWORD
try {
    $existing = Test-Path -LiteralPath $store -PathType Leaf
    if ($existing -ne (Test-Path -LiteralPath $passwordFile -PathType Leaf)) {
        throw 'Incomplete signing credentials. Restore the matching key and DPAPI file before building.'
    }
    if ($existing) {
        $secure = ConvertTo-SecureString ([IO.File]::ReadAllText($passwordFile))
    } else {
        $random = [Security.Cryptography.RandomNumberGenerator]::Create()
        $bytes = New-Object byte[] 32
        try {
            $random.GetBytes($bytes)
            $secure = ConvertTo-SecureString ([Convert]::ToBase64String($bytes)) -AsPlainText -Force
        } finally {
            [Array]::Clear($bytes, 0, $bytes.Length)
            $random.Dispose()
        }
        [IO.File]::WriteAllText($passwordFile, (ConvertFrom-SecureString $secure), [Text.Encoding]::ASCII)
    }
    $ptr = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($secure)
    try { $env:HUNAU_BUILD_PASSWORD = [Runtime.InteropServices.Marshal]::PtrToStringBSTR($ptr) }
    finally {
        [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($ptr)
        $secure.Dispose()
    }
    if (-not $existing) {
        Invoke-AndroidTool $keytool -genkeypair -noprompt -keystore $store -storetype PKCS12 -alias hunau -keyalg RSA -keysize 3072 -validity 10000 -dname 'CN=HUNAU Local' '-storepass:env' HUNAU_BUILD_PASSWORD '-keypass:env' HUNAU_BUILD_PASSWORD
    }
    Invoke-AndroidTool $java -jar $signer sign --ks $store --ks-key-alias hunau --ks-pass env:HUNAU_BUILD_PASSWORD --key-pass env:HUNAU_BUILD_PASSWORD --out $signed $aligned
} finally {
    $env:HUNAU_BUILD_PASSWORD = $previous
    $lock.Dispose()
}
Invoke-AndroidTool $align -c 4 $signed
Invoke-AndroidTool $java -jar $signer verify --verbose $signed
Copy-Item -LiteralPath $signed -Destination $result -Force
Write-Output $result
