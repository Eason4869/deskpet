"""Real update worker + ZIP/Inno, using isolated AppId, mutex and shortcut group.

The parent and restarted EXE are small owned probes, so a running user's pet is
never stopped or awakened. Only the uninstall registry constant is substituted
in the installed fixture worker; all update implementation bodies are unchanged.
"""
from pathlib import Path
from zipfile import ZipFile, ZIP_DEFLATED
import hashlib
import ctypes
import atexit
import json
import os
import re
import shutil
import subprocess
import sys
import time
import uuid
import winreg

PROJECT = Path(__file__).resolve().parents[1]
sys.path.insert(0,str(PROJECT))
from tools.release_assets import installer_asset_name
VERSION = re.search(r'DisplayVersion="([^"]+)"', (PROJECT / 'src/ReleaseInfo.cs').read_text(encoding='utf-8-sig')).group(1)
for argument in sys.argv[1:]:
    if argument.startswith('--version='):
        VERSION=argument.split('=',1)[1]
installer_asset_name(VERSION)  # Reject malformed fixture overrides before any mutation.
ROOT = PROJECT / 'work' / ('update-lifecycle-' + uuid.uuid4().hex)
ROOT.mkdir(parents=True)
CSC = Path(os.environ['WINDIR']) / 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
FRAMEWORK = CSC.parent
INNO = Path(os.environ.get('DESKPET_TEST_INNO', str(PROJECT / 'work/tools/inno/ISCC.exe')))
APP_ID = '3B63C162-076E-4B2F-BDCC-2572664875A9'
passed = 0
# All native fixture windows remain on this owned inactive desktop.
desktop_name='DeskPet-Update-'+uuid.uuid4().hex
user32=ctypes.WinDLL('user32',use_last_error=True)
user32.CreateDesktopW.restype=ctypes.c_void_p
user32.CreateDesktopW.argtypes=[ctypes.c_wchar_p,ctypes.c_void_p,ctypes.c_void_p,ctypes.c_uint,ctypes.c_uint,ctypes.c_void_p]
desktop=user32.CreateDesktopW(desktop_name,None,None,0,0x10000000,None)
if not desktop: raise ctypes.WinError(ctypes.get_last_error())
user32.CloseDesktop.argtypes=[ctypes.c_void_p]
atexit.register(user32.CloseDesktop,desktop)
LEGACY_WORKER=next((Path(value.split('=',1)[1]).resolve() for value in sys.argv[1:] if value.startswith('--legacy-worker=')),None)
CLEAN_RUNTIME=next((Path(value.split('=',1)[1]).resolve() for value in sys.argv[1:] if value.startswith('--clean-runtime=')),None)
OLD_VERSION='0.9.3' if LEGACY_WORKER else '0.3.1'

def check(value, text):
    global passed
    if not value:
        raise AssertionError(text)
    passed += 1
    print('PASS ' + text, flush=True)

def start(command, cwd):
    info = subprocess.STARTUPINFO()
    info.dwFlags |= subprocess.STARTF_USESHOWWINDOW
    info.wShowWindow = 0
    info.lpDesktop = desktop_name
    return subprocess.Popen([str(x) for x in command], cwd=str(cwd), startupinfo=info, creationflags=subprocess.CREATE_NO_WINDOW)

def run(command, cwd=ROOT, timeout=90):
    with start(command, cwd) as process:
        code = process.wait(timeout=timeout)
    if code:
        raise AssertionError('fixture command failed with exit code ' + str(code))

def wait_for(predicate, seconds=20):
    end = time.monotonic() + seconds
    while time.monotonic() < end:
        if predicate():
            return
        time.sleep(.05)
    raise AssertionError('timed out waiting for update lifecycle')

def ticks(pid):
    # PowerShell reports precisely the same DateTime ticks as Process.StartTime.
    result = subprocess.run(['powershell.exe', '-NoProfile', '-Command',
        '[Diagnostics.Process]::GetProcessById([int]$env:DESKPET_TEST_PARENT_ID).StartTime.ToUniversalTime().Ticks'],
        env=dict(os.environ, DESKPET_TEST_PARENT_ID=str(pid)), capture_output=True, check=True)
    return int(result.stdout.decode('ascii').strip())

from worker_fixture import compile_sources, numeric, COMMIT

def compile_worker(destination, fixture_id=None, version=None):
    compile_sources(destination, version or VERSION, fixture_id)

def compile_parent(destination, mutex, old):
    source = '''using System;using System.IO;using System.Threading;
        [assembly:System.Reflection.AssemblyVersion("%s")]
        [assembly:System.Reflection.AssemblyInformationalVersion("%s")]
        public static class Probe{[STAThread]public static void Main(string[] args){
        string data=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"data");Directory.CreateDirectory(data);
        if(args.Length>0 && args[0]=="--update-result"){File.WriteAllText(Path.Combine(data,"restarted"),"%s");return;}
        using(var mutex=new Mutex(false,@"%s")){File.WriteAllText(Path.Combine(data,"parent-started"),"ready");
        while(!File.Exists(Path.Combine(data,"exit-parent")))Thread.Sleep(40);}}}''' % (
            numeric(OLD_VERSION if old else VERSION), (OLD_VERSION if old else VERSION)+'+'+COMMIT, 'old' if old else VERSION, mutex)
    script = destination.parent / ('ParentOld.cs' if old else 'ParentNew.cs')
    script.write_text(source, encoding='utf-8')
    run([CSC, '/nologo', '/codepage:65001', '/utf8output', '/target:winexe', '/out:' + str(destination), script])
    shutil.copy2(PROJECT / 'app.config', Path(str(destination) + '.config'))

def setup(runtime, stage, version, fixture_id, mutex, group):
    installer = stage / 'installer'
    installer.mkdir(exist_ok=True)
    text = (PROJECT / 'installer/DeskPet.iss').read_text(encoding='utf-8-sig')
    text = text.replace(APP_ID, fixture_id).replace('Local\\Dafeiyu.DeskPet.Installation', mutex)
    text = text.replace('DefaultGroupName=桌面伙伴', 'DefaultGroupName=' + group).replace('AppName=桌面伙伴', 'AppName=DeskPet Update Fixture')
    # The fixture uses an absolute icon reference and its own start-menu group.
    text = text.replace('SetupIconFile=..\\assets\\pet.ico', 'SetupIconFile=' + str(PROJECT / 'assets/pet.ico'))
    # Test-only installation: retain real file/version/rollback behavior without
    # any user's startup or shortcut side effects.
    text = re.sub(r'(?ms)^\[Icons\].*?(?=^\[Code\])', '', text)
    start = text.index('procedure RemoveLegacyShortcut(')
    end = text.index('function InitializeSetup()', start)
    text = text[:start] + "procedure CurStepChanged(CurStep: TSetupStep);\nbegin\n  if CurStep = ssInstall then RetireKnownFiles;\n  if CurStep = ssPostInstall then RetiredSuccess := True;\nend;\n\n" + text[end:]
    text = text[:text.index('procedure CurUninstallStepChanged(')]
    assert '[Icons]' not in text and '[Run]' not in text and 'CurrentVersion\\Run' not in text and 'RemoveLegacyShortcut' not in text
    script = installer / 'DeskPet.iss'
    script.write_text(text, encoding='utf-8-sig')
    shutil.copy2(PROJECT / 'installer/ChineseSimplified.isl', installer / 'ChineseSimplified.isl')
    shutil.copytree(PROJECT / 'installer/assets', installer / 'assets', dirs_exist_ok=True)
    (stage / 'assets').mkdir(exist_ok=True)
    shutil.copy2(PROJECT / 'assets/deskpet-logo.png', stage / 'assets/deskpet-logo.png')
    for source in (PROJECT / 'installer').glob('*.iss'):
        if source.name == 'DeskPet.iss':
            continue
        content = source.read_text(encoding='utf-8-sig').replace(APP_ID, fixture_id)
        content = content.replace(r'Software\Microsoft\Windows\CurrentVersion\Run',
                                  r'Software\DeskPet.Tests\UpdateFixture' + '\\' + fixture_id)
        for token, folder in (('{autodesktop}', 'desktop'), ('{userprograms}', 'programs'), ('{group}', 'group')):
            content = content.replace(token, str(stage / folder))
        (installer / source.name).write_text(content, encoding='utf-8-sig')
    from tools.runtime_package import BINARIES,write_inno_files
    files=[dict(destination=p.relative_to(runtime).as_posix()) for p in runtime.rglob('*') if p.is_file()]
    write_inno_files(files,runtime,installer/'files.iss')
    run([INNO, '/Qp', '/DRuntimeDir=' + str(runtime), '/DRuntimeFiles=' + str(installer/'files.iss'), '/DOutputDir=' + str(stage), '/DProductVersion=' + version,
        '/DAssemblyVersion=' + numeric(version), '/DInformationalVersion=' + version+'+'+COMMIT, '/DRepositoryUrl=https://github.com/Eason4869/deskpet',
        '/DInstallerBaseName=' + installer_asset_name(version)[:-4], script])
    return stage / installer_asset_name(version)

def scenario(mode, abandon=False, blocked_receipts=False, invalid_package=False):
    stage = ROOT / ('abandoned' if abandon else mode + ('-blocked' if blocked_receipts else '') + ('-invalid' if invalid_package else ''))
    stage.mkdir()
    directory = stage / '中文 app with spaces'
    runtime = stage / 'runtime'
    runtime.mkdir()
    fixture_id = str(uuid.uuid4()).upper()
    mutex = 'Local\\DeskPet.UpdateFixture.' + uuid.uuid4().hex
    group = 'DeskPet Update Fixture ' + uuid.uuid4().hex
    exe = runtime / '桌面伙伴.exe'
    compile_parent(exe, mutex, True)
    worker = runtime / 'DeskPet.Update.exe'
    if LEGACY_WORKER and mode=='portable':
        shutil.copy2(LEGACY_WORKER,worker)
        shutil.copy2(Path(str(LEGACY_WORKER)+'.config'),Path(str(worker)+'.config'))
    else:compile_worker(worker, fixture_id if mode == 'installed' else None, OLD_VERSION)
    for name in ['README.md', 'CHANGELOG.md']:
        shutil.copy2(PROJECT / name, runtime / name)
    for name in ['docs', 'templates', 'previews']:
        shutil.copytree(PROJECT / name, runtime / name, ignore=shutil.ignore_patterns('superpowers', '*.gif'))
    parent = updater = None
    registered = False
    try:
        if mode == 'installed':
            first = setup(runtime, stage, '0.3.1', fixture_id, mutex, group)
            run([first, '/VERYSILENT', '/SUPPRESSMSGBOXES', '/SP-', '/NORESTART', '/DIR=' + str(directory), '/TASKS='])
            registered = True
        else:
            shutil.copytree(runtime, directory, ignore=shutil.ignore_patterns('*.cs'))
        data = directory / 'data'
        data.mkdir(exist_ok=True)
        (data / 'settings.json').write_text('private configuration sentinel', encoding='utf-8')
        (data / 'skins' / 'custom').mkdir(parents=True)
        (data / 'skins/custom/pet.json').write_text('imported pet sentinel', encoding='utf-8')
        (data / 'history').mkdir()
        (data / 'history/keep.history').write_text('private history sentinel', encoding='utf-8')
        old_hash = hashlib.sha256((directory / '桌面伙伴.exe').read_bytes()).hexdigest()
        parent = start([directory / '桌面伙伴.exe'], directory)
        wait_for(lambda: (data / 'parent-started').exists())
        work = data / 'updates' / uuid.uuid4().hex
        work.mkdir(parents=True)
        if blocked_receipts:
            (data / 'update-result.json').mkdir()
            (work / 'result.json').mkdir()
        compile_parent(exe, mutex, False)
        compile_worker(worker, fixture_id if mode == 'installed' else None)
        (runtime / 'README.md').write_text('updated readme', encoding='utf-8')
        if mode=='installed' and invalid_package:
            compile_parent(exe, mutex, True)
        from tools.runtime_package import collect_runtime_files,stage_runtime
        target_runtime=stage/'target-runtime'
        stage_runtime(collect_runtime_files(PROJECT,runtime),target_runtime)
        if mode == 'installed':
            built = setup(target_runtime, stage, VERSION, fixture_id, mutex, group)
            package = work / (('DeskPet-Setup-' + VERSION + '.exe') if '--legacy-installer-name' in sys.argv else built.name)
            shutil.copy2(built, package)
        else:
            package = work / ('DeskPet-Windows-' + VERSION + '.zip')
            with ZipFile(package, 'w', ZIP_DEFLATED) as bundle:
                for file in target_runtime.rglob('*'):
                    if file.is_file() and file.suffix != '.cs':
                        name = 'DafeiyuDeskPet/' + file.relative_to(target_runtime).as_posix()
                        if invalid_package and file.name == '桌面伙伴.exe':
                            bundle.writestr(name, b'invalid executable fixture')
                        else:
                            bundle.write(file, name)
        job = {'InstallationDirectory': str(directory), 'WorkDirectory': str(work), 'PackagePath': str(package),
            'Mode': mode, 'InstalledVersion': OLD_VERSION, 'TargetVersion': VERSION,
            'Size': package.stat().st_size, 'Digest': hashlib.sha256(package.read_bytes()).hexdigest(),
            'AssetUrl': 'https://github.com/Eason4869/deskpet/releases/download/v' + VERSION + '/' + package.name,
            'ParentPid': parent.pid, 'ParentStartedUtcTicks': ticks(parent.pid)}
        if not LEGACY_WORKER:
            job.update(ProtocolVersion=2, InstalledAssemblyVersion=numeric(OLD_VERSION), TargetAssemblyVersion=numeric(VERSION),
                       InstalledBuildId=OLD_VERSION+'+'+COMMIT, TargetBuildId=VERSION+'+'+COMMIT)
        path = work / 'job.json'
        path.write_text(json.dumps(job), encoding='utf-8')
        shutil.copy2(directory / 'DeskPet.Update.exe', work / 'DeskPet.Update.exe')
        shutil.copy2(directory / 'DeskPet.Update.exe.config', work / 'DeskPet.Update.exe.config')
        updater = start([work / 'DeskPet.Update.exe', path], work)
        wait_for(lambda: (work / 'ready').exists() or updater.poll() is not None)
        check((work / 'ready').exists() and updater.poll() is None, mode + ': real helper validates and acknowledges handoff')
        time.sleep(.2)
        check(parent.poll() is None and hashlib.sha256((directory / '桌面伙伴.exe').read_bytes()).hexdigest() == old_hash,
              mode + ': helper waits for the old process without replacing a running EXE')
        if abandon:
            (work / 'abort').write_text('aborted handoff', encoding='ascii')
            wait_for(lambda: updater.poll() is not None, 3)
            check(updater.returncode != 0 and parent.poll() is None and
                  hashlib.sha256((directory / '桌面伙伴.exe').read_bytes()).hexdigest() == old_hash,
                  'abandoned handoff cannot apply later when the app normally exits')
            return
        (data / 'exit-parent').write_text('exit', encoding='ascii')
        parent.wait(timeout=10)
        code = updater.wait(timeout=90)
        check((code != 0) if invalid_package else (code == 0), mode + ': real update helper reports the correct result')
        wait_for(lambda: (data / 'restarted').exists())
        check((data / 'restarted').read_text() == ('old' if invalid_package else VERSION),
              mode + (': restarts the old executable after rejecting a corrupt package' if invalid_package else ': automatically restarts the updated executable'))
        check((data / 'settings.json').read_text() == 'private configuration sentinel' and
              (data / 'skins/custom/pet.json').read_text() == 'imported pet sentinel' and
              (data / 'history/keep.history').read_text() == 'private history sentinel', mode + ': preserves settings, history and imported skins')
        if blocked_receipts:
            check((data / 'update-result.json').is_dir() and (work / 'result.json').is_dir(), 'failed receipt writes cannot prevent restart')
        else:
            result = json.loads((data / 'update-result.json').read_text(encoding='utf-8'))
            check(result['Success'] == (not invalid_package) and result['Version'] == VERSION, mode + ': restart receives the matching update receipt')
        if invalid_package:
            check(hashlib.sha256((directory/'桌面伙伴.exe').read_bytes()).hexdigest()==old_hash, mode+': rejected update restores the original executable')
            if mode=='installed':
                with winreg.OpenKey(winreg.HKEY_CURRENT_USER, 'Software\\Microsoft\\Windows\\CurrentVersion\\Uninstall\\{'+fixture_id+'}_is1') as key:
                    check(winreg.QueryValueEx(key,'DisplayVersion')[0]=='0.3.1','failed installer restores the original uninstall metadata')
    finally:
        if parent is not None and parent.poll() is None:
            (directory / 'data/exit-parent').write_text('exit', encoding='ascii')
            parent.wait(timeout=10)
        if updater is not None and updater.poll() is None:
            updater.wait(timeout=130)
        if registered:
            run([directory / 'unins000.exe', '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART'])
            check((directory / 'data/settings.json').exists(), 'isolated uninstall preserves user-data fixture')

def clean_install(runtime):
    stage=ROOT/'clean';stage.mkdir();directory=stage/'中文 clean install'
    fixture_id=str(uuid.uuid4()).upper()
    installer=setup(runtime,stage,VERSION,fixture_id,'Local\\DeskPet.CleanFixture.'+uuid.uuid4().hex,'DeskPet Clean Fixture '+uuid.uuid4().hex)
    try:
        run([installer,'/VERYSILENT','/SUPPRESSMSGBOXES','/SP-','/NORESTART','/DIR='+str(directory),'/TASKS='])
        from tools.runtime_package import collect_runtime_files
        expected={item['destination'] for item in collect_runtime_files(PROJECT,runtime)}
        actual={p.relative_to(directory).as_posix() for p in directory.rglob('*') if p.is_file() and not re.fullmatch(r'unins[0-9]+\.(exe|dat)',p.name)}
        check(actual==expected,'clean installation matches the portable runtime file set exactly ('+str(len(actual))+' files)')
        check(all((directory/name).read_bytes()==(runtime/name).read_bytes() for name in expected),'clean installation preserves all staged bytes')
    finally:
        uninstaller=directory/'unins000.exe'
        if uninstaller.is_file():run([uninstaller,'/VERYSILENT','/SUPPRESSMSGBOXES','/NORESTART'])

if CLEAN_RUNTIME:
    clean_install(CLEAN_RUNTIME)
elif LEGACY_WORKER:
    scenario('portable')
elif '--installed-only' in sys.argv:
    if not INNO.is_file():
        raise AssertionError('real Inno compiler is required for the installed lifecycle fixture')
    scenario('installed')
    scenario('installed', invalid_package=True)
elif '--receipts-only' in sys.argv:
    scenario('portable', blocked_receipts=True)
    scenario('portable', blocked_receipts=True, invalid_package=True)
else:
    scenario('portable')
    scenario('portable', abandon=True)
    scenario('portable', blocked_receipts=True)
    scenario('portable', blocked_receipts=True, invalid_package=True)
    if not INNO.is_file():
        raise AssertionError('real Inno compiler is required for the installed lifecycle fixture')
    scenario('installed')
    scenario('installed', invalid_package=True)
(ROOT / 'result.json').write_text(json.dumps({'passed': passed, 'version': VERSION}), encoding='utf-8')
print('Update lifecycle smoke: %d passed' % passed, flush=True)
