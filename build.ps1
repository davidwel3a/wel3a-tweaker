# Builds Wel3aTweaker.exe into .\dist
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$assets = Join-Path $root 'src\Wel3aTweaker\Assets'

if (-not (Test-Path (Join-Path $assets 'icon.ico'))) {
    & (Join-Path $root 'tools\make-icon.ps1')
}

dotnet publish (Join-Path $root 'src\Wel3aTweaker\Wel3aTweaker.csproj') -c Release -o (Join-Path $root 'dist') --nologo
if ($LASTEXITCODE -ne 0) { throw "Build failed" }

Write-Output ""
Write-Output "Done: $(Join-Path $root 'dist\Wel3aTweaker.exe')"
