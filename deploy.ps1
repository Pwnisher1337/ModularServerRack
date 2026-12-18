param(
    [string]$ModsRoot = (Join-Path ([Environment]::GetFolderPath('MyDocuments')) "My Games\Stationeers\mods"),
    [switch]$ForceHandle
)

$ErrorActionPreference = "Stop"
$RepoRoot = Split-Path -Parent $MyInvocation.MyCommand.Path
$Csproj   = Join-Path $RepoRoot "src\UnityKit\ModularServerRack.csproj"
$Target   = Join-Path $ModsRoot "ModularServerRack"

Write-Host "Building ModularServerRack (Release)..." -ForegroundColor Cyan
dotnet build $Csproj -c Release
if ($LASTEXITCODE -ne 0) { throw "Build failed!" }

$DllPath = Join-Path $RepoRoot "src\UnityKit\bin\Release\net48\ModularServerRack.dll"
if (-not (Test-Path $DllPath)) { throw "Built DLL not found at $DllPath" }

New-Item -ItemType Directory -Force -Path (Join-Path $Target "About") | Out-Null
New-Item -ItemType Directory -Force -Path (Join-Path $Target "GameData\Language") | Out-Null

$RepoAbout   = Join-Path $RepoRoot "mod\About\About.xml"
$TargetAbout = Join-Path $Target "About\About.xml"
$Utf8NoBom   = New-Object System.Text.UTF8Encoding($false)
$HandleRegex = '<WorkshopHandle>\s*(\d+)\s*</WorkshopHandle>'

$repoXmlText = [System.IO.File]::ReadAllText($RepoAbout)
[uint64]$repoHandle = 0
$repoMatch = [regex]::Match($repoXmlText, $HandleRegex)
if ($repoMatch.Success) { [uint64]$repoHandle = [uint64]$repoMatch.Groups[1].Value }

$targetXmlOverride = $null
if (Test-Path $TargetAbout) {
    $targetXmlText = [System.IO.File]::ReadAllText($TargetAbout)
    [uint64]$targetHandle = 0
    $targetMatch = [regex]::Match($targetXmlText, $HandleRegex)
    if ($targetMatch.Success) { [uint64]$targetHandle = [uint64]$targetMatch.Groups[1].Value }

    if ($targetHandle -gt 0 -and $repoHandle -eq 0) {
        $repoXmlText = [regex]::Replace($repoXmlText, $HandleRegex, "<WorkshopHandle>$targetHandle</WorkshopHandle>", 1)
        [System.IO.File]::WriteAllText($RepoAbout, $repoXmlText, $Utf8NoBom)
        Write-Host "Synced published WorkshopHandle ($targetHandle) from deployed About.xml back to mod\About\About.xml." -ForegroundColor Yellow
    }
    elseif ($targetHandle -gt 0 -and $repoHandle -gt 0 -and $targetHandle -ne $repoHandle -and -not $ForceHandle) {
        Write-Warning "Deployed About.xml has WorkshopHandle=$targetHandle while mod\About\About.xml has $repoHandle. Preserving $targetHandle in deployed About.xml to prevent duplicate Workshop uploads (pass -ForceHandle to override)."
        $targetXmlOverride = [regex]::Replace($repoXmlText, $HandleRegex, "<WorkshopHandle>$targetHandle</WorkshopHandle>", 1)
    }
}

try {
    Copy-Item $DllPath (Join-Path $Target "ModularServerRack.dll") -Force -ErrorAction Stop
}
catch [System.IO.IOException] {
    if (Get-Process -Name "rocketstation" -ErrorAction SilentlyContinue) {
        throw "Cannot overwrite ModularServerRack.dll while Stationeers (rocketstation.exe) is running. Close Stationeers and re-run deploy.ps1."
    }
    throw
}
if ($null -ne $targetXmlOverride) {
    [System.IO.File]::WriteAllText($TargetAbout, $targetXmlOverride, $Utf8NoBom)
}
else {
    Copy-Item $RepoAbout $TargetAbout -Force
}
Copy-Item (Join-Path $RepoRoot "mod\GameData\electronics.xml") (Join-Path $Target "GameData\electronics.xml") -Force
Copy-Item (Join-Path $RepoRoot "mod\GameData\Language\english.xml") (Join-Path $Target "GameData\Language\english.xml") -Force

$ContractsSrc = Join-Path $RepoRoot "mod\Contracts"
if (Test-Path $ContractsSrc) {
    $ContractsDst = Join-Path $Target "Contracts"
    New-Item -ItemType Directory -Force -Path $ContractsDst | Out-Null
    Copy-Item (Join-Path $ContractsSrc "*.xml") $ContractsDst -Force
}

$ThumbSrc = Join-Path $RepoRoot "preview_out\renders\Workshop_HeroPreview.png"
if (-not (Test-Path $ThumbSrc)) {
    $ThumbSrc = Join-Path $RepoRoot "docs\images\hero_preview.png"
}
if (Test-Path $ThumbSrc) {
    Copy-Item $ThumbSrc (Join-Path $Target "About\Preview.png") -Force
    Copy-Item $ThumbSrc (Join-Path $Target "About\thumb.png") -Force
}

Write-Host "Deployed cleanly to: $Target" -ForegroundColor Green
Get-ChildItem $Target -Recurse | Select-Object FullName, Length
