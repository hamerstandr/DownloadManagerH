[CmdletBinding()]
param([Parameter(Mandatory)][string]$OutputDirectory)
$ErrorActionPreference='Stop'
$root=(Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$output=[IO.Path]::GetFullPath($OutputDirectory)
if(Test-Path -LiteralPath $output){throw 'Use a new empty QA output path'}
[void](New-Item -ItemType Directory -Path $output)
Push-Location $root
try {
    dotnet pack developer/Statistics/Statistics.csproj -c Release -o $output
    if($LASTEXITCODE){throw 'Statistics pack failed'}
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $id='hamerstandr.DownloadManagerH.Statistics'
    $version='2.0.0-preview.1'
    if(@(Get-ChildItem -LiteralPath $output -File).Count -ne 1){throw 'Unexpected output files'}
    $path=Join-Path $output "$id.$version.nupkg"
    $archive=[IO.Compression.ZipFile]::OpenRead($path)
    try{
        $allowed=@('_rels/.rels',"$id.nuspec",'PACKAGE.md','lib/net10.0/DownloadManagerH.Statistics.dll','[Content_Types].xml','package/services/metadata/core-properties/nuget.psmdcp')
        $actual=@($archive.Entries|ForEach-Object FullName)
        if(Compare-Object $actual $allowed -CaseSensitive){throw 'Unexpected package content'}
        $reader=[IO.StreamReader]::new($archive.GetEntry("$id.nuspec").Open())
        try{[xml]$spec=$reader.ReadToEnd()}finally{$reader.Dispose()}
        $m=$spec.package.metadata
        if($m.id -cne $id -or $m.version -ne $version -or $m.repository.url -ne 'https://github.com/hamerstandr/DownloadManagerH'){throw 'Unexpected identity'}
        if(@($m.dependencies.group.dependency|Where-Object { $_ }).Count -ne 0){throw 'Unexpected dependencies'}
    }finally{$archive.Dispose()}
    $consumer=Join-Path ([IO.Path]::GetTempPath()) ("dmh-statistics-"+[Guid]::NewGuid().ToString('N'))
    [void](New-Item -ItemType Directory -Path $consumer)
    $cache=Join-Path $consumer 'packages'
    $project=Join-Path $consumer 'Consumer.csproj'
    @"
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup><TargetFramework>net10.0</TargetFramework><OutputType>Exe</OutputType></PropertyGroup>
  <ItemGroup><PackageReference Include="$id" Version="[$version]"/></ItemGroup>
</Project>
"@ | Set-Content -LiteralPath $project -Encoding utf8
    @'
using DownloadManagerH.Models;
using System;
var s = new DownloadStatistics();
if(s.GetCurrentSpeed()!=0 || s.GetEstimatedTimeRemaining(1024)!=null) throw new Exception("Initial stats");
for(int i=1;i<=105;i++)s.AddSpeedSample(i);
if(s.SpeedHistory.Count!=100 || s.AverageSpeed!=55.5 || s.PeakSpeed!=105 || s.GetCurrentSpeed()!=103) throw new Exception("Rolling windows");
if(s.GetEstimatedTimeRemaining(206)?.TotalSeconds!=2 || s.GetEstimatedTimeRemaining(0)!=null) throw new Exception("ETA");
s.RecordError("synthetic"); s.RecordPause(); s.RecordRetry(); s.Complete();
if(s.ErrorCount!=1 || s.PauseCount!=1 || s.RetryCount!=1 || s.LastError!="synthetic" || s.EndTime==null) throw new Exception("Counters");
Console.WriteLine("Package-only consumer passed: rolling metrics, ETA and counters");
'@ | Set-Content -LiteralPath (Join-Path $consumer 'Program.cs') -Encoding utf8
    dotnet restore $project --source $output --packages $cache -p:NuGetAudit=false
    if($LASTEXITCODE){throw 'Package-only restore failed'}
    $assets=Get-Content -LiteralPath (Join-Path $consumer 'obj/project.assets.json') -Raw | ConvertFrom-Json
    if(Compare-Object @($assets.libraries.PSObject.Properties.Name) @("$id/$version")){throw 'Wrong dependency resolution'}
    dotnet run --project $project -c Release --no-restore
    if($LASTEXITCODE){throw 'Consumer build/run failed'}
    Write-Output 'Exact archive allowlist, package metadata and consumer passed.'
}finally{Pop-Location}
