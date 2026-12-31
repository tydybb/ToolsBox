param(
    [string]$OutputDirectory = (Join-Path $PSScriptRoot '../bin/publish/yuyufish-complete-personal')
)

$ErrorActionPreference = 'Stop'
$projectPath = Join-Path $PSScriptRoot '../src/ToolsBox.App/ToolsBox.App.csproj'
# Personal build: retain the existing countdown characters AND the optional game scenery.
# Pass these as global properties so resources and compile-time catalogs agree.
$publishArguments = @(
    'publish', $projectPath, '-c', 'Release', '-r', 'win-x64', '--self-contained', 'false',
    '-p:PublishProfile=PortableWinX64', '-p:IncludePrivateArtwork=true',
    '-p:IncludeYuYuFishArtwork=true', '-o', $OutputDirectory
)
& dotnet @publishArguments
if ($LASTEXITCODE -ne 0) { throw "Personal build failed with exit code $LASTEXITCODE" }
