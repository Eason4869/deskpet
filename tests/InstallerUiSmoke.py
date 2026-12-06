"""Compile and drive the actual installer in a unique, owned native fixture.

The production script is copied with unique AppId, mutex, Run key and shortcut
paths. These substitutions live only here; no fixture define enters release code.
All setup windows run on an inactive Windows desktop, never the user's desktop.
"""
from pathlib import Path
import argparse
import ctypes
from ctypes import wintypes as W
import json
import hashlib
import os
import re
import shutil
import stat
import subprocess
import time
import uuid
import winreg
import zipfile
from WindowsShortcut import Shortcut, create_shortcut

parser=argparse.ArgumentParser()
parser.add_argument('--compiler',type=Path,default=Path(os.environ.get('DESKPET_TEST_INNO','work/tools/inno/ISCC.exe')))
parser.add_argument('--mutate-hidden-dir',action='store_true',help='Mutation check: restore the old reinstall path-hiding bug in the owned copy only.')
parser.add_argument('--mutate-no-previous-dir',action='store_true',help='Mutation check: stop reusing the previous directory in the owned copy only.')
parser.add_argument('--mutate-unready-finish',action='store_true',help='Mutation check: remove only the unready Finish-entry guard in the owned copy.')
parser.add_argument('--finish-regressions-only',action='store_true',help='Run the focused completion state/ownership regressions only.')
parser.add_argument('--progress-animation-only',action='store_true',help='Check the progress ring and portrait animation during native extraction.')
parser.add_argument('--uninstall-ui-only',action='store_true',help='Check native uninstall progress, completion and optional data removal.')
parser.add_argument('--running-app-only',action='store_true',help='Check the installer prompt for an existing running DeskPet instance.')
parser.add_argument('--downloads-only',action='store_true',help='Check the installer download choices and progress page with an owned fixture.')
args=parser.parse_args()
PROJECT=Path(__file__).resolve().parents[1]
ROOT=PROJECT/'work'/('installer-ui-'+uuid.uuid4().hex)
ROOT.mkdir(parents=True)
IDENTITY=str(uuid.uuid4()).upper()
RUN_KEY='Software\\DeskPet.Tests\\InstallerUi\\'+IDENTITY
APP_KEY='Software\\Microsoft\\Windows\\CurrentVersion\\Uninstall\\{'+IDENTITY+'}_is1'
DESKTOP=ROOT/'desktop';DESKTOP.mkdir()
FINISH_READY=ROOT/'finish-options-ready'
FINISH_ENTERED=ROOT/'finish-unready-entry'
FINISH_GATE_TEXT='Owned finish readiness gate'
PROGRESS_FEEDBACK_ARMED=ROOT/'progress-feedback-armed'
PROGRESS_GATE_TEXT='Owned progress feedback gate'
finish_gate_observed=False
SHORTCUT=DESKTOP/'桌面伙伴.lnk'
INSTALL=ROOT/'中文 install'
DEFAULT_INSTALL=ROOT/'default install'
GUARD_PROBE=PROJECT/'work'/('installer-guard-probe-'+uuid.uuid4().hex)
user=ctypes.WinDLL('user32',use_last_error=True)
user.SetProcessDPIAware()
user.CreateDesktopW.argtypes=[W.LPCWSTR,ctypes.c_void_p,ctypes.c_void_p,W.DWORD,W.DWORD,ctypes.c_void_p]
user.CreateDesktopW.restype=ctypes.c_void_p
desktop_name='DeskPet-InstallerUi-'+uuid.uuid4().hex
desktop=user.CreateDesktopW(desktop_name,None,None,0,0x10000000,None)
assert desktop,ctypes.WinError(ctypes.get_last_error())
user.SetThreadDesktop.argtypes=[ctypes.c_void_p]
assert user.SetThreadDesktop(desktop),ctypes.WinError(ctypes.get_last_error())
ENUM=ctypes.WINFUNCTYPE(W.BOOL,W.HWND,W.LPARAM)
user.EnumDesktopWindows.argtypes=[ctypes.c_void_p,ENUM,W.LPARAM]
user.EnumWindows.argtypes=[ENUM,W.LPARAM]
user.EnumChildWindows.argtypes=[W.HWND,ENUM,W.LPARAM]
user.SendMessageW.argtypes=[W.HWND,W.UINT,W.WPARAM,W.LPARAM]
user.SendMessageW.restype=W.LPARAM
user.PostMessageW.argtypes=[W.HWND,W.UINT,W.WPARAM,W.LPARAM]
user.GetWindowTextW.argtypes=[W.HWND,W.LPWSTR,ctypes.c_int]
user.GetClassNameW.argtypes=[W.HWND,W.LPWSTR,ctypes.c_int]
user.GetWindowThreadProcessId.argtypes=[W.HWND,ctypes.POINTER(W.DWORD)]
user.GetWindowThreadProcessId.restype=W.DWORD
user.IsWindowVisible.argtypes=[W.HWND]
user.IsWindowEnabled.argtypes=[W.HWND]
user.GetDlgCtrlID.argtypes=[W.HWND]
user.IsWindow.argtypes=[W.HWND]
passed=0
processes=[]
kernel=ctypes.WinDLL('kernel32',use_last_error=True)

class StartupInfo(ctypes.Structure):
    _fields_=[('cb',W.DWORD),('reserved',W.LPWSTR),('desktop',W.LPWSTR),('title',W.LPWSTR),
        ('x',W.DWORD),('y',W.DWORD),('xsize',W.DWORD),('ysize',W.DWORD),('xchars',W.DWORD),('ychars',W.DWORD),
        ('fill',W.DWORD),('flags',W.DWORD),('show',W.WORD),('reserved_size',W.WORD),('reserved2',ctypes.c_void_p),
        ('stdin',W.HANDLE),('stdout',W.HANDLE),('stderr',W.HANDLE)]

class ProcessInfo(ctypes.Structure):
    _fields_=[('process',W.HANDLE),('thread',W.HANDLE),('pid',W.DWORD),('tid',W.DWORD)]

class JobBasicLimits(ctypes.Structure):
    _fields_=[('process_time',ctypes.c_longlong),('job_time',ctypes.c_longlong),
        ('flags',W.DWORD),('minimum_working_set',ctypes.c_size_t),('maximum_working_set',ctypes.c_size_t),
        ('active_process_limit',W.DWORD),('affinity',ctypes.c_size_t),('priority',W.DWORD),('scheduling',W.DWORD)]

class JobLimits(ctypes.Structure):
    _fields_=[('basic',JobBasicLimits),('io_counters',ctypes.c_ulonglong*6),
        ('process_memory',ctypes.c_size_t),('job_memory',ctypes.c_size_t),
        ('peak_process_memory',ctypes.c_size_t),('peak_job_memory',ctypes.c_size_t)]

class JobAccounting(ctypes.Structure):
    _fields_=[('times',ctypes.c_longlong*4),('page_faults',W.DWORD),('total_processes',W.DWORD),
        ('active_processes',W.DWORD),('terminated_processes',W.DWORD)]

kernel.CreateProcessW.argtypes=[W.LPCWSTR,W.LPWSTR,ctypes.c_void_p,ctypes.c_void_p,W.BOOL,W.DWORD,ctypes.c_void_p,W.LPCWSTR,ctypes.POINTER(StartupInfo),ctypes.POINTER(ProcessInfo)]
kernel.WaitForSingleObject.argtypes=[W.HANDLE,W.DWORD]
kernel.OpenProcess.argtypes=[W.DWORD,W.BOOL,W.DWORD]
kernel.OpenProcess.restype=W.HANDLE
kernel.GetExitCodeProcess.argtypes=[W.HANDLE,ctypes.POINTER(W.DWORD)]
kernel.TerminateProcess.argtypes=[W.HANDLE,W.UINT]
kernel.CloseHandle.argtypes=[W.HANDLE]
kernel.CreateJobObjectW.argtypes=[ctypes.c_void_p,W.LPCWSTR]
kernel.CreateJobObjectW.restype=W.HANDLE
kernel.SetInformationJobObject.argtypes=[W.HANDLE,ctypes.c_int,ctypes.c_void_p,W.DWORD]
kernel.QueryInformationJobObject.argtypes=[W.HANDLE,ctypes.c_int,ctypes.c_void_p,W.DWORD,ctypes.c_void_p]
kernel.AssignProcessToJobObject.argtypes=[W.HANDLE,W.HANDLE]
kernel.ResumeThread.argtypes=[W.HANDLE]
kernel.ResumeThread.restype=W.DWORD

class FixtureJob:
    def __init__(self):
        self.handle=kernel.CreateJobObjectW(None,None)
        if not self.handle:raise ctypes.WinError(ctypes.get_last_error())
        limits=JobLimits()
        limits.basic.flags=0x2000  # JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE
        if not kernel.SetInformationJobObject(self.handle,9,ctypes.byref(limits),ctypes.sizeof(limits)):
            error=ctypes.WinError(ctypes.get_last_error())
            self.close()
            raise error

    def close(self):
        if self.handle:
            kernel.CloseHandle(self.handle)
            self.handle=None

    def is_idle(self):
        accounting=JobAccounting()
        if not kernel.QueryInformationJobObject(self.handle,1,ctypes.byref(accounting),ctypes.sizeof(accounting),None):
            raise ctypes.WinError(ctypes.get_last_error())
        return accounting.active_processes==0

class NativeProcess:
    def __init__(self,info):self.info=info;self.pid=info.pid
    def poll(self):
        code=W.DWORD();kernel.GetExitCodeProcess(self.info.process,ctypes.byref(code))
        return None if code.value==259 else code.value
    def wait(self,timeout=30):
        if kernel.WaitForSingleObject(self.info.process,int(timeout*1000))!=0:raise TimeoutError('native installer timeout')
        return self.poll()

def check(condition,label):
    global passed
    assert condition,label
    passed+=1;print('PASS '+label,flush=True)

def wait(predicate,label,seconds=30):
    end=time.monotonic()+seconds
    while time.monotonic()<end:
        result=predicate()
        if result:return result
        time.sleep(.04)
    raise AssertionError('timeout: '+label+' windows='+repr([(classname(w),text(w)) for w in windows()])+' processes='+repr([p.poll() for p in processes]))

def text(hwnd):
    buf=ctypes.create_unicode_buffer(2048);user.SendMessageW(hwnd,0xD,len(buf),ctypes.cast(buf,ctypes.c_void_p).value);return buf.value

def classname(hwnd):
    buf=ctypes.create_unicode_buffer(256);user.GetClassNameW(hwnd,buf,len(buf));return buf.value

def windows():
    result=[]
    @ENUM
    def collect(hwnd,unused):
        result.append(hwnd)
        return True
    user.EnumWindows(collect,0)
    return result

def controls(hwnd):
    result=[]
    @ENUM
    def collect(child,unused):
        if user.IsWindowVisible(child):result.append(child)
        return True
    user.EnumChildWindows(hwnd,collect,0)
    return result

def find(hwnd,caption):
    return next((c for c in controls(hwnd) if text(c).replace('&','').strip()==caption),None)

def click(hwnd):
    assert hwnd,'missing native button'
    if classname(hwnd)=='TNewCheckBox':
        user.GetClientRect.argtypes=[W.HWND,ctypes.POINTER(W.RECT)]
        rect=W.RECT();assert user.GetClientRect(hwnd,ctypes.byref(rect))
        at=5|((rect.bottom//2)<<16)
        user.SendMessageW(hwnd,0x201,1,at)
        user.SendMessageW(hwnd,0x202,0,at)
        return
    user.PostMessageW(hwnd,0x201,1,5|(5<<16))
    user.PostMessageW(hwnd,0x202,0,5|(5<<16))

def set_text(hwnd,value):
    buffer=ctypes.create_unicode_buffer(value)
    user.SendMessageW(hwnd,0xC,0,ctypes.cast(buffer,ctypes.c_void_p).value)

def keyboard_space(hwnd):
    user.AttachThreadInput.argtypes=[W.DWORD,W.DWORD,W.BOOL]
    user.SetFocus.argtypes=[W.HWND];user.SetFocus.restype=W.HWND
    owner=user.GetWindowThreadProcessId(hwnd,None);caller=kernel.GetCurrentThreadId()
    assert user.AttachThreadInput(caller,owner,True)
    try:
        user.SetFocus(hwnd)
        user.PostMessageW(hwnd,0x100,0x20,0);user.PostMessageW(hwnd,0x101,0x20,0)
        time.sleep(.15)
    finally:user.AttachThreadInput(caller,owner,False)

def check_finish_checkbox_hit_targets(w):
    user.GetWindowLongW.argtypes=[W.HWND,ctypes.c_int];user.GetWindowLongW.restype=ctypes.c_long
    user.GetClientRect.argtypes=[W.HWND,ctypes.POINTER(W.RECT)]
    for caption in ('创建桌面快捷方式','开机时启动桌面伙伴'):
        box=find(w,caption)
        assert box and classname(box)=='TNewCheckBox' and user.IsWindowEnabled(box),caption
        check((user.GetWindowLongW(box,-16)&0x10000)!=0,caption+' retains a keyboard tab stop and native caption')
        rect=W.RECT();assert user.GetClientRect(box,ctypes.byref(rect))
        middle=rect.bottom//2

        def checked():return user.SendMessageW(box,0xF0,0,0)  # BM_GETCHECK

        def mouse(left,right):
            user.SendMessageW(box,0x201,1,left[0]|(left[1]<<16))
            user.SendMessageW(box,0x202,0,right[0]|(right[1]<<16))

        initial=checked()
        for edge in ((middle*3,middle),(rect.right-6,middle),(5,1)):
            mouse(edge,edge)
            check(checked()==initial,caption+' ignores clicks outside the square at '+str(edge))
        mouse((5,middle),(middle*3,middle))
        check(checked()==initial,caption+' ignores a press dragged from the square onto its caption')
        mouse((5,middle),(5,middle))
        check(checked()==1-initial,caption+' still toggles on the visible square')
        keyboard_space(box)
        check(checked()==initial,caption+' still toggles with Space and restores its initial setting')
    snapshot(w,'finish-checkbox-hit-targets')

def focused_control(w):
    class GuiThreadInfo(ctypes.Structure):
        _fields_=[('size',W.DWORD),('flags',W.DWORD),('active',W.HWND),('focus',W.HWND),
          ('capture',W.HWND),('menu_owner',W.HWND),('move_size',W.HWND),('caret',W.HWND),('caret_bounds',W.RECT)]
    user.GetGUIThreadInfo.argtypes=[W.DWORD,ctypes.POINTER(GuiThreadInfo)]
    info=GuiThreadInfo();info.size=ctypes.sizeof(info)
    assert user.GetGUIThreadInfo(user.GetWindowThreadProcessId(w,None),ctypes.byref(info)),ctypes.WinError(ctypes.get_last_error())
    return info.focus

def start(command,*,allow_reuse_previous=False,guard_probe=False):
    executable=Path(command[0]).resolve()
    assert executable.is_relative_to(ROOT.resolve()),'refusing to execute a fixture program outside its owned root'
    if executable.name in ('installer.exe','legacy-installer.exe'):
        targets=[str(value)[5:] for value in command[1:] if str(value).upper().startswith('/DIR=')]
        if guard_probe:
            assert len(targets)==1 and Path(targets[0]).resolve()==GUARD_PROBE.resolve() and not GUARD_PROBE.exists()
            assert GUARD_PROBE.resolve().parent==(PROJECT/'work').resolve(),'negative guard probe must remain inside repository work'
        elif allow_reuse_previous:
            assert not targets,'reuse-previous fixture must not override /DIR'
            with winreg.OpenKey(winreg.HKEY_CURRENT_USER,APP_KEY) as key:
                previous=winreg.QueryValueEx(key,'Inno Setup: App Path')[0]
            assert Path(previous).resolve()==INSTALL.resolve() and (INSTALL/'桌面伙伴.exe').is_file(),'no-/DIR mode requires the exact existing owned fixture registration'
        else:
            assert len(targets)==1 and Path(targets[0]).resolve().is_relative_to(ROOT.resolve()),'every ordinary installer launch requires one explicit owned /DIR'
    si=StartupInfo();si.cb=ctypes.sizeof(si);si.desktop=desktop_name
    info=ProcessInfo();line=ctypes.create_unicode_buffer(subprocess.list2cmdline(list(map(str,command))))
    # Inno extracts and launches the UI from a temporary executable. Attach its
    # launcher before it can create children, including workers that outlive it.
    if not kernel.CreateProcessW(None,line,None,None,False,4,None,str(ROOT),ctypes.byref(si),ctypes.byref(info)):
        raise ctypes.WinError(ctypes.get_last_error())  # CREATE_SUSPENDED
    try:
        if not kernel.AssignProcessToJobObject(fixture_job.handle,info.process) or kernel.ResumeThread(info.thread)==0xffffffff:
            raise ctypes.WinError(ctypes.get_last_error())
    except Exception:
        kernel.TerminateProcess(info.process,1)
        kernel.WaitForSingleObject(info.process,5000)
        kernel.CloseHandle(info.process)
        raise
    finally:
        kernel.CloseHandle(info.thread)
    p=NativeProcess(info)
    processes.append(p);return p

def setup(*flags,allow_reuse_previous=False):
    FINISH_READY.unlink(missing_ok=True)
    directory=[] if allow_reuse_previous or any(str(flag).upper().startswith('/DIR=') for flag in flags) else ['/DIR='+str(INSTALL)]
    return start([ROOT/'installer.exe','/SP-','/NORESTART',*directory,'/LOG='+str(ROOT/('setup-'+str(len(processes))+'.log')),'/GROUP=DeskPetFixture-'+IDENTITY,*flags],allow_reuse_previous=allow_reuse_previous)

def wizard():
    return next((w for w in windows() if classname(w)=='TWizardForm'),None)

def path_page():
    # BorderStyle changes recreate the early wizard HWND during initialization.
    # Acquire the ready window, never retain that transient pre-layout handle.
    def ready():
        w=wizard()
        return w if w and find(w,'恢复默认') else None
    try:w=wait(ready,'always-visible editable directory page')
    except Exception:
        w=wizard()
        if w:snapshot(w,'failed-page');print('CONTROLS',[(classname(c),text(c)) for c in controls(w)],flush=True)
        raise
    return w

def check_fixture_process_cleanup():
    global fixture_job
    launcher=setup()
    wizard_window=path_page()
    worker_id=W.DWORD()
    user.GetWindowThreadProcessId(wizard_window,ctypes.byref(worker_id))
    check(worker_id.value not in (0,launcher.pid),'native wizard is an Inno launcher child')
    worker=kernel.OpenProcess(0x00100000,False,worker_id.value)  # SYNCHRONIZE
    if not worker:raise ctypes.WinError(ctypes.get_last_error())
    try:
        fixture_job.close()
        check(kernel.WaitForSingleObject(worker,10000)==0,'closing the fixture job ends the extracted wizard')
        launcher.wait(timeout=10)
        check(not INSTALL.exists(),'interrupted fixture leaves the installation path untouched')
    finally:
        kernel.CloseHandle(worker)
    fixture_job=FixtureJob()

def check_running_app_startup():
    executable=INSTALL/'桌面伙伴.exe'
    marker=INSTALL/'graceful-exit.txt'
    check(setup('/VERYSILENT','/SUPPRESSMSGBOXES').wait(timeout=90)==0,'startup fixture establishes the exact registered installation')
    original=executable.read_bytes()

    def startup_prompt(caption):
        def locate():
            return next((button for window in windows() if user.IsWindowVisible(window)
                         for button in [find(window,caption)] if button),None)
        return wait(locate,'setup startup button '+caption)

    def hold(path):
        app=start([path,'--hold-for-upgrade'])
        window=wait(lambda:next((w for w in windows() if user.IsWindowVisible(w) and text(w)=='DeskPet upgrade fixture'),None),
                    'running fixture with the installed app mutex')
        return app,window

    app,_=hold(executable)
    silent=setup('/VERYSILENT','/SUPPRESSMSGBOXES')
    check(silent.wait()!=0 and app.poll() is None and not marker.exists(),
          'an unattended attempt leaves the running installation intact')

    pending=setup()
    startup_prompt('退出并继续')
    click(startup_prompt('取消'))
    check(pending.wait()!=0 and app.poll() is None and not marker.exists() and executable.read_bytes()==original,
          'cancel leaves the running registered instance and installed file intact')

    pending=setup()
    confirm=startup_prompt('退出并继续')
    user.GetAncestor.argtypes=[W.HWND,W.UINT]
    user.GetAncestor.restype=W.HWND
    prompt=user.GetAncestor(confirm,2)  # GA_ROOT
    snapshot(prompt,'running-deskpet-confirm')
    check(app.poll() is None and not marker.exists(),'the new prompt appears before any graceful close request')
    click(confirm)
    w=path_page()
    check(app.wait()==0 and marker.read_text(encoding='utf-8')=='saved' and executable.read_bytes()==original,
          'confirmation saves and closes the registered app before proceeding to the wizard')
    click(find(w,'×'))
    dialog=wait(lambda:next((window for window in windows() if classname(window)=='#32770' and user.IsWindowVisible(window)),None),
                'cancel setup after closing the fixture')
    yes=wait(lambda:next((button for button in controls(dialog) if user.GetDlgCtrlID(button)==6),None),
             'native cancellation confirmation button')
    click(yes)
    check(pending.wait()!=0,'canceling the wizard after confirmation does not overwrite existing files')
    check(executable.read_bytes()==original,'the installed app remains available after setup cancellation')

    foreign=ROOT/'unregistered';foreign.mkdir()
    other=foreign/executable.name;shutil.copy2(executable,other)
    app,window=hold(other)
    pending=setup()
    click(startup_prompt('退出并继续'))
    click(startup_prompt('关闭安装程序'))
    check(pending.wait()!=0 and app.poll() is None and not (foreign/marker.name).exists(),
          'a matching window title and mutex outside the registered path cannot be closed')
    user.PostMessageW(window,0x10,0,0)
    check(app.wait()==0,'the fixture closes its own unrelated process')
    uninstaller=registered_uninstaller()
    check(start([uninstaller,'/VERYSILENT','/SUPPRESSMSGBOXES','/NORESTART']).wait(timeout=90)==0,
          'startup fixture removes only its registered installation')
    wait(lambda:not executable.exists(),'startup fixture program removal')
    marker.unlink()
    wait(lambda:not uninstaller.exists(),'startup fixture uninstaller removal')
    if INSTALL.is_dir():INSTALL.rmdir()

def path_edit(w):
    return next(c for c in controls(w) if classname(c)=='TNewPathEdit')

def snapshot(w,name,settle=.2):
    if settle:time.sleep(settle)
    from PIL import Image
    rect=W.RECT();user.GetWindowRect.argtypes=[W.HWND,ctypes.POINTER(W.RECT)];user.GetWindowRect(w,ctypes.byref(rect))
    width,height=rect.right-rect.left,rect.bottom-rect.top
    assert width>0 and height>0,'cannot capture an expired or not-yet-sized native window'
    gdi=ctypes.WinDLL('gdi32');user.GetWindowDC.restype=ctypes.c_void_p;user.GetWindowDC.argtypes=[W.HWND]
    gdi.CreateCompatibleDC.argtypes=[ctypes.c_void_p];gdi.CreateCompatibleDC.restype=ctypes.c_void_p
    gdi.CreateCompatibleBitmap.argtypes=[ctypes.c_void_p,ctypes.c_int,ctypes.c_int];gdi.CreateCompatibleBitmap.restype=ctypes.c_void_p
    gdi.SelectObject.argtypes=[ctypes.c_void_p,ctypes.c_void_p];gdi.SelectObject.restype=ctypes.c_void_p
    dc=user.GetWindowDC(w);mem=gdi.CreateCompatibleDC(dc);bmp=gdi.CreateCompatibleBitmap(dc,width,height);old=gdi.SelectObject(mem,bmp)
    user.PrintWindow.argtypes=[W.HWND,ctypes.c_void_p,W.UINT];user.PrintWindow(w,mem,2)
    class Header(ctypes.Structure):
        _fields_=[('size',W.DWORD),('width',W.LONG),('height',W.LONG),('planes',W.WORD),('bits',W.WORD),('compression',W.DWORD),('image',W.DWORD),('x',W.LONG),('y',W.LONG),('used',W.DWORD),('important',W.DWORD)]
    header=Header(40,width,-height,1,32,0,0,0,0,0,0);data=ctypes.create_string_buffer(width*height*4)
    gdi.GetDIBits.argtypes=[ctypes.c_void_p,ctypes.c_void_p,W.UINT,W.UINT,ctypes.c_void_p,ctypes.c_void_p,W.UINT]
    gdi.GetDIBits(mem,bmp,0,height,data,ctypes.byref(header),0)
    Image.frombuffer('RGB',(width,height),data,'raw','BGRX',0,1).save(ROOT/(name+'.png'))
    gdi.SelectObject(mem,old)
    gdi.DeleteObject.argtypes=[ctypes.c_void_p];gdi.DeleteDC.argtypes=[ctypes.c_void_p];user.ReleaseDC.argtypes=[W.HWND,ctypes.c_void_p]
    gdi.DeleteObject(bmp);gdi.DeleteDC(mem);user.ReleaseDC(w,dc)

def button_snapshot(w,hwnd,name):
    from PIL import Image
    snapshot(w,name,settle=0)
    window,button=W.RECT(),W.RECT()
    user.GetWindowRect(w,ctypes.byref(window))
    user.GetWindowRect(hwnd,ctypes.byref(button))
    with Image.open(ROOT/(name+'.png')) as image:
        return image.crop((button.left-window.left,button.top-window.top,button.right-window.left,button.bottom-window.top))

def button_difference(left,right):
    from PIL import ImageChops, ImageStat
    return sum(ImageStat.Stat(ImageChops.difference(left,right)).mean)

def check_red_close(image,expected,phase,scaling_tolerance=0):
    red=[];light_ink=[]
    for y in range(image.height):
        for x in range(image.width):
            r,g,b=image.getpixel((x,y))
            if max(abs(channel-target) for channel,target in zip((r,g,b),expected))<=scaling_tolerance:
                red.append((x,y))
            if image.width//4<=x<image.width*3//4 and image.height//4<=y<image.height*3//4 and r>=245 and g>=245 and b>=215:
                light_ink.append((x,y))
    check(len(red)*3>image.width*image.height and len(light_ink)>=2,phase+' shows the specified red fill and a white close glyph')
    for ink, surface in zip(zip(*light_ink),zip(*red)):
        check(abs((min(ink)+max(ink))-(min(surface)+max(surface)))<=2,phase+' centers the close glyph on the red fill')

def check_neutral_close(image,phase):
    pixels={color for _,color in image.getcolors(image.width*image.height)}
    check((217,37,54) not in pixels and (185,30,45) not in pixels,phase+' keeps a neutral close button')

def check_button_feedback(w,phase,captions):
    for index,caption in enumerate(captions):
        button=find(w,caption)
        assert button and user.IsWindowEnabled(button),caption
        name=f'{phase}-button-{index}'
        idle=button_snapshot(w,button,name+'-idle')
        if caption=='×': check_neutral_close(idle,phase+' idle')
        user.SendMessageW(button,0x200,0,12|(12<<16))  # WM_MOUSEMOVE
        hovered=button_snapshot(w,button,name+'-hover')
        check(button_difference(idle,hovered)>3,caption+' highlights on hover')
        # Inno's scaled PNG readback can round by two channel values, while the source swatch is checked exactly.
        if caption=='×': check_red_close(hovered,(217,37,54),phase+' hover',scaling_tolerance=2)
        user.SendMessageW(button,0xF3,1,0)  # BM_SETSTATE
        pressed=button_snapshot(w,button,name+'-pressed')
        check(button_difference(hovered,pressed)>3,caption+' shows a distinct pressed surface')
        if caption=='×': check_red_close(pressed,(185,30,45),phase+' press',scaling_tolerance=2)
        user.SendMessageW(button,0xF3,0,0)
        user.SendMessageW(button,0x2A3,0,0)  # WM_MOUSELEAVE
        check(button_difference(idle,button_snapshot(w,button,name+'-leave'))<1,caption+' restores its idle or focus surface on leave')

def run_value():
    try:
        with winreg.OpenKey(winreg.HKEY_CURRENT_USER,RUN_KEY) as key:return winreg.QueryValueEx(key,'DafeiyuDeskPet')[0]
    except FileNotFoundError:return None

def registered_uninstaller():
    with winreg.OpenKey(winreg.HKEY_CURRENT_USER,APP_KEY) as key:
        command=winreg.QueryValueEx(key,'UninstallString')[0]
    path=Path(command.split('"')[1] if command.startswith('"') else command)
    assert path.resolve().parent==INSTALL.resolve() and re.fullmatch(r'unins\d+\.exe',path.name),'uninstaller must belong to the exact owned installation'
    return path


def uninstall_ui():
    data = INSTALL/'data'
    settings = data/'settings.json'
    history = data/'history'/'conversation.json'
    outside = ROOT/'outside-data'
    outside.mkdir()
    sentinel = outside/'do-not-delete.txt'
    sentinel.write_bytes(b'outside the owned app data')
    data_label = '删除应用数据文件'
    user.GetWindowLongW.argtypes=[W.HWND,ctypes.c_int];user.GetWindowLongW.restype=ctypes.c_long

    def check_chrome(w,can_close):
        close=find(w,'关闭')
        check(user.GetWindowLongW(w,-16)&0x00C00000==0 and close and bool(user.IsWindowEnabled(close))==can_close,
              'uninstall uses one branded title bar with the correct close state')
        return close

    def check_close_feedback(w,phase):
        close=find(w,'关闭')
        check_neutral_close(button_snapshot(w,close,phase+'-close-idle'),phase+' idle')
        user.SendMessageW(close,0x200,0,12|(12<<16))  # WM_MOUSEMOVE
        check_red_close(button_snapshot(w,close,phase+'-close-hover'),(217,37,54),phase+' hover')
        user.SendMessageW(close,0x201,1,12|(12<<16))  # WM_LBUTTONDOWN
        check_red_close(button_snapshot(w,close,phase+'-close-pressed'),(185,30,45),phase+' press')
        user.SendMessageW(close,0x1F,0,0)  # WM_CANCELMODE releases without clicking
        user.SendMessageW(close,0x2A3,0,0)  # WM_MOUSELEAVE
        check_neutral_close(button_snapshot(w,close,phase+'-close-leave'),phase+' leave')

    def install():
        p=setup('/VERYSILENT','/SUPPRESSMSGBOXES')
        check(p.wait(timeout=90)==0,'owned test install succeeds')
        history.parent.mkdir(parents=True,exist_ok=True)
        settings.write_bytes(b'{"owned":true}')
        history.write_bytes(b'owned chat history')
        return registered_uninstaller()

    def completion():
        return next((w for w in windows()
                     if user.IsWindowVisible(w) and text(w)=='桌面伙伴 · 卸载完成'
                     and find(w,'完成')), None)

    def confirmation():
        return next((w for w in windows()
                     if user.IsWindowVisible(w) and text(w)=='桌面伙伴 · 确认卸载'
                     and find(w,'取消') and find(w,'确认卸载')), None)

    def show_confirmation():
        w=wait(confirmation,'branded pre-removal uninstall confirmation')
        check((INSTALL/'桌面伙伴.exe').is_file() and settings.is_file() and history.is_file(),
              'native confirmation precedes program and data removal')
        check(focused_control(w)==find(w,'取消'),'native uninstall confirmation focuses Cancel')
        check_chrome(w,True)
        return w

    def show_completion():
        w=wait(completion,'native uninstall completion')
        check(not (INSTALL/'桌面伙伴.exe').exists() and settings.is_file() and history.is_file(),
              'uninstall completion appears after program removal with data still present')
        option=find(w,data_label)
        check(option and user.IsWindowEnabled(option) and user.SendMessageW(option,0xF0,0,0)==0,
              'data removal is available and unchecked by default')
        check_chrome(w,True)
        return w,option

    executable=install()
    flags=[executable,'/SILENT','/NORESTART','/DESKPETUNINSTALLUI']
    program=INSTALL/'桌面伙伴.exe'
    shortcut_bytes=b'owned custom shortcut fixture'
    program_hash=hashlib.sha256(program.read_bytes()).digest()
    startup_value=f'"{program}" --startup'
    SHORTCUT.write_bytes(shortcut_bytes)
    with winreg.CreateKey(winreg.HKEY_CURRENT_USER,RUN_KEY) as key:
        winreg.SetValueEx(key,'DafeiyuDeskPet',0,winreg.REG_SZ,startup_value)
    for action in ('Cancel','Close','Escape'):
        p=start(flags)
        w=show_confirmation()
        if action=='Cancel':
            snapshot(w,'uninstall-confirm')
            check_close_feedback(w,'uninstall-confirm')
            click(find(w,'取消'))
        elif action=='Close':click(find(w,'关闭'))
        else:user.PostMessageW(w,0x100,0x1B,0)  # WM_KEYDOWN / Escape
        p.wait()
        check(not confirmation() and not completion() and executable.is_file() and registered_uninstaller()==executable and
              hashlib.sha256(program.read_bytes()).digest()==program_hash and SHORTCUT.read_bytes()==shortcut_bytes and
              tuple(DESKTOP.iterdir())==(SHORTCUT,) and run_value()==startup_value and
              settings.read_bytes()==b'{"owned":true}' and history.read_bytes()==b'owned chat history',
              action+' at confirmation preserves files, registry registration and startup setting')
    SHORTCUT.unlink()
    with winreg.OpenKey(winreg.HKEY_CURRENT_USER,RUN_KEY,0,winreg.KEY_SET_VALUE) as key:
        winreg.DeleteValue(key,'DafeiyuDeskPet')

    p=start([*flags,'/LOG='+str(ROOT/'uninstall-ui-keep.log')])
    click(find(show_confirmation(),'确认卸载'))
    def active_progress():
        for w in windows():
            if user.IsWindowVisible(w) and text(w)=='桌面伙伴 · 正在卸载':
                if any(re.fullmatch(r'[1-9]\d?%',text(c)) for c in controls(w)):
                    return w
        return None
    progress=wait(active_progress,'native uninstall reports intermediate progress')
    disabled_close=check_chrome(progress,False)
    user.SendMessageW(disabled_close,0x200,0,12|(12<<16))  # WM_MOUSEMOVE
    check_neutral_close(button_snapshot(progress,disabled_close,'uninstall-progress-close-disabled'),'uninstall progress')
    snapshot(progress,'uninstall-progress',settle=0)
    w,_=show_completion()
    snapshot(w,'uninstall-complete')
    check_close_feedback(w,'uninstall-completion')
    click(find(w,'完成'))
    wait(lambda:not user.IsWindow(w),'close completion after keeping data')
    check(p.wait()==0 and settings.read_bytes()==b'{"owned":true}' and history.read_bytes()==b'owned chat history',
          'normal Finish preserves all data when the option is unchecked')

    executable=install()
    with winreg.OpenKey(winreg.HKEY_CURRENT_USER,APP_KEY) as key:
        command=winreg.QueryValueEx(key,'UninstallString')[0]
        quiet=winreg.QueryValueEx(key,'QuietUninstallString')[0]
    check(command == f'"{executable}" /SILENT /DESKPETUNINSTALLUI /DESKPETUNINSTALLCONFIRM',
          'Windows Settings runs the same uninstall wizard')
    quiet_flags=quiet.split('"',2)[2].upper().split()
    check(quiet_flags in [['/SILENT'],['/VERYSILENT']],
          'Windows silent uninstall keeps its unattended command')
    shell_flags=command.split('"',2)[2].split()
    p=start([executable,*shell_flags,'/NORESTART','/LOG='+str(ROOT/'uninstall-ui-delete.log')])
    confirm=show_confirmation()
    check(not any(classname(window)=='#32770' and user.IsWindowVisible(window) for window in windows()),
          'Windows Settings displays one branded confirmation')
    click(find(confirm,'确认卸载'))
    w,option=show_completion()
    click(option)
    wait(lambda:user.SendMessageW(option,0xF0,0,0)==1,'data removal checkbox is selected')
    check(data.is_dir(),'selecting the checkbox does not immediately remove data')
    junction=data/'outside-link'
    assert junction.parent.resolve()==data.resolve() and outside.resolve().parent==ROOT.resolve()
    subprocess.run(['cmd.exe','/d','/c','mklink','/J',str(junction),str(outside)],
                   check=True,capture_output=True,creationflags=subprocess.CREATE_NO_WINDOW)
    assert junction.lstat().st_reparse_tag==stat.IO_REPARSE_TAG_MOUNT_POINT, 'the owned data contains an actual NTFS junction'
    snapshot(w,'uninstall-complete-selected')
    with history.open('rb') as locked:
        click(find(w,'完成'))
        wait(lambda:find(w,'部分数据未能删除。请关闭占用文件的程序后重试。'),'cleanup failure is displayed')
        check(user.IsWindow(w) and not settings.exists() and history.is_file() and locked.read()==b'owned chat history',
              'failed cleanup keeps the completion page open so remaining files can be retried')
    click(find(w,'完成'))
    wait(lambda:not user.IsWindow(w),'close completion after deleting data')
    check(p.wait()==0 and not data.exists() and sentinel.read_bytes()==b'outside the owned app data',
          'checked Finish removes the entire owned data tree without following its junction')
    check(not any(classname(window)=='#32770' and user.IsWindowVisible(window) for window in windows()),
          'normal completion displays no second native success dialog')

    executable=install()
    p=start([executable,'/SILENT','/NORESTART','/DESKPETUNINSTALLUI'])
    click(find(show_confirmation(),'确认卸载'))
    w,option=show_completion()
    click(option)
    wait(lambda:user.SendMessageW(option,0xF0,0,0)==1,'selection before closing')
    click(find(w,'关闭'))
    wait(lambda:not user.IsWindow(w),'close completion using the window close action')
    check(p.wait()==0 and settings.is_file() and history.is_file(),
          'window close preserves data even if the checkbox was selected')

    executable=install()
    p=start([executable,*quiet_flags,'/NORESTART'])
    check(p.wait()==0,'registered quiet uninstall returns without waiting for the wizard')
    wait(lambda:not executable.exists(),'quiet removal self-terminates')
    check(not confirmation() and not completion() and settings.is_file() and history.is_file(),
          'registered quiet uninstall preserves data without confirmation or completion pages')

    executable=install()
    p=start([executable,'/VERYSILENT','/SUPPRESSMSGBOXES','/NORESTART','/DESKPETUNINSTALLUI'])
    check(p.wait()==0,'unattended uninstall returns without waiting for the wizard')
    wait(lambda:not executable.exists(),'unattended removal self-terminates')
    check(not completion() and settings.is_file() and history.is_file(),
          'unattended uninstall never displays a cleanup choice or deletes data')

def finish_page(w):
    action=find(w,'完成并启动');later=find(w,'完成，稍后启动')
    return action if action and later and user.IsWindowEnabled(action) and user.IsWindowEnabled(later) else None

def download_options():
    from PIL import Image

    choices = ROOT/'download-choices'
    mode = ROOT/'download-mode'
    p = setup()
    w = path_page()
    companions = find(w, '下载全量角色包')
    copilot = find(w, '安装运行依赖')
    check(all(box and user.SendMessageW(box, 0xF0, 0, 0) == 1 for box in (companions, copilot)),
          'native installer shows both download options checked by default')
    snapshot(w, 'download-options')
    mode.write_text('skip', encoding='ascii')
    click(find(w, '开始安装'))
    button = wait(lambda: find(w, '跳过剩余下载'), 'download assistant on the installing page')
    wait(choices.is_file, 'owned helper receives the selected options')
    check(choices.read_text(encoding='ascii') == '1 1', 'both selections reach the helper')
    spinners, checkmarks = [], []
    for name in ('download-assistant', 'download-status-1', 'download-status-2'):
        snapshot(w, name)
        with Image.open(ROOT/(name+'.png')) as image:
            sx, sy = image.width/1000, image.height/636
            for top, frames in ((264, spinners), (334, checkmarks)):
                frames.append(image.crop((round(400*sx), round(top*sy),
                                          round(419*sx), round((top+19)*sy))))
    check(any(button_difference(spinners[0], frame) > 1 for frame in spinners[1:]),
          'the optional pack row shows an animated installation spinner')
    check(any(red < 130 and green > red + 35 and green > blue + 10
              for _, (red, green, blue) in checkmarks[0].getcolors(4096)) and
          all(button_difference(checkmarks[0], frame) == 0 for frame in checkmarks[1:]),
          'the installed Copilot row reuses the static green installation checkmark')
    click(button)
    wait((ROOT/'download-skip-received').is_file, 'helper sees the skip signal')
    wait(lambda: finish_page(w), 'skip remaining downloads returns to completion')
    snapshot(w, 'download-skipped')
    click(find(w, '完成，稍后启动'))
    check(p.wait(timeout=20) == 0, 'skipping optional downloads leaves the main install successful')
    mode.unlink()
    for companions_selected, copilot_selected in ((True, False), (False, True), (False, False)):
        choices.unlink(missing_ok=True)
        p = setup()
        w = path_page()
        for selected, caption in ((companions_selected,'下载全量角色包'), (copilot_selected,'安装运行依赖')):
            if not selected:
                click(find(w, caption))
        complete_install(w)
        expected = f'{int(companions_selected)} {int(copilot_selected)}'
        check(choices.read_text(encoding='ascii') == expected if companions_selected or copilot_selected else not choices.exists(),
              f'installer executes exactly the selected downloads ({expected})')
        click(find(w, '完成，稍后启动'))
        check(p.wait(timeout=20) == 0, 'finishes after processing the selected optional downloads')
    choices.unlink(missing_ok=True)
    p = setup('/VERYSILENT','/SUPPRESSMSGBOXES')
    check(p.wait(timeout=60) == 0 and not choices.exists(), 'silent update skips the download assistant')

def completion_state(w,name):
    rows=[dict(hwnd=int(c),control_id=user.GetDlgCtrlID(c),kind=classname(c),caption=text(c),enabled=bool(user.IsWindowEnabled(c)),checked=int(user.SendMessageW(c,0xF0,0,0))) for c in controls(w)] if w else []
    data=dict(root=str(ROOT),app_id=IDENTITY,options_loaded=FINISH_READY.exists(),shortcut_exists=SHORTCUT.exists(),startup=run_value(),controls=rows)
    (ROOT/(name+'.json')).write_text(json.dumps(data,ensure_ascii=False,indent=2),encoding='utf-8')
    if w:snapshot(w,name)
    return data

def observe_finish_gate(w):
    global finish_gate_observed
    if finish_gate_observed:return
    dialog=next((d for d in windows() if classname(d)=='#32770' and any(FINISH_GATE_TEXT in text(c) for c in controls(d))),None)
    if not dialog:return
    finish_gate_observed=True
    # A real modal message loop provides the same reentrant dispatch opportunity
    # as COM. Re-enable only this owned wizard to model COM's nonmodal pump.
    user.EnableWindow.argtypes=[W.HWND,W.BOOL];user.EnableWindow(w,True)
    action=find(w,'完成并启动');later=find(w,'完成，稍后启动')
    boxes=[find(w,'创建桌面快捷方式'),find(w,'开机时启动桌面伙伴')]
    completion_state(w,'finish-loading')
    check(not FINISH_READY.exists() and all(boxes) and not any(user.IsWindowEnabled(c) for c in boxes),'loading completion choices cannot be edited during reentrant ownership reads')
    check(action and later and not user.IsWindowEnabled(action) and not user.IsWindowEnabled(later),'loading completion actions are disabled before readiness publication')
    before=SHORTCUT.read_bytes();startup=run_value()
    # The owned source invokes the actual Finish callback before loading, even
    # though normal native input routing correctly rejects disabled buttons.
    check(FINISH_ENTERED.read_text()=='rejected' and not FINISH_READY.exists() and wizard()==w and not (INSTALL/'launch.txt').exists() and SHORTCUT.read_bytes()==before and run_value()==startup,'unready Finish entry cannot launch or change inherited options')
    user.PostMessageW(dialog,0x10,0,0)
    wait(lambda:FINISH_READY.exists() and finish_page(w),'initialized completion choices and actions are published together')
    completion_state(w,'finish-ready')

def complete_install(w,verify_progress_feedback=False):
    if verify_progress_feedback:PROGRESS_FEEDBACK_ARMED.write_text('armed')
    click(find(w,'开始安装'))
    values=set();captured=False;animation_samples=[]
    if verify_progress_feedback:
        # Hold native extraction at an actual intermediate progress callback.
        # Otherwise a fast runner can replace Cancel with Finish between captures.
        def progress_gate():
            return next((d for d in windows() if classname(d)=='#32770' and
                         any(PROGRESS_GATE_TEXT in text(c) for c in controls(d))),None)
        gate=wait(progress_gate,'intermediate installation feedback gate')
        user.EnableWindow.argtypes=[W.HWND,W.BOOL];user.EnableWindow(w,True)
        try:
            snapshot(w,'progress');captured=True
            check_button_feedback(w,'progress',['取消安装'])
            check(not finish_page(w) and bool(find(w,'取消安装')),
                  'progress feedback is verified before the completion page replaces Cancel')
            values.update(int(text(c)) for c in controls(w)
                          if classname(c)=='TNewStaticText' and text(c).isdigit())
        finally:
            user.PostMessageW(gate,0x10,0,0)
    carousel_started=None;carousel_frames=[];next_carousel_sample=0.0
    next_animation_sample=0.0
    end=time.monotonic()+60
    while time.monotonic()<end and not finish_page(w):
        if not args.progress_animation_only:observe_finish_gate(w)
        if args.progress_animation_only and carousel_started is None and (ROOT/'hero-before.bmp').is_file():
            carousel_started=time.monotonic()
        for c in controls(w):
            value=text(c)
            if classname(c)=='TNewStaticText' and value.isdigit():
                values.add(int(value))
                if 0<int(value)<100 and not captured:
                    snapshot(w,'progress');captured=True
                if (carousel_started is not None and time.monotonic()-carousel_started<3.8 and
                        time.monotonic()>=next_carousel_sample):
                    name='carousel-frame-'+str(len(carousel_frames));snapshot(w,name,settle=0)
                    carousel_frames.append(name);next_carousel_sample=time.monotonic()+.02
                if (args.progress_animation_only and 0<int(value)<100 and len(animation_samples)<24
                        and time.monotonic()>=next_animation_sample):
                    from PIL import Image
                    name='progress-frame-'+str(len(animation_samples));snapshot(w,name,settle=0)
                    image=Image.open(ROOT/(name+'.png')).convert('RGB')
                    sx,sy=image.width/1000,image.height/636
                    def ring(y):return image.crop((round(400*sx),round(y*sy),round(419*sx),round((y+19)*sy))).tobytes()
                    animation_samples.append((ring(393),ring(432)))
                    # Vary the sample spacing so capture and the native 100 ms timer do not stay in phase.
                    next_animation_sample=time.monotonic()+(0.07,0.11,0.16)[len(animation_samples)%3]
        time.sleep(.015)
    wait(lambda:finish_page(w),'completion page')
    if args.progress_animation_only:
        check(len(animation_samples)>=3,'native progress remains visible for animation sampling')
        check(len({active for active,pending in animation_samples})>=3,'active installation ring rotates across captured native frames')
        check(len({pending for active,pending in animation_samples})==1,'pending verification ring remains static')
        check_carousel_transition(carousel_frames)
    return values


def check_carousel_transition(frames):
    from PIL import Image, ImageChops, ImageStat

    check(len(frames)>=3,'captured consecutive portrait frames during actual extraction')
    def load(name):
        with Image.open(ROOT/(name+'.png')) as image:
            return image.convert('RGB')

    before=load('progress');images=[load(name) for name in frames];after=images[-1]
    sx,sy=before.width/1000,before.height/636
    def region(image,box):
        return image.crop(tuple(round(value*(sx if i%2==0 else sy)) for i,value in enumerate(box)))
    def distance(left,right):
        return sum(ImageStat.Stat(ImageChops.difference(left,right)).mean)

    portrait=(60,175,300,486)
    start=region(before,portrait);end=region(after,portrait)
    span=distance(start,end)
    check(span>12,'the requested portrait settles on different character artwork')
    distances=[(distance(region(frame,portrait),start),distance(region(frame,portrait),end)) for frame in images]
    check(all(a+b<span*1.12 for a,b in distances),'no portrait frame flashes to a partial or cleared surface')
    backdrop=(8,225,20,470)
    steady=region(before,backdrop)
    check(all(distance(steady,region(frame,backdrop))<2 for frame in images),'the backdrop stays painted throughout the portrait transition')
    with Image.open(ROOT/'hero-before.bmp') as before_buffer, Image.open(ROOT/'hero-after.bmp') as after_buffer:
        first,last=before_buffer.convert('RGB'),after_buffer.convert('RGB')
    buffer_span=distance(first,last)
    blended=[]
    for path in ROOT.glob('hero-step-*.bmp'):
        with Image.open(path) as frame:
            frame=frame.convert('RGB');blended.append((distance(first,frame),distance(frame,last)))
    check(any(a>buffer_span*.12 and b>buffer_span*.12 and a+b<buffer_span*1.08 for a,b in blended),
          'the native installer publishes blended portrait frames during extraction')

def compile_fixture():
    script=ROOT/'script';shutil.copytree(PROJECT/'installer',script)
    from PIL import Image
    for state,color in (('hover',(217,37,54,255)),('pressed',(185,30,45,255))):
        with Image.open(script/'assets'/f'button-close-{state}.png') as surface:
            check(surface.getpixel((surface.width//2,8*3))==color,'installer close '+state+' artwork uses the exact color')
    # This desktop does not receive physical input. Both the styled and native
    # handlers track the real cursor and immediately leave after a synthetic move.
    # Let the test drive enter and leave while retaining native focus and press handling.
    native_dispatch='  Result := StyleDefaultSubclass(Window, Msg, WParam, LParam);'
    for filename in ('NativeStyle.iss','UninstallUi.iss'):
        style=script/filename
        style_source=style.read_text(encoding='utf-8-sig')
        assert style_source.count('StyleTrackMouse(Tracking);')==1,'unexpected native button mouse tracking hook'
        assert style_source.count(native_dispatch)==1,'unexpected native button message dispatch'
        style_source=style_source.replace('StyleTrackMouse(Tracking);','{ The isolated fixture sends WM_MOUSELEAVE explicitly. }')
        style_source=style_source.replace(native_dispatch,'  if Msg = $200 then Result := 0 else '+native_dispatch.strip())
        style.write_text(style_source,encoding='utf-8-sig')
    shutil.copytree(PROJECT/'assets',ROOT/'assets',ignore=shutil.ignore_patterns('*'))
    # Only the two tracked assets referenced outside the installer folder.
    for name in ('pet.ico','deskpet-logo.png'):shutil.copy2(PROJECT/'assets'/name,ROOT/'assets'/name)
    for file in script.glob('*.iss'):
        content=file.read_text(encoding='utf-8-sig')
        if file.name=='InstallerUi.iss':
            # Fixture-only modal dispatch keeps the native controls responsive
            # while extraction waits for the test to finish all four captures.
            needle='  UiPercent.Left := ScaleX(538) - UiPercent.Width;'
            assert content.count(needle)==1
            armed=str(PROGRESS_FEEDBACK_ARMED).replace("'","''")
            content=content.replace(needle,needle+f"\n  if (Round((CurProgress * 100.0) / MaxProgress) > 0) and (Round((CurProgress * 100.0) / MaxProgress) < 100) and FileExists('{armed}') then begin DeleteFile('{armed}'); MsgBox('{PROGRESS_GATE_TEXT}', mbInformation, MB_OK); end;")
        if args.progress_animation_only and file.name=='InstallerUi.iss':
            needle='procedure CurInstallProgressChanged(CurProgress, MaxProgress: Integer);\nbegin'
            assert content.count(needle)==1
            # Slow only the owned fixture's copy loop so several real timer
            # frames can be observed, even on a fast filesystem.
            content=content.replace(needle,needle+'\n  if (CurProgress > 0) and (CurProgress < MaxProgress) then Sleep(20);')
            needle='  if CurPageID = wpInstalling then WizardForm.CancelButton.Left := ScaleX(849)'
            assert content.count(needle)==1
            content=content.replace(needle,'  if CurPageID = wpInstalling then CarouselElapsed := 0;\n'+needle)
            # Exercise animation regardless of the host account's visual-effects preference.
            needle='HeroAnimationsEnabled($1042, 0, Enabled, 0) and (Enabled = 0)'
            assert content.count(needle)==1
            content=content.replace(needle,'False')
            evidence=str(ROOT.resolve()).replace("'","''")+'\\'
            needle='  CopyHeroBitmap(HeroFadeFrom, HeroImage.Bitmap);'
            assert content.count(needle)==1
            content=content.replace(needle,needle+f"\n  if (WizardForm.CurPageID = wpInstalling) and (Index = 1) then begin HeroFadeFrom.SaveToFile('{evidence}hero-before.bmp'); RoleBitmaps[Index].SaveToFile('{evidence}hero-after.bmp'); end;")
            needle='  PublishHeroFrame(HeroFadeFrame);'
            assert content.count(needle)==1
            content=content.replace(needle,needle+f"\n  if (WizardForm.CurPageID = wpInstalling) and (HeroTargetRole = 1) then HeroFadeFrame.SaveToFile('{evidence}hero-step-' + IntToStr(HeroFadeElapsed) + '.bmp');")
        content=content.replace(r'DefaultDirName={localappdata}\Programs\EbaoDeskPet','DefaultDirName='+str(DEFAULT_INSTALL))
        # Bound the native reset action too; no fixture control points at the
        # real user's default installation directory.
        content=content.replace(r'{localappdata}\Programs\EbaoDeskPet',str(DEFAULT_INSTALL))
        if file.name=='DeskPet.iss':
            assert 'DefaultDirName='+str(DEFAULT_INSTALL) in content,'fixture default directory must be replaced before compilation'
        if file.name=='VersionGuard.iss':
            # Last boundary before native directory creation/file retirement.
            # Even a UI edit or future omitted flag cannot escape this fixture.
            needle="  Result := ''; Path := ExpandConstant('{app}\\桌面伙伴.exe');"
            assert content.count(needle)==1,'native prepare-to-install safety injection must match exactly once'
            prefix=str(ROOT.resolve()).replace("'","''")+'\\'
            guard="  if CompareText(Copy(AddBackslash(ExpandFileName(WizardDirValue)), 1, Length('"+prefix+"')), '"+prefix+"') <> 0 then begin Result := 'Fixture refuses installation outside its owned root.'; Exit; end;\n"
            content=content.replace(needle,guard+needle)
        if file.name=='FinishOptions.iss' and not (args.progress_animation_only or args.downloads_only):
            # This message loop and its acknowledgements exist only in the
            # already isolated, uniquely identified fixture source copy.
            used=str(ROOT/'finish-gate-used').replace("'","''")
            ready=str(FINISH_READY).replace("'","''");entered=str(FINISH_ENTERED).replace("'","''")
            marker='  OptionsLoading := True;'
            assert content.count(marker)==1
            content=content.replace(marker,marker+"\n  if not FileExists('"+used+"') then begin SaveStringToFile('"+used+"', 'entered', False); if NextButtonClick(wpFinished) then SaveStringToFile('"+entered+"', 'accepted', False) else SaveStringToFile('"+entered+"', 'rejected', False); MsgBox('"+FINISH_GATE_TEXT+"', mbInformation, MB_OK); end;")
            marker='    OptionsLoaded := True;';assert content.count(marker)==1
            content=content.replace(marker,marker+" SaveStringToFile('"+ready+"', 'ready', False);")
            if args.mutate_unready_finish:
                marker='  if not OptionsLoaded or OptionsLoading then begin Result := False; Exit; end;'
                assert content.count(marker)==1;content=content.replace(marker,'')
            # Pascal functions must precede their callers. Relocate this exact
            # unchanged body in the owned copy so the probe can call real Finish.
            first=content.index('procedure LoadFinishOptions;');last=content.index('function ApplyFinishOptions:',first)
            load=content[first:last];content=content[:first]+content[last:]+'\n'+load
        if args.mutate_hidden_dir:content=content.replace('DisableDirPage=no','DisableDirPage=auto')
        if args.mutate_no_previous_dir:content=content.replace('UsePreviousAppDir=yes','UsePreviousAppDir=no')
        content=content.replace('3B63C162-076E-4B2F-BDCC-2572664875A9',IDENTITY)
        content=content.replace(r'Local\Dafeiyu.DeskPet.Installation','Local\\DeskPet.InstallerUi.'+IDENTITY)
        content=content.replace(r'Software\Microsoft\Windows\CurrentVersion\Run',RUN_KEY)
        content=content.replace('{autodesktop}',str(DESKTOP)).replace('{userprograms}',str(ROOT/'programs')).replace('{group}',str(ROOT/'group'))
        file.write_text(content,encoding='utf-8-sig')
    source=ROOT/'Fixture.cs'
    version,assembly='1.0.4-dev.1','1.0.4.0'
    if args.uninstall_ui_only or args.downloads_only:
        release=(PROJECT/'src/ReleaseInfo.cs').read_text(encoding='utf-8-sig')
        version=re.search(r'DisplayVersion="([^"]+)"',release)[1]
        assembly=re.search(r'AssemblyVersion="([^"]+)"',release)[1]
    source.write_text(f'[assembly:System.Reflection.AssemblyVersion("{assembly}")][assembly:System.Reflection.AssemblyInformationalVersion("{version}")]'+r'''
class Fixture {
    sealed class RunningWindow : System.Windows.Forms.Form {
        protected override void WndProc(ref System.Windows.Forms.Message message) {
            if(message.Msg==0xD && message.LParam!=System.IntPtr.Zero && message.WParam.ToInt32()>0) {
                const string title="DeskPet upgrade fixture";
                int count=System.Math.Min(title.Length,message.WParam.ToInt32()-1);
                var caption=(title.Substring(0,count)+"\0").ToCharArray();
                System.Runtime.InteropServices.Marshal.Copy(caption,0,message.LParam,caption.Length);
                message.Result=new System.IntPtr(count);
                return;
            }
            base.WndProc(ref message);
        }
    }
    [System.STAThread]
    static void Main(string[] args) {
        string root=System.AppDomain.CurrentDomain.BaseDirectory;
        if(args.Length==4 && args[0]=="--install-addons") {
            string testRoot=System.IO.Directory.GetParent(root.TrimEnd('\\')).FullName;
            System.IO.File.WriteAllText(System.IO.Path.Combine(testRoot,"download-choices"),args[2]+" "+args[3]);
            bool waitToSkip=System.IO.File.Exists(System.IO.Path.Combine(testRoot,"download-mode"));
            if(args[2]=="1")System.IO.File.WriteAllText(System.IO.Path.Combine(args[1],"companions"),waitToSkip?"28":"100");
            if(args[3]=="1")System.IO.File.WriteAllText(System.IO.Path.Combine(args[1],"copilot"),"100");
            if(waitToSkip) {
                string skip=System.IO.Path.Combine(args[1],"skip");
                var until=System.DateTime.UtcNow.AddSeconds(12);
                while(System.DateTime.UtcNow<until && !System.IO.File.Exists(skip))
                    System.Threading.Thread.Sleep(50);
                if(System.IO.File.Exists(skip))
                    System.IO.File.WriteAllText(System.IO.Path.Combine(testRoot,"download-skip-received"),"1");
                System.Environment.ExitCode=1;
            }
            return;
        }
        if(args.Length==1 && args[0]=="--hold-for-upgrade") {
            using(var mutex=new System.Threading.Mutex(false,@"Local\DeskPet.InstallerUi.{{IDENTITY}}"))
            using(var window=new RunningWindow {ShowInTaskbar=false}) {
                window.FormClosing+=delegate {System.IO.File.WriteAllText(System.IO.Path.Combine(root,"graceful-exit.txt"),"saved");};
                System.Windows.Forms.Application.Run(window);
            }
            return;
        }
        System.IO.File.AppendAllText(System.IO.Path.Combine(root,"launch.txt"),"launch\n");
    }
}
'''.replace('{{IDENTITY}}',IDENTITY),encoding='utf-8-sig')
    payload=ROOT/'runtime';payload.mkdir()
    csc=Path(os.environ['WINDIR'])/'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
    subprocess.run([str(csc),'/nologo','/target:winexe','/r:System.Windows.Forms.dll','/out:'+str(payload/'桌面伙伴.exe'),str(source)],check=True,capture_output=True)
    (payload/'payload.bin').write_bytes(os.urandom(24*1024*1024))
    if args.uninstall_ui_only:
        # Actual uninstall log entries keep the native progress bar active long
        # enough to sample an intermediate value on fast Windows CI runners.
        for index in range(8000):
            (payload/f'progress-{index:04d}.bin').write_bytes(b'owned uninstall progress fixture')
    include=ROOT/'runtime.iss'
    include.write_text('Source: "'+str(payload/'*')+'"; DestDir: "{app}"; Flags: ignoreversion\n',encoding='utf-8-sig')
    command=[args.compiler,'/Qp','/DRuntimeDir='+str(payload),'/DRuntimeFiles='+str(include),'/DProductVersion='+version,'/DInformationalVersion='+version,'/DAssemblyVersion='+assembly,'/DRepositoryUrl=https://example.invalid','/DInstallerBaseName=installer','/DOutputDir='+str(ROOT),script/'DeskPet.iss']
    result=subprocess.run(list(map(str,command)),capture_output=True,timeout=120)
    (ROOT/'compile.log').write_bytes(result.stdout+result.stderr)
    if result.returncode: print((result.stdout+result.stderr).decode('utf-8',errors='replace'),flush=True)
    check(result.returncode==0,'production script compiles with native Inno (see compile.log)')
    legacy=script/'DeskPet-legacy.iss'
    legacy.write_text((script/'DeskPet.iss').read_text(encoding='utf-8-sig').replace('; Flags: uninsneveruninstall',''),encoding='utf-8-sig')
    legacy_command=[str(legacy) if str(value)==str(script/'DeskPet.iss') else str(value).replace('/DInstallerBaseName=installer','/DInstallerBaseName=legacy-installer') for value in command]
    result=subprocess.run(legacy_command,capture_output=True,timeout=120)
    (ROOT/'legacy-compile.log').write_bytes(result.stdout+result.stderr)
    check(result.returncode==0,'legacy unconditional icon-log fixture compiles separately')

def change_link_hotkey():
    values=create_shortcut(SHORTCUT,INSTALL/'桌面伙伴.exe',working_directory=INSTALL,
        icon=INSTALL/'桌面伙伴.exe',hotkey=0x0644)
    check(values['hotkey']==0x0644,'Unicode fixture preserves the exact target and user hotkey')
    return SHORTCUT.read_bytes()


def preserve_shortcut_evidence():
    with Shortcut(SHORTCUT,load=True) as link:values=link.read()
    values.update(sha256=hashlib.sha256(SHORTCUT.read_bytes()).hexdigest(),
        process_acp=ctypes.windll.kernel32.GetACP(),compiler=str(args.compiler),
        target_sha256=hashlib.sha256((INSTALL/'桌面伙伴.exe').read_bytes()).hexdigest())
    with zipfile.ZipFile(ROOT/'shortcut-evidence.zip','w',zipfile.ZIP_DEFLATED) as archive:
        archive.write(SHORTCUT,'桌面伙伴.lnk')
        archive.writestr('metadata.json',json.dumps(values,ensure_ascii=False,indent=2))
        for source in (ROOT/'script').glob('*.iss'):archive.write(source,'script/'+source.name)
        archive.write(ROOT/'runtime.iss','runtime.iss')

def finish_regressions():
    results=[]
    def record(condition,label):
        results.append((bool(condition),label))
        print(('PASS' if condition else 'FAIL')+' regression: '+label,flush=True)
    def uninstall():
        executable=registered_uninstaller()
        p=start([executable,'/VERYSILENT','/SUPPRESSMSGBOXES','/NORESTART'])
        check(p.wait(timeout=30)==0,'focused fixture uninstalls normally')
        wait(lambda:not executable.exists(),'focused uninstaller cleanup')

    # Real inherited Inno task state, followed by the app updater's exact flags
    # (including protocol 2 identity) with no task override whatsoever.
    p=start([ROOT/'legacy-installer.exe','/VERYSILENT','/SUPPRESSMSGBOXES','/SP-','/NORESTART','/DIR='+str(INSTALL),'/TASKS=desktopicon'])
    check(p.wait(timeout=60)==0 and SHORTCUT.exists(),'legacy fixture selects and creates desktopicon')
    preserve_shortcut_evidence()
    p=setup(allow_reuse_previous=True);w=path_page();complete_install(w)
    inherited_box=find(w,'创建桌面快捷方式')
    check(user.SendMessageW(inherited_box,0xF0,0,0)==1,'inherited desktop option starts checked')
    check_finish_checkbox_hit_targets(w)
    click(inherited_box)
    check(user.SendMessageW(inherited_box,0xF0,0,0)==0,'clicking the inherited checkbox square opts out before Finish')
    click(find(w,'完成，稍后启动'))
    check(p.wait(timeout=20)==0 and not SHORTCUT.exists(),'interactive Finish opts out of inherited desktop link')
    with winreg.OpenKey(winreg.HKEY_CURRENT_USER,APP_KEY) as key:selected=winreg.QueryValueEx(key,'Inno Setup: Selected Tasks')[0]
    check('desktopicon' in selected,'actual historical Inno desktop task remains inherited')
    p=setup('/VERYSILENT','/SUPPRESSMSGBOXES','/NORESTARTAPPLICATIONS','/NOCLOSEAPPLICATIONS','/EXPECTEDBUILD=1.0.4-dev.1')
    check(p.wait(timeout=60)==0,'ordinary updater flags without TASKS succeed')
    record(not SHORTCUT.exists(),'ordinary silent update preserves interactive desktop opt-out')
    uninstall();wait(lambda:not INSTALL.exists(),'fresh-install reset for partial Finish case')

    # Let desktop creation succeed, then fail startup ownership validation after
    # Finish has loaded its initial state. The real foreign-value guard supplies
    # the failure without test hooks in production code or registry ACL changes.
    p=setup();w=path_page();complete_install(w)
    desktop_box=find(w,'创建桌面快捷方式');startup_box=find(w,'开机时启动桌面伙伴')
    click(startup_box)
    changed_command='"'+str(ROOT/'changed startup owner.exe')+'" --startup'
    with winreg.CreateKey(winreg.HKEY_CURRENT_USER,RUN_KEY) as key:winreg.SetValueEx(key,'DafeiyuDeskPet',0,winreg.REG_SZ,changed_command)
    click(find(w,'完成，稍后启动'))
    dialog=wait(lambda:next((d for d in windows() if classname(d)=='#32770'),None),'startup ownership failure after shortcut creation')
    check(p.poll() is None and SHORTCUT.exists() and run_value()==changed_command,'real startup ownership failure follows successful desktop creation')
    user.PostMessageW(dialog,0x10,0,0);wait(lambda:not user.IsWindow(dialog),'partial Finish error dismissal')
    click(desktop_box);click(startup_box);click(find(w,'完成，稍后启动'))
    check(p.wait(timeout=20)==0,'revised unchecked Finish choices succeed')
    record(not SHORTCUT.exists() and run_value()==changed_command,'unchecked retry removes only its own partially created link and preserves foreign startup')
    with winreg.OpenKey(winreg.HKEY_CURRENT_USER,RUN_KEY,0,winreg.KEY_SET_VALUE) as key:winreg.DeleteValue(key,'DafeiyuDeskPet')

    # Only Hotkey differs from installed defaults. Exercise explicit silent
    # update, interactive opt-out, and native uninstall as independent checks.
    p=setup('/VERYSILENT','/SUPPRESSMSGBOXES','/TASKS=desktopicon');check(p.wait(timeout=60)==0,'explicit desktop creation remains supported')
    before=change_link_hotkey()
    p=setup('/VERYSILENT','/SUPPRESSMSGBOXES','/TASKS=desktopicon');check(p.wait(timeout=60)==0,'hotkey fixture silent update succeeds')
    record(SHORTCUT.exists() and SHORTCUT.read_bytes()==before,'silent explicit task preserves a same-target hotkey-modified link')
    before=change_link_hotkey()
    p=setup();w=path_page();complete_install(w)
    desktop_box=find(w,'创建桌面快捷方式')
    record(not user.IsWindowEnabled(desktop_box),'Finish protects a same-target shortcut with a real COM hotkey')
    if user.IsWindowEnabled(desktop_box) and user.SendMessageW(desktop_box,0xF0,0,0)==1:click(desktop_box)
    click(find(w,'完成，稍后启动'));check(p.wait(timeout=20)==0,'hotkey fixture finishes normally')
    record(SHORTCUT.exists() and SHORTCUT.read_bytes()==before,'Finish does not remove the user hotkey shortcut')
    before=change_link_hotkey();uninstall()
    record(SHORTCUT.exists() and SHORTCUT.read_bytes()==before,'uninstall preserves a same-target hotkey-modified link byte for byte')
    if SHORTCUT.exists():SHORTCUT.unlink()
    wait(lambda:not INSTALL.exists(),'focused fixture directory cleanup')
    # A blank icon filename does not make a nonzero custom icon index owned.
    # Corrupt files must likewise survive both update and uninstall unchanged.
    for label,corrupt in (('blank icon with nonzero index',False),('truncated shortcut',True)):
        p=setup('/VERYSILENT','/SUPPRESSMSGBOXES','/TASKS=desktopicon')
        check(p.wait(timeout=60)==0,'protected-link fixture installs')
        values=create_shortcut(SHORTCUT,INSTALL/'桌面伙伴.exe',working_directory=INSTALL,icon_index=2)
        check(values['icon']=='' and values['icon_index']==2,'blank custom icon fixture round-trips exactly')
        if corrupt:SHORTCUT.write_bytes(SHORTCUT.read_bytes()[:30])
        before=SHORTCUT.read_bytes()
        p=setup('/VERYSILENT','/SUPPRESSMSGBOXES','/TASKS=desktopicon')
        check(p.wait(timeout=60)==0,'protected-link fixture updates')
        record(SHORTCUT.read_bytes()==before,'silent update protects '+label)
        p=setup();w=path_page();complete_install(w)
        record(not user.IsWindowEnabled(find(w,'创建桌面快捷方式')),'Finish protects '+label)
        click(find(w,'完成，稍后启动'));check(p.wait(timeout=20)==0,'protected-link fixture finishes')
        uninstall();record(SHORTCUT.read_bytes()==before,'uninstall preserves '+label)
        SHORTCUT.unlink();wait(lambda:not INSTALL.exists(),'protected-link fixture directory cleanup')
    for condition,label in results:check(condition,label)
    (ROOT/'finish-regressions.json').write_text(json.dumps({'passed':len(results),'results':results},ensure_ascii=False,indent=2),encoding='utf-8')

fixture_job=FixtureJob()
try:
    compile_fixture()
    if args.downloads_only:
        download_options()
        (ROOT/'result.json').write_text(json.dumps({'passed':passed,'root':str(ROOT)},indent=2),encoding='utf-8')
        print('Installer download assistant: '+str(passed)+' passed; evidence '+str(ROOT),flush=True)
        raise SystemExit(0)
    if args.uninstall_ui_only:
        uninstall_ui()
        (ROOT/'result.json').write_text(json.dumps({'passed':passed,'root':str(ROOT)},ensure_ascii=False,indent=2),encoding='utf-8')
        print('Uninstall UI smoke: '+str(passed)+' passed; evidence '+str(ROOT),flush=True)
        raise SystemExit(0)
    if args.progress_animation_only:
        p=setup();w=path_page()
        roles={'E包','大肥鱼','马尔芙','小贝','咕嘎'}
        check(not any(classname(c)=='TNewButton' and text(c) in roles for c in controls(w)),
              'portrait indicators are visual only and have no native focusable buttons')
        complete_install(w)
        click(find(w,'完成，稍后启动'));check(p.wait(timeout=20)==0,'animation fixture finishes normally')
        (ROOT/'animation-result.json').write_text(json.dumps({'passed':passed,'root':str(ROOT)},indent=2),encoding='utf-8')
        print('Installer animation evidence: '+str(ROOT),flush=True)
        raise SystemExit(0)
    check_running_app_startup()
    if args.running_app_only:
        print('Installer running app smoke: '+str(passed)+' passed; evidence '+str(ROOT),flush=True)
        raise SystemExit(0)
    check_fixture_process_cleanup()
    finish_regressions()
    if args.finish_regressions_only:raise SystemExit(0)
    p=start([ROOT/'installer.exe','/SP-','/VERYSILENT','/SUPPRESSMSGBOXES','/NORESTART','/DIR='+str(GUARD_PROBE),'/LOG='+str(ROOT/'target-guard.log')],guard_probe=True)
    check(p.wait(timeout=30)!=0 and not GUARD_PROBE.exists(),'native PrepareToInstall guard rejects a repository sibling target before directory creation')
    p=setup('/DIR='+str(INSTALL));w=path_page()
    set_text(path_edit(w),r'D:\Apps\EbaoDeskPet');user.SendMessageW(path_edit(w),0xB1,-1,-1);snapshot(w,'path');set_text(path_edit(w),str(INSTALL))
    check(text(path_edit(w))==str(INSTALL),'native editable path accepts Chinese characters and spaces')
    set_text(path_edit(w),str(ROOT/'changed-before-reset'))
    keyboard_space(find(w,'恢复默认'))
    check(text(path_edit(w))==str(DEFAULT_INSTALL),'native focused button supports Space and bounded fixture reset-to-default')
    set_text(path_edit(w),str(INSTALL))
    check(not SHORTCUT.exists() and run_value() is None,'path selection has no completion side effects')
    check_button_feedback(w,'path',['−','×','恢复默认','浏览文件夹…','开始安装'])
    click(find(w,'×'))
    dialog=wait(lambda:next((d for d in windows() if classname(d)=='#32770'),None),'cancel confirmation')
    yes=wait(lambda:next((c for c in controls(dialog) if user.GetDlgCtrlID(c)==6),None),'native cancellation confirmation button')
    click(yes)
    check(p.wait(timeout=15)!=0 and not INSTALL.exists() and not SHORTCUT.exists() and run_value() is None,'cancelling before install applies no options')
    p=setup('/DIR='+str(ROOT/'initial'));w=path_page()
    edit=path_edit(w);value=ctypes.create_unicode_buffer(str(INSTALL));user.SendMessageW(edit,0xC,0,ctypes.cast(value,ctypes.c_void_p).value)
    check(text(edit)==str(INSTALL),'native directory input is editable: '+repr(text(edit)))
    values=complete_install(w,verify_progress_feedback=True);snapshot(w,'complete')
    check(focused_control(w)==find(w,'完成并启动'),'completion focuses the main action instead of a title-bar control')
    check_button_feedback(w,'finish',['完成并启动','完成，稍后启动'])
    check(not SHORTCUT.exists() and run_value() is None,'completion choices remain unapplied before Finish')
    shortcut_box=find(w,'创建桌面快捷方式');startup_box=find(w,'开机时启动桌面伙伴')
    check(user.SendMessageW(shortcut_box,0xF0,0,0)==1 and user.SendMessageW(startup_box,0xF0,0,0)==0,'new install defaults to shortcut on and startup off')
    # A legitimate filesystem failure must remain on Finish and permit retry.
    SHORTCUT.mkdir();click(startup_box);click(find(w,'完成，稍后启动'))
    dialog=wait(lambda:next((d for d in windows() if classname(d)=='#32770'),None),'completion failure is surfaced')
    check(p.poll() is None and run_value() is None,'failed completion applies no startup setting and keeps wizard open')
    snapshot(dialog,'completion-error')
    user.PostMessageW(dialog,0x10,0,0)
    wait(lambda:not user.IsWindow(dialog),'completion error acknowledgement');SHORTCUT.rmdir()
    click(find(w,'完成，稍后启动'));check(p.wait(timeout=20)==0,'Finish later retries successfully')
    check(SHORTCUT.exists() and run_value()=='"'+str(INSTALL/'桌面伙伴.exe')+'" --startup','Finish applies real shortcut and quoted startup command')
    check(not (INSTALL/'launch.txt').exists(),'Finish later does not launch')
    settings=INSTALL/'data/settings.json';settings.parent.mkdir();settings.write_bytes(b'{"Volume":27,"unrelated":"preserve"}')
    settings_before=settings.read_bytes()
    p=setup(allow_reuse_previous=True);w=path_page()
    check(text(path_edit(w))==str(INSTALL),'reinstall still shows and reuses previous directory')
    complete_install(w)
    check(user.SendMessageW(find(w,'创建桌面快捷方式'),0xF0,0,0)==1 and user.SendMessageW(find(w,'开机时启动桌面伙伴'),0xF0,0,0)==1,'upgrade preserves owned shortcut and startup selections')
    click(find(w,'创建桌面快捷方式'));click(find(w,'开机时启动桌面伙伴'));click(find(w,'完成并启动'));check(p.wait(timeout=20)==0,'Finish and launch succeeds')
    wait(lambda:(INSTALL/'launch.txt').is_file() and (INSTALL/'launch.txt').read_bytes().endswith(b'\n'),'one complete launch record')
    check((INSTALL/'launch.txt').read_text().splitlines()==['launch'] and not SHORTCUT.exists() and run_value() is None,'explicit unchecked owned options remove only own settings and launch once')
    p=start([ROOT/'legacy-installer.exe','/VERYSILENT','/SUPPRESSMSGBOXES','/NORESTART','/SP-','/DIR='+str(INSTALL),'/TASKS=desktopicon','/LOG='+str(ROOT/'legacy-install.log')])
    check(p.wait(timeout=60)==0 and SHORTCUT.exists(),'genuine old unconditional desktop icon entry is present in uninstall log')
    p=setup('/VERYSILENT','/SUPPRESSMSGBOXES','/TASKS=desktopicon')
    check(p.wait(timeout=60)==0 and SHORTCUT.exists() and run_value() is None,'silent /TASKS=desktopicon remains compatible and never enables startup')
    check((INSTALL/'launch.txt').read_text().splitlines()==['launch'],'silent setup never launches')
    foreign='"'+str(ROOT/'other app.exe')+'" --startup'
    with winreg.CreateKey(winreg.HKEY_CURRENT_USER,RUN_KEY) as key:winreg.SetValueEx(key,'DafeiyuDeskPet',0,winreg.REG_SZ,foreign)
    # Preserve a same-target link whose description the user modified.
    create_shortcut(SHORTCUT,INSTALL/'桌面伙伴.exe',working_directory=INSTALL,description='custom description',icon=INSTALL/'桌面伙伴.exe')
    shortcut_before=SHORTCUT.read_bytes()
    p=setup('/VERYSILENT','/SUPPRESSMSGBOXES','/TASKS=desktopicon')
    check(p.wait(timeout=60)==0 and run_value()==foreign and SHORTCUT.read_bytes()==shortcut_before,'silent explicit shortcut task also preserves modified link and foreign startup')
    p=setup();w=path_page();complete_install(w)
    check(not user.IsWindowEnabled(find(w,'创建桌面快捷方式')) and not user.IsWindowEnabled(find(w,'开机时启动桌面伙伴')),'foreign startup and modified shortcut options are protected')
    click(find(w,'完成，稍后启动'));check(p.wait(timeout=20)==0,'protected upgrade finishes normally')
    check(run_value()==foreign and SHORTCUT.read_bytes()==shortcut_before,'Finish preserves foreign Run value and user-modified shortcut byte for byte')
    uninstaller=registered_uninstaller()
    p=start([uninstaller,'/VERYSILENT','/SUPPRESSMSGBOXES','/NORESTART']);check(p.wait(timeout=30)==0,'actual owned uninstaller succeeds')
    wait(lambda:not (INSTALL/'桌面伙伴.exe').exists(),'uninstall')
    wait(lambda:not uninstaller.exists(),'uninstaller self-removal before reinstall')
    check(run_value()==foreign and SHORTCUT.read_bytes()==shortcut_before,'uninstall preserves foreign startup and user-modified shortcut')
    check(settings.read_bytes()==settings_before,'upgrade and uninstall preserve settings bytes')
    SHORTCUT.unlink()
    with winreg.OpenKey(winreg.HKEY_CURRENT_USER,RUN_KEY,0,winreg.KEY_SET_VALUE) as key:winreg.DeleteValue(key,'DafeiyuDeskPet')
    p=setup('/VERYSILENT','/SUPPRESSMSGBOXES','/TASKS=desktopicon');check(p.wait(timeout=60)==0,'owned shortcut uninstall fixture installs')
    with winreg.CreateKey(winreg.HKEY_CURRENT_USER,RUN_KEY) as key:winreg.SetValueEx(key,'DafeiyuDeskPet',0,winreg.REG_SZ,'"'+str(INSTALL/'桌面伙伴.exe')+'" --startup')
    p=start([registered_uninstaller(),'/VERYSILENT','/SUPPRESSMSGBOXES','/NORESTART']);check(p.wait(timeout=30)==0,'owned shortcut fixture uninstalls')
    wait(lambda:not SHORTCUT.exists(),'owned desktop shortcut cleanup')
    check(not SHORTCUT.exists() and run_value() is None,'actual uninstall removes exactly owned shortcut and startup')
    check(any(0<v<100 for v in values),'native percentage shows actual intermediate installation progress')
    (ROOT/'result.json').write_text(json.dumps({'passed':passed,'progress_values':sorted(values),'root':str(ROOT)},ensure_ascii=False,indent=2),encoding='utf-8')
    print('Installer UI smoke: '+str(passed)+' passed; evidence '+str(ROOT),flush=True)
except Exception as failure:
    evidence=dict(success=False,passed=passed,root=str(ROOT),error=repr(failure))
    try:
        evidence['completion']=completion_state(wizard(),'failure-controls')
        if SHORTCUT.is_file():
            with Shortcut(SHORTCUT,load=True) as link:evidence['shortcut_unicode']=link.read()
    except Exception as diagnostic:
        evidence['diagnostic_error']=repr(diagnostic);print('Failure evidence could not complete: '+repr(diagnostic),flush=True)
    (ROOT/'result.json').write_text(json.dumps(evidence,ensure_ascii=False,indent=2),encoding='utf-8')
    print('Failed fixture evidence: '+str(ROOT),flush=True)
    raise
finally:
    fixture_job.close()
    try:
        try:uninstaller=registered_uninstaller()
        except FileNotFoundError:uninstaller=None
        if uninstaller is not None and uninstaller.exists():
            fixture_job=FixtureJob()
            p=start([uninstaller,'/VERYSILENT','/SUPPRESSMSGBOXES','/NORESTART']);p.wait(timeout=30)
            wait(fixture_job.is_idle,'owned cleanup process tree exits')
    finally:
        fixture_job.close()
        try:winreg.DeleteKey(winreg.HKEY_CURRENT_USER,RUN_KEY)
        except FileNotFoundError:pass
        user.CloseDesktop.argtypes=[ctypes.c_void_p];user.CloseDesktop(desktop)
        for p in processes:kernel.CloseHandle(p.info.process)
