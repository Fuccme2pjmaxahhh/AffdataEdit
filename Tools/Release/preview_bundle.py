import hashlib
import json
from pathlib import Path


def check_preview_bundle(prefix, root, entries=None):
    if prefix not in ("windows", "macos"):
        return
    assets = Path(__file__).resolve().parents[2] / "Assets"
    platforms = json.loads((assets / "Editor/PreviewTools/bundle.json").read_text(encoding="utf-8"))
    expected = {item["path"]: item["source"] for item in platforms[prefix]}
    names = {Path(item["path"]).name.lower() for files in platforms.values() for item in files}
    if entries is None:
        entries = []
        for file in root.rglob("*"):
            if file.name.lower() not in names or not file.is_file():
                continue
            if file.is_symlink():
                raise ValueError(f"Unexpected symlink: {file}")
            with file.open("rb") as stream:
                digest = hashlib.file_digest(stream, "sha256").hexdigest()
            entries.append({"path": file.relative_to(root).as_posix(), "sha256": digest,
                            "executable": bool(file.stat().st_mode & 0o111)})
    found = {e["path"]: e for e in entries if Path(e["path"]).name.lower() in names}
    if expected.keys() != found.keys():
        raise ValueError(f"Invalid {prefix} preview bundle: missing {sorted(expected.keys() - found.keys())}, "
                         f"unexpected {sorted(found.keys() - expected.keys())}")
    for path, source in expected.items():
        with (assets / source).open("rb") as stream:
            if hashlib.file_digest(stream, "sha256").hexdigest() != found[path]["sha256"]:
                raise ValueError(f"Packaged {path} differs from {source}")
        if prefix == "macos" and (not found[path].get("executable") or (root / path).stat().st_mode & 0o111 != 0o111):
            raise ValueError(f"Missing execute permissions: {path}")


if __name__ == "__main__":
    import sys

    check_preview_bundle(sys.argv[1], Path(sys.argv[2]))
