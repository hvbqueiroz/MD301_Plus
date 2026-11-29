param(
    [Parameter(Mandatory)][string]$Package,
    [ValidatePattern('^(\d+)?$')][string]$ReplaceDraftId
)

$ErrorActionPreference = 'Stop'
foreach ($name in 'STORE_TENANT_ID', 'STORE_CLIENT_ID', 'STORE_CLIENT_SECRET', 'STORE_IDENTITY_NAME', 'STORE_PUBLISHER') {
    if ([string]::IsNullOrWhiteSpace([Environment]::GetEnvironmentVariable($name))) {
        throw "Missing $name. Check the Microsoft Store publishing setup in docs\GUIDE.md."
    }
}

$packagePath = (Resolve-Path -LiteralPath $Package).ProviderPath
Add-Type -AssemblyName System.IO.Compression.FileSystem
$archive = [IO.Compression.ZipFile]::OpenRead($packagePath)
try {
    $reader = [IO.StreamReader]::new($archive.GetEntry('AppxManifest.xml').Open())
    try { [xml]$manifest = $reader.ReadToEnd() } finally { $reader.Dispose() }
} finally {
    $archive.Dispose()
}
$identity = $manifest.Package.Identity
if ($identity.Name -cne $env:STORE_IDENTITY_NAME -or $identity.Publisher -cne $env:STORE_PUBLISHER) {
    throw 'The verified MSIX does not match the configured Store identity.'
}
$version = [version]$identity.Version

$tenant = [guid]$env:STORE_TENANT_ID
$client = [guid]$env:STORE_CLIENT_ID
try {
    $auth = Invoke-RestMethod -Method Post -Uri "https://login.microsoftonline.com/$tenant/oauth2/token" `
        -ContentType 'application/x-www-form-urlencoded' -MaximumRedirection 0 -TimeoutSec 60 -Body @{
            grant_type = 'client_credentials'
            client_id = $client.ToString()
            client_secret = $env:STORE_CLIENT_SECRET
            resource = 'https://manage.devcenter.microsoft.com'
        }
} catch {
    throw 'Microsoft Entra authentication failed. Check the Store application credentials.'
}
if (!$auth.access_token) { throw 'Microsoft Entra did not return an access token.' }
$headers = @{ Authorization = "Bearer $($auth.access_token)" }
$appUri = 'https://manage.devcenter.microsoft.com/v1.0/my/applications/9PG3VJDNT81F'
$request = @{ Headers = $headers; MaximumRedirection = 0; TimeoutSec = 60 }

$app = Invoke-RestMethod @request -Uri $appUri
if ($app.id -ne '9PG3VJDNT81F' -or $app.packageIdentityName -cne $identity.Name -or
    $app.publisherName -cne $identity.Publisher) {
    throw 'Partner Center returned an unexpected app or publisher identity.'
}
$published = $app.lastPublishedApplicationSubmission.id
if ($published -notmatch '^\d+$') { throw 'No previously published submission was found.' }
$baseline = Invoke-RestMethod @request -Uri "$appUri/submissions/$published"
$packages = @($baseline.applicationPackages | Where-Object { $_ -and $_.fileStatus -ne 'PendingDelete' })
if (!$packages.Count) { throw 'The last published submission has no packages to compare.' }
foreach ($previous in $packages) {
    if ($version -le [version]$previous.version) {
        Write-Output "Store package $version is not newer than the published package $($previous.version); nothing to submit."
        return
    }
}
if ($packages.Count -ne 1 -or $baseline.pricing.priceId -ne 'Free') {
    throw 'Automatic updates require one existing package and a free Store listing. Review this update in Partner Center.'
}

$pending = $app.pendingApplicationSubmission.id
if ($ReplaceDraftId) {
    if ($pending -ne $ReplaceDraftId -or $pending -eq $published) {
        throw "The requested draft $ReplaceDraftId is not the current pending Store submission."
    }
    $pendingUri = "$appUri/submissions/$pending"
    $status = Invoke-RestMethod @request -Uri "$pendingUri/status"
    if ($status.status -ne 'PendingCommit') {
        throw "Store submission $pending is not an uncommitted draft ($($status.status)); it will not be replaced."
    }
    $null = Invoke-RestMethod @request -Method Delete -Uri $pendingUri
    Write-Output "Discarded requested Store draft $pending."
} elseif ($pending) {
    throw "Partner Center already has pending submission $pending. Automatic updates do not overwrite existing submissions."
}

$draft = Invoke-RestMethod @request -Method Post -Uri "$appUri/submissions"
$id = $draft.id
if ($id -notmatch '^\d+$' -or $id -eq $published) { throw 'Partner Center did not return a new submission ID.' }
Write-Output "Created Store submission $id for package $version."
$upload = [uri]$draft.fileUploadUrl
if ($upload.Scheme -ne 'https' -or $upload.Host -notlike '*.blob.core.windows.net') {
    throw "Unexpected upload destination for Store submission $id."
}
$draftPackages = @($draft.applicationPackages | Where-Object { $_ -and $_.fileStatus -ne 'PendingDelete' })
if ($draftPackages.Count -ne 1 -or $draftPackages[0].version -ne $packages[0].version -or
    $draft.pricing.priceId -ne 'Free' -or $draft.status -ne 'PendingCommit') {
    throw "Store submission $id does not match the expected published baseline. Inspect it in Partner Center."
}

$draftPackages[0].fileStatus = 'PendingDelete'
$draft.applicationPackages = @($draft.applicationPackages) + @{
    fileName = [IO.Path]::GetFileName($packagePath)
    fileStatus = 'PendingUpload'
    minimumDirectXVersion = $draftPackages[0].minimumDirectXVersion
    minimumSystemRam = $draftPackages[0].minimumSystemRam
}
$draft.PSObject.Properties.Remove('fileUploadUrl')
$submissionUri = "$appUri/submissions/$id"
$updated = Invoke-RestMethod @request -Method Put -Uri $submissionUri -ContentType 'application/json' `
    -Body (ConvertTo-Json -InputObject $draft -Depth 100 -Compress)
if ($updated.id -ne $id -or $updated.status -ne 'PendingCommit') {
    throw "Partner Center did not confirm the package update for submission $id."
}

$zip = Join-Path $env:RUNNER_TEMP "MD301Plus-Store-$([guid]::NewGuid()).zip"
try {
    Compress-Archive -LiteralPath $packagePath -DestinationPath $zip
    try {
        $null = Invoke-RestMethod -Method Put -Uri $upload -Headers @{ 'x-ms-blob-type' = 'BlockBlob' } `
            -ContentType 'application/zip' -InFile $zip -MaximumRedirection 0 -TimeoutSec 180
    } catch {
        throw "Package upload failed for Store submission $id. Inspect the draft before retrying."
    }
} finally {
    if (Test-Path -LiteralPath $zip) { Remove-Item -LiteralPath $zip }
}

$commit = Invoke-RestMethod @request -Method Post -Uri "$submissionUri/commit"
if ($commit.status -notin 'CommitStarted', 'PreProcessing', 'Certification', 'Release',
    'PendingPublication', 'Publishing', 'Published') {
    throw "Store submission $id returned unexpected commit status '$($commit.status)'. Inspect it in Partner Center."
}
Write-Output "Store submission $id accepted ($($commit.status)). Track certification in Partner Center."
