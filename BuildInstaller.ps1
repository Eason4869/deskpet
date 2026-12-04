param([string]$Compiler = '', [string]$OutputDirectory = '',
    [string]$SignToolPath = '', [string]$SigningCertificateThumbprint = '',
    [string]$ArtifactSigningDlibPath = '', [string]$ArtifactSigningMetadataPath = '',
    [string]$ArtifactSigningPublisherSubject = '', [switch]$Compatibility, [string]$AppDirectory = '')
$ErrorActionPreference = 'Stop'
$projectRoot = $PSScriptRoot
$outputRoot = Join-Path (Split-Path $projectRoot -Parent) 'outputs'
if ($OutputDirectory) { $outputRoot = [IO.Path]::GetFullPath($OutputDirectory) }
$runtimeRoot = Join-Path $outputRoot 'DafeiyuDeskPet'
if ($Compatibility -and !$AppDirectory) { throw 'Compatibility requires an explicit AppDirectory.' }
if ($AppDirectory) { $runtimeRoot = [IO.Path]::GetFullPath($AppDirectory) }
$signing = $null
if ($SignToolPath -or $SigningCertificateThumbprint -or $ArtifactSigningDlibPath -or
    $ArtifactSigningMetadataPath -or $ArtifactSigningPublisherSubject) {
    . (Join-Path $projectRoot 'tools/WindowsPublisherSigning.ps1')
    $signing = Get-DeskPetSigningContext -SignToolPath $SignToolPath -Thumbprint $SigningCertificateThumbprint `
        -ArtifactSigningDlibPath $ArtifactSigningDlibPath -ArtifactSigningMetadataPath $ArtifactSigningMetadataPath `
        -ArtifactSigningPublisherSubject $ArtifactSigningPublisherSubject
    $signCommand = Get-DeskPetInnoSignCommand $signing
}
$releaseSource = Get-Content -LiteralPath (Join-Path $projectRoot 'src\ReleaseInfo.cs') -Raw -Encoding UTF8
$productVersion = [regex]::Match($releaseSource, 'DisplayVersion="([^"]+)"').Groups[1].Value
$assemblyVersion = [regex]::Match($releaseSource, 'AssemblyVersion="([^"]+)"').Groups[1].Value
$repositoryUrl = [regex]::Match($releaseSource, 'RepositoryUrl="([^"]+)"').Groups[1].Value
if (!$productVersion -or !$assemblyVersion -or !$repositoryUrl) { throw 'ReleaseInfo metadata is incomplete.' }
$installerBaseName = $(if (!$Compatibility -and [version]($productVersion.Split('-')[0]) -ge [version]'0.6.0') { 'DeskPet-Windows-Setup-' } else { 'DeskPet-Setup-' }) + $productVersion
$commit = ""
try { $commit = (@(& git -C $projectRoot rev-parse HEAD 2>$null) -join "").Trim() } catch { $commit = "" }
if ($productVersion.Contains('-dev') -and $commit -notmatch '^[a-f0-9]{40}$') { throw 'Preview packages require a verifiable Git commit.' }
$expectedIdentity = $productVersion + $(if($commit -match '^[a-f0-9]{40}$'){'+'+$commit}else{''})


if (!$Compiler) { $Compiler = $env:INNO_SETUP_COMPILER }
if (!$Compiler) {
    $compilerCandidates = @((Join-Path $projectRoot 'work\tools\inno\ISCC.exe'),(Join-Path ${env:ProgramFiles(x86)} 'Inno Setup 6\ISCC.exe'),(Join-Path ${env:ProgramFiles(x86)} 'Inno Setup 7\ISCC.exe'))
    $Compiler = $compilerCandidates | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
}
if (!$Compiler -or !(Test-Path -LiteralPath $Compiler)) { throw 'Install Inno Setup 6.7+ and pass -Compiler <ISCC.exe>.' }
$workRoot = [IO.Path]::GetFullPath((Join-Path $projectRoot 'work'))
$stagingRoot = Join-Path $workRoot ('installer-runtime-'+[guid]::NewGuid().ToString('N'))
$runtimeInclude = $stagingRoot + '.iss'
$stagingArguments = @('--project', $projectRoot, '--app', $runtimeRoot, '--stage', $stagingRoot, '--inno', $runtimeInclude)
if ($Compatibility) { $stagingArguments += '--compatibility' }
& python -X utf8 (Join-Path $projectRoot 'tools/runtime_package.py') @stagingArguments
if ($LASTEXITCODE -ne 0) { throw 'Runtime staging failed.' }
$definitions = @('/Qp',('/DRuntimeDir='+$stagingRoot),('/DRuntimeFiles='+$runtimeInclude),('/DOutputDir='+$outputRoot),('/DProductVersion='+$productVersion),('/DInformationalVersion='+$expectedIdentity),('/DAssemblyVersion='+$assemblyVersion),('/DRepositoryUrl='+$repositoryUrl),('/DInstallerBaseName='+$installerBaseName))
if ($signing) {
    foreach ($name in @('桌面伙伴.exe','DeskPet.Update.exe')) {
        Assert-DeskPetPublisherSignature (Join-Path $stagingRoot $name) $signing
    }
    $signedUninstallers = Join-Path $stagingRoot 'signed-uninstaller'
    New-Item -ItemType Directory -Path $signedUninstallers -Force | Out-Null
    $definitions += @('/DDeskPetSignedBuild', ('/DSignedUninstallersDir='+$signedUninstallers),
        ('/SDeskPetPublisher='+$signCommand))
}
& $Compiler @definitions (Join-Path $projectRoot 'installer\DeskPet.iss')
if ($LASTEXITCODE -ne 0) { throw 'Installer compilation failed.' }
$installerPath = Join-Path $outputRoot ($installerBaseName+'.exe')
if ($signing) { Assert-DeskPetPublisherSignature $installerPath $signing }
if ($Compatibility -and (Get-Item -LiteralPath $installerPath).Length -gt 300MB) {
    throw 'The compatible installer exceeds the legacy 300 MiB download limit.'
}
$manifestPath = Join-Path $outputRoot 'SHA256.txt'
$installerName = [System.IO.Path]::GetFileName($installerPath)
$manifestLines = @()
if (Test-Path -LiteralPath $manifestPath) {
    $manifestLines = @([System.IO.File]::ReadAllLines($manifestPath) | Where-Object { !$_.EndsWith('  '+$installerName,[System.StringComparison]::Ordinal) })
}
$installerStream = [System.IO.File]::OpenRead($installerPath)
$installerHasher = [System.Security.Cryptography.SHA256]::Create()
try { $installerDigest = [System.BitConverter]::ToString($installerHasher.ComputeHash($installerStream)).Replace('-','').ToLowerInvariant() }
finally { $installerStream.Dispose(); $installerHasher.Dispose() }
$manifestLines += $installerDigest+'  '+$installerName
[System.IO.File]::WriteAllLines($manifestPath,$manifestLines,[System.Text.UTF8Encoding]::new($false))
$staged = Get-Item -LiteralPath $stagingRoot
if ($staged.Parent.FullName -ne $workRoot -or $staged.Attributes.HasFlag([IO.FileAttributes]::ReparsePoint)) { throw 'Unexpected installer staging directory.' }
Remove-Item -LiteralPath $staged.FullName -Recurse -Force
Remove-Item -LiteralPath $runtimeInclude -Force
Get-Item -LiteralPath $installerPath | Select-Object FullName,Length
