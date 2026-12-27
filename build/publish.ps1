# Release çıktıları: artifacts\MacroZ.exe (taşınabilir) ve artifacts\MacroZ-Setup.exe (kurulum)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$out = Join-Path $root 'artifacts'
$work = Join-Path $root 'artifacts\obj'
$app = Join-Path $root 'src\MacroZ.App'
$setup = Join-Path $root 'src\MacroZ.Setup'

function Invoke-Dotnet { & dotnet @args; if ($LASTEXITCODE -ne 0) { throw "dotnet $($args[0]) başarısız oldu" } }

if (Test-Path $work) { Remove-Item $work -Recurse -Force }
New-Item -ItemType Directory -Force "$work\files" | Out-Null
$common = '-c', 'Release', '-r', 'win-x64', '--self-contained', 'true', '-p:PublishSingleFile=true', '-p:DebugType=none', '--nologo', '-v', 'q'

# Kurulan sürüm: hızlı açılış için ReadyToRun, sıkıştırma yok, geçici klasöre açılma yok
Invoke-Dotnet publish $app @common '-p:PublishReadyToRun=true' -o "$work\installed"
# Taşınabilir sürüm: tek dosya
Invoke-Dotnet publish $app @common '-p:EnableCompressionInSingleFile=true' '-p:IncludeNativeLibrariesForSelfExtract=true' -o "$work\portable"

Invoke-Dotnet build $setup -c Release --nologo -v q -o "$work\uninstall"
Copy-Item "$work\uninstall\Uninstall.exe" "$work\installed"
Compress-Archive "$work\installed\*" "$work\payload.zip" -CompressionLevel Optimal
Invoke-Dotnet build $setup -c Release --nologo -v q "-p:Payload=$work\payload.zip" -o "$work\setup"

Copy-Item "$work\portable\MacroZ.exe", "$work\setup\MacroZ-Setup.exe" $out -Force
Remove-Item $work -Recurse -Force
Get-ChildItem $out -File | Select-Object Name, @{ n = 'MB'; e = { [math]::Round($_.Length / 1MB, 1) } }
