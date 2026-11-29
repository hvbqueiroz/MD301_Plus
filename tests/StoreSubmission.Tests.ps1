param([Parameter(Mandatory)][string]$Package)

$ErrorActionPreference = 'Stop'
$env:RUNNER_TEMP = [IO.Path]::GetTempPath()
$env:STORE_TENANT_ID = '11111111-1111-1111-1111-111111111111'
$env:STORE_CLIENT_ID = $env:STORE_TENANT_ID
$env:STORE_CLIENT_SECRET = 'test'
Add-Type -AssemblyName System.IO.Compression.FileSystem
$archive = [IO.Compression.ZipFile]::OpenRead((Resolve-Path -LiteralPath $Package).ProviderPath)
try {
    $reader = [IO.StreamReader]::new($archive.GetEntry('AppxManifest.xml').Open())
    try { [xml]$manifest = $reader.ReadToEnd() } finally { $reader.Dispose() }
} finally {
    $archive.Dispose()
}
$env:STORE_IDENTITY_NAME = $manifest.Package.Identity.Name
$env:STORE_PUBLISHER = $manifest.Package.Identity.Publisher

function Invoke-RestMethod {
    param($Method, $Uri, $Headers, $ContentType, $MaximumRedirection, $TimeoutSec, $Body, $InFile)
    if ($Uri -like '*/oauth2/token') { return @{ access_token = 'test' } }
    if ($Method -in 'Post', 'Put', 'Delete') { $calls.Add("$Method $Uri") }
    $old = [pscustomobject]@{
        version = $publishedVersion
        fileStatus = 'Uploaded'
        minimumDirectXVersion = 'None'
        minimumSystemRam = 'None'
    }
    switch -Wildcard ($Uri) {
        '*/9PG3VJDNT81F' {
            return @{
                id = '9PG3VJDNT81F'
                packageIdentityName = $env:STORE_IDENTITY_NAME
                publisherName = $env:STORE_PUBLISHER
                lastPublishedApplicationSubmission = @{ id = '11' }
                pendingApplicationSubmission = @{ id = $pending }
            }
        }
        '*/submissions/11' { return @{ applicationPackages = @($old); pricing = @{ priceId = 'Free' } } }
        '*/submissions/22/status' { return @{ status = $pendingStatus } }
        '*/submissions/22' { if ($Method -eq 'Delete') { return } }
        '*/submissions' {
            return [pscustomobject]@{
                id = '33'
                fileUploadUrl = 'https://test.blob.core.windows.net/mock'
                applicationPackages = @($old)
                pricing = @{ priceId = 'Free' }
                status = 'PendingCommit'
            }
        }
        '*/submissions/33' {
            $update = ConvertFrom-Json -InputObject $Body
            if ($update.fileUploadUrl -or $update.applicationPackages.Count -ne 2 -or
                $update.applicationPackages[0].fileStatus -ne 'PendingDelete' -or
                $update.applicationPackages[1].fileStatus -ne 'PendingUpload') {
                throw 'Unexpected Store update payload.'
            }
            return @{ id = '33'; status = 'PendingCommit' }
        }
        'https://test.blob.core.windows.net/mock' {
            $zip = [IO.Compression.ZipFile]::OpenRead($InFile)
            try {
                if ($zip.Entries.Count -ne 1 -or $zip.Entries[0].Name -ne (Split-Path -Leaf $Package)) {
                    throw 'The upload ZIP does not contain the verified package.'
                }
            } finally { $zip.Dispose() }
            return
        }
        '*/submissions/33/commit' { return @{ status = 'CommitStarted' } }
    }
    throw "Unexpected Store request: $Method $Uri"
}

$submit = Join-Path $PSScriptRoot '..\.github\Submit-StoreUpdate.ps1'
foreach ($scenario in @(
    @{ name = 'new version'; operations = 'Post,Put,Put,Post' },
    @{ name = 'already published'; current = $true },
    @{ name = 'pending draft'; pending = '22'; error = 'already has pending' },
    @{ name = 'exact draft replacement'; pending = '22'; replace = '22'; operations = 'Delete,Post,Put,Put,Post' },
    @{ name = 'wrong draft'; pending = '22'; replace = '99'; error = 'not the current pending' },
    @{ name = 'under certification'; pending = '22'; replace = '22'; status = 'Certification'; error = 'not an uncommitted draft' }
)) {
    $calls = [Collections.Generic.List[string]]::new()
    $publishedVersion = if ($scenario.current) { $manifest.Package.Identity.Version } else { '0.0.0.0' }
    $pending = $scenario.pending
    $pendingStatus = if ($scenario.status) { $scenario.status } else { 'PendingCommit' }
    $failure = $null
    try {
        & $submit -Package $Package -ReplaceDraftId $scenario.replace
    } catch { $failure = $_ }
    if ($scenario.error) {
        if ($failure.Exception.Message -notlike "*$($scenario.error)*") { throw "Expected error: $($scenario.error). Got: $failure" }
    } elseif ($failure) { throw $failure }
    $operations = ($calls | ForEach-Object { ($_ -split ' ', 2)[0] }) -join ','
    if ($operations -ne [string]$scenario.operations) { throw "Unexpected operations for $($scenario.name): $calls" }
    Write-Output "PASS: $($scenario.name)"
}
