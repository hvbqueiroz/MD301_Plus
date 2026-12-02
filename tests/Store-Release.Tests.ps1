param(
    [Parameter(Mandatory)][string]$Package,
    [Parameter(Mandatory)][string]$Icon
)

$ErrorActionPreference = 'Stop'
$packageName = Split-Path -Leaf $Package
if ($packageName -notmatch '^MD301Plus-(\d+\.\d+\.\d+)\.0\.msix$') { throw 'Expected a versioned test MSIX.' }
$testVersion = $Matches[1]
$testIcon = "MD301Plus-Store-Icon-$testVersion.png"
$testNotes = "Version $testVersion`nTested release notes."
$newDescription = 'A customizable Windows action ring. No specific mouse is required.'
$env:STORE_TENANT_ID = '11111111-1111-1111-1111-111111111111'
$env:STORE_CLIENT_ID = '22222222-2222-2222-2222-222222222222'
$env:STORE_CLIENT_SECRET = 'test-secret'
$env:GITHUB_STEP_SUMMARY = $null
$testBundle = New-Item -ItemType Directory -Path (Join-Path ([IO.Path]::GetTempPath()) "MD301Plus-StoreTest-$([guid]::NewGuid())")
$submit = Join-Path $PSScriptRoot '..\tools\Store-Release.ps1'

function New-TestSubmission {
    [pscustomobject]@{
        id = '22'; status = 'PendingCommit'; fileUploadUrl = 'https://test.blob.core.windows.net/ingestion/example?sig=test'
        targetPublishMode = 'Manual'; visibility = 'Public'; notesForCertification = 'Keep certification notes'
        pricing = @{ priceId = 'Free' }
        applicationPackages = @([pscustomobject]@{
            fileName = 'old.msix'; architecture = 'Neutral'; version = $publishedVersion; fileStatus = 'Uploaded'
            minimumDirectXVersion = 'None'; minimumSystemRam = 'None'
        })
        listings = @{ 'en-us' = @{ baseListing = [pscustomobject]@{
            description = 'Keep the description'; releaseNotes = 'Old notes'
            images = @(
                [pscustomobject]@{ fileName = 'screenshot.png'; imageType = 'Screenshot'; fileStatus = 'Uploaded' },
                [pscustomobject]@{ fileName = 'old-icon.png'; imageType = 'Icon'; fileStatus = 'Uploaded' }
            )
        } }; 'fr-fr' = @{ baseListing = @{ releaseNotes = 'Unchanged' } } }
    }
}

# All HTTP calls from the script are intercepted; an unexpected request fails instead of reaching the network.
function Invoke-RestMethod {
    param($Method = 'Get', $Uri, $Headers, $ContentType, $Body, $InFile, $MaximumRedirection, $TimeoutSec, $ErrorAction)
    if ($Uri -like '*/oauth2/token' -and $Method -eq 'Post') { return @{ access_token = 'test-token' } }
    if ($Method -ne 'Get') { $calls.Add($Method + ' ' + ([uri]$Uri).AbsolutePath) }
    switch -Wildcard ($Uri) {
        '*/applications/9PG3VJDNT81F' {
            return @{
                id = '9PG3VJDNT81F'; packageIdentityName = $env:STORE_IDENTITY_NAME; publisherName = $env:STORE_PUBLISHER
                lastPublishedApplicationSubmission = @{ id = '11' }; pendingApplicationSubmission = @{ id = $testPending }
            }
        }
        '*/submissions/11' { return New-TestSubmission }
        '*/submissions/33/status' { return @{ status = 'Certification' } }
        '*/submissions' { if ($Method -eq 'Post') { return New-TestSubmission } }
        '*/submissions/22' {
            $update = ConvertFrom-Json -InputObject $Body
            $english = $update.listings.'en-us'.baseListing
            if ($Method -ne 'Put' -or $update.fileUploadUrl -or $update.id -or $update.status -or
                $english.description -cne $expectedDescription -or $english.releaseNotes -cne $testNotes -or
                $update.listings.'fr-fr'.baseListing.releaseNotes -cne 'Unchanged' -or
                $update.notesForCertification -cne 'Keep certification notes' -or $update.pricing.priceId -ne 'Free' -or
                $update.visibility -ne 'Public' -or $update.targetPublishMode -ne 'Immediate' -or
                $update.applicationPackages.Count -ne 2 -or $update.applicationPackages[0].fileStatus -ne 'PendingDelete' -or
                $update.applicationPackages[1].fileName -cne $packageName -or $update.applicationPackages[1].fileStatus -ne 'PendingUpload' -or
                $english.images.Count -ne 3 -or $english.images[0].fileStatus -ne 'Uploaded' -or
                $english.images[1].fileStatus -ne 'PendingDelete' -or $english.images[2].imageType -ne 'Icon' -or
                $english.images[2].fileName -cne $testIcon -or $english.images[2].fileStatus -ne 'PendingUpload') {
                $testFailures.Add('Submission payload did not preserve the existing listing while replacing only the intended data.')
                throw $testFailures[0]
            }
            $update | Add-Member -NotePropertyName id -NotePropertyValue '22'
            $update | Add-Member -NotePropertyName status -NotePropertyValue 'PendingCommit'
            return $update
        }
        'https://test.blob.core.windows.net/ingestion/example?sig=test' {
            if ($Headers.ContainsKey('Authorization')) { $testFailures.Add('A Store API token must not be sent to Blob Storage.') }
            $zip = [IO.Compression.ZipFile]::OpenRead($InFile)
            try {
                if ($zip.Entries.Count -ne 2 -or $packageName -cnotin $zip.Entries.FullName -or $testIcon -cnotin $zip.Entries.FullName) {
                    $testFailures.Add('The upload ZIP is missing the MSIX or tile icon.')
                }
            } finally { $zip.Dispose() }
            if ($failUpload) { throw 'test signed URL must not be shown' }
            return
        }
        '*/submissions/22/commit' { if ($Method -eq 'Post') { return @{ status = 'CommitStarted' } } }
    }
    $testFailures.Add('Unexpected HTTP operation.')
    throw $testFailures[0]
}

try {
    Copy-Item -LiteralPath $Package -Destination $testBundle.FullName
    Copy-Item -LiteralPath $Icon -Destination (Join-Path $testBundle.FullName $testIcon)
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    foreach ($scenario in @(
        @{ name = 'validate'; mode = 'Validate' },
        @{ name = 'wrong notes version'; mode = 'Validate'; badNotes = $true; error = 'Store release notes must start' },
        @{ name = 'blank description'; mode = 'Validate'; description = ' '; error = 'The Store description must be nonempty' },
        @{ name = 'read only'; mode = 'CheckAccess'; pending = '33'; output = 'Certification' },
        @{ name = 'already published'; current = $true; output = 'Skipped' },
        @{ name = 'pending draft'; pending = '33'; error = 'already pending' },
        @{ name = 'upload failure'; failUpload = $true; operations = 'Post,Put,Put'; error = 'Uploading the package and icon' },
        @{ name = 'new package with unchanged description'; operations = 'Post,Put,Put,Post'; output = 'Submitted' },
        @{ name = 'new package and description'; description = $newDescription; operations = 'Post,Put,Put,Post'; output = 'Submitted' }
    )) {
        $calls = [Collections.Generic.List[string]]::new()
        $testFailures = [Collections.Generic.List[string]]::new()
        $publishedVersion = if ($scenario.current) { "$testVersion.0" } else { '0.0.0.0' }
        $testPending = $scenario.pending
        $failUpload = $scenario.failUpload
        $mode = if ($scenario.mode) { $scenario.mode } else { 'Submit' }
        $notesForScenario = if ($scenario.badNotes) { "Version 0.0.0`nOld release notes." } else { $testNotes }
        Set-Content -LiteralPath (Join-Path $testBundle.FullName 'release-notes.txt') -Value $notesForScenario -Encoding UTF8
        $descriptionPath = Join-Path $testBundle.FullName 'description.txt'
        $expectedDescription = 'Keep the description'
        if ($scenario.ContainsKey('description')) {
            $expectedDescription = $scenario.description
            Set-Content -LiteralPath $descriptionPath -Value $expectedDescription -Encoding UTF8
        } elseif (Test-Path -LiteralPath $descriptionPath) {
            Remove-Item -LiteralPath $descriptionPath
        }
        $failure = $null
        try { $result = & $submit -Mode $mode -Version $testVersion -Bundle $testBundle.FullName } catch { $failure = $_ }
        if ($testFailures.Count) { throw ($testFailures -join '; ') }
        if ($scenario.error) {
            if (!$failure -or $failure.Exception.Message -notlike "*$($scenario.error)*" -or
                $failure.Exception.Message -like '*test signed URL*') { throw "Unexpected error in $($scenario.name): $failure" }
        } elseif ($failure) { throw $failure }
        if ($scenario.output -and ($result -join ' ') -notlike "*$($scenario.output)*") {
            throw "Unexpected workflow status for $($scenario.name): $result"
        }
        if (($calls | ForEach-Object { ($_ -split ' ', 2)[0] }) -join ',' -ne [string]$scenario.operations) {
            throw "Unexpected writes in $($scenario.name): $calls"
        }
        Write-Output "PASS: $($scenario.name)"
    }
} finally {
    Remove-Item -LiteralPath $testBundle.FullName -Recurse -Force
}
