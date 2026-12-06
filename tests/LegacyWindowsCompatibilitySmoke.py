"""Apply a staged Windows release to published clients on a disposable x64 runner."""
import argparse
from contextlib import contextmanager
import hashlib
import os
from pathlib import Path
import re
import shutil
import subprocess
import tempfile
import time
from urllib.request import Request, urlopen
from zipfile import ZipFile

MIB = 1024 * 1024
RELEASES = "https://github.com/Eason4869/deskpet/releases/download"
RUNTIME = "DafeiyuDeskPet"
APP = "桌面伙伴.exe"
WORKER = "DeskPet.Update.exe"
UNINSTALL_KEY = r"Software\Microsoft\Windows\CurrentVersion\Uninstall\{3B63C162-076E-4B2F-BDCC-2572664875A9}_is1"
SILENT = ["/VERYSILENT", "/SUPPRESSMSGBOXES", "/NORESTART"]
# SHA-256 and sizes from the corresponding public GitHub Release assets.
PUBLISHED = {
    "1.0.10": (
        (289291187, "f9d9932b3adcadeeaad7ffb6ac698e236521eb6cc5b9d43c1aeaf8ba9dcc8b0a"),
        (278251334, "e1d1afdfb8e26050141f1db74458ce7e6db85635aeb11b9b878b2ed5dd7b06c0"),
    ),
    "1.0.11-dev.2": (
        (289521468, "2a96be91a8a7693fd85ee8c5d55e78addd3cb3db2e5cc8a27c8db52f4fea812d"),
        (278449761, "b8ab6085298fae65dbbe324c1a7f1a0ab42b13404d367c13e03d7705c1155c11"),
    ),
    "1.0.11": (
        (475580529, "61d133b33ca8e21ebbd2c86f281f9ae17ac956bb0f8c9e62e1d94f1d0915ead4"),
        (463198511, "68c743ce6e93db8e13ebe33d0d9f1ea1bc89857385b096e51b819452674a2f7f"),
    ),
    "1.0.12": (
        (289821897, "5b8641c364aac54176ee373afb5e19c74a5be1bdaf1bc48d93c33599f5b3c7c2"),
        (278646751, "e88ea8d88840ceac5416be9578597bfca4c703ada7c44392084a15adb783ebaa"),
    ),
}


@contextmanager
def temporary_directory(*, prefix, dir, cleanup_timeout=30):
    directory = tempfile.TemporaryDirectory(prefix=prefix, dir=dir)
    try:
        yield directory.name
    finally:
        # Inno's extracted uninstaller can retain its log briefly after the
        # launcher exits and registration disappears. Only retry sharing locks.
        deadline = time.monotonic() + cleanup_timeout
        while True:
            try:
                directory.cleanup()
                break
            except PermissionError as error:
                if getattr(error, 'winerror', None) not in (32, 33) or time.monotonic() >= deadline:
                    raise
                time.sleep(.1)


def staged_assets(options):
    assets = tuple(path.resolve(strict=True) for path in (options.portable, options.setup, options.full_setup))
    match = re.fullmatch(r"DeskPet-Windows-([0-9]+\.[0-9]+\.[0-9]+(?:-dev\.[1-9][0-9]*)?)\.zip", assets[0].name)
    if not match:
        raise ValueError(f"Expected DeskPet-Windows-<version>.zip, got {assets[0].name}")
    version = match.group(1)
    names = (f"DeskPet-Setup-{version}.exe", f"DeskPet-Windows-Setup-{version}.exe")
    for asset, name in zip(assets[1:], names):
        if asset.name != name:
            raise ValueError(f"Expected staged asset {name}, got {asset.name}")
    for asset in assets[:2]:
        if not 0 < asset.stat().st_size <= 300 * MIB:
            raise ValueError(f"{asset.name} exceeds the published clients' 300 MiB download limit or is empty.")
    primary_size = assets[2].stat().st_size
    if options.light_primary_setup:
        if not 0 < primary_size <= 300 * MIB:
            raise ValueError(f"{assets[2].name} must fit the 300 MiB limit to verify selection by name.")
    elif primary_size <= 300 * MIB:
        raise ValueError(f"{assets[2].name} must exceed 300 MiB to test selection of the compatible installer.")
    return version, assets


def extract_target(package, directory):
    directory.mkdir()
    with ZipFile(package) as archive:
        expanded = sum(entry.file_size for entry in archive.infolist())
        if expanded > 400 * MIB:
            raise ValueError(f"{package.name} expands to {expanded} bytes, above the 400 MiB legacy limit.")
        for name in (APP, WORKER):
            with archive.open(f"{RUNTIME}/{name}") as source, (directory / name).open("wb") as target:
                shutil.copyfileobj(source, target)


def download_published(root, version, name, pin):
    size, expected = pin
    target = root / name
    url = f"{RELEASES}/v{version}/{name}"
    request = Request(url, headers={"User-Agent": "DeskPet-Legacy-Windows-Smoke"})
    actual = hashlib.sha256()
    transferred = 0
    with urlopen(request, timeout=120) as response, target.open("wb") as output:
        while chunk := response.read(MIB):
            transferred += len(chunk)
            if transferred > size:
                raise ValueError(f"{name} exceeded its pinned published size.")
            actual.update(chunk)
            output.write(chunk)
    if transferred != size or actual.hexdigest() != expected:
        raise ValueError(f"{name} differs from its pinned published size or SHA-256.")
    print(f"PASS pinned published asset {name} ({size} bytes, SHA-256 {expected})", flush=True)
    return target


def legacy_asset(root, version, name, pin, archived_v1011):
    if version != "1.0.11" or archived_v1011 is None:
        return download_published(root, version, name, pin)

    asset = archived_v1011 / name
    size, expected = pin
    if asset.stat().st_size != size:
        raise ValueError(f"Archived {name} differs from its pinned published size.")
    with asset.open("rb") as source:
        actual = hashlib.file_digest(source, "sha256").hexdigest()
    if actual != expected:
        raise ValueError(f"Archived {name} differs from its pinned published SHA-256.")
    print(f"PASS pinned archived asset {name} ({size} bytes, SHA-256 {expected})", flush=True)
    return asset


def install_registrations():
    import winreg

    for hive in (winreg.HKEY_CURRENT_USER, winreg.HKEY_LOCAL_MACHINE):
        for view in (winreg.KEY_WOW64_64KEY, winreg.KEY_WOW64_32KEY):
            try:
                with winreg.OpenKey(hive, UNINSTALL_KEY, 0, winreg.KEY_READ | view) as key:
                    try:
                        yield winreg.QueryValueEx(key, "InstallLocation")[0]
                    except FileNotFoundError:
                        yield ""
            except FileNotFoundError:
                continue


def registered_at(location):
    return any(entry and Path(entry).resolve() == location for entry in install_registrations())


def exercise(root, version, pins, runner, target, target_version, assets, archived_v1011):
    package = legacy_asset(root, version, f"DeskPet-Windows-{version}.zip", pins[0], archived_v1011)
    # The lightweight installer and ZIP are the matching source build variants from 1.0.12.
    setup_prefix = "DeskPet-Setup" if version == "1.0.12" else "DeskPet-Windows-Setup"
    installer = legacy_asset(root, version, f"{setup_prefix}-{version}.exe", pins[1], archived_v1011)

    with ZipFile(package) as archive:
        archive.extractall(root)
    original = root / RUNTIME
    portable = root / "portable"
    shutil.copytree(original, portable)
    common = [str(runner), version, target_version]
    inputs = [str(asset) for asset in assets]
    subprocess.run(
        [*common, str(portable), str(original), str(target), "portable", *inputs],
        check=True, timeout=600,
    )

    if list(install_registrations()):
        raise RuntimeError("Run the installed-upgrade smoke on a disposable Windows runner without an existing DeskPet installation.")
    installed = root / "installed"
    try:
        subprocess.run(
            [str(installer), *SILENT, "/SP-", "/NOCLOSEAPPLICATIONS", "/NORESTARTAPPLICATIONS",
             f"/DIR={installed}", "/TASKS=", f"/LOG={root / 'install.log'}"],
            check=True, timeout=600,
        )
        subprocess.run(
            [*common, str(installed), str(original), str(target), "installed", *inputs],
            check=True, timeout=600,
        )
    finally:
        if registered_at(installed):
            uninstaller = installed / "unins000.exe"
            subprocess.run([str(uninstaller), *SILENT, f"/LOG={root / 'uninstall.log'}"], check=True, timeout=300)
            if registered_at(installed):
                raise RuntimeError(f"Test's temporary installation remains registered at {installed}.")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--portable", required=True, type=Path, help="Staged compatible portable ZIP.")
    parser.add_argument("--setup", required=True, type=Path, help="Staged legacy-compatible setup EXE.")
    parser.add_argument("--full-setup", required=True, type=Path, help="Staged full setup EXE, also present in release metadata.")
    parser.add_argument("--light-primary-setup", action="store_true",
                        help="Expect the primary setup to fit the legacy size cap as well.")
    parser.add_argument("--work-directory", required=True, type=Path, help="Short writable path on a disposable Windows runner.")
    parser.add_argument("--archived-v1011", type=Path, help="Original Windows CI artifact contents for the retired v1.0.11 release.")
    parser.add_argument("--source-version", action="append", choices=PUBLISHED,
                        help="Published version to upgrade. Repeat to test several versions.")
    options = parser.parse_args()

    target_version, assets = staged_assets(options)
    if os.name != "nt":
        parser.error("A disposable x64 Windows runner with .NET Framework 4.8 is required.")
    if list(install_registrations()):
        parser.error("The installed-upgrade smoke requires a disposable runner without an existing DeskPet installation.")
    compiler = Path(os.environ["WINDIR"]) / "Microsoft.NET/Framework64/v4.0.30319/csc.exe"
    with temporary_directory(prefix="deskpet-legacy-", dir=options.work_directory.resolve()) as work:
        root = Path(work)
        target = root / "target"
        extract_target(assets[0], target)
        runner = root / "CompatibilitySmoke.exe"
        subprocess.run([
            str(compiler), "/nologo", "/codepage:65001", "/reference:System.Net.Http.dll",
            "/reference:System.Web.Extensions.dll", f"/out:{runner}",
            str(Path(__file__).with_suffix(".cs")),
        ], check=True, timeout=30)
        sources = options.source_version or ("1.0.10", "1.0.11-dev.2", "1.0.11")
        for version in sources:
            with temporary_directory(prefix=f"{version}-", dir=root) as fixture:
                exercise(Path(fixture), version, PUBLISHED[version], runner, target, target_version, assets, options.archived_v1011)


if __name__ == "__main__":
    main()
