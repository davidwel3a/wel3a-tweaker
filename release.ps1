# Builds a release and publishes it to GitHub Releases, where the app's updater looks for it.
#
#   1. Bump <Version> in src\Wel3aTweaker\Wel3aTweaker.csproj  (e.g. 1.2.0 -> 1.3.0)
#   2. $env:GITHUB_TOKEN = "<a token with 'Contents: read and write' on the repo>"
#   3. .\release.ps1 -Notes "What changed in this version"
#
# Without GITHUB_TOKEN it only builds dist\ and prints what to upload by hand.
param([string]$Notes = "")
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot

# single source of truth for the repo: Updater.Repo in the app
$updater = Get-Content (Join-Path $root 'src\Wel3aTweaker\Core\Updater.cs') -Raw
$repo = [regex]::Match($updater, 'public const string Repo = "([^"]*)"').Groups[1].Value
if (-not $repo) { throw 'Set Updater.Repo ("owner/repo") in src\Wel3aTweaker\Core\Updater.cs first.' }

$csproj = Get-Content (Join-Path $root 'src\Wel3aTweaker\Wel3aTweaker.csproj') -Raw
$version = [regex]::Match($csproj, '<Version>([^<]+)</Version>').Groups[1].Value
$tag = "v$version"
Write-Output "Repo: $repo   Version: $tag"

# build
& (Join-Path $root 'build.ps1') | Out-Null
$exe = Join-Path $root 'dist\Wel3aTweaker.exe'
$hash = (Get-FileHash $exe -Algorithm SHA256).Hash.ToLowerInvariant()
$shaFile = "$exe.sha256"
Set-Content $shaFile "$hash  Wel3aTweaker.exe" -Encoding ascii -NoNewline
Write-Output "SHA256: $hash"

if (-not $env:GITHUB_TOKEN) {
    Write-Output ""
    Write-Output "No GITHUB_TOKEN set. Publish by hand:"
    Write-Output "  https://github.com/$repo/releases/new?tag=$tag"
    Write-Output "  Tag: $tag   Attach: dist\Wel3aTweaker.exe and dist\Wel3aTweaker.exe.sha256"
    return
}

$headers = @{
    Authorization          = "Bearer $env:GITHUB_TOKEN"
    Accept                 = 'application/vnd.github+json'
    'X-GitHub-Api-Version' = '2022-11-28'
    'User-Agent'           = 'Wel3aTweaker-Release'
}
[Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12

$body = @{ tag_name = $tag; name = "Wel3a Tweaker $tag"; body = $Notes; draft = $false; prerelease = $false } | ConvertTo-Json
$release = Invoke-RestMethod -Method Post -Uri "https://api.github.com/repos/$repo/releases" -Headers $headers -Body $body -ContentType 'application/json'

foreach ($file in @($exe, $shaFile)) {
    $name = Split-Path $file -Leaf
    $url = "https://uploads.github.com/repos/$repo/releases/$($release.id)/assets?name=$name"
    Invoke-RestMethod -Method Post -Uri $url -Headers $headers -InFile $file -ContentType 'application/octet-stream' | Out-Null
    Write-Output "Uploaded $name"
}
Write-Output "Published: $($release.html_url)"
