# Descarga en engines/ el programa que dibuja los PDF cuando no hay LibreOffice (rhwp, licencia MIT).
# La version y la suma SHA-256 son las que fija Filee en vendor/Filee/Filee.Engines/Infrastructure/engines.json.
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$root = Split-Path $PSScriptRoot
$rhwp = (Get-Content "$root/vendor/Filee/Filee.Engines/Infrastructure/engines.json" -Raw | ConvertFrom-Json).components.rhwp
$target = "$root/engines/rhwp"
$zip = Join-Path ([IO.Path]::GetTempPath()) "rhwp-$($rhwp.version).zip"

Invoke-WebRequest $rhwp.url -OutFile $zip -UseBasicParsing
if ((Get-FileHash $zip -Algorithm SHA256).Hash -ne $rhwp.sha256) { Remove-Item $zip; throw 'La descarga no coincide con la suma SHA-256 esperada.' }
if (Test-Path $target) { Remove-Item $target -Recurse -Force }
New-Item -ItemType Directory $target -Force | Out-Null
Expand-Archive $zip $target
Remove-Item $zip
# rhwp.exe tiene que quedar directamente en engines/rhwp.
$exe = Get-ChildItem $target -Recurse -Filter rhwp.exe | Select-Object -First 1
if (-not $exe) { throw 'rhwp.exe no esta en el archivo descargado.' }
if ($exe.DirectoryName -ne (Resolve-Path $target).Path) { Get-ChildItem $exe.DirectoryName | Move-Item -Destination $target; Remove-Item $exe.DirectoryName }
Write-Output "rhwp $($rhwp.version) en $target"
