param(
    [string]$Version = '0.0.0.20',
    [string]$Changelog = ''
)
$ErrorActionPreference = 'Stop'
$utf8 = [Text.UTF8Encoding]::new($false)
$root = Split-Path $PSScriptRoot -Parent
$stage = Join-Path $root "obj/release-v$Version"
New-Item -ItemType Directory -Force -Path $stage | Out-Null

dotnet run --project (Join-Path $root 'tests/Regression.csproj') -c Release
if ($LASTEXITCODE) { throw 'Regression failed' }

$buildOutput = Join-Path $root "obj/build-$Version-$([Guid]::NewGuid().ToString('N'))"
dotnet build (Join-Path $root 'src/LuckyStar.csproj') -c Release "-p:OutputPath=$buildOutput/"
if ($LASTEXITCODE) { throw 'Build failed' }

$zip = Join-Path $buildOutput 'LuckyStarMOGAI/latest.zip'
Copy-Item -LiteralPath $zip -Destination (Join-Path $stage 'latest.zip') -Force

$entry = Get-Content (Join-Path $buildOutput 'LuckyStarMOGAI/LuckyStarMOGAI.json') -Raw -Encoding UTF8 | ConvertFrom-Json
if ($entry.InternalName -cne 'LuckyStarMOGAI' -or $entry.DalamudApiLevel -ne 15 -or $entry.AssemblyVersion -ne $Version) {
    throw 'Manifest identity, API or version mismatch'
}

$link = "https://github.com/Laficia/RankA-helper/releases/download/luckystarmogai-v$Version/latest.zip"
$entry | Add-Member -NotePropertyMembers @{
    RepoUrl             = 'https://github.com/Laficia/RankA-helper/tree/main/LuckyStarMOGAI'
    DownloadLinkInstall = $link
    DownloadLinkUpdate  = $link
    DownloadLinkTesting = $link
    LastUpdate          = [DateTimeOffset]::UtcNow.ToUnixTimeSeconds()
    IsHide              = $false
    IsTestingExclusive  = $false
    Changelog           = $Changelog
} -Force

$stagedManifest = Join-Path $stage 'manifest.json'
[IO.File]::WriteAllText($stagedManifest, (ConvertTo-Json -InputObject $entry -Depth 12) + "`n", $utf8)
Copy-Item (Join-Path $root 'README.md') (Join-Path $stage 'LuckyStarMOGAI-README.md') -Force
Copy-Item (Join-Path $root 'LICENSE.md') (Join-Path $stage 'LICENSE-AGPL-3.0.md') -Force

Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
$sourcePath = Join-Path $stage 'LuckyStarMOGAI-source.zip'
$stream = [IO.File]::Open($sourcePath, [IO.FileMode]::Create)
$archive = [IO.Compression.ZipArchive]::new($stream, [IO.Compression.ZipArchiveMode]::Create)
try {
    $sources = @('src', 'tests', 'tools', 'scripts', '.gitignore', 'Directory.Build.props', 'LICENSE.md', 'NOTICE.md', 'README.md', 'THIRD-PARTY-LICENSES')
    foreach ($item in $sources) {
        $full = Join-Path $root $item
        if (Test-Path $full -PathType Leaf) {
            [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $full, "LuckyStarMOGAI/$item") | Out-Null
        } elseif (Test-Path $full -PathType Container) {
            Get-ChildItem -LiteralPath $full -Recurse -File -Force | Where-Object { $_.FullName -notmatch '[\\/](bin|obj|research|\.git|\.vs)[\\/]' } | ForEach-Object {
                $rel = $_.FullName.Substring($root.Length + 1).Replace('\', '/')
                [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $_.FullName, "LuckyStarMOGAI/$rel") | Out-Null
            }
        }
    }
} finally {
    $archive.Dispose()
    $stream.Dispose()
}

$hashes = foreach ($name in @('latest.zip', 'LuckyStarMOGAI-source.zip')) {
    "$((Get-FileHash (Join-Path $stage $name) -Algorithm SHA256).Hash.ToLowerInvariant())  $name"
}
$hashes | Set-Content (Join-Path $stage 'LuckyStarMOGAI-SHA256SUMS.txt') -Encoding ascii
Write-Output $stage
