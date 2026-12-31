#!/usr/bin/env python3
"""Builds the browser extensions from extension/:
  build/extension-chrome/   + build/NexonicExtension-<version>.zip      (Chrome, Edge, Brave, Vivaldi, Opera)
  build/extension-firefox/  + build/NexonicFirefoxAddon-<version>.xpi   (Firefox)
  build/store/              store uploads: Chrome Web Store and Edge Add-ons zips (no "key": the store gives the ID),
                            addons.mozilla.org zip and a source zip for its review (see docs/STORES.md)
"""
import json, re, shutil, sys, zipfile
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
SRC = ROOT / "extension"
OUT = ROOT / "build"
VERSION = (ROOT / "VERSION").read_text(encoding="utf-8").strip()
FIREFOX_ID = "{dec29d70-4c6f-43f7-aacd-af2ae04cd4c2}"
SKIP = {"package.json", "package-lock.json", "node_modules"}  # and the tests


def copy(dest: Path):
    if dest.exists():
        shutil.rmtree(dest)
    shutil.copytree(SRC, dest, ignore=lambda d, names: [n for n in names if n in SKIP or n.endswith(".test.js")])
    (dest / "background.js").write_text(for_version((SRC / "background.js").read_text(encoding="utf-8")), encoding="utf-8")


def for_version(background: str) -> str:
    """The background script knows the version it was built for (BUILT_FOR), to notice a copy left over from before an update."""
    if background.count('"__VERSION__"') != 1:
        raise SystemExit("background.js must have one BUILT_FOR version")
    return background.replace('"__VERSION__"', json.dumps(VERSION))


def firefox_background() -> str:
    """posts.js + helpers.js + adblock.js + background.js as one classic script, checked to name every import it removes."""
    background = (SRC / "background.js").read_text(encoding="utf-8")
    imports = re.findall(r'^import\s*\{(.*?)\}\s*from\s*"\./([\w-]+\.js)";', background, flags=re.S | re.M)
    # Imported for what they do, not for names (posts.js, a classic script the pages load too): joined first, as they are.
    modules = [(m, (SRC / m).read_text(encoding="utf-8")) for m in re.findall(r'^import\s*"\./([\w-]+\.js)";', background, flags=re.M)]
    for names, module in imports:
        text = (SRC / module).read_text(encoding="utf-8")
        if re.search(r"^import ", text, flags=re.M):
            raise SystemExit(f"{module} imports other modules; the Firefox build only joins single-file modules")
        exported = set(re.findall(r"^export\s+(?:async\s+)?(?:function|const|let|class)\s+(\w+)", text, flags=re.M))
        missing = {n.strip() for n in names.split(",") if n.strip()} - exported
        if missing:
            raise SystemExit(f"Firefox build: {module} does not export {sorted(missing)}")
        modules.append((module, re.sub(r"^export ", "", text, flags=re.M)))
    body = re.sub(r'^import\s*\{.*?\}\s*from\s*"[^"]+";\n', "", background, flags=re.S | re.M)
    body = re.sub(r'^import\s*"[^"]+";[^\n]*\n', "", body, flags=re.M)
    if re.search(r"^import ", body, flags=re.M):
        raise SystemExit("Firefox build: background.js has an import this build can't join")
    names = ", ".join(m for m, _ in modules)
    return f"// Built from {names} and background.js\n" + "\n".join(t for _, t in modules) + "\n" + body


def zip_dir(folder: Path, target: Path):
    target.unlink(missing_ok=True)
    with zipfile.ZipFile(target, "w", zipfile.ZIP_DEFLATED) as z:
        for f in sorted(folder.rglob("*")):
            if f.is_file():
                z.write(f, f.relative_to(folder).as_posix())


def main():
    OUT.mkdir(exist_ok=True)
    manifest = json.loads((SRC / "manifest.json").read_text(encoding="utf-8"))
    manifest["version"] = VERSION

    chrome = OUT / "extension-chrome"
    copy(chrome)
    (chrome / "manifest.json").write_text(json.dumps(manifest, indent=2) + "\n", encoding="utf-8")
    zip_dir(chrome, OUT / f"NexonicExtension-{VERSION}.zip")

    firefox = OUT / "extension-firefox"
    copy(firefox)
    m = dict(manifest)
    m.pop("key", None)
    m.pop("minimum_chrome_version", None)
    m["permissions"] = [p for p in m["permissions"] if p != "downloads.ui"]  # Firefox has no switch for its download list
    # Firefox 128 (the oldest supported: the YouTube script runs in the page's own world) does not know match_origin_as_fallback.
    m["content_scripts"] = [{k: v for k, v in c.items() if k != "match_origin_as_fallback"} for c in m["content_scripts"]]
    # Firefox runs the background as a page script: join every module the background imports, then the background
    # itself, into one classic script (the import lines go, the modules' own exports become plain declarations).
    (firefox / "background.js").write_text(for_version(firefox_background()), encoding="utf-8")
    m["background"] = {"scripts": ["background.js"]}
    m["browser_specific_settings"] = {
        "gecko": {"id": FIREFOX_ID, "strict_min_version": "128.0", "data_collection_permissions": {"required": ["none"]}}
    }
    (firefox / "manifest.json").write_text(json.dumps(m, indent=2) + "\n", encoding="utf-8")
    zip_dir(firefox, OUT / f"NexonicFirefoxAddon-{VERSION}.xpi")

    # Store uploads. The stores assign their own extension ID, so the development "key" is left out; the browser helper
    # accepts the store IDs listed in NativeMessaging.AllowedExtensionIds once they are known.
    store = OUT / "store"
    if store.exists():
        shutil.rmtree(store)
    store.mkdir()
    upload = store / "chromium"
    shutil.copytree(chrome, upload)
    m = dict(manifest)
    m.pop("key", None)
    (upload / "manifest.json").write_text(json.dumps(m, indent=2) + "\n", encoding="utf-8")
    zip_dir(upload, store / f"NexonicExtension-chrome-web-store-{VERSION}.zip")
    zip_dir(upload, store / f"NexonicExtension-edge-add-ons-{VERSION}.zip")
    shutil.rmtree(upload)
    zip_dir(firefox, store / f"NexonicFirefoxAddon-amo-{VERSION}.zip")
    # addons.mozilla.org asks for the source when an upload's code was combined: background.js is helpers.js plus
    # background.js, built by this script.
    with zipfile.ZipFile(store / f"NexonicFirefoxAddon-amo-source-{VERSION}.zip", "w", zipfile.ZIP_DEFLATED) as z:
        for f in sorted(SRC.rglob("*")):
            if f.is_file() and "node_modules" not in f.parts:
                z.write(f, ("extension" / f.relative_to(SRC)).as_posix())
        z.write(Path(__file__), "scripts/build-extensions.py")
        z.write(ROOT / "VERSION", "VERSION")
        z.writestr("BUILD.txt", "Build: python3 scripts/build-extensions.py (Python 3.8+, no other tools). The add-on is build/extension-firefox.\n")
    print(f"Built the Chrome extension and the Firefox add-on {VERSION} in {OUT}")


if __name__ == "__main__":
    sys.exit(main())
