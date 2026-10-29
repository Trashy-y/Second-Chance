$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot -Parent
$source=[IO.File]::ReadAllText((Join-Path $root 'SecondChance/MinimapRouteWindow.cs'))
$start=$source.IndexOf('    internal sealed class MinimapRouteImage')
$route=$source.Substring($start).TrimEnd()
$route=$route.Substring(0,$route.LastIndexOf('}'))
$scratch=Join-Path $root 'work/RadarUiTests'
New-Item -ItemType Directory -Path $scratch -Force | Out-Null
$template=[IO.File]::ReadAllText((Join-Path $PSScriptRoot 'RadarUiTests.cs.template'))
[IO.File]::WriteAllText((Join-Path $scratch 'Program.cs'),$template.Replace('/* ACTUAL ROUTE IMAGE */',$route))
$files=@('MapPresentation','RadarSweep','MinimapSweepImage','MinimapRadarFrame','MinimapElevationBadge') | ForEach-Object { '<Compile Include="../../SecondChance/'+$_+'.cs" />' }
$project='<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net10.0</TargetFramework><MSBuildEnableWorkloadResolver>false</MSBuildEnableWorkloadResolver></PropertyGroup><ItemGroup>'+($files -join '')+'</ItemGroup></Project>'
[IO.File]::WriteAllText((Join-Path $scratch 'RadarUiTests.csproj'),$project)
$env:MSBuildEnableWorkloadResolver='false'
dotnet run --project (Join-Path $scratch 'RadarUiTests.csproj') -c Release -p:NuGetAudit=false
if($LASTEXITCODE -ne 0){throw 'Radar UI checks failed'}
