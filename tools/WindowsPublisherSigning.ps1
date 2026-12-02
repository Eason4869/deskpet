function Get-DeskPetSigningContext([string]$SignToolPath, [string]$Thumbprint) {
    if ($Thumbprint -notmatch '^[a-fA-F0-9]{40}$') {
        throw 'Provide the 40-digit SHA-1 thumbprint of a code-signing certificate installed for the current user.'
    }
    $certificate = Get-Item -LiteralPath ("Cert:\CurrentUser\My\" + $Thumbprint) -ErrorAction SilentlyContinue
    if (!$certificate -or !$certificate.HasPrivateKey -or $certificate.NotBefore -gt (Get-Date) -or $certificate.NotAfter -le (Get-Date)) {
        throw 'The selected code-signing certificate or its private key is unavailable.'
    }
    $usage = $certificate.Extensions | Where-Object { $_.Oid.Value -eq '2.5.29.37' }
    if (!$usage -or @($usage.EnhancedKeyUsages | ForEach-Object Value) -notcontains '1.3.6.1.5.5.7.3.3') {
        throw 'The selected certificate does not include the code-signing extended key usage.'
    }
    if (!$SignToolPath) { throw 'Provide the Windows SDK SignTool executable path.' }
    $tool = Get-Item -LiteralPath $SignToolPath
    if ($tool.PSIsContainer -or $tool.Name -ine 'signtool.exe' -or $tool.FullName -match '["$%\r\n]') {
        throw 'The signing tool must be signtool.exe at a literal path.'
    }
    [pscustomobject]@{
        Tool = $tool.FullName
        Thumbprint = $certificate.Thumbprint
        Arguments = @('sign','/s','My','/sha1',$certificate.Thumbprint,'/fd','SHA256','/td','SHA256','/tr','https://timestamp.digicert.com')
    }
}

function Assert-DeskPetPublisherSignature([string]$Path, $Signing) {
    $signature = Get-AuthenticodeSignature -LiteralPath $Path
    if ($signature.Status -ne 'Valid' -or !$signature.SignerCertificate -or
        $signature.SignerCertificate.Thumbprint -ne $Signing.Thumbprint -or !$signature.TimeStamperCertificate) {
        throw "Missing valid timestamped signature from the selected publisher on $(Split-Path -Leaf $Path)."
    }
}

function Set-DeskPetPublisherSignature([string]$Path, $Signing) {
    $arguments = $Signing.Arguments
    & $Signing.Tool @arguments $Path
    if ($LASTEXITCODE -ne 0) { throw "SignTool failed for $(Split-Path -Leaf $Path)." }
    Assert-DeskPetPublisherSignature $Path $Signing
}
