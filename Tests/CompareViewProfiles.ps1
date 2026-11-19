# Compare two sc_profile_views captures (off/compact/expanded) side by side.
# Usage: .\Tests\CompareViewProfiles.ps1 -BaselineDir <dir> -BaselineLabel abyss32 -CandidateDir <dir> -CandidateLabel abyss33
param(
    [string]$BaselineDir = (Join-Path (Split-Path $PSScriptRoot -Parent) 'Verification\v0732-stage-matrix\dampcavesimple'),
    [string]$BaselineLabel = 'abyss32',
    [string]$CandidateDir = 'C:\Users\evolu\AppData\Roaming\Thunderstore Mod Manager\DataFolder\RiskOfRain2\profiles\SecondChance-ContourTest\BepInEx',
    [string]$CandidateLabel = 'abyss33'
)
$ErrorActionPreference = 'Stop'
$rows = foreach ($view in 'off', 'compact', 'expanded') {
    foreach ($side in @(@{Dir = $BaselineDir; Label = $BaselineLabel}, @{Dir = $CandidateDir; Label = $CandidateLabel})) {
        $file = Join-Path $side.Dir ("SecondChance-frames-{0}_{1}.json" -f $side.Label, $view)
        if (!(Test-Path -LiteralPath $file)) { Write-Warning "Missing $file"; continue }
        $j = Get-Content -LiteralPath $file -Raw | ConvertFrom-Json
        [pscustomobject]@{
            View = $view; Build = $j.version; Mean = [math]::Round($j.meanMs, 2); P95 = [math]::Round($j.p95Ms, 2)
            P99 = [math]::Round($j.p99Ms, 2); Over25 = $j.framesOver25ms; Over33 = $j.framesOver33ms
            MapCpu = [math]::Round($j.meanMapCpuMs, 2); Monsters = [math]::Round($j.averageMonsters, 1)
            SourceFaces = $j.loadStart.sourceFaces; DisplayFaces = $j.loadStart.displayFaces; Pages = $j.loadStart.renderPages
        }
    }
}
$rows | Format-Table -AutoSize
