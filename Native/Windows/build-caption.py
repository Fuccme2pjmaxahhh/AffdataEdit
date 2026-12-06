"""Rebuild the embedded Win64 caption plug-in in an x64 Native Tools prompt."""
from pathlib import Path
import shutil
import subprocess
import tempfile

source = Path(__file__).resolve().parent
assets = source.parents[1] / "Assets"
icon = assets / "Editor/WindowsTitleBar.ico.bytes"
target = assets / "Plugins/AffdataWindowCaption.dll"

with tempfile.TemporaryDirectory(prefix="affdata-caption-") as directory:
    build = Path(directory)
    (build / "caption.rc").write_text(f'201 ICON "{icon.as_posix()}"\n', encoding="utf-16")
    subprocess.run(["rc", "/nologo", "caption.rc"], cwd=build, check=True)
    subprocess.run([
        "cl", "/nologo", "/W4", "/WX", "/std:c++17", "/EHsc", "/O2", "/MT", "/LD", "/guard:cf",
        str(source / "WindowCaption.cpp"), "caption.res", "user32.lib", "comctl32.lib", "shell32.lib", "windowsapp.lib", "dwmapi.lib", "cabinet.lib", "gdi32.lib",
        "/link", "/machine:x64", "/Brepro", f"/out:{target.name}",
    ], cwd=build, check=True)
    shutil.copyfile(build / target.name, target)
