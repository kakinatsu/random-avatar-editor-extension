"""各ツールの依存パッケージがそろうかを、空のプロジェクトに実際に導入して確かめる。

  check_dependencies.py <vrc-get> <index.json>

使うのは、手元の Packages/ にあるツール、index.json に載っている依存パッケージ、VRChat公式の2つのリポジトリだけ。
index.json は、site/source.toml からvpmrepo-neobuilderで作ったものを渡す。
"""
import os
import subprocess
import sys
import tempfile
from pathlib import Path

from build_release import PACKAGES, read_json, write_json

UNITY = "m_EditorVersion: 2022.3.22f1\n"


def run(vrc_get, home, *args):
    env = {**os.environ, "XDG_DATA_HOME": str(home)}
    result = subprocess.run([vrc_get, *args], env=env, stdout=subprocess.PIPE, stderr=subprocess.STDOUT, text=True)
    return result.returncode, result.stdout


def setup(vrc_get, home, index):
    # 公開済みのツールを除き、手元の内容だけを使う
    listing = read_json(index)
    for package in PACKAGES:
        listing["packages"].pop(package.name, None)
    write_json(home / "index.json", {"repo": listing})  # vrc-getが手元のファイルに求める形

    commands = [("repo", "add", home / "index.json"), *(("user-package", "add", p) for p in PACKAGES), ("update",)]
    for command in commands:
        code, output = run(vrc_get, home, *map(str, command))
        if code:
            sys.exit(f"vrc-get {command[0]} に失敗しました。\n{output}")
    # リポジトリを読めなくてもvrc-getは成功扱いにするので、エラーの行（e: で始まる）で見分ける
    if any(line.startswith("e:") for line in output.splitlines()):
        sys.exit(f"リポジトリを取得できません。接続の失敗なら、時間をおいて再実行してください。\n{output}")


def install(vrc_get, home, project, versions):
    """projectにversions（IDとバージョンの辞書）を順に導入し、失敗したときの出力を返す。成功したら空文字を返す。"""
    (project / "Assets").mkdir(parents=True)
    (project / "Packages").mkdir()
    (project / "ProjectSettings").mkdir()
    (project / "ProjectSettings" / "ProjectVersion.txt").write_text(UNITY, encoding="utf-8")
    for name, version in versions.items():
        # バージョンを省くと、アルファ版やベータ版が候補から外れて見つからない
        code, output = run(vrc_get, home, "install", name, version, "--yes", "--no-update", "--project", str(project))
        # 競合があっても --yes では導入が進み、成功扱いになる。競合の見出しは ** で始まる
        if code or any(line.startswith("**") for line in output.splitlines()):
            return output
    return ""


def main(vrc_get, index):
    vrc_get = str(Path(vrc_get).resolve())
    tools = {package.name: read_json(package / "package.json")["version"] for package in PACKAGES}
    failed = False
    with tempfile.TemporaryDirectory() as temp:
        home = Path(temp)
        setup(vrc_get, home, Path(index))
        for label, targets in [*((name, {name: version}) for name, version in tools.items()), ("全ツールを同時に導入", tools)]:
            project = home / "projects" / label
            error = install(vrc_get, home, project, targets)
            if error:
                failed = True
                print(f"::error::{label}: 依存パッケージがそろいません。\n{error}")
            else:
                locked = read_json(project / "Packages" / "vpm-manifest.json")["locked"]
                versions = ", ".join(f"{name} {package['version']}" for name, package in locked.items() if name not in tools)
                print(f"{label}: OK（{versions or '依存なし'}）")
    sys.exit(failed)


if __name__ == "__main__":
    if len(sys.argv) != 3:
        sys.exit(__doc__)
    main(*sys.argv[1:])
