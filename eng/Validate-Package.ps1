param(
    [string]$RepositoryRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path,
    [string]$ArtifactsDirectory = (Join-Path (Resolve-Path (Join-Path $PSScriptRoot '..')).Path 'artifacts')
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression.FileSystem

$package = Get-ChildItem -Path $ArtifactsDirectory -Filter '*.nupkg' -File | Select-Object -First 1
if ($null -eq $package) {
    throw "No .nupkg package found in $ArtifactsDirectory"
}

$symbolPackage = Get-ChildItem -Path $ArtifactsDirectory -Filter '*.snupkg' -File | Select-Object -First 1
if ($null -eq $symbolPackage) {
    throw "No symbol package found in $ArtifactsDirectory"
}

$archive = [System.IO.Compression.ZipFile]::OpenRead($package.FullName)
try {
    $entries = @($archive.Entries | ForEach-Object { $_.FullName })
    foreach ($tfm in @('netstandard2.0', 'net8.0', 'net10.0')) {
        $expected = "lib/$tfm/Db2.HealthChecks.dll"
        if ($entries -notcontains $expected) {
            throw "Package is missing $expected"
        }
    }

    foreach ($expected in @('README.md', 'LICENSE')) {
        if ($entries -notcontains $expected) {
            throw "Package is missing $expected"
        }
    }

    $nuspecEntry = $archive.Entries | Where-Object { $_.FullName -like '*.nuspec' } | Select-Object -First 1
    if ($null -eq $nuspecEntry) {
        throw 'Package is missing its nuspec metadata'
    }

    $reader = New-Object System.IO.StreamReader($nuspecEntry.Open())
    try {
        [xml]$nuspec = $reader.ReadToEnd()
    }
    finally {
        $reader.Dispose()
    }

    $dependencyGroups = @($nuspec.package.metadata.dependencies.group | ForEach-Object { $_.targetFramework })
    foreach ($tfm in @('.NETStandard2.0', 'net8.0', 'net10.0')) {
        if ($dependencyGroups -notcontains $tfm) {
            throw "Package is missing its $tfm dependency group"
        }
    }
}
finally {
    $archive.Dispose()
}

$packageVersion = $package.BaseName -replace '^s4ndr0ne\.Db2\.HealthChecks\.', ''
$consumerDirectory = Join-Path ([System.IO.Path]::GetTempPath()) ("Db2.HealthChecks.Consumer." + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $consumerDirectory -Force | Out-Null

try {
    $escapedArtifactsDirectory = [System.Security.SecurityElement]::Escape($ArtifactsDirectory)
    @"
<?xml version="1.0" encoding="utf-8"?>
<configuration>
  <packageSources>
    <clear />
    <add key="local" value="$escapedArtifactsDirectory" />
    <add key="nuget.org" value="https://api.nuget.org/v3/index.json" />
  </packageSources>
</configuration>
"@ | Set-Content -Path (Join-Path $consumerDirectory 'NuGet.config') -Encoding utf8

    @"
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net10.0</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="s4ndr0ne.Db2.HealthChecks" Version="$packageVersion" />
  </ItemGroup>
</Project>
"@ | Set-Content -Path (Join-Path $consumerDirectory 'Db2.HealthChecks.Consumer.csproj') -Encoding utf8

    @'
using Db2.HealthChecks;
using Microsoft.Extensions.DependencyInjection;

var services = new ServiceCollection();
services.AddHealthChecks().AddDb2Check("db2", options =>
{
    options.AsyncConnectionFactory = (_, _) =>
        Task.FromResult<System.Data.Common.DbConnection>(null!);
});

Console.WriteLine("Db2.HealthChecks package consumer OK.");
'@ | Set-Content -Path (Join-Path $consumerDirectory 'Program.cs') -Encoding utf8

    $projectPath = Join-Path $consumerDirectory 'Db2.HealthChecks.Consumer.csproj'
    & dotnet restore $projectPath --configfile (Join-Path $consumerDirectory 'NuGet.config') --verbosity quiet
    if ($LASTEXITCODE -ne 0) {
        throw "Consumer restore failed with exit code $LASTEXITCODE"
    }

    & dotnet run --project $projectPath --no-restore --verbosity quiet
    if ($LASTEXITCODE -ne 0) {
        throw "Consumer execution failed with exit code $LASTEXITCODE"
    }
}
finally {
    Remove-Item -Path $consumerDirectory -Recurse -Force -ErrorAction SilentlyContinue
}
