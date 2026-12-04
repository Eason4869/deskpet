"""Apply staged Windows 1.0.11 assets to both published clients on a disposable x64 runner."""
import argparse
import hashlib
import os
from pathlib import Path
import shutil
import subprocess
import tempfile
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
        (289521468, "2a96be91a8a7693fd85ee8c5d55e78addd3cb3db2e5cc8db52f4fea812d"),
        (278449761, "b8ab6085298fae65dbbe324c1a7f1a0ab42b13404d367c13e03d7705c1155c11"),
    ),
}


def staged_assets(options):
    assets = tuple(path.resolve(strict=True) for path in (options.portable, options.setup, options.full_setup))
    names = ("DeskPet-Windows-1.0.11.zip", "DeskPet-Setup-1.0.11.exe", "DeskPet-Windows-Setup-1.0.11.exe")
    for asset, name in zip(assets, names):
        if asset.name != name:
            raise ValueError(f"Expected staged asset {name}, got {asset.name}")
    for asset in assets[:2]:
        if not 0 < asset.stat().st_size <= 300 * MIB:
            raise ValueError(f"{asset.name} exceeds the published clients' 300 MiB download limit or is empty.")
    if assets[2].stat().st_size <= 300 * MIB:
        raise ValueError(f"{assets[2].name} must exceed 300 MiB to test selection of the compatible installer.")
    return assets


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


def exercise(root, version, pins, runner, target, assets):
    root.mkdir()
    package = download_published(root, version, f"DeskPet-Windows-{version}.zip", pins[0])
    installer = download_published(root, version, f"DeskPet-Windows-Setup-{version}.exe", pins[1])

    with ZipFile(package) as archive:
        archive.extractall(root)
    original = root / RUNTIME
    portable = root / "portable"
    shutil.copytree(original, portable)
    common = [str(runner), version]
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
    parser.add_argument("--work-directory", required=True, type=Path, help="Short writable path on a disposable Windows runner.")
    options = parser.parse_args()

    assets = staged_assets(options)
    if os.name != "nt":
        parser.error("A disposable x64 Windows runner with .NET Framework 4.8 is required.")
    if list(install_registrations()):
        parser.error("The installed-upgrade smoke requires a disposable runner without an existing DeskPet installation.")
    compiler = Path(os.environ["WINDIR"]) / "Microsoft.NET/Framework64/v4.0.30319/csc.exe"
    with tempfile.TemporaryDirectory(prefix="deskpet-legacy-", dir=options.work_directory.resolve()) as work:
        root = Path(work)
        target = root / "target"
        extract_target(assets[0], target)
        runner = root / "CompatibilitySmoke.exe"
        subprocess.run([
            str(compiler), "/nologo", "/codepage:65001", "/reference:System.Net.Http.dll",
            "/reference:System.Web.Extensions.dll", f"/out:{runner}",
            str(Path(__file__).with_suffix(".cs")),
        ], check=True, timeout=30)
        for version, pins in PUBLISHED.items():
            exercise(root / version, version, pins, runner, target, assets)


if __name__ == "__main__":
    main()
