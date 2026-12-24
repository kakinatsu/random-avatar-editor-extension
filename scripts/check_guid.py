"""パッケージ内の .meta の漏れ、GUIDの重複、既存のGUIDの変更を見つける。

  check_guid.py <比較元>    比較元（例: origin/main）から分岐した後のコミット済みの変更を調べる

GUIDをわざと変える場合は、環境変数 PR_BODY に「GUID変更OK: <パス>」の行を書く。フォルダを書くと、その中もすべて認める。
"""
import os
import re
import subprocess
import sys
from collections import defaultdict

ALLOW = re.compile(r"^[\s\-*]*GUID変更OK[:：]\s*`?(.+?)`?\s*$", re.MULTILINE)
GUID = re.compile(rb"^guid: ([0-9a-f]{32})\s*$", re.MULTILINE)


def git(*args, data=None):
    return subprocess.run(["git", *args], input=data, stdout=subprocess.PIPE, check=True).stdout


def is_ignored(path):
    """Unityが取り込まない名前（Documentation~ など）を含むか。"""
    return any(
        name.startswith(".") or name.endswith(("~", ".tmp")) or name.lower() == "cvs"
        for name in path.split("/")
    )


def read_packages(commit):
    """アセット（ファイルとフォルダ）のパスの集合と、.meta に書かれたGUIDを返す。"""
    assets, metas = set(), {}
    for entry in git("ls-tree", "-r", "-z", commit, "--", "Packages/").decode().split("\0"):
        if not entry:
            continue
        info, path = entry.split("\t", 1)
        if path.count("/") < 2 or is_ignored(path):
            continue
        if path.endswith(".meta"):
            metas[path[: -len(".meta")]] = info.split()[2]
        else:
            assets.add(path)
        # Packages/<パッケージID> 自体には .meta が付かない
        folder = path.rpartition("/")[0]
        while folder.count("/") >= 2:
            assets.add(folder)
            folder = folder.rpartition("/")[0]
    return assets, dict(zip(metas, read_guids(metas.values())))


def read_guids(blobs):
    output = git("cat-file", "--batch", data="".join(f"{blob}\n" for blob in blobs).encode())
    position = 0
    for _ in blobs:
        header_end = output.index(b"\n", position)
        size = int(output[position:header_end].split()[2])
        match = GUID.search(output, header_end + 1, header_end + 1 + size)
        yield match and match[1].decode()
        position = header_end + 1 + size + 1


def find_broken(assets, guids):
    """今の状態だけで分かる問題を返す。"""
    problems = [f"{path}: .meta がありません" for path in sorted(assets - guids.keys())]
    problems += [f"{path}.meta: 対応するファイルやフォルダがありません" for path in sorted(guids.keys() - assets)]
    problems += [f"{path}.meta: GUIDを読み取れません" for path, guid in sorted(guids.items()) if not guid]
    owners = defaultdict(list)
    for path, guid in sorted(guids.items()):
        if guid:
            owners[guid].append(path)
    problems += [f"GUID {guid} が重複しています: {', '.join(paths)}" for guid, paths in owners.items() if len(paths) > 1]
    return problems


def find_changed(old_guids, assets, guids):
    """既存のGUIDが変わったか、なくなったパスと、その説明を返す。GUIDを保った移動は問題にしない。"""
    remaining = set(guids.values())
    for path, old in sorted(old_guids.items()):
        if not old:
            continue
        if path in guids:
            if guids[path] and guids[path] != old:
                yield path, f"GUIDが変わっています（{old} → {guids[path]}）"
        elif old not in remaining and path not in assets:
            yield path, f"削除されたか、GUIDを変えて移動されています（{old}）"


def main(base):
    fork_point = git("merge-base", base, "HEAD").decode().strip()
    _, old_guids = read_packages(fork_point)
    assets, guids = read_packages("HEAD")
    allowed = [path.rstrip("/") for path in ALLOW.findall(os.environ.get("PR_BODY", ""))]

    broken = find_broken(assets, guids)
    rejected = []
    for path, reason in find_changed(old_guids, assets, guids):
        if any(path == item or path.startswith(item + "/") for item in allowed):
            print(f"承認済み: {path}: {reason}")
        else:
            rejected.append((path, reason))

    if broken:
        print("\n次の問題を直してください。")
        print("\n".join(f"- {problem}" for problem in broken))
    if rejected:
        print("\n既存のGUIDが失われています。利用者のアバターから設定が外れるため、元の .meta に戻してください。")
        print("\n".join(f"- {path}: {reason}" for path, reason in rejected))
        print("\nわざと変える場合だけ、理由と次の行をPRの本文に書いてください。フォルダのパスでまとめて書けます。")
        print("\n".join(f"GUID変更OK: {path}" for path, _ in rejected))
    if broken or rejected:
        sys.exit(1)
    print(f"問題はありません（{len(guids)}件の .meta を確認）。")


if __name__ == "__main__":
    if len(sys.argv) != 2:
        sys.exit(__doc__)
    main(sys.argv[1])
