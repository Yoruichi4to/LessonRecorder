"""
Упаковка Mac-сборки в LessonRecorder.app и zip-архив (запускать на Windows после dotnet publish).

    python package_mac.py

Берёт publish/osx-arm64 и publish/osx-x64, собирает .app с Info.plist и иконкой,
и пакует в zip с правильными правами (исполняемый файл 755), чтобы на Mac программа запускалась.
"""
import os
import struct
import zipfile

ROOT = os.path.dirname(os.path.abspath(__file__))
PUBLISH = os.path.join(ROOT, "publish")
OUT = os.path.join(os.path.dirname(ROOT), "release", "mac")
VERSION = "3.0.1"
APP = "LessonRecorder.app"

INFO_PLIST = """<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
    <key>CFBundleName</key><string>LessonRecorder</string>
    <key>CFBundleDisplayName</key><string>Запись на вводный урок</string>
    <key>CFBundleIdentifier</key><string>com.lessonrecorder.app</string>
    <key>CFBundleExecutable</key><string>LessonRecorder</string>
    <key>CFBundleIconFile</key><string>app.icns</string>
    <key>CFBundlePackageType</key><string>APPL</string>
    <key>CFBundleShortVersionString</key><string>{v}</string>
    <key>CFBundleVersion</key><string>{v}</string>
    <key>LSMinimumSystemVersion</key><string>12.0</string>
    <key>NSHighResolutionCapable</key><true/>
    <key>NSPrincipalClass</key><string>NSApplication</string>
    <key>LSApplicationCategoryType</key><string>public.app-category.business</string>
</dict>
</plist>
""".format(v=VERSION)

EXECUTABLES = {"LessonRecorder", "createdump"}


def build_icns():
    chunks = b""
    for kind, size in (("ic07", 128), ("ic08", 256), ("ic09", 512)):
        with open(os.path.join(PUBLISH, "icon", "icon_%d.png" % size), "rb") as f:
            data = f.read()
        chunks += kind.encode("ascii") + struct.pack(">I", len(data) + 8) + data
    return b"icns" + struct.pack(">I", len(chunks) + 8) + chunks


def add_file(z, arcname, data, executable=False):
    info = zipfile.ZipInfo(arcname, date_time=(2026, 11, 19, 12, 0, 0))
    info.create_system = 3  # Unix — чтобы macOS прочитала права
    mode = 0o100755 if executable else 0o100644
    info.external_attr = mode << 16
    info.compress_type = zipfile.ZIP_DEFLATED
    z.writestr(info, data)


def add_dir(z, arcname):
    info = zipfile.ZipInfo(arcname.rstrip("/") + "/", date_time=(2026, 11, 19, 12, 0, 0))
    info.create_system = 3
    info.external_attr = (0o040755 << 16) | 0x10
    z.writestr(info, b"")


def package(rid, label, instructions):
    src = os.path.join(PUBLISH, rid)
    zip_path = os.path.join(OUT, "LessonRecorder-%s-mac-%s.zip" % (VERSION, label))
    top = "LessonRecorder-mac-%s/" % label
    icns = build_icns()

    with zipfile.ZipFile(zip_path, "w") as z:
        add_dir(z, top)
        for d in (APP, APP + "/Contents", APP + "/Contents/MacOS", APP + "/Contents/Resources"):
            add_dir(z, top + d)
        add_file(z, top + APP + "/Contents/Info.plist", INFO_PLIST.encode("utf-8"))
        add_file(z, top + APP + "/Contents/PkgInfo", b"APPL????")
        add_file(z, top + APP + "/Contents/Resources/app.icns", icns)

        for name in sorted(os.listdir(src)):
            full = os.path.join(src, name)
            if os.path.isdir(full) or name.endswith(".pdb"):
                continue
            with open(full, "rb") as f:
                add_file(z, top + APP + "/Contents/MacOS/" + name, f.read(), executable=name in EXECUTABLES)

        add_file(z, top + "Инструкция.txt", instructions.encode("utf-8"))

    print(zip_path, os.path.getsize(zip_path) // (1024 * 1024), "MB")


if __name__ == "__main__":
    os.makedirs(OUT, exist_ok=True)
    with open(os.path.join(ROOT, "Инструкция для Mac.txt"), encoding="utf-8") as f:
        text = f.read()
    package("osx-arm64", "apple-silicon", text)
    package("osx-x64", "intel", text)
