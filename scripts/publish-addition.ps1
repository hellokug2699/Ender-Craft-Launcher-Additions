param(
    [Parameter(Mandatory = $true)][string]$PackageDirectory,
    [string]$Repository = "hellokug2699/Ender-Craft-Launcher-Additions",
    [string]$CatalogPath = "catalog.json",
    [string]$SignaturePath = "catalog.json.sig",
    [string]$TrustPath = "trust/additions-trust.json",
    [string]$SigningKeyPath = $env:ECL_ADDITIONS_SIGNING_KEY,
    [string]$KeyId = "ecl-additions",
    [switch]$SkipUpload
)

$ErrorActionPreference = "Stop"

if (-not (Test-Path $PackageDirectory)) {
    throw "Package directory not found: $PackageDirectory"
}
if (-not (Test-Path $CatalogPath)) {
    throw "Catalog file not found: $CatalogPath"
}
if ([string]::IsNullOrWhiteSpace($SigningKeyPath) -or -not (Test-Path $SigningKeyPath)) {
    throw "Signing key not found. Set ECL_ADDITIONS_SIGNING_KEY or pass -SigningKeyPath."
}

$catalog = Get-Content $CatalogPath -Raw -Encoding UTF8 | ConvertFrom-Json
$packages = Get-ChildItem -Path $PackageDirectory -Filter "*.zip" -File | Sort-Object Name
if ($packages.Count -eq 0) {
    throw "No addition ZIP packages found in $PackageDirectory."
}

foreach ($pkg in $packages) {
    if ($pkg.Name -notmatch '^([a-z0-9][a-z0-9.-]*)-([0-9]+\.[0-9]+\.[0-9]+(?:-[0-9A-Za-z.-]+)?)\.zip$') {
        Write-Warning "Skipping unrecognized package filename: $($pkg.Name)"
        continue
    }

    $id = $Matches[1]
    $version = $Matches[2]
    $tag = "additions-$id-$version"
    $hash = (Get-FileHash $pkg.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
    $size = $pkg.Length
    $url = "https://github.com/$Repository/releases/download/$tag/$($pkg.Name)"

    if (-not $SkipUpload) {
        & gh release view $tag --repo $Repository *> $null
        if ($LASTEXITCODE -eq 0) {
            & gh release upload $tag $pkg.FullName --repo $Repository --clobber
            if ($LASTEXITCODE -ne 0) { throw "Failed to upload asset to existing release $tag." }
        }
        else {
            & gh release create $tag $pkg.FullName --repo $Repository --title "Additions package: $id $version" --notes "Official ECL Addition package for $id $version.`n`nSHA-256: $hash"
            if ($LASTEXITCODE -ne 0) { throw "Failed to create release $tag." }
        }
    }

    $entry = $catalog.additions | Where-Object { $_.id -eq $id } | Select-Object -First 1
    if ($null -ne $entry) {
        $entry.version = $version
        $entry.package.url = $url
        $entry.package.size = $size
        $entry.package.sha256 = $hash
        $entry.package.releaseTag = $tag
        Write-Host "Updated catalog entry: $id $version -> $url"
    }
    else {
        Write-Warning "Catalog has no existing entry for $id; add metadata to catalog.json before publishing."
    }
}

$catalogJson = (($catalog | ConvertTo-Json -Depth 16) -replace "`r`n", "`n" -replace "`r", "`n") + "`n"
[System.IO.File]::WriteAllText($CatalogPath, $catalogJson, [System.Text.UTF8Encoding]::new($false))

$privatePem = Get-Content $SigningKeyPath -Raw -Encoding UTF8
$catalogBytes = [System.IO.File]::ReadAllBytes((Resolve-Path $CatalogPath))
$rsa = [System.Security.Cryptography.RSA]::Create()
try {
    $rsa.ImportFromPem($privatePem)
    $sigBytes = $rsa.SignData(
        $catalogBytes,
        [System.Security.Cryptography.HashAlgorithmName]::SHA256,
        [System.Security.Cryptography.RSASignaturePadding]::Pss)
}
finally {
    $rsa.Dispose()
}

$envelope = [ordered]@{
    schemaVersion = 1
    keyId         = $KeyId
    algorithm     = "RSA-PSS-SHA256"
    signature     = [Convert]::ToBase64String($sigBytes)
}
$envelopeJson = (($envelope | ConvertTo-Json) -replace "`r`n", "`n" -replace "`r", "`n") + "`n"
[System.IO.File]::WriteAllText($SignaturePath, $envelopeJson, [System.Text.UTF8Encoding]::new($false))

if (Test-Path $TrustPath) {
    $trust = Get-Content $TrustPath -Raw -Encoding UTF8 | ConvertFrom-Json
    $pubKey = ($trust.keys | Where-Object { $_.keyId -ceq $KeyId } | Select-Object -First 1).publicKey
    $verifyRsa = [System.Security.Cryptography.RSA]::Create()
    try {
        $verifyRsa.ImportFromPem([string]$pubKey)
        $ok = $verifyRsa.VerifyData(
            $catalogBytes,
            $sigBytes,
            [System.Security.Cryptography.HashAlgorithmName]::SHA256,
            [System.Security.Cryptography.RSASignaturePadding]::Pss)
        if (-not $ok) { throw "Signature self-check failed against $TrustPath." }
    }
    finally {
        $verifyRsa.Dispose()
    }
}

Write-Host "Catalog updated and signed successfully." -ForegroundColor Green
