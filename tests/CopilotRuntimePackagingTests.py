"""Verify the full and compatible app resources used for Windows release staging."""
import hashlib
import os
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))


@unittest.skipUnless(os.name == 'nt', 'Managed resource probe uses the Windows compiler')
class CopilotRuntimePackagingTests(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name)
        self.archive = self.root / 'runtime.zip'
        self.archive.write_bytes(b'known archive bytes')
        self.source = self.root / 'Fixture.cs'
        self.source.write_text('class Fixture { static void Main() {} }', encoding='utf-8')

    def compile_app(self, *, archive=False, download=None, ebao=True):
        compiler = Path(os.environ['WINDIR']) / 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
        resources = {}
        if ebao:
            resources['Dafeiyu.BundledEbao.zip'] = b'ebao archive'
            resources['Dafeiyu.BundledEbao.inventory.json'] = b'{}'
        if archive:
            resources['Dafeiyu.CopilotRuntimeArchive'] = self.archive.read_bytes()
        if download is not None:
            resources['Dafeiyu.CopilotRuntimeDownload'] = download
        inputs = []
        for name, contents in resources.items():
            path = self.root / name
            path.write_bytes(contents)
            inputs.append(f'/resource:{path},{name},private')
        subprocess.run([str(compiler), '/nologo', f'/out:{self.root / "桌面伙伴.exe"}',
                        str(self.source), *inputs], check=True, capture_output=True)

    def metadata(self):
        contents = self.archive.read_bytes()
        return f'{hashlib.sha256(contents).hexdigest()}\n{len(contents)}\n'.encode('ascii')

    def test_full_and_compatibility_resources_match_the_published_archive(self):
        from tools.runtime_package import validate_copilot_resources
        self.compile_app(archive=True)
        full_ebao = validate_copilot_resources(self.root, self.archive)
        self.assertEqual(len(full_ebao), 2)
        with self.assertRaises(ValueError):
            validate_copilot_resources(self.root, self.archive, compatibility=True)
        self.compile_app(download=self.metadata())
        compat_ebao = validate_copilot_resources(self.root, self.archive, compatibility=True)
        self.assertEqual(compat_ebao, full_ebao)
        validate_copilot_resources(self.root, compatibility=True)
        with self.assertRaises(ValueError):
            validate_copilot_resources(self.root, self.archive)

    def test_changed_archive_and_missing_ebao_fail_staging(self):
        from tools.runtime_package import validate_copilot_resources
        self.compile_app(download=self.metadata())
        self.archive.write_bytes(b'other archive bytes')
        with self.assertRaises(ValueError):
            validate_copilot_resources(self.root, self.archive, compatibility=True)
        self.compile_app(download=self.metadata(), ebao=False)
        with self.assertRaises(ValueError):
            validate_copilot_resources(self.root, self.archive, compatibility=True)


if __name__ == '__main__':
    unittest.main()
