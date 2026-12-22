"""Low-disk alternative after dotnet publish. Reuse only the locked Windows iOS runtime."""
import hashlib
import shutil
import sys
import zipfile
from pathlib import Path


def digest(path):
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


base, sums, application, output = map(Path, sys.argv[1:])
known = {line.split(None, 1)[1]: line.split()[0] for line in sums.read_text().splitlines()}
for path in (base, Path("tools/ios/package-lock.json"), Path("packaging/node-runtime/package-lock.json")):
    if known.get(path.as_posix()) != digest(path):
        raise RuntimeError(f"Unverified cache or dependency change: {path}")
    print("SHA256 OK", path)
with zipfile.ZipFile(base) as cache:
    for file in ("usb.mjs", "wired.mjs", "package.json", "package-lock.json"):
        source = Path("tools/ios") / file
        if cache.read(source.as_posix()) != source.read_bytes():
            raise RuntimeError(f"Runtime changed: {file}")
        print("Identical", source)
    with zipfile.ZipFile(output, "x", zipfile.ZIP_DEFLATED, compresslevel=5) as target:
        for file in application.rglob("*"):
            if file.is_file() and file.relative_to(application).parts[0] not in ("tools", "samples"):
                target.write(file, file.relative_to(application))
        target.write("tools/verify.mjs")
        for sample in ("PageFlow", "DeviceInfo", "Replays"):
            for path in Path("samples", sample).rglob("*"):
                if path.is_file() and not path.name.startswith("."):
                    target.write(path)
        for name in cache.namelist():
            if name.startswith("tools/ios/") and not name.endswith("/"):
                with cache.open(name) as src, target.open(name, "w") as dst:
                    shutil.copyfileobj(src, dst)
print("Reused tools/ios only. New executable directory:", application)
print("Windows ZIP created", output)
