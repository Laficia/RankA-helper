param([string]$Version='0.0.0.20')
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot -Parent
$stage=Join-Path $root "obj/release-v$Version"
New-Item -ItemType Directory -Force -Path $stage | Out-Null
dotnet run --project (Join-Path $root 'tests/Regression.csproj') -c Release
if($LASTEXITCODE){throw 'Regression failed'}
$buildOutput=Join-Path $root "obj/build-$Version-$([Guid]::NewGuid().ToString('N'))"
dotnet build (Join-Path $root 'src/LuckyStar.csproj') -c Release "-p:OutputPath=$buildOutput/"
if($LASTEXITCODE){throw 'Build failed'}
$zip=Join-Path $buildOutput 'LuckyStarMOGAI/latest.zip'
Copy-Item -LiteralPath $zip -Destination (Join-Path $stage 'latest.zip') -Force
$indexUrl='https://raw.githubusercontent.com/Laficia/DalamudPlugins/main/pluginmaster.json'
$raw=(Invoke-WebRequest $indexUrl -UseBasicParsing).Content
$index=ConvertFrom-Json $raw
$stamp=[DateTimeOffset]::UtcNow.ToOffset([TimeSpan]::FromHours(8)).ToString('yyyyMMdd-HHmmss')
$backup=Join-Path $root "obj/backups/before-LuckyStarMOGAI-$stamp"
New-Item -ItemType Directory -Force -Path $backup | Out-Null
[IO.File]::WriteAllText((Join-Path $backup 'pluginmaster.json'),$raw,[Text.UTF8Encoding]::new($false))
$previous=$index | Where-Object InternalName -EQ 'LuckyStarMOGAI' | Select-Object -First 1
$rollbackName=if($previous){"rollback-luckystarmogai-$($previous.AssemblyVersion).json"}else{"rollback-before-luckystarmogai-$Version.json"}
[IO.File]::WriteAllText((Join-Path $stage $rollbackName),$raw,[Text.UTF8Encoding]::new($false))
$entry=Get-Content (Join-Path $buildOutput 'LuckyStarMOGAI/LuckyStarMOGAI.json') -Raw -Encoding UTF8 | ConvertFrom-Json
if($entry.InternalName -cne 'LuckyStarMOGAI' -or $entry.DalamudApiLevel -ne 15 -or $entry.AssemblyVersion -ne $Version){throw 'Manifest identity, API or version mismatch'}
$link="https://github.com/Laficia/RankA-helper/releases/download/luckystarmogai-v$Version/latest.zip"
$entry | Add-Member -NotePropertyMembers @{DownloadLinkInstall=$link;DownloadLinkUpdate=$link;DownloadLinkTesting=$link;LastUpdate=[DateTimeOffset]::UtcNow.ToUnixTimeSeconds();IsHide=$false;IsTestingExclusive=$false;Changelog="$Version：修复国服 7.x 四大区互通下「前往」误判跨大区与 IsPublic 过滤导致无法解析现役 WorldID 的问题；跨服前往优先调用 DailyRoutines 快捷跨服模块（精准数字 /pdr worldtravel <WorldID>），未启用时自动回退 Lifestream 并联合检查 CanVisitSameDC || CanVisitCrossDC。"} -Force
$stagedManifest=Join-Path $stage 'manifest.json'
[IO.File]::WriteAllText($stagedManifest,(ConvertTo-Json -InputObject $entry -Depth 12) + "`n",[Text.UTF8Encoding]::new($false))
Copy-Item (Join-Path $root 'README.md') (Join-Path $stage 'LuckyStarMOGAI-README.md') -Force
Copy-Item (Join-Path $root 'LICENSE.md') (Join-Path $stage 'LICENSE-AGPL-3.0.md') -Force
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
$sourcePath=Join-Path $stage 'LuckyStarMOGAI-source.zip'
$stream=[IO.File]::Open($sourcePath,[IO.FileMode]::Create)
$archive=[IO.Compression.ZipArchive]::new($stream,[IO.Compression.ZipArchiveMode]::Create)
try {
    $sources=@('src','tests','tools','scripts','.gitignore','Directory.Build.props','LICENSE.md','NOTICE.md','README.md','THIRD-PARTY-LICENSES')
    foreach($item in $sources){
        Get-ChildItem -LiteralPath (Join-Path $root $item) -Recurse -File -Force | Where-Object {$_.FullName -notmatch '[\\/](bin|obj|research|\.git|\.vs)[\\/]'} | ForEach-Object {
            $rel=$_.FullName.Substring($root.Length + 1).Replace('\','/')
            [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive,$_.FullName,"LuckyStarMOGAI/$rel") | Out-Null
        }
    }
} finally {$archive.Dispose();$stream.Dispose()}
$hashes=foreach($name in @('latest.zip','LuckyStarMOGAI-source.zip')){"$((Get-FileHash (Join-Path $stage $name) -Algorithm SHA256).Hash.ToLowerInvariant())  $name"}
$hashes | Set-Content (Join-Path $stage 'LuckyStarMOGAI-SHA256SUMS.txt') -Encoding ascii
[pscustomobject]@{Version=$Version;Backup=$backup;Stage=$stage;SHA256=(Get-FileHash (Join-Path $stage 'latest.zip')).Hash;Published=$false;InGameVerified=$false} | ConvertTo-Json | Set-Content (Join-Path $stage 'verification.json') -Encoding utf8
Write-Output $stage