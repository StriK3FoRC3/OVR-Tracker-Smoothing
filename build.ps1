param([switch]$SkipTests)
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
cmake -S . -B build-native -G "Visual Studio 17 2022" -A x64
if ($LASTEXITCODE) { throw "CMake configuration failed." }
cmake --build build-native --config Release
if ($LASTEXITCODE) { throw "Native build failed." }
dotnet publish app/SmoothTracking.csproj -c Release -o build/app --self-contained true -r win-x64 -p:NuGetAudit=false
if ($LASTEXITCODE) { throw "Desktop app build failed." }
New-Item -ItemType Directory -Force build/app/driver/resources/settings | Out-Null
Copy-Item driver/driver.vrdrivermanifest build/app/driver/
Copy-Item driver/resources/settings/default.vrsettings build/app/driver/resources/settings/
New-Item -ItemType Directory -Force build/app/licenses | Out-Null
Copy-Item third_party/openvr/LICENSE build/app/licenses/OpenVR-LICENSE.txt
Copy-Item third_party/minhook/LICENSE.txt build/app/licenses/MinHook-LICENSE.txt
Copy-Item LICENSE.txt build/app/LICENSE.txt
Copy-Item README.md build/app/README.md
if (-not $SkipTests) {
    ctest --test-dir build-native -C Release --output-on-failure
    if ($LASTEXITCODE) { throw "Native checks failed." }
    $previousData = $env:SMOOTHTRACKING_DATA_DIR
    try {
        $env:SMOOTHTRACKING_DATA_DIR = Join-Path $PSScriptRoot 'build-native/test-user'
        New-Item -ItemType Directory -Force $env:SMOOTHTRACKING_DATA_DIR | Out-Null
        $check = Start-Process -FilePath (Join-Path $PSScriptRoot 'build/OVR Tracker Smoothing.exe') -ArgumentList '--self-test' -PassThru -Wait -WindowStyle Hidden
        if ($check.ExitCode) { throw "App checks failed. See build/app/self-test-results.txt." }
    } finally { $env:SMOOTHTRACKING_DATA_DIR = $previousData }
}
Write-Host "Ready: $PSScriptRoot\build\OVR Tracker Smoothing.exe"
