$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $PSScriptRoot
$project = Join-Path $root 'src/DisplayManager.Wpf/DisplayManager.Wpf.csproj'
$publish = Join-Path $root 'artifacts/publish'
$output = Join-Path $publish 'win-x64'
$staging = Join-Path $publish ('staging-' + [guid]::NewGuid().ToString('N'))

try {
    $options = @(
        'publish', $project, '-c', 'Release', '-r', 'win-x64', '--self-contained', 'true', '-o', $staging
        '-p:PublishSingleFile=true', '-p:IncludeNativeLibrariesForSelfExtract=true'
        '-p:PublishTrimmed=false', '-p:PublishAot=false', '-p:DebugType=None'
    )
    dotnet @options
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed with exit code $LASTEXITCODE." }

    $files = @(Get-ChildItem -LiteralPath $staging -Force)
    if ($files.Count -ne 1 -or $files[0].Name -ne 'DisplayManager.Wpf.exe') {
        throw 'Publish did not produce the expected single executable.'
    }

    New-Item -ItemType Directory -Path $output -Force | Out-Null
    $exe = Join-Path $output 'DisplayManager.exe'
    Move-Item -LiteralPath $files[0].FullName -Destination $exe -Force
    Write-Output $exe
}
finally {
    if (Test-Path -LiteralPath $staging -PathType Container) {
        Get-ChildItem -LiteralPath $staging -File -Force | Remove-Item -Force
        if (!(Get-ChildItem -LiteralPath $staging -Force)) {
            Remove-Item -LiteralPath $staging
        }
    }
}
