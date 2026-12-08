param(
    [string]$BaseUrl = "https://island-desktop.pages.dev",
    [string]$Version = ""
)

$ErrorActionPreference = "Stop"
$BaseUrl = $BaseUrl.TrimEnd('/')

if ($Version -eq "") {
    [xml]$csproj = Get-Content "$PSScriptRoot\Island.csproj"
    $Version = $csproj.Project.PropertyGroup.Version
}

Write-Host "Publishing Island v$Version..." -ForegroundColor Cyan
dotnet publish "$PSScriptRoot\Island.csproj" -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o "$PSScriptRoot\publish" --no-restore | Out-Host

$dlDir = "$PSScriptRoot\web\public\downloads"
New-Item -ItemType Directory -Path $dlDir -Force | Out-Null
Get-ChildItem $dlDir -Filter "Island-v*.zip" -ErrorAction SilentlyContinue | Remove-Item -Force

$zipName = "Island-v$Version-Windows-x64.zip"
$zipPath = Join-Path $dlDir $zipName
Compress-Archive -Path "$PSScriptRoot\publish\Island.exe", "$PSScriptRoot\publish\WebView2Loader.dll" -DestinationPath $zipPath -CompressionLevel Optimal -Force

$sizeMb = [math]::Round((Get-Item $zipPath).Length / 1MB, 2)
$sha = (Get-FileHash $zipPath -Algorithm SHA256).Hash.ToLowerInvariant()
$manifest = [ordered]@{
    version    = $Version
    url        = "$BaseUrl/downloads/$zipName"
    sha256     = $sha
    size_mb    = $sizeMb
    releasedAt = (Get-Date).ToUniversalTime().ToString("yyyy-MM-dd")
    notes      = "Transparent Screen Canvas, Liquid Glass toolbar, Gemini Decision 1 smart triage & visual watching, and dynamic Antigravity Cloud Agent."
} | ConvertTo-Json

Set-Content -Path "$PSScriptRoot\web\public\latest.json" -Value $manifest -Encoding UTF8

Write-Host "`nRelease v$Version ready ($sizeMb MB, SHA-256: $sha)" -ForegroundColor Green
Write-Host "Files written to web\public\:"
Write-Host "  - web\public\downloads\$zipName"
Write-Host "  - web\public\latest.json"
Write-Host "Run 'cd web && npm run build' to rebuild the Next.js static export in web\out\."
