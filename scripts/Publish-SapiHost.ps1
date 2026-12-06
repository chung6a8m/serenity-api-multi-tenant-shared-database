param(
    [string] $OutputDirectory = 'artifacts/sapi-04a'
)

$ErrorActionPreference = 'Stop'
$repository = Split-Path -Parent $PSScriptRoot
$output = [IO.Path]::GetFullPath([IO.Path]::Combine($repository, $OutputDirectory))
$publish = Join-Path $output 'publish'
$manifest = Join-Path $output 'package-manifest.json'
if ((Test-Path -LiteralPath $publish) -or (Test-Path -LiteralPath $manifest)) {
    throw 'Use a fresh output directory for each publish.'
}

Push-Location $repository
try {
    $source = git rev-parse HEAD
    if ($LASTEXITCODE -ne 0) { throw 'Cannot determine the source commit.' }
    $changes = git status --porcelain --untracked-files=normal
    if ($LASTEXITCODE -ne 0) { throw 'Cannot determine the source tree status.' }

    $sdk = dotnet --version
    if ($LASTEXITCODE -ne 0) { throw 'Cannot determine the SDK version.' }
    $project = 'src/SerenityApi.Web/SerenityApi.Web.csproj'
    dotnet restore $project --locked-mode
    if ($LASTEXITCODE -ne 0) { throw 'Locked package restore failed.' }
    dotnet publish $project --configuration Release --no-restore --self-contained false -p:UseAppHost=false --output $publish
    if ($LASTEXITCODE -ne 0) { throw 'Host publish failed.' }

    $files = @(Get-ChildItem -LiteralPath $publish -File -Recurse | ForEach-Object {
        [ordered]@{
            path = $_.FullName.Substring($publish.Length + 1).Replace('\', '/')
            sha256 = (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
        }
    } | Sort-Object { $_.path })
    [ordered]@{
        source = $source
        workingTreeClean = !$changes
        sdk = $sdk
        targetFramework = 'net10.0'
        deployment = 'framework-dependent'
        buildOS = [Runtime.InteropServices.RuntimeInformation]::OSDescription
        packagesLockSha256 = (Get-FileHash -LiteralPath 'src/SerenityApi.Web/packages.lock.json' -Algorithm SHA256).Hash.ToLowerInvariant()
        files = $files
    } | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath $manifest -Encoding utf8
    Write-Output $manifest
}
finally {
    Pop-Location
}
