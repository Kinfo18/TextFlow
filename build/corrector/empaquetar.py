"""python empaquetar.py <folder> <zip>: a zip that only depends on the contents (fixed dates, sorted entries)."""
import pathlib, sys, zipfile

folder, target = pathlib.Path(sys.argv[1]), pathlib.Path(sys.argv[2])
names = sorted(path.relative_to(folder).as_posix() for path in folder.rglob("*") if path.is_file())
with zipfile.ZipFile(target, "w") as archive:
    for name in names:
        entry = zipfile.ZipInfo(name, (2026, 1, 1, 0, 0, 0))
        entry.compress_type = zipfile.ZIP_DEFLATED
        archive.writestr(entry, (folder / name).read_bytes(), compresslevel=9)
size = sum((folder / name).stat().st_size for name in names)
print(f"{len(names)} files, {size} bytes unpacked, {target.stat().st_size} bytes zipped")
