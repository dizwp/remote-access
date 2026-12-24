param([string]$Dotnet = "dotnet")
$ErrorActionPreference = "Stop"
Set-Location (Split-Path $PSScriptRoot)
$dir = Join-Path $PWD "dist/Remote-Access-2.1"
if (Test-Path $dir) { throw "Choose a clean build directory. dist/Remote-Access-2.1 already exists." }
New-Item -ItemType Directory "$dir/Apps/Runtime/shared" -Force | Out-Null
$runtime = Split-Path (Get-Command $Dotnet).Source
foreach ($name in "RemoteClient","RemoteServer") {
    & $Dotnet publish "$name/$name.csproj" -c Release -o "$dir/Apps/$name" -p:DebugType=None -p:DebugSymbols=false -p:ContinuousIntegrationBuild=true
    if ($LASTEXITCODE) { throw "Build failed for $name" }
}
foreach ($family in "Microsoft.NETCore.App","Microsoft.WindowsDesktop.App") {
    $v = Get-ChildItem "$runtime/shared/$family" -Directory | Where-Object Name -match '^10\.0\.\d+$' | Sort-Object { [version]$_.Name } | Select-Object -Last 1
    if (!$v) { throw "Windows x64 .NET 10 SDK required" }
    New-Item "$dir/Apps/Runtime/shared/$family" -ItemType Directory | Out-Null
    Copy-Item $v.FullName "$dir/Apps/Runtime/shared/$family/" -Recurse
}
Copy-Item "$runtime/host","$runtime/dotnet.exe","$runtime/LICENSE.txt","$runtime/ThirdPartyNotices.txt" "$dir/Apps/Runtime/" -Recurse
Copy-Item Room.html,README.md,docs "$dir/" -Recurse
Push-Location $dir
try {
    Get-ChildItem -File -Recurse | Get-FileHash -Algorithm SHA256 | ForEach-Object { "$($_.Hash)  $($_.Path.Substring($dir.Length+1))" } | Set-Content SHA256.txt -Encoding utf8
    tar.exe -a -cf ../Remote-Access-2.1.zip Apps docs Room.html README.md SHA256.txt
    if ($LASTEXITCODE) { throw "ZIP creation failed" }
} finally { Pop-Location }
Get-FileHash "$dir.zip"
