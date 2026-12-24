"""Markdownにある、リポジトリ内のファイルへのリンク切れを見つける。

  check_links.py

外部のURLと、見出しへのリンク（#以降）は調べない。
site/content/ のリンクは公開ページのURLを指すため、対象から外す。
"""
import posixpath
import re
import subprocess
import sys
from pathlib import Path
from urllib.parse import unquote

ROOT = Path(__file__).resolve().parent.parent

# リンクとして表示されない部分
IGNORED = re.compile(
    r"^(?P<indent>[ \t>]*)(?P<fence>`{3,}|~{3,})[^\n]*\n.*?(?:^[ \t>]*(?P=fence)[`~]*[ \t]*$|\Z)"  # コードブロック
    r"|<!--.*?-->"
    r"|(?<!`)(?P<ticks>`+)(?!`)[^\n]*?(?<!`)(?P=ticks)(?!`)",  # 文中のコード
    re.M | re.S,
)
LINK = re.compile(
    r"\]\(\s*(?P<inline><[^>\n]*>|(?:[^\s()]|\([^\s()]*\))+)"  # [文字](リンク先)
    r"|^ {0,3}\[[^\]\n]+\]:\s*(?P<reference><[^>\n]*>|\S+)"  # [名前]: リンク先
    r"|<[a-z][^>]*?\s(?:href|src)=[\"'](?P<html>[^\"']*)[\"']",
    re.M | re.I,
)
EXTERNAL = re.compile(r"[a-z][a-z0-9+.\-]*:|//", re.I)


def list_files():
    """コミット済みのファイルと、これから追加するファイルを返す。大文字と小文字は区別する。"""
    output = subprocess.run(
        ["git", "ls-files", "-z", "--cached", "--others", "--exclude-standard"],
        cwd=ROOT, stdout=subprocess.PIPE, check=True,
    ).stdout.decode()
    return {name for name in output.split("\0") if name and (ROOT / name).is_file()}


def find_links(text):
    """行番号とリンク先を返す。"""
    text = IGNORED.sub(lambda match: "\n" * match[0].count("\n"), text)
    for match in LINK.finditer(text):
        target = match["inline"] or match["reference"] or match["html"] or ""
        yield text.count("\n", 0, match.start()) + 1, target.strip("<>")


def resolve(source, target):
    """リンク先を、リポジトリの一番上からのパスにする。調べなくてよいリンクなら None を返す。"""
    if EXTERNAL.match(target):
        return None
    path = unquote(re.split(r"[?#]", target, maxsplit=1)[0])
    if not path:
        return None
    base = "" if path.startswith("/") else posixpath.dirname(source)
    return posixpath.normpath(posixpath.join(base, path.lstrip("/")))


def main():
    files = list_files()
    existing = files | {parent.as_posix() for name in files for parent in Path(name).parents}
    documents = sorted(name for name in files if name.endswith(".md") and not name.startswith("site/content/"))
    broken = []
    checked = 0
    for source in documents:
        for line, target in find_links((ROOT / source).read_text(encoding="utf-8")):
            path = resolve(source, target)
            if path is None:
                continue
            checked += 1
            if path not in existing:
                broken.append(f"{source}:{line}: リンク先がありません: {target}")
    if broken:
        print("\n".join(broken))
        sys.exit(1)
    print(f"リンク切れはありません（{len(documents)}ファイル、{checked}件のリンクを確認）。")


if __name__ == "__main__":
    main()
