#Requires -Version 5.1

[CmdletBinding()]
param()

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$repositoryRoot = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$projectPath = Join-Path $repositoryRoot 'backend\ReviewOgiri.Api\ReviewOgiri.Api.csproj'
$frontendPath = Join-Path $repositoryRoot 'frontend'
$artifactsPath = Join-Path $repositoryRoot 'artifacts'
$publishParent = Join-Path $artifactsPath 'publish'
$publishPath = Join-Path $publishParent 'linux-x64'
$packagePath = Join-Path $artifactsPath 'review-ogiri-linux-x64.zip'
$pendingPackagePath = Join-Path $artifactsPath 'review-ogiri-linux-x64.pending.zip'

foreach ($commandName in @('dotnet', 'npm.cmd', 'tar.exe')) {
    if ($null -eq (Get-Command $commandName -ErrorAction SilentlyContinue)) {
        throw "必要なコマンドが見つかりません: $commandName"
    }
}
if (-not (Test-Path -LiteralPath $projectPath -PathType Leaf)) {
    throw "APIプロジェクトが見つかりません: $projectPath"
}

# 再帰削除の対象はリポジトリ内の固定出力先だけとし、リンク経由で外部へ到達する構成も拒否する。
$resolvedPublishPath = [System.IO.Path]::GetFullPath($publishPath)
if (-not $resolvedPublishPath.StartsWith($repositoryRoot + '\', [StringComparison]::OrdinalIgnoreCase)) {
    throw '発行先がリポジトリの外側を指しています。'
}
foreach ($outputDirectory in @($artifactsPath, $publishParent, $resolvedPublishPath)) {
    if (Test-Path -LiteralPath $outputDirectory) {
        $directory = Get-Item -LiteralPath $outputDirectory -Force
        if (-not $directory.PSIsContainer -or ($directory.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
            throw "出力先には通常のディレクトリを指定してください: $outputDirectory"
        }
    }
}

Write-Host 'Reactの本番成果物を再ビルドします。' -ForegroundColor Cyan
& npm.cmd --prefix $frontendPath run build
if ($LASTEXITCODE -ne 0) {
    throw "Reactのビルドに失敗しました。終了コード: $LASTEXITCODE"
}

if (Test-Path -LiteralPath $resolvedPublishPath) {
    Remove-Item -LiteralPath $resolvedPublishPath -Recurse -Force
}
New-Item -ItemType Directory -Path $resolvedPublishPath -Force | Out-Null

Write-Host 'Linux App Service向けのRelease発行物を作成します。' -ForegroundColor Cyan
& dotnet publish $projectPath --configuration Release --runtime linux-x64 --self-contained false --output $resolvedPublishPath
if ($LASTEXITCODE -ne 0) {
    throw "dotnet publishに失敗しました。終了コード: $LASTEXITCODE"
}

# APIの起動に必要な設定と、画面・共有画像がZIP直下から正しい場所にあることを検査する。
$requiredEntries = @(
    'ReviewOgiri.Api.dll',
    'ReviewOgiri.Api.deps.json',
    'ReviewOgiri.Api.runtimeconfig.json',
    'appsettings.json',
    'wwwroot/index.html',
    'wwwroot/ogp.png',
    'wwwroot/favicon.png',
    'wwwroot/apple-touch-icon.png',
    'wwwroot/site-logo.png'
)
foreach ($entryName in $requiredEntries) {
    if (-not (Test-Path -LiteralPath (Join-Path $resolvedPublishPath $entryName) -PathType Leaf)) {
        throw "発行物に必須ファイルがありません: $entryName"
    }
}

try {
    if (Test-Path -LiteralPath $pendingPackagePath) {
        Remove-Item -LiteralPath $pendingPackagePath -Force
    }
    $publishedItems = @(Get-ChildItem -LiteralPath $resolvedPublishPath -Force | Select-Object -ExpandProperty Name)
    Push-Location $resolvedPublishPath
    try {
        # ご依頼手帳でのLinux配置失敗を踏まえ、Compress-Archiveではなくtar.exeを使用する。
        & tar.exe -a -c -f $pendingPackagePath @publishedItems
        if ($LASTEXITCODE -ne 0) {
            throw "ZIPの作成に失敗しました。終了コード: $LASTEXITCODE"
        }
    }
    finally {
        Pop-Location
    }

    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $archive = [System.IO.Compression.ZipFile]::OpenRead($pendingPackagePath)
    try {
        $entryNames = @($archive.Entries | Select-Object -ExpandProperty FullName)
        foreach ($entryName in $entryNames) {
            if ($entryName.IndexOf([char]92) -ge 0 -or $entryName -match '(^/)|(^[A-Za-z]:)|(^|/)\.\.(/|$)') {
                throw "ZIP内にLinux非互換、または展開先の外側を指すパスがあります: $entryName"
            }
            # ローカル設定や資格情報を誤って発行対象にした場合も、配置前に止める。
            if ($entryName -match '(^|/)(\.env($|\.)|secrets\.json$|appsettings\.Local\.json$)|\.(pfx|p12|publishsettings|pubxml)$') {
                throw "ZIP内にローカル設定または資格情報ファイルがあります: $entryName"
            }
        }
        foreach ($entryName in $requiredEntries) {
            if ($entryNames -cnotcontains $entryName -or $archive.GetEntry($entryName).Length -eq 0) {
                throw "ZIPに必須ファイルがないか、空です: $entryName"
            }
        }
        foreach ($extension in @('js', 'css')) {
            $assets = @($archive.Entries | Where-Object { $_.FullName -cmatch "^wwwroot/assets/.+\.$extension`$" -and $_.Length -gt 0 })
            if ($assets.Count -eq 0) {
                throw "ZIPにReactの本番アセットがありません: $extension"
            }
        }
        $fileCount = @($archive.Entries | Where-Object { -not $_.FullName.EndsWith('/') }).Count
    }
    finally {
        $archive.Dispose()
    }

    # 検査が終わるまで既存の完成ZIPを保持し、不完全なZIPを完成品として残さない。
    Move-Item -LiteralPath $pendingPackagePath -Destination $packagePath -Force
}
finally {
    if (Test-Path -LiteralPath $pendingPackagePath) {
        Remove-Item -LiteralPath $pendingPackagePath -Force
    }
}

$package = Get-Item -LiteralPath $packagePath
$packageHash = Get-FileHash -LiteralPath $packagePath -Algorithm SHA256
Write-Host 'App Service用パッケージの作成と検査が完了しました。' -ForegroundColor Green
Write-Output "PackagePath: $($package.FullName)"
Write-Output "FileCount: $fileCount"
Write-Output "SizeMiB: $([Math]::Round($package.Length / 1MB, 2))"
Write-Output "SHA256: $($packageHash.Hash)"
