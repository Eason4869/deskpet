param(
    [Parameter(Mandatory)][string]$OutputDirectory,
    [Parameter(Mandatory)][string]$SignToolPath,
    [Parameter(Mandatory)][string]$SigningCertificateThumbprint,
    [string]$Compiler = '',
    [string]$GmailOAuthClientManifest = '',
    [string]$CopilotRuntimeArchive = ''
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'tools/WindowsPublisherSigning.ps1')
$signing = Get-DeskPetSigningContext $SignToolPath $SigningCertificateThumbprint
$output = [IO.Path]::GetFullPath($OutputDirectory)
if ((Test-Path -LiteralPath $output) -and @(Get-ChildItem -LiteralPath $output -Force).Count -gt 0) {
    throw 'Choose a new output directory for signed artifacts.'
}
$app = Join-Path $output 'DafeiyuDeskPet'
$downloadApp = Join-Path $output 'UpdateApp'
$build = @{ Target = 'App'; OutputDirectory = $app; GmailOAuthClientManifest = $GmailOAuthClientManifest }

$previousArchive = $env:DESKPET_COPILOT_ARCHIVE
if (!$CopilotRuntimeArchive) { $CopilotRuntimeArchive = $previousArchive }
if (!$CopilotRuntimeArchive) {
    $CopilotRuntimeArchive = Join-Path $PSScriptRoot ('work/signed-runtime-' + [guid]::NewGuid().ToString('N') + '/copilot.zip')
    & (Join-Path $PSScriptRoot 'tools/BuildCopilotRuntime.ps1') -OutputFile $CopilotRuntimeArchive
}
$CopilotRuntimeArchive = (Get-Item -LiteralPath $CopilotRuntimeArchive).FullName
try {
    $env:DESKPET_COPILOT_ARCHIVE = $CopilotRuntimeArchive
    & (Join-Path $PSScriptRoot 'Build.ps1') @build
    if ($LASTEXITCODE -ne 0) { throw 'Application build failed.' }
    $build.OutputDirectory = $downloadApp
    $build.CopilotRuntimeDownloadArchive = $CopilotRuntimeArchive
    & (Join-Path $PSScriptRoot 'Build.ps1') @build
    if ($LASTEXITCODE -ne 0) { throw 'Download-enabled application build failed.' }
} finally {
    $env:DESKPET_COPILOT_ARCHIVE = $previousArchive
}
foreach ($directory in @($app,$downloadApp)) {
    foreach ($name in @('桌面伙伴.exe','DeskPet.Update.exe')) {
        Set-DeskPetPublisherSignature (Join-Path $directory $name) $signing
    }
}
& python -X utf8 (Join-Path $PSScriptRoot 'Package.py') --output-directory $output `
    --compat-app-directory $downloadApp --copilot-runtime-archive $CopilotRuntimeArchive
if ($LASTEXITCODE -ne 0) { throw 'Packaging failed.' }
$installer = @{
    Compiler = $Compiler; OutputDirectory = $output; AppDirectory = $downloadApp
    SignToolPath = $signing.Tool; SigningCertificateThumbprint = $signing.Thumbprint
}
& (Join-Path $PSScriptRoot 'BuildInstaller.ps1') @installer
if ($LASTEXITCODE -ne 0) { throw 'Signed installer compilation failed.' }
& (Join-Path $PSScriptRoot 'BuildInstaller.ps1') @installer -Compatibility
if ($LASTEXITCODE -ne 0) { throw 'Signed compatibility installer compilation failed.' }
