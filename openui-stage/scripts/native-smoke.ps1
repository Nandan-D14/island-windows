# Compile the production WebView2 window and store with isolated app data and no desktop capture.
$ErrorActionPreference = 'Stop'
$stage = Split-Path $PSScriptRoot
$root = Split-Path $stage
$dir = Join-Path $stage 'obj/native-smoke'
New-Item -Path $dir -ItemType Directory -Force | Out-Null
$code = Get-Content (Join-Path $root 'OpenUiControl.cs') -Raw
$code = $code.Substring(0, $code.IndexOf('static class WebImageFetcher'))
$code = $code -replace 'Environment.GetFolderPath\(Environment.SpecialFolder.(Local)?ApplicationData\)', 'Smoke.Profile'
if ($code.Contains('Environment.GetFolderPath') -or !$code.Contains('Smoke.Profile')) { throw 'Profile isolation failed' }
Set-Content (Join-Path $dir 'Stage.cs') $code -Encoding utf8
Copy-Item (Join-Path $PSScriptRoot 'NativeSmoke.cs') $dir
Copy-Item (Join-Path $root 'DesktopBrief.cs') $dir
Copy-Item (Join-Path $root 'WidgetLibrary.cs') $dir
Copy-Item (Join-Path $root 'QuickQuestion.xaml*') $dir
$env:ISLAND_SMOKE_OUTPUT = Join-Path $root 'artifacts/verify'
New-Item $env:ISLAND_SMOKE_OUTPUT -ItemType Directory -Force | Out-Null
$features = Get-Content (Join-Path $root 'Features.cs') -Raw
$start = $features.IndexOf('static (string icon, string desc) Wmo')
$end = $features.IndexOf('};',$start)
Set-Content (Join-Path $dir 'Weather.cs') ("namespace Island; public partial class MainWindow {" + $features.Substring($start,$end-$start+2) + "}") -Encoding utf8
@'
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net9.0-windows10.0.19041.0</TargetFramework>
    <UseWPF>true</UseWPF>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
    <NuGetAudit>false</NuGetAudit>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="Microsoft.Web.WebView2" Version="1.0.4314.35"/>
    <EmbeddedResource Include="../../dist/index.html" LogicalName="Island.OpenUi.index.html"/>
    <EmbeddedResource Include="../../dist/openui-prompt.txt" LogicalName="Island.OpenUi.prompt.txt"/>
  </ItemGroup>
</Project>
'@ | Set-Content (Join-Path $dir 'Smoke.csproj') -Encoding utf8
dotnet run --project (Join-Path $dir 'Smoke.csproj') -c Release
exit $LASTEXITCODE
