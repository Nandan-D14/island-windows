# Publish the single-file Windows installer. Run after building the OpenUI bundle.
$ErrorActionPreference = 'Stop'
$root = Split-Path (Split-Path $PSScriptRoot)
$build = Join-Path $root 'bin/Release/island-installer'
dotnet publish (Join-Path $root 'Island.csproj') -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=None -o $build -clp:ErrorsOnly
if ($LASTEXITCODE -ne 0) { throw "Island publish failed" }
$output = Join-Path $root 'artifacts'
New-Item -ItemType Directory -Path $output -Force | Out-Null
$archive = Join-Path $output 'Island-OpenUI-Windows.zip'
$files = @(Get-Item -LiteralPath (Join-Path $build 'Island.exe'))
$required = 'Island.exe','DEMO-GUIDE.md'
$temp = Join-Path $output ("Island-" + [Guid]::NewGuid().ToString('N') + '.zip')
$zip = [IO.Compression.ZipFile]::Open($temp, 'Create')
try {
    foreach ($file in ($files | Sort-Object FullName)) {
        $entry = [IO.Path]::GetRelativePath($build, $file.FullName).Replace('\','/')
        [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $file.FullName, $entry)
    }
    foreach ($name in @('DEMO-GUIDE.md','README.md')) {
        [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, (Join-Path $root $name), $name)
    }
} finally { $zip.Dispose() }
$zip = [IO.Compression.ZipFile]::OpenRead($temp)
try {
    foreach ($entry in $required) {
        if ($zip.GetEntry($entry).Length -le 0) { throw "Missing $entry" }
    }
    foreach ($file in $files) {
        $entry = [IO.Path]::GetRelativePath($build, $file.FullName).Replace('\','/')
        $stream = $zip.GetEntry($entry).Open()
        try {
            $hash = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($stream))
            if ($hash -ne (Get-FileHash -LiteralPath $file.FullName).Hash) { throw "Hash mismatch for $entry" }
        } finally { $stream.Dispose() }
    }
    Write-Output "$($zip.Entries.Count) entries. Installer hash verified."
} finally { $zip.Dispose() }
[IO.File]::Move($temp, $archive, $true)
Get-FileHash -LiteralPath $archive | Format-List Hash,Path
