import argparse
import uuid
from tools.runtime_package import (
    COMPAT_ARCHIVE_LIMIT, COMPAT_PORTABLE_EXPANDED_LIMIT, collect_runtime_files,
    file_sha256, stage_runtime, stream_sha256, validate_binaries, validate_copilot_resources,
)
import csv
import io
from pathlib import Path
import hashlib
import json
import shutil
import subprocess
import re
from zipfile import ZipFile, ZIP_DEFLATED
from PIL import Image
from tools.release_assets import installer_asset_name
from tools.build_official_companions import build as build_official_companions

PROJECT=Path(__file__).resolve().parent
arguments=argparse.ArgumentParser(description='Create clean versioned DeskPet release archives.')
arguments.add_argument('--output-directory',type=Path,help='Release output root; its DafeiyuDeskPet subdirectory must contain the built app')
arguments.add_argument('--template-directory',type=Path,help='Completed v2 authoring template directory')
arguments.add_argument('--check-inputs',action='store_true',help='Inspect packaging inputs without copying or creating archives')
arguments.add_argument('--compat-app-directory',type=Path,help='Signed light application; build with -CopilotRuntimeDownloadArchive')
arguments.add_argument('--copilot-runtime-archive',type=Path,help='Copilot ZIP shared by the full and light builds')
options=arguments.parse_args()
if (options.compat_app_directory is None) != (options.copilot_runtime_archive is None):
    arguments.error('--compat-app-directory and --copilot-runtime-archive must be supplied together.')
OUTPUT=(options.output_directory or PROJECT.parent/'outputs').resolve()
if OUTPUT==PROJECT:
    arguments.error('The output directory must be separate from the source root.')
APP=OUTPUT/'DafeiyuDeskPet'
compat_app=options.compat_app_directory.resolve() if options.compat_app_directory else None
copilot_archive=options.copilot_runtime_archive.resolve() if options.copilot_runtime_archive else None
if compat_app == APP.resolve():
    arguments.error('The full and compatible application directories must be distinct.')
bundled_template=PROJECT/'templates/high-fps-v2'
TEMPLATE=(options.template_directory or (bundled_template if bundled_template.is_dir() else PROJECT.parent/'high-fps-pet-template-v2')).resolve()
template_manifest=json.loads((TEMPLATE/'pet.json').read_text(encoding='utf-8-sig'))
assert template_manifest['version']==2 and len(template_manifest['animations'])==17, 'Generate the v2 template first.'
template_files=[p for p in sorted(TEMPLATE.rglob('*')) if p.is_file() and p.suffix.lower() in {'.png','.json','.svg','.md','.txt','.csv'}]
# Retired high-frame generations remain local; releases retain original runtime
# atlases, the low-frame bundled preset, public tests and authoring templates.
retired_source_tools={'PackDrawnMotion.py','PackXiaobei.py','tests/MotionSourceExport.cs','tests/SmoothMotionTests.cs'}
def include_source(file):
    relative=file.relative_to(PROJECT)
    if not file.is_file() or OUTPUT in file.resolve().parents:return False
    if compat_app is not None and (compat_app in file.resolve().parents or file.resolve()==copilot_archive):return False
    if any(part.lower() in {'work','bin','obj','data','outputs','research','__pycache__','.git','.superpowers','.codex','.agents','.aws','.ssh'} for part in relative.parts):return False
    if file.name.lower() in {'.env','credentials','credentials.json','auth.json','id_rsa','id_ed25519'} or file.name.lower().startswith('.env.'):return False
    name=relative.as_posix()
    if name.startswith(('docs/superpowers/','assets/drawn-source','assets/motion-source/','assets/motion/')) or name in retired_source_tools:return False
    if file.suffix.lower() in {'.log','.tmp','.pyc','.pdb','.pfx','.p12','.key'}:return False
    return True
source_files=[p for p in sorted(PROJECT.rglob('*')) if include_source(p)]
runtime_plan=collect_runtime_files(PROJECT,APP)
compat_plan=collect_runtime_files(PROJECT,compat_app) if compat_app is not None else None
if options.check_inputs:
    report={'runtime_files':runtime_plan,'source_files':len(source_files),'template_files':len(template_files),'archives_created':False}
    if compat_plan is not None: report['compat_runtime_files']=compat_plan
    print(json.dumps(report,ensure_ascii=False,indent=2))
    raise SystemExit(0)
OUTPUT.mkdir(parents=True,exist_ok=True)
release_source=(PROJECT/'src/ReleaseInfo.cs').read_text(encoding='utf-8-sig')
version=re.search(r'DisplayVersion="([^"]+)"',release_source).group(1)
validate_binaries(PROJECT,APP)
if compat_app is not None:
    validate_binaries(PROJECT,compat_app)
    full_ebao=validate_copilot_resources(APP,copilot_archive)
    compat_ebao=validate_copilot_resources(compat_app,copilot_archive,compatibility=True)
    if full_ebao != compat_ebao:
        raise ValueError('Full and compatible applications must contain the same bundled Ebao.')
RUNTIME=OUTPUT/('runtime-'+uuid.uuid4().hex)
stage_runtime(runtime_plan,RUNTIME)
(OUTPUT/'runtime-stage.json').write_text(json.dumps({'path':str(RUNTIME)}),encoding='utf-8')

# Supplemental builtin artwork is embedded in the executable. Check every
# authored interaction frame before distributing the runtime and source archives.
for pet in ['e-bao', 'dafeiyu', 'marfu']:
    with Image.open(PROJECT/'assets'/(pet+'-interactions.png')) as image:
        assert image.size == (1920,4160) and image.mode == 'RGBA', pet
        for row in range(8):
            for col in range(4):
                bbox=image.crop((col*480,row*520,(col+1)*480,(row+1)*520)).getbbox()
                assert bbox and bbox[0]>0 and bbox[1]>0 and bbox[2]<480 and bbox[3]<520, (pet,row,col,bbox)
    print('PASS interaction source validation: '+pet)

counts=[6,8,8,4,5,8,6,6,6,8,8]
for prefix in ['', 'e-bao-', 'marfu-']:
    with Image.open(PROJECT/'assets'/(prefix+'spritesheet.png')) as image:
        assert image.size==(3840,5720) and image.mode=='RGBA'
        for row,count in enumerate(counts):
            for col in range(8):
                frame=image.crop((col*480,row*520,(col+1)*480,(row+1)*520))
                bbox=frame.getbbox()
                if col<count:
                    assert bbox and bbox[0]>0 and bbox[1]>0 and bbox[2]<480 and bbox[3]<520, (prefix,row,col,bbox)
                else:
                    assert bbox is None, (prefix,row,col,'unused cell')
    print('PASS HD source validation: '+(prefix or 'dafeiyu'))

def write_portable(path, stage, plan, app, *, compatibility=False):
    entries={'DafeiyuDeskPet/'+entry['destination']:stage/entry['destination'] for entry in plan}
    if compatibility and sum(file.stat().st_size for file in entries.values()) > COMPAT_PORTABLE_EXPANDED_LIMIT:
        raise ValueError('The compatible portable exceeds the legacy 400 MiB expanded limit.')
    with ZipFile(path,'w',ZIP_DEFLATED,compresslevel=6) as bundle:
        for name, file in sorted(entries.items()):
            bundle.write(file,name)
    if compatibility and path.stat().st_size > COMPAT_ARCHIVE_LIMIT:
        raise ValueError('The compatible portable exceeds the legacy 300 MiB download limit.')
    with ZipFile(path) as bundle:
        assert bundle.testzip() is None
        assert not any('/data/' in name for name in bundle.namelist())
        assert not any(name.endswith(('.cs','.py','.ps1','.log','.gif','/verification.md')) or '/tests/' in name or '/work/' in name for name in bundle.namelist())
        assert not any('/templates/' in name or '/previews/' in name for name in bundle.namelist())
        assert set(bundle.namelist())==set(entries)
        with bundle.open('DafeiyuDeskPet/桌面伙伴.exe') as exe:
            assert stream_sha256(exe)==file_sha256(app/'桌面伙伴.exe')

runtime_zip=OUTPUT/('DeskPet-Windows-'+('Full-' if compat_plan is not None else '')+version+'.zip')
write_portable(runtime_zip,RUNTIME,runtime_plan,APP)
compat_artifacts=[]
if compat_plan is not None:
    compat_stage=OUTPUT/('runtime-compat-'+uuid.uuid4().hex)
    stage_runtime(compat_plan,compat_stage)
    compat_zip=OUTPUT/('DeskPet-Windows-'+version+'.zip')
    write_portable(compat_zip,compat_stage,compat_plan,compat_app,compatibility=True)
    copilot_asset=OUTPUT/('DeskPet-Windows-Copilot-Runtime-'+version+'.zip')
    if copilot_archive != copilot_asset.resolve():
        shutil.copyfile(copilot_archive,copilot_asset)
    if file_sha256(copilot_asset) != file_sha256(copilot_archive):
        raise ValueError('Released Copilot runtime archive differs from the embedded metadata.')
    with ZipFile(copilot_asset) as bundle:
        if 'DeskPet.CopilotBridge.exe' not in bundle.namelist() or bundle.testzip() is not None:
            raise ValueError('Released Copilot runtime does not contain a valid bridge.')
    compat_artifacts=[compat_zip,copilot_asset]
source_zip=OUTPUT/('DeskPet-Source-'+version+'.zip')
with ZipFile(source_zip,'w',ZIP_DEFLATED,compresslevel=6) as bundle:
    for file in source_files:
        bundle.write(file,'DafeiyuDeskPet/'+file.relative_to(PROJECT).as_posix())
    for file in template_files:
        if file not in source_files:bundle.write(file,'DafeiyuDeskPet/templates/high-fps-v2/'+file.relative_to(TEMPLATE).as_posix())

template_zip=OUTPUT/('DeskPet-Skin-Template-v2-'+version+'.zip')
with ZipFile(template_zip,'w',ZIP_DEFLATED,compresslevel=6) as bundle:
    for file in template_files:bundle.write(file,'high-fps-v2/'+file.relative_to(TEMPLATE).as_posix())
    for file in sorted((PROJECT/'templates').glob('*')):
        if file.is_file() and file.name!='runtime-readme.md' and file.suffix.lower() in {'.png','.json','.svg','.md','.txt','.csv'}:
            bundle.write(file,'legacy-v1/'+file.name)

# Full official packages share one source-only authoring path with the resource
# release. Default and every released holiday outfit stay in each versioned ZIP.
companion_output=OUTPUT/('complete-companions-'+uuid.uuid4().hex)
build_official_companions(PROJECT,companion_output,version)
subprocess.run(['powershell.exe','-NoProfile','-ExecutionPolicy','Bypass','-File',str(PROJECT/'Build.ps1'),'-Target','OfficialCompanionPackageSmoke','-TestArguments',str(companion_output/'artifacts')],cwd=PROJECT,check=True,timeout=1200)
skin_artifacts=[]
for source in sorted((companion_output/'artifacts').iterdir()):
    destination=OUTPUT/source.name
    shutil.copyfile(source,destination)
    if hashlib.sha256(source.read_bytes()).digest()!=hashlib.sha256(destination.read_bytes()).digest():
        raise RuntimeError('Complete companion artifact copy changed bytes')
    skin_artifacts.append(destination)

with ZipFile(source_zip) as bundle: assert bundle.testzip() is None
app_asset=OUTPUT/('DeskPet-Windows-App-'+version+'.exe')
shutil.copy2(APP/'桌面伙伴.exe',app_asset)
artifacts=[app_asset,runtime_zip]+compat_artifacts+[source_zip,template_zip]+skin_artifacts
setup=OUTPUT/installer_asset_name(version)
if setup.exists(): artifacts.append(setup)
if compat_plan is not None:
    compat_setup=OUTPUT/('DeskPet-Setup-'+version+'.exe')
    if compat_setup.exists() and compat_setup != setup:
        if compat_setup.stat().st_size > COMPAT_ARCHIVE_LIMIT:
            raise ValueError('The compatible installer exceeds the legacy 300 MiB download limit.')
        artifacts.append(compat_setup)
(OUTPUT/'SHA256.txt').write_text('\n'.join(file_sha256(p)+'  '+str(p.relative_to(OUTPUT)) for p in artifacts)+'\n',encoding='utf-8')
print('PASS archive integrity, executable identity and clean settings')
for file in artifacts: print(str(file)+' (%0.1f MB)'%(file.stat().st_size/(1024*1024)))
