$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot '../tools/WindowsPublisherSigning.ps1')

function Assert-Rejected([scriptblock]$Action, [string]$Expected) {
    try {
        & $Action | Out-Null
    } catch {
        if ($_.Exception.Message -like "*$Expected*") { return }
        throw
    }
    throw "Expected rejection: $Expected"
}

$fixture = Join-Path $PSScriptRoot ('../work/signing fixture ' + [guid]::NewGuid())
New-Item -ItemType Directory -Path $fixture -Force | Out-Null
try {
    $tool = New-Item -ItemType File -Path (Join-Path $fixture 'signtool.exe')
    $dlib = New-Item -ItemType File -Path (Join-Path $fixture 'Azure.CodeSigning.Dlib.dll')
    $metadata = New-Item -ItemType File -Path (Join-Path $fixture 'metadata.json')
    $subject = 'CN=DeskPet signing test'
    $parameters = @{
        SignToolPath = $tool.FullName
        ArtifactSigningDlibPath = $dlib.FullName
        ArtifactSigningMetadataPath = $metadata.FullName
        ArtifactSigningPublisherSubject = $subject
    }

    $signing = Get-DeskPetSigningContext @parameters
    if ($signing.Subject -cne $subject -or $signing.Arguments -notcontains $dlib.FullName) {
        throw 'Artifact Signing context did not bind the configured publisher and client.'
    }
    $command = Get-DeskPetInnoSignCommand $signing
    foreach ($path in @($tool.FullName, $dlib.FullName, $metadata.FullName)) {
        if (!$command.Contains(('$q' + $path + '$q'))) {
            throw "Inno SignTool command did not quote: $path"
        }
    }
    if (!$command.EndsWith(' $f')) { throw 'Inno SignTool command lost its output file argument.' }

    Assert-Rejected { Get-DeskPetSigningContext -SignToolPath $tool.FullName -ArtifactSigningDlibPath $dlib.FullName } 'all Artifact Signing'
    Assert-Rejected { Get-DeskPetSigningContext @parameters -Thumbprint ('A' * 40) } 'one signing provider'

    $script:signature = [pscustomobject]@{
        Status = 'Valid'
        SignerCertificate = [pscustomobject]@{ Subject = $subject; Thumbprint = 'fixture' }
        TimeStamperCertificate = [pscustomobject]@{}
    }
    function Get-AuthenticodeSignature { param([string]$LiteralPath) $script:signature }
    Assert-DeskPetPublisherSignature $tool.FullName $signing
    $signature.SignerCertificate.Thumbprint = 'rotated fixture certificate'
    Assert-DeskPetPublisherSignature $tool.FullName $signing
    Assert-Rejected { Assert-DeskPetPublisherSignature $tool.FullName @{} } 'selected publisher'
    $signature.SignerCertificate.Subject = 'CN=Other publisher'
    Assert-Rejected { Assert-DeskPetPublisherSignature $tool.FullName $signing } 'selected publisher'
    $signature.SignerCertificate.Subject = $subject
    $signature.TimeStamperCertificate = $null
    Assert-Rejected { Assert-DeskPetPublisherSignature $tool.FullName $signing } 'timestamped signature'
    $signature.TimeStamperCertificate = [pscustomobject]@{}
    $signature.Status = 'NotSigned'
    Assert-Rejected { Assert-DeskPetPublisherSignature $tool.FullName $signing } 'timestamped signature'
    'Windows publisher signing checks passed.'
} finally {
    $work = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '../work')).ProviderPath
    $owned = Get-Item -LiteralPath $fixture
    if ($owned.Parent.FullName -eq $work -and !$owned.Attributes.HasFlag([IO.FileAttributes]::ReparsePoint)) {
        Remove-Item -LiteralPath $owned.FullName -Recurse -Force
    }
}
