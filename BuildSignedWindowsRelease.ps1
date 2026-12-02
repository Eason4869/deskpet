param(
    [Parameter(Mandatory)][string]$OutputDirectory,
    [Parameter(Mandatory)][string]$SignToolPath,
    [Parameter(Mandatory)][string]$SigningCertificateThumbprint,
    [string]$Compiler = '',
    [string]$GmailOAuthClientManifest = ''
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'tools/WindowsPublisherSigning.ps1')
$signing = Get-DeskPetSigningContext $SignToolPath $SigningCertificateThumbprint
$output = [IO.Path]::GetFullPath($OutputDirectory)
if ((Test-Path -LiteralPath $output) -and @(Get-ChildItem -LiteralPath $output -Force).Count -gt 0) {
    throw 'Choose a new output directory for signed artifacts.'
}
$app = Join-Path $output 'DafeiyuDeskPet'
$build = @{ Target = 'App'; OutputDirectory = $app; GmailOAuthClientManifest = $GmailOAuthClientManifest }

& (Join-Path $PSScriptRoot 'Build.ps1') @build
if ($LASTEXITCODE -ne 0) { throw 'Application build failed.' }
foreach ($name in @('桌面伙伴.exe','DeskPet.Update.exe')) {
    Set-DeskPetPublisherSignature (Join-Path $app $name) $signing
}
& python -X utf8 (Join-Path $PSScriptRoot 'Package.py') --output-directory $output
if ($LASTEXITCODE -ne 0) { throw 'Packaging failed.' }
& (Join-Path $PSScriptRoot 'BuildInstaller.ps1') -Compiler $Compiler -OutputDirectory $output `
    -SignToolPath $signing.Tool -SigningCertificateThumbprint $signing.Thumbprint
if ($LASTEXITCODE -ne 0) { throw 'Signed installer compilation failed.' }
