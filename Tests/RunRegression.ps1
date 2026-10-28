$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$source = [IO.File]::ReadAllText((Join-Path $root 'SecondChance\SecondChancePlugin.cs'))
$methods = @('RefreshOwnedRadarMarkers', 'DestroyOwnedRadarMarker', 'ClearOwnedRadarMarkers', 'GuardRetryButton', 'RestoreRetryButton', 'TryAutomaticRetry', 'HideRetryButton', 'GetRemainingStageRetries', 'ApplyMinimapRuntimeState', 'CancelMinimapBuild')
$extracted = foreach ($name in $methods) {
    $match = [regex]::Match($source, '(?m)^        private (?:void|int) ' + $name + '\(')
    if (!$match.Success) { throw "Missing method: $name" }
    $start = $match.Index
    $open = $source.IndexOf('{', $start)
    $depth = 1
    $end = $open + 1
    while ($depth -gt 0 -and $end -lt $source.Length) {
        if ($source[$end] -eq '{') { $depth++ }
        if ($source[$end] -eq '}') { $depth-- }
        $end++
    }
    $source.Substring($start, $end - $start)
}
$scratch = Join-Path $root 'work\Regression'
New-Item -ItemType Directory -Path $scratch -Force | Out-Null
$template = [IO.File]::ReadAllText((Join-Path $PSScriptRoot 'Regression.cs.template'))
[IO.File]::WriteAllText((Join-Path $scratch 'Program.cs'), $template.Replace('/* ACTUAL METHODS */', ($extracted -join "`n")))
'<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net10.0</TargetFramework><MSBuildEnableWorkloadResolver>false</MSBuildEnableWorkloadResolver></PropertyGroup></Project>' | Set-Content (Join-Path $scratch 'Regression.csproj')
$env:MSBuildEnableWorkloadResolver = 'false'
dotnet run --project (Join-Path $scratch 'Regression.csproj') -c Release -p:NuGetAudit=false
if ($LASTEXITCODE -ne 0) { throw 'Regression checks failed' }
