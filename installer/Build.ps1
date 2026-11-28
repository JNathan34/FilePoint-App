#Requires -Version 7.0
param([ValidateSet('x64', 'arm64')][string]$Architecture = 'x64')
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
Push-Location (Split-Path $PSScriptRoot)
try {
    $project = 'src/FilePoint.Desktop/FilePoint.Desktop.csproj'
    $version = ([xml](Get-Content -LiteralPath $project -Raw)).Project.PropertyGroup.Version
    $publishDir = Join-Path $PWD "artifacts/publish/$Architecture"
    $msi = Join-Path $PWD "artifacts/FilePoint-Desktop-$version-$Architecture.msi"
    dotnet tool restore
    dotnet publish $project -c Release -r "win-$Architecture" --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=None -o $publishDir
    dotnet wix build installer/FilePoint.Desktop.wxs -arch $Architecture -d "PublishDir=$publishDir" -d "AppVersion=$version" -o $msi
    dotnet wix msi validate $msi -sice ICE91
    Copy-Item -LiteralPath README.md -Destination "$publishDir/README.md"
    Compress-Archive -Path "$publishDir/*" -DestinationPath "artifacts/FilePoint-Desktop-$version-$Architecture.zip" -Force
    Get-FileHash -Algorithm SHA256 $msi, "artifacts/FilePoint-Desktop-$version-$Architecture.zip" | ForEach-Object {
        "$($_.Hash.ToLowerInvariant())  $(Split-Path $_.Path -Leaf)"
    } | Set-Content "artifacts/SHA256SUMS-$Architecture.txt" -Encoding ascii
}
finally { Pop-Location }
