"""Verify release guards in owned Git repositories without any GitHub writes."""
from pathlib import Path
from types import SimpleNamespace
import os
import json
import shutil
import subprocess
import sys
import tempfile
import threading
import unittest
from unittest.mock import patch
import LegacyWindowsCompatibilitySmoke as legacy

PROJECT=Path(__file__).resolve().parents[1]

@unittest.skipUnless(os.name == 'nt', 'Windows sharing violations')
class LegacyFixtureCleanupTests(unittest.TestCase):
    def test_cleanup_waits_for_uninstall_log_to_close(self):
        handle = timer = None
        try:
            with legacy.temporary_directory(prefix='legacy-lock-', dir=PROJECT/'work') as name:
                root = Path(name)
                # Python's Windows file handle denies deletion until closed.
                handle = (root/'uninstall.log').open('wb')
                timer = threading.Timer(.3, handle.close)
                timer.start()
            self.assertFalse(root.exists())
        finally:
            if timer is not None:
                timer.join()
            if handle is not None:
                handle.close()

    def test_persistent_lock_still_fails_cleanup(self):
        with tempfile.TemporaryDirectory(dir=PROJECT/'work') as parent:
            handle = None
            try:
                with self.assertRaises(PermissionError):
                    with legacy.temporary_directory(prefix='legacy-lock-', dir=parent, cleanup_timeout=0) as name:
                        handle = (Path(name)/'uninstall.log').open('wb')
            finally:
                if handle is not None:
                    handle.close()

class WindowsReleaseTests(unittest.TestCase):
    def test_upgrade_smoke_accepts_matching_preview_and_stable_assets(self):
        cases = (('1.0.13-dev.1', 301, False), ('1.0.13', 300, True))
        for version, primary_size, light_primary in cases:
            with self.subTest(version=version), tempfile.TemporaryDirectory(dir=PROJECT/'work') as temp:
                root = Path(temp)
                portable = root/f'DeskPet-Windows-{version}.zip'
                setup = root/f'DeskPet-Setup-{version}.exe'
                full_setup = root/f'DeskPet-Windows-Setup-{version}.exe'
                portable.write_bytes(b'zip')
                setup.write_bytes(b'setup')
                full_setup.write_bytes(bytes(primary_size))
                with patch.object(legacy, 'MIB', 1):
                    self.assertEqual(legacy.staged_assets(SimpleNamespace(
                        portable=portable, setup=setup, full_setup=full_setup,
                        light_primary_setup=light_primary)),
                        (version, (portable, setup, full_setup)))

    def test_tag_branch_cleanliness_and_latest_guards(self):
        with tempfile.TemporaryDirectory(dir=PROJECT/'work') as temp:
            root=Path(temp)
            (root/'src').mkdir();(root/'tools').mkdir()
            for name in ['release_assets.py','verify_windows_release.py']:
                shutil.copy2(PROJECT/'tools'/name,root/'tools'/name)
            (root/'.gitignore').write_text('work/\n__pycache__/\n',encoding='utf-8')
            def git(*args):
                return subprocess.check_output(['git',*args],cwd=root,stderr=subprocess.STDOUT,text=True).strip()
            def commit(version,assembly='0.9.4.0'):
                (root/'src/ReleaseInfo.cs').write_text('DisplayVersion="'+version+'"; AssemblyVersion="'+assembly+'";',encoding='utf-8')
                git('add','.');git('commit','-qm','Owned release fixture')
                return git('rev-parse','HEAD')
            def verify(tag,allowed,latest=None,branch=None):
                command=[sys.executable,'tools/verify_windows_release.py','--tag',tag,'--output','work/result.json']
                if latest:command+=['--latest',latest]
                if branch is not None:
                    command += ['--branch', branch]
                result=subprocess.run(command,cwd=root,capture_output=True,text=True)
                self.assertEqual(result.returncode==0,allowed,result.stderr)
                return json.loads((root/'work/result.json').read_text()) if allowed else None
            git('init','-q');git('config','user.name','DeskPet test');git('config','user.email','fixture@example.invalid')
            stable=commit('0.9.4');git('tag','v0.9.4');git('update-ref','refs/remotes/origin/main',stable)
            self.assertEqual(verify('v0.9.4',True,'v0.9.3')['make_latest'],'true')
            verify('v0.9.4',False,'v0.9.4');verify('v0.9.4',False,'v0.9.5')
            verify('v0.9.3',False)
            (root/'dirty.txt').write_text('dirty');verify('v0.9.4',False);(root/'dirty.txt').unlink()
            preview=commit('0.9.5-dev.2','0.9.5.0');git('tag','v0.9.5-dev.2');git('update-ref','refs/remotes/origin/dev',preview)
            metadata=verify('v0.9.5-dev.2',True,'v0.9.4')
            self.assertEqual(metadata['branch'], 'dev')
            self.assertTrue(metadata['prerelease']);self.assertEqual(metadata['make_latest'],'false')
            verify('v0.9.5-dev.2', False, branch='main')
            git('update-ref', '-d', 'refs/remotes/origin/main')
            verify('v0.9.5-dev.2', False, branch='main')
            git('update-ref', 'refs/remotes/origin/main', preview)
            git('update-ref','refs/remotes/origin/dev',stable);verify('v0.9.5-dev.2',False)
            metadata = verify('v0.9.5-dev.2', True, 'v0.9.4', branch='main')
            self.assertEqual(metadata['branch'], 'main')
            self.assertEqual(metadata['commit'], preview)
            self.assertTrue(metadata['prerelease'])
            self.assertEqual(metadata['make_latest'], 'false')
            verify('v0.9.5-dev.2', False, branch='dev')
            dirty = root / 'dirty.txt'
            dirty.write_text('dirty')
            verify('v0.9.5-dev.2', False, branch='main')
            dirty.unlink()
            git('tag', '-d', 'v0.9.5-dev.2')
            git('branch', 'v0.9.5-dev.2')
            verify('v0.9.5-dev.2', False, branch='main')
            git('tag', 'v0.9.5-dev.2', stable)
            verify('v0.9.5-dev.2', False, branch='main')
            broken=commit('0.9.6','0.9.5.0');git('tag','v0.9.6');git('update-ref','refs/remotes/origin/main',broken)
            verify('v0.9.6',False)
            major=commit('1.0.0','1.0.0.0');git('tag','v1.0.0')
            git('update-ref','refs/remotes/origin/dev',major)
            verify('v1.0.0',False,'v0.11.4')
            git('update-ref','refs/remotes/origin/main',major)
            metadata=verify('v1.0.0',True,'v0.11.4')
            self.assertEqual(metadata['branch'],'main')
            self.assertFalse(metadata['prerelease']);self.assertEqual(metadata['make_latest'],'true')
            verify('v1.0.0',False,'v1.0.0')
            self.assertEqual(verify('v1.0.0', True, 'v0.11.4', branch='main')['branch'], 'main')
            verify('v1.0.0', False, 'v1.0.0', branch='main')
            verify('v1.0.0', False, 'v0.11.4', branch='dev')

if __name__=='__main__':unittest.main()
