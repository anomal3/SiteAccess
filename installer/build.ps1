# Сборка установщика: powershell -ExecutionPolicy Bypass -File installer\build.ps1
# Нужны .NET 9 SDK и Inno Setup 6. Результат: installer\output\SiteAccess-Setup-<версия>.exe
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12

$here = $PSScriptRoot
$root = Split-Path -Parent $here
$version = ([xml](Get-Content "$root\SiteWidget.csproj")).Project.PropertyGroup.Version

$iscc = "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe", "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe" |
    Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) { throw 'Inno Setup 6 не найден: winget install JRSoftware.InnoSetup' }

# 1. Установщик .NET 9 Desktop Runtime с сайта Microsoft, с проверкой хэша и подписи
$meta = Invoke-RestMethod 'https://builds.dotnet.microsoft.com/dotnet/release-metadata/9.0/releases.json'
$release = $meta.releases | Where-Object { $_.'release-version' -eq $meta.'latest-release' }
$file = $release.windowsdesktop.files | Where-Object { $_.rid -eq 'win-x64' -and $_.name -like '*.exe' }
$runtimeName = "windowsdesktop-runtime-$($release.windowsdesktop.version)-win-x64.exe"
$redist = "$here\redist"
$runtime = "$redist\$runtimeName"
New-Item -ItemType Directory -Force $redist | Out-Null
if (-not (Test-Path $runtime)) { Invoke-WebRequest $file.url -OutFile $runtime -UseBasicParsing }
if ((Get-FileHash $runtime -Algorithm SHA512).Hash -ne $file.hash) { throw "Хэш не совпал: $runtime" }
$sign = Get-AuthenticodeSignature $runtime
if ($sign.Status -ne 'Valid' -or $sign.SignerCertificate.Subject -notlike '*O=Microsoft Corporation*') {
    throw "Нет действительной подписи Microsoft: $runtime"
}
"Runtime: $runtimeName"

# 2. Приложение
$publish = "$here\publish"
if (Test-Path $publish) { Remove-Item $publish -Recurse -Force }
Push-Location $root
try { dotnet publish SiteWidget.csproj -c Release -r win-x64 --self-contained false -o $publish -nologo }
finally { Pop-Location }
if ($LASTEXITCODE -ne 0) { throw 'dotnet publish завершился с ошибкой' }

# 3. Установщик
& $iscc /Qp "/DAppVersion=$version" "/DPublishDir=$publish" "/DRuntimeFile=$runtimeName" "$here\SiteAccess.iss"
if ($LASTEXITCODE -ne 0) { throw 'ISCC завершился с ошибкой' }

Get-Item "$here\output\SiteAccess-Setup-$version.exe" | ForEach-Object {
    "{0}  {1:N1} MB  SHA256 {2}" -f $_.FullName, ($_.Length / 1MB), (Get-FileHash $_.FullName).Hash
}
