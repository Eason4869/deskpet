param(
    [Parameter(Mandatory=$true)][string]$OutputFile,
    [string]$Dotnet='dotnet',
    [string]$RestoreSource
)
$ErrorActionPreference='Stop'
$root=Split-Path -Parent $PSScriptRoot
$project=Join-Path $root 'desktop/DeskPet.CopilotBridge/DeskPet.CopilotBridge.csproj'
$output=[IO.Path]::GetFullPath($OutputFile)
if ([IO.Path]::GetExtension($output) -cne '.zip') { throw 'The output file must have a .zip extension.' }
$parent=[IO.Path]::GetDirectoryName($output)
New-Item -ItemType Directory -Path $parent -Force | Out-Null
$staging=Join-Path $parent ('copilot-runtime-'+[Guid]::NewGuid().ToString('N'))
$restore=@('restore',$project,'--locked-mode','-r','win-x64','-p:SelfContained=true')
if ($RestoreSource) { $restore+=@('--source',$RestoreSource) }
& $Dotnet @restore
if ($LASTEXITCODE) { throw 'Copilot SDK restore failed.' }
& $Dotnet publish $project --no-restore -c Release -r win-x64 --self-contained true -p:DebugType=None -p:DebugSymbols=false -o $staging
if ($LASTEXITCODE) { throw 'Copilot runtime build failed.' }
$bridge=Join-Path $staging 'DeskPet.CopilotBridge.exe'
if (!(Test-Path -LiteralPath $bridge -PathType Leaf)) { throw 'Copilot bridge is missing from the runtime.' }
if (Test-Path -LiteralPath $output) { throw 'Choose a new output archive.' }
& python -X utf8 -c 'import shutil,sys; shutil.make_archive(sys.argv[1][:-4],"zip",root_dir=sys.argv[2])' $output $staging
if ($LASTEXITCODE) { throw 'Copilot runtime archive failed.' }
Write-Output $output
