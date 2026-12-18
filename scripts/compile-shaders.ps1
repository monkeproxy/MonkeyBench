$ErrorActionPreference = "Stop"

$repoRoot = Split-Path -Parent $PSScriptRoot
$shadersDir = Join-Path $repoRoot "shaders"
$outDir = Join-Path $shadersDir "compiled"
New-Item -ItemType Directory -Force -Path $outDir | Out-Null

function Find-Fxc {
    $cmd = Get-Command fxc.exe -ErrorAction SilentlyContinue
    if ($cmd) { return $cmd.Source }

    $kitsRoot = "${env:ProgramFiles(x86)}\Windows Kits\10\bin"
    if (Test-Path $kitsRoot) {
        $candidates = Get-ChildItem -Path $kitsRoot -Filter "fxc.exe" -Recurse -ErrorAction SilentlyContinue |
            Where-Object { $_.FullName -match "\\x64\\fxc\.exe$" } |
            Sort-Object FullName -Descending
        if ($candidates) { return $candidates[0].FullName }
    }

    throw "fxc.exe not found. Install the Windows 10/11 SDK."
}

$fxc = Find-Fxc
Write-Host "Using fxc.exe: $fxc"

$targets = @(
    @{ File = "SceneWorldVS.hlsl";    Profile = "vs_4_0"; Out = "SceneWorldVS.cso" },
    @{ File = "SceneWorldPS.hlsl";    Profile = "ps_4_0"; Out = "SceneWorldPS.cso" },
    @{ File = "SceneSkyVS.hlsl";      Profile = "vs_4_0"; Out = "SceneSkyVS.cso" },
    @{ File = "SceneSkyPS.hlsl";      Profile = "ps_4_0"; Out = "SceneSkyPS.cso" },
    @{ File = "SceneParticleVS.hlsl"; Profile = "vs_4_0"; Out = "SceneParticleVS.cso" },
    @{ File = "SceneParticlePS.hlsl"; Profile = "ps_4_0"; Out = "SceneParticlePS.cso" },
    @{ File = "ImGuiVS.hlsl";         Profile = "vs_4_0"; Out = "ImGuiVS.cso" },
    @{ File = "ImGuiPS.hlsl";         Profile = "ps_4_0"; Out = "ImGuiPS.cso" }
)

foreach ($t in $targets) {
    $src = Join-Path $shadersDir $t.File
    $dst = Join-Path $outDir $t.Out
    Write-Host "Compiling $($t.File) ($($t.Profile)) -> $($t.Out)..."
    & $fxc /nologo /T $t.Profile /E main /O3 /Fo $dst $src
    if ($LASTEXITCODE -ne 0) {
        throw "fxc failed compiling $($t.File) with exit code $LASTEXITCODE"
    }
}

Write-Host "All shaders compiled successfully to $outDir"
