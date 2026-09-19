$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path $PSScriptRoot -Parent
$envPath = Join-Path $projectRoot '.env'

# 再実行時は既存DBのパスワードを変えず、同じ値を再登録する。
if (-not (Test-Path -LiteralPath $envPath)) {
    $rng = [System.Security.Cryptography.RandomNumberGenerator]::Create()
    try {
        $passwordBytes = New-Object byte[] 32
        $keyBytes = New-Object byte[] 64
        $rng.GetBytes($passwordBytes)
        $rng.GetBytes($keyBytes)
        $password = [Convert]::ToBase64String($passwordBytes)
        $key = [Convert]::ToBase64String($keyBytes)
        [IO.File]::WriteAllText($envPath, "POSTGRES_PASSWORD=$password`nAZURITE_ACCOUNT_KEY=$key`n")
    } finally { $rng.Dispose() }
}

$values = @{}
foreach ($line in [IO.File]::ReadAllLines($envPath)) {
    if ($line -match '^([A-Z_]+)=(.*)$') { $values[$matches[1]] = $matches[2] }
}
if (-not $values.POSTGRES_PASSWORD -or -not $values.AZURITE_ACCOUNT_KEY) {
    throw '.env requires POSTGRES_PASSWORD and AZURITE_ACCOUNT_KEY.'
}
$connection = "Host=127.0.0.1;Port=5434;Username=review_ogiri_user;Password=$($values.POSTGRES_PASSWORD)"
$secrets = @{
    'ConnectionStrings:DefaultConnection' = "$connection;Database=review_ogiri"
    'ConnectionStrings:TestConnection' = "$connection;Database=review_ogiri_test;Pooling=false"
    'BlobStorage:ConnectionString' = "DefaultEndpointsProtocol=http;AccountName=reviewogiri;AccountKey=$($values.AZURITE_ACCOUNT_KEY);BlobEndpoint=http://127.0.0.1:10010/reviewogiri;"
}
# 標準入力で渡し、秘密情報をコマンド引数や画面へ表示しない。
$secrets | ConvertTo-Json -Compress | dotnet user-secrets set --project "$projectRoot/backend/ReviewOgiri.Api" | Out-Null
if ($LASTEXITCODE -ne 0) { throw 'User Secrets registration failed.' }
Write-Output 'Local secrets registered (values hidden).'
