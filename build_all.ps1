param(
    [switch]$SkipQa
)

$ErrorActionPreference = "Stop"
$env:STORM_QA_SILENT_BG = "1"
$env:PYTHONUTF8 = "1"

# Rule 4 & 16: BelowNormal priority + reserve >=1 full CPU core
$proc = [System.Diagnostics.Process]::GetCurrentProcess()
$proc.PriorityClass = [System.Diagnostics.ProcessPriorityClass]::BelowNormal
$cores = [Environment]::ProcessorCount
if ($cores -gt 2) {
    $cap = [Math]::Max(2, [Math]::Min($cores - 2, [int][Math]::Floor($cores * 0.25) + 2))
    $proc.ProcessorAffinity = [IntPtr](([int64]1 -shl $cap) - 1)
}
$maxCargoJobs = [Math]::Max(2, [Math]::Min(3, $cores - 2))
$maxGradleWorkers = [Math]::Max(2, [Math]::Min(3, $cores - 2))

$baseDir = $PSScriptRoot
if (-not $baseDir) { $baseDir = (Get-Location).Path }
$filesDir = Join-Path $baseDir "Files"
$installerDir = Join-Path $baseDir "installer\StormInstaller"
$payloadDir = Join-Path $installerDir "Payload"
$androidDir = Join-Path $baseDir "android"

$cargoTxt = Get-Content (Join-Path $baseDir "Cargo.toml") -Raw
$appVersion = ""
if ($cargoTxt -match '(?m)^version\s*=\s*"([^"]+)"') { $appVersion = $Matches[1] }
if ($appVersion -notmatch '^\d+\.\d+\.\d+$') {
    throw "CRITICAL: Invalid workspace Cargo.toml version '$appVersion' (expected X.Y.Z without v prefix)"
}

Write-Host "=================================================================" -ForegroundColor Cyan
Write-Host "   STORM CONNECT $appVersion - PURE-RUST RELEASE PIPELINE" -ForegroundColor Cyan
Write-Host "=================================================================" -ForegroundColor Cyan

# Cleanup stale artifacts
if (Test-Path $filesDir) { Remove-Item "$filesDir\*" -Recurse -Force -ErrorAction SilentlyContinue }
New-Item -ItemType Directory -Path $filesDir -Force | Out-Null
New-Item -ItemType Directory -Path $payloadDir -Force | Out-Null

# Locate Authenticode signing tool and CN=STORM TEAM certificate
$signtool = Get-ChildItem "C:\Program Files (x86)\Windows Kits\10\bin\*\x64\signtool.exe" -ErrorAction SilentlyContinue |
    Sort-Object FullName -Descending | Select-Object -First 1 -ExpandProperty FullName
$cert = $null
foreach ($loc in @('CurrentUser', 'LocalMachine')) {
    try {
        $store = [System.Security.Cryptography.X509Certificates.X509Store]::new('My', $loc)
        $store.Open('ReadOnly')
        $cert = $store.Certificates | Where-Object { $_.HasPrivateKey -and $_.Subject -like "*CN=STORM TEAM*" } | Select-Object -First 1
        $store.Close()
        if ($cert) { break }
    } catch { }
}
if (-not $cert) {
    throw "CRITICAL: CN=STORM TEAM certificate with private key not found!"
}
$certThumb = $cert.Thumbprint

function Invoke-StormSign([string]$FilePath) {
    if ($signtool -and (Test-Path $signtool)) {
        $tsUrls = @("http://timestamp.digicert.com", "http://timestamp.sectigo.com")
        foreach ($ts in $tsUrls) {
            & $signtool sign /fd SHA256 /tr $ts /td SHA256 /d "STORM CONNECT" /du "https://stormgamesworld.ru/programs/STORM_CONNECT" /sha1 $certThumb $FilePath | Out-Null
            if ($LASTEXITCODE -eq 0) { return }
        }
        & $signtool sign /fd SHA256 /d "STORM CONNECT" /sha1 $certThumb $FilePath | Out-Null
        if ($LASTEXITCODE -ne 0) { throw "signtool failed for $FilePath" }
    } else {
        $sig = Set-AuthenticodeSignature -FilePath $FilePath -Certificate $cert -HashAlgorithm SHA256
        if ($sig.Status -ne 'Valid') { throw "Authenticode signing failed for $FilePath" }
    }
}

# Step 0: Pre-flight QA Gate
if (-not $SkipQa) {
    Write-Host "[0/6] Running Pre-flight QA Gate (version parity, JS syntax, Rust tests)..." -ForegroundColor Yellow

    $gradleTxt = Get-Content (Join-Path $androidDir "app\build.gradle.kts") -Raw
    if ($gradleTxt -notmatch ("versionName\s*=\s*`"" + [regex]::Escape($appVersion) + "`"")) {
        throw "Version mismatch in android/app/build.gradle.kts"
    }
    $instProjTxt = Get-Content (Join-Path $installerDir "StormInstaller.csproj") -Raw
    if ($instProjTxt -notmatch ("<Version>" + [regex]::Escape($appVersion) + "</Version>")) {
        throw "Version mismatch in StormInstaller.csproj"
    }
    $instProgTxt = Get-Content (Join-Path $installerDir "Program.cs") -Raw
    if ($instProgTxt -notmatch ("AppVersion\s*=\s*`"" + [regex]::Escape($appVersion) + "`"")) {
        throw "Version mismatch in StormInstaller/Program.cs"
    }

    if (Get-Command node -ErrorAction SilentlyContinue) {
        foreach ($jsf in @("ui\i18n.js", "ui\guide.js", "ui\app.js", "ui\storm_uniform_icon_grid.js")) {
            & node --check (Join-Path $baseDir $jsf)
            if ($LASTEXITCODE -ne 0) { throw "JS syntax check failed: $jsf" }
        }
    }

    Push-Location $baseDir
    try {
        cargo test --workspace --jobs $maxCargoJobs
        if ($LASTEXITCODE -ne 0) { throw "Rust workspace tests failed!" }
    } finally {
        Pop-Location
    }
}

# Step 1: Build Native Rust Windows Desktop + Relay Binaries
Write-Host "[1/6] Building Pure-Rust Windows Desktop & Relay (Release)..." -ForegroundColor Yellow
Push-Location $baseDir
try {
    cargo build --release --bin storm_connect --bin storm-connect-relay --jobs $maxCargoJobs
    if ($LASTEXITCODE -ne 0) { throw "Rust Windows release build failed!" }
} finally {
    Pop-Location
}

$rawDesktopExe = Join-Path $baseDir "target\release\storm_connect.exe"
$rawRelayExe = Join-Path $baseDir "target\release\storm-connect-relay.exe"
if (-not (Test-Path $rawDesktopExe)) { throw "Missing built desktop binary: $rawDesktopExe" }

# Verify version metadata on GUI desktop binary and console relay binary
$fileVer = (Get-Item $rawDesktopExe).VersionInfo.ProductVersion
if (-not $fileVer -or -not $fileVer.StartsWith($appVersion)) {
    throw "Desktop PE ProductVersion mismatch: '$fileVer' does not start with '$appVersion'"
}
if (Test-Path $rawRelayExe) {
    $relayVer = ((& $rawRelayExe --version) | Out-String).Trim()
    if ($relayVer -ne $appVersion) { throw "Relay --version mismatch: '$relayVer' != '$appVersion'" }
}
$deskMb = [math]::Round((Get-Item $rawDesktopExe).Length / 1MB, 2)
Write-Host "  -> Native Rust storm_connect.exe built: $deskMb MB (ProductVersion=$fileVer)" -ForegroundColor Green

# Step 2: Stage Portable ZIP & Installer Payload
Write-Host "[2/6] Signing & Packaging Portable ZIP and Installer Payload..." -ForegroundColor Yellow
$stageDir = Join-Path $env:TEMP ("STORM_CONNECT_STAGE_" + [guid]::NewGuid().ToString("N").Substring(0, 8))
New-Item -ItemType Directory -Path $stageDir -Force | Out-Null

try {
    $stagedExe = Join-Path $stageDir "STORM CONNECT.exe"
    Copy-Item $rawDesktopExe $stagedExe -Force
    Copy-Item (Join-Path $baseDir "AppIcon.ico") (Join-Path $stageDir "AppIcon.ico") -Force
    if (Test-Path $rawRelayExe) {
        $stagedRelay = Join-Path $stageDir "storm-connect-relay.exe"
        Copy-Item $rawRelayExe $stagedRelay -Force
        Invoke-StormSign $stagedRelay
    }
    Invoke-StormSign $stagedExe

    # Export STORM TEAM public root certificate for StormInstaller
    $cerPath = Join-Path $payloadDir "STORM_SERTIFICATE.cer"
    [System.IO.File]::WriteAllBytes($cerPath, $cert.Export([System.Security.Cryptography.X509Certificates.X509ContentType]::Cert))

    # Build installer Payload.zip (without portable marker)
    $payloadZip = Join-Path $payloadDir "Payload.zip"
    if (Test-Path $payloadZip) { Remove-Item $payloadZip -Force }
    Compress-Archive -Path "$stageDir\*" -DestinationPath $payloadZip -CompressionLevel Optimal -Force

    # Add portable marker and build Portable ZIP
    New-Item -ItemType File -Path (Join-Path $stageDir "portable.marker") -Force | Out-Null
    $portableZip = Join-Path $filesDir "STORM_CONNECT_${appVersion}.zip"
    Compress-Archive -Path "$stageDir\*" -DestinationPath $portableZip -CompressionLevel Optimal -Force
} finally {
    Remove-Item $stageDir -Recurse -Force -ErrorAction SilentlyContinue
}

# Step 3: Build & Sign StormInstaller Setup.exe
Write-Host "[3/6] Building & Signing StormInstaller Setup..." -ForegroundColor Yellow
dotnet publish "$installerDir\StormInstaller.csproj" -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -m:1 /nr:false
if ($LASTEXITCODE -ne 0) { throw "StormInstaller publish failed!" }
$rawSetupExe = Join-Path $installerDir "bin\Release\net10.0-windows\win-x64\publish\STORM_CONNECT_${appVersion}_Setup.exe"
$finalSetupExe = Join-Path $filesDir "STORM_CONNECT_${appVersion}_Setup.exe"
Copy-Item $rawSetupExe $finalSetupExe -Force
Invoke-StormSign $finalSetupExe
Remove-Item $payloadDir -Recurse -Force -ErrorAction SilentlyContinue

# Step 4: Cross-compile Rust Core (.so) for Android (arm64-v8a + armeabi-v7a + x86_64)
Write-Host "[4/6] Cross-compiling libstorm_connect_core.so (arm64-v8a, armeabi-v7a, x86_64)..." -ForegroundColor Yellow
if (-not $env:ANDROID_HOME -or -not (Test-Path $env:ANDROID_HOME)) {
    $defaultSdk = Join-Path $env:LOCALAPPDATA "Android\Sdk"
    if (Test-Path $defaultSdk) { $env:ANDROID_HOME = $defaultSdk }
    elseif ($env:ANDROID_SDK_ROOT -and (Test-Path $env:ANDROID_SDK_ROOT)) { $env:ANDROID_HOME = $env:ANDROID_SDK_ROOT }
}
$ndkRoot = $env:ANDROID_NDK_HOME
if (-not $ndkRoot -or -not (Test-Path $ndkRoot)) {
    $ndkRoot = Get-ChildItem (Join-Path $env:ANDROID_HOME "ndk") -Directory -ErrorAction SilentlyContinue |
        Sort-Object Name -Descending | Select-Object -First 1 -ExpandProperty FullName
}
if (-not $ndkRoot -or -not (Test-Path $ndkRoot)) {
    throw "CRITICAL: Android NDK not found under $env:ANDROID_HOME\ndk"
}
$ndkBin = Join-Path $ndkRoot "toolchains\llvm\prebuilt\windows-x86_64\bin"
$env:CARGO_TARGET_AARCH64_LINUX_ANDROID_LINKER = "$ndkBin\aarch64-linux-android26-clang.cmd"
$env:CC_aarch64_linux_android = "$ndkBin\aarch64-linux-android26-clang.cmd"
$env:AR_aarch64_linux_android = "$ndkBin\llvm-ar.exe"

$env:CARGO_TARGET_ARMV7_LINUX_ANDROIDEABI_LINKER = "$ndkBin\armv7a-linux-androideabi26-clang.cmd"
$env:CC_armv7_linux_androideabi = "$ndkBin\armv7a-linux-androideabi26-clang.cmd"
$env:AR_armv7_linux_androideabi = "$ndkBin\llvm-ar.exe"

$env:CARGO_TARGET_X86_64_LINUX_ANDROID_LINKER = "$ndkBin\x86_64-linux-android26-clang.cmd"
$env:CC_x86_64_linux_android = "$ndkBin\x86_64-linux-android26-clang.cmd"
$env:AR_x86_64_linux_android = "$ndkBin\llvm-ar.exe"

Push-Location $baseDir
try {
    foreach ($t in @("aarch64-linux-android", "armv7-linux-androideabi", "x86_64-linux-android")) {
        Write-Host "  -> Building storm-connect-core for $t..." -ForegroundColor Cyan
        cargo build --release -p storm-connect-core --lib --target $t --jobs $maxCargoJobs
        if ($LASTEXITCODE -ne 0) { throw "Android Rust cross-compile failed for $t" }
    }
} finally {
    Pop-Location
}

$abiMap = @{
    "aarch64-linux-android" = "arm64-v8a"
    "armv7-linux-androideabi" = "armeabi-v7a"
    "x86_64-linux-android" = "x86_64"
}
foreach ($kv in $abiMap.GetEnumerator()) {
    $dst = Join-Path $androidDir ("app\src\main\jniLibs\" + $kv.Value)
    New-Item -ItemType Directory -Path $dst -Force | Out-Null
    Copy-Item (Join-Path $baseDir ("target\" + $kv.Key + "\release\libstorm_connect_core.so")) $dst -Force
}

# Step 5: Test & Build Signed Android Release APK
Write-Host "[5/6] Testing & Building Signed Android Release APK..." -ForegroundColor Yellow
if (-not $env:JAVA_HOME -or -not (Test-Path $env:JAVA_HOME)) {
    $discoveredJdk = Get-ChildItem (Join-Path $env:USERPROFILE ".jdks") -Directory -Filter "jdk-21*" -ErrorAction SilentlyContinue |
        Sort-Object Name -Descending | Select-Object -First 1 -ExpandProperty FullName
    if ($discoveredJdk) { $env:JAVA_HOME = $discoveredJdk }
}
if ($env:JAVA_HOME) { $env:Path = "$env:JAVA_HOME\bin;$env:Path" }

Push-Location $androidDir
try {
    & .\gradlew.bat testDebugUnitTest lintVitalRelease assembleRelease "--max-workers=$maxGradleWorkers" "-Dorg.gradle.priority=low" --no-daemon
    if ($LASTEXITCODE -ne 0) { throw "Android Gradle test/build failed!" }
} finally {
    Pop-Location
}

$rawApk = Join-Path $androidDir "app\build\outputs\apk\release\app-release.apk"
if (-not (Test-Path $rawApk)) { throw "Release APK not found: $rawApk" }
$finalApk = Join-Path $filesDir "STORM_CONNECT_${appVersion}.apk"
Copy-Item $rawApk $finalApk -Force

# Step 6: Verify APK & Windows Signatures + SHA-256 Summary
$apksigner = Get-ChildItem "$env:ANDROID_HOME\build-tools\*\apksigner.bat" -ErrorAction SilentlyContinue |
    Sort-Object FullName -Descending | Select-Object -First 1 -ExpandProperty FullName
if ($apksigner) {
    Write-Host "[6/6] Verifying APK signature..." -ForegroundColor Yellow
    & $apksigner verify --verbose $finalApk
    if ($LASTEXITCODE -ne 0) { throw "APK signature verification failed!" }
}

Write-Host "`n=================================================================" -ForegroundColor Green
Write-Host "   STORM CONNECT $appVersion PURE-RUST ARTIFACTS READY IN Files\" -ForegroundColor Green
Get-ChildItem $filesDir -File | Sort-Object Name | ForEach-Object {
    $hash = (Get-FileHash $_.FullName -Algorithm SHA256).Hash
    $mb = [math]::Round($_.Length / 1MB, 2)
    Write-Host ("   {0} ({1} MB, {2} bytes) | SHA256: {3}" -f $_.Name, $mb, $_.Length, $hash) -ForegroundColor Cyan
}
Write-Host "=================================================================" -ForegroundColor Green
