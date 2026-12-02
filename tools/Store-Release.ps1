[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateSet('Validate', 'CheckAccess', 'Submit')][string]$Mode,
    [string]$Version,
    [string]$Bundle
)

$ErrorActionPreference = 'Stop'
$product = '9PG3VJDNT81F'
$appUri = "https://manage.devcenter.microsoft.com/v1.0/my/applications/$product"
$overview = "https://partner.microsoft.com/en-us/dashboard/products/$product/overview"
$description = $null

function Write-StoreResult([string]$Message) {
    Write-Output $Message
    if ($env:GITHUB_STEP_SUMMARY) {
        Add-Content -LiteralPath $env:GITHUB_STEP_SUMMARY -Encoding UTF8 -Value "$Message`n`n[Partner Center]($overview)"
    }
}

function Assert-Identity([string]$Name, [string]$Publisher) {
    if ([string]::IsNullOrWhiteSpace($env:STORE_IDENTITY_NAME) -or [string]::IsNullOrWhiteSpace($env:STORE_PUBLISHER) -or
        $Name -cne $env:STORE_IDENTITY_NAME -or $Publisher -cne $env:STORE_PUBLISHER) {
        throw 'Store identity or publisher does not match the repository configuration.'
    }
}

function Invoke-StoreRequest([string]$Operation, [hashtable]$Request) {
    try {
        Invoke-RestMethod @Request -MaximumRedirection 0 -TimeoutSec 90 -ErrorAction Stop
    } catch {
        # REST errors can contain credentials or signed upload URLs. Report only the operation and HTTP status.
        $response = $_.Exception.Response
        $status = if ($response -and $response.StatusCode) { " (HTTP $([int]$response.StatusCode))" } else { '' }
        throw "$Operation failed$status. Check the submission in Partner Center before retrying."
    }
}

if ($Mode -ne 'CheckAccess') {
    if ($Version -cnotmatch '^\d+\.\d+\.\d+$' -or !$Bundle) {
        throw 'A three-part app version and a release bundle directory are required.'
    }
    $packageVersion = [version]"$Version.0"
    $packageName = "MD301Plus-$packageVersion.msix"
    $iconName = "MD301Plus-Store-Icon-$Version.png"
    $packagePath = (Resolve-Path -LiteralPath (Join-Path $Bundle $packageName)).ProviderPath
    $iconPath = (Resolve-Path -LiteralPath (Join-Path $Bundle $iconName)).ProviderPath
    $notesPath = Join-Path $Bundle 'release-notes.txt'
    $notes = ([string](Get-Content -LiteralPath $notesPath -Raw -Encoding UTF8)).Trim()
    if ($notes.Length -gt 1500 -or ($notes -split '\r?\n', 2)[0] -cne "Version $Version" -or
        $notes.Length -le "Version $Version".Length) {
        throw "Store release notes must start with 'Version $Version', include release details, and fit in 1500 characters."
    }
    $descriptionPath = Join-Path $Bundle 'description.txt'
    if (Test-Path -LiteralPath $descriptionPath) {
        $description = ([string](Get-Content -LiteralPath $descriptionPath -Raw -Encoding UTF8)).Trim()
        if ($description.Length -eq 0 -or $description.Length -gt 10000) {
            throw 'The Store description must be nonempty and fit in 10,000 characters.'
        }
    }

    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $archive = [IO.Compression.ZipFile]::OpenRead($packagePath)
    try {
        $reader = [IO.StreamReader]::new($archive.GetEntry('AppxManifest.xml').Open())
        try { [xml]$manifest = $reader.ReadToEnd() } finally { $reader.Dispose() }
        $identity = $manifest.Package.Identity
        Assert-Identity $identity.Name $identity.Publisher
        if ($identity.Version -ne $packageVersion.ToString() -or $identity.ProcessorArchitecture -ne 'neutral' -or
            $manifest.Package.Dependencies.TargetDeviceFamily.Name -ne 'Windows.Desktop' -or
            $archive.GetEntry('AppxSignature.p7x')) {
            throw 'The bundle must contain the matching unsigned, neutral Windows Desktop MSIX.'
        }
    } finally { $archive.Dispose() }

    Add-Type -AssemblyName System.Drawing
    $icon = [Drawing.Image]::FromFile($iconPath)
    try {
        if ($icon.Width -ne 300 -or $icon.Height -ne 300 -or $icon.RawFormat.Guid -ne [Drawing.Imaging.ImageFormat]::Png.Guid) {
            throw 'The Store tile icon must be a 300 x 300 PNG.'
        }
    } finally { $icon.Dispose() }
    if ($Mode -eq 'Validate') {
        Write-StoreResult "Validated Store bundle $packageVersion."
        return
    }
}

$tenant = $client = [guid]::Empty
if (![guid]::TryParse($env:STORE_TENANT_ID, [ref]$tenant) -or $tenant -eq [guid]::Empty -or
    ![guid]::TryParse($env:STORE_CLIENT_ID, [ref]$client) -or $client -eq [guid]::Empty -or
    [string]::IsNullOrWhiteSpace($env:STORE_CLIENT_SECRET)) {
    throw 'Set STORE_TENANT_ID, STORE_CLIENT_ID, and STORE_CLIENT_SECRET in the microsoft-store environment.'
}
$auth = Invoke-StoreRequest 'Microsoft Entra authentication' @{
    Method = 'Post'; Uri = "https://login.microsoftonline.com/$tenant/oauth2/token"
    ContentType = 'application/x-www-form-urlencoded'
    Body = @{
        grant_type = 'client_credentials'; client_id = $client.ToString()
        client_secret = $env:STORE_CLIENT_SECRET; resource = 'https://manage.devcenter.microsoft.com'
    }
}
if (!$auth.access_token) { throw 'Microsoft Entra did not return an access token.' }
$headers = @{ Authorization = "Bearer $($auth.access_token)" }
$app = Invoke-StoreRequest 'Reading MD301 Plus' @{ Uri = $appUri; Headers = $headers }
if ($app.id -cne $product) { throw 'Partner Center returned an unexpected product.' }
Assert-Identity $app.packageIdentityName $app.publisherName

$published = $app.lastPublishedApplicationSubmission.id
$pending = $app.pendingApplicationSubmission.id
if ($published -notmatch '^\d+$' -or ($pending -and $pending -notmatch '^\d+$')) {
    throw 'Partner Center returned an unexpected submission reference or no published submission.'
}
$baseline = Invoke-StoreRequest 'Reading the published submission' @{ Uri = "$appUri/submissions/$published"; Headers = $headers }
$packages = @($baseline.applicationPackages | Where-Object { $_ -and $_.fileStatus -ne 'PendingDelete' })
if (!$packages.Count) { throw 'The published submission has no packages to compare.' }
$liveVersions = @($packages | ForEach-Object { [version]$_.version })
if ($Mode -eq 'CheckAccess') {
    Write-StoreResult "Access verified for $product. Published package version(s): $($liveVersions -join ', ')."
    if ($pending) {
        $status = Invoke-StoreRequest 'Reading pending submission status' @{ Uri = "$appUri/submissions/$pending/status"; Headers = $headers }
        $state = if ($status.status -cmatch '^[A-Za-z]+$') { $status.status } else { 'unknown' }
        Write-StoreResult "Existing submission $pending status: $state. Nothing was changed."
    }
    return
}

if (@($liveVersions | Where-Object { $_ -ge $packageVersion }).Count) {
    Write-StoreResult "Skipped $packageVersion because the Store already has that version or newer."
    return
}
if ($pending) { throw "Submission $pending is already pending. Resolve it in Partner Center; this workflow does not modify existing drafts." }
if ($packages.Count -ne 1 -or $packages[0].architecture -ne 'neutral' -or !$baseline.listings.'en-us'.baseListing) {
    throw 'This workflow only updates one neutral package and an existing en-us listing. Review other layouts manually.'
}

$draft = Invoke-StoreRequest 'Creating a Store draft' @{ Method = 'Post'; Uri = "$appUri/submissions"; Headers = $headers }
$id = $draft.id
if ($id -notmatch '^\d+$' -or $id -eq $published -or $draft.status -ne 'PendingCommit') {
    throw 'Partner Center did not return a new editable draft. Inspect the product before retrying.'
}
Write-StoreResult "Created draft $id for $packageVersion. It has not been submitted."
$submissionUri = "$appUri/submissions/$id"
$uploadUri = $null
if (![uri]::TryCreate([string]$draft.fileUploadUrl, [UriKind]::Absolute, [ref]$uploadUri) -or $uploadUri.Scheme -cne 'https' -or
    $uploadUri.Host -notlike '*.blob.core.windows.net' -or !$uploadUri.IsDefaultPort -or $uploadUri.UserInfo) {
    throw "Unexpected upload destination for draft $id."
}

$draftPackages = @($draft.applicationPackages | Where-Object { $_ -and $_.fileStatus -ne 'PendingDelete' })
$listing = $draft.listings.'en-us'.baseListing
if ($draftPackages.Count -ne 1 -or $draftPackages[0].version -ne $packages[0].version -or
    $draftPackages[0].architecture -ne $packages[0].architecture -or !$listing) {
    throw "Draft $id does not match the published package and listing. No draft changes were made."
}
$oldPackage = $draftPackages[0]
$oldPackage.fileStatus = 'PendingDelete'
$draft.applicationPackages = @($draft.applicationPackages) + @{
    fileName = $packageName; fileStatus = 'PendingUpload'
    minimumDirectXVersion = $oldPackage.minimumDirectXVersion; minimumSystemRam = $oldPackage.minimumSystemRam
}
$listing.releaseNotes = $notes
if ($null -ne $description) { $listing.description = $description }
$images = @($listing.images | Where-Object { $_ })
foreach ($image in $images) {
    if ($image.imageType -eq 'Icon') { $image.fileStatus = 'PendingDelete' }
}
$listing.images = $images + @{ fileName = $iconName; imageType = 'Icon'; fileStatus = 'PendingUpload' }
$draft.targetPublishMode = 'Immediate'
foreach ($property in 'id', 'status', 'statusDetails', 'fileUploadUrl', 'friendlyName') {
    $draft.PSObject.Properties.Remove($property)
}

$updated = Invoke-StoreRequest "Updating draft $id" @{
    Method = 'Put'; Uri = $submissionUri; Headers = $headers; ContentType = 'application/json'
    Body = (ConvertTo-Json -InputObject $draft -Depth 100 -Compress)
}
if ($updated.id -ne $id -or $updated.status -ne 'PendingCommit' -or
    ([string]$updated.listings.'en-us'.baseListing.releaseNotes).Trim() -cne $notes -or
    ($null -ne $description -and ([string]$updated.listings.'en-us'.baseListing.description).Trim() -cne $description) -or
    !($updated.applicationPackages | Where-Object { $_.fileName -ceq $packageName -and $_.fileStatus -eq 'PendingUpload' }) -or
    !($updated.listings.'en-us'.baseListing.images | Where-Object { $_.fileName -ceq $iconName -and $_.fileStatus -eq 'PendingUpload' })) {
    throw "Partner Center did not confirm the requested changes to draft $id. It was not submitted."
}

$zip = Join-Path ([IO.Path]::GetTempPath()) "MD301Plus-Store-$([guid]::NewGuid()).zip"
try {
    Compress-Archive -LiteralPath $packagePath, $iconPath -DestinationPath $zip
    $null = Invoke-StoreRequest "Uploading the package and icon for draft $id" @{
        Method = 'Put'; Uri = $uploadUri; Headers = @{ 'x-ms-blob-type' = 'BlockBlob' }
        ContentType = 'application/zip'; InFile = $zip
    }
} finally {
    if (Test-Path -LiteralPath $zip) { Remove-Item -LiteralPath $zip }
}

$commit = Invoke-StoreRequest "Submitting draft $id for certification" @{ Method = 'Post'; Uri = "$submissionUri/commit"; Headers = $headers }
if ($commit.status -notin 'CommitStarted', 'PreProcessing', 'Certification', 'Release', 'Publishing', 'PendingPublication', 'Published') {
    throw "Partner Center did not confirm submission $id. Inspect its status before retrying."
}
if ($commit.status -eq 'Published') { Write-StoreResult "Published $packageVersion as submission $id." }
else { Write-StoreResult "Submitted $packageVersion for certification as $id ($($commit.status)). This is not a publication confirmation." }
