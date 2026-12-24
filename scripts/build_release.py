"""ツールごとの配布ZIPを作る。

  build_release.py <出力先>    <出力先>/<ID>-<version>/ に、各ツールのZIPと package.json を作る

index.json とページは .github/workflows/pages.yml が site/ の設定から作る。
"""
import json
import os
import re
import sys
import tomllib
import zipfile
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
# パッケージ直下にある、利用者に配らないもの（開発用のテスト）
EXCLUDED = {"Tests", "Tests.meta", "Tests~"}
PACKAGES = sorted(path.parent for path in (ROOT / "Packages").glob("*/package.json"))
REPO = os.environ.get("GITHUB_REPOSITORY", "kakinatsu/random-avatar-editor-extension")


def read_json(path):
    return json.loads(path.read_text(encoding="utf-8"))


def write_json(path, data):
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(json.dumps(data, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")


def release_notes(package, version):
    changelog = (package / "CHANGELOG.md").read_text(encoding="utf-8")
    section = re.search(rf"^## {re.escape(version)}\n(.*?)(?=^## |\Z)", changelog, re.M | re.S)
    if not section:
        sys.exit(f"{package.name}: CHANGELOG.md に {version} の見出しがありません。")
    return section[1].strip() + "\n"


def listed_packages():
    source = tomllib.loads((ROOT / "site" / "source.toml").read_text(encoding="utf-8"))
    return {name for entry in source["github"] if entry["repo"] == REPO for name in entry["packages"]}


def build_zips(out):
    listed = listed_packages()
    license_text = (ROOT / "LICENSE.md").read_bytes()
    for package in PACKAGES:
        manifest = read_json(package / "package.json")
        if manifest["name"] != package.name:
            sys.exit(f"{package.name}: フォルダ名と package.json の name が違います。")
        if package.name not in listed:
            sys.exit(f"{package.name}: site/source.toml の packages に書かれていません。")
        if (package / "LICENSE.md").read_bytes() != license_text:
            sys.exit(f"{package.name}: LICENSE.md がリポジトリ直下のものと違います。")
        tag = f"{manifest['name']}-{manifest['version']}"
        notes = release_notes(package, manifest["version"])
        manifest["url"] = f"https://github.com/{REPO}/releases/download/{tag}/{tag}.zip"
        write_json(out / tag / "package.json", manifest)
        # package.json をZIPの直下に置く
        with zipfile.ZipFile(out / tag / f"{tag}.zip", "w", zipfile.ZIP_DEFLATED) as archive:
            for file in sorted(p for p in package.rglob("*") if p.is_file()):
                path = file.relative_to(package)
                if path.parts[0] not in EXCLUDED:
                    archive.write(file, path.as_posix())
        (out / f"{tag}.title").write_text(f"{manifest['displayName']} {manifest['version']}", encoding="utf-8")
        (out / f"{tag}.md").write_text(notes, encoding="utf-8")
        print(tag)


if __name__ == "__main__":
    if len(sys.argv) != 2:
        sys.exit(__doc__)
    build_zips(Path(sys.argv[1]))
