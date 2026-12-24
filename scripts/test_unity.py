"""全ツールのコンパイルとテストを、手元のUnity 2022.3.22f1で実行する。

  test_unity.py <プロジェクト>

<プロジェクト> には、VCCかALCOMで全ツールの依存パッケージを入れたアバタープロジェクトを渡す。
このプロジェクトは読むだけで、変更しない。unity-test/ に検査用のプロジェクトを作り、そこで実行する。

Unityは、必ずUnity CLI（unity コマンド）から起動する。AIがUnityを動かすときは、CLIなどUnityが指定する方法を使うことが、
Unityの利用規約（17.2(ff)、26条）で求められているため。
"""
import shutil
import subprocess
import sys
import xml.etree.ElementTree as ET
from pathlib import Path

from build_release import PACKAGES, ROOT, read_json, write_json

UNITY_VERSION = "2022.3.22f1"
WORK = ROOT / "unity-test"
TEST_RESULTS = WORK / "test-results.xml"
# Tests~ のテストは、この名前のプロジェクトでしか動かず、すぐ上の .ValidationResults に結果を書く
PROJECT = WORK / ".ValidationProject"
RESULTS = WORK / ".ValidationResults"
# Tests~ のテスト。実行するクラスと、結果のファイル
VALIDATIONS = {
    "dev.colnatsu.animation-clip-reference-swapper": ("AnimationClipReferenceSwapperValidation", "animation-results.txt"),
    "dev.colnatsu.folder-name-resolver": ("FolderNameResolverValidation", "results.txt"),
}
# Tests~ のテストを、Test Runnerから呼ぶコード。unity run は、呼んだメソッドが戻るとUnityを終了するので、
# Folder Name Resolverのように、そのあとも続くテストが途中で切れる
BRIDGE = """using System.Collections;
using UnityEngine.TestTools;

public class ValidationBridge
{
%s
}
"""
BRIDGE_TEST = "    [UnityTest] public IEnumerator Run%s() { %s.Run(); while (true) yield return null; }"


def check_source(source):
    if source.is_relative_to(WORK):
        sys.exit("検査用に作られたプロジェクトは渡せません。元のプロジェクトを渡してください。")
    version = source / "ProjectSettings" / "ProjectVersion.txt"
    if not version.is_file():
        sys.exit(f"{source} はUnityプロジェクトではありません。")
    if f"m_EditorVersion: {UNITY_VERSION}\n" not in version.read_text(encoding="utf-8"):
        sys.exit(f"{source} はUnity {UNITY_VERSION} のプロジェクトではありません。")
    tools = {package.name for package in PACKAGES}
    needed = {name for package in PACKAGES for name in read_json(package / "package.json").get("vpmDependencies", {})} - tools
    missing = sorted(name for name in needed if not (source / "Packages" / name / "package.json").is_file())
    if missing:
        sys.exit("VCCかALCOMで、次のパッケージをプロジェクトに入れてください。\n" + "\n".join(missing))
    for name in sorted(needed):
        print(f"{name} {read_json(source / 'Packages' / name / 'package.json')['version']}")


def prepare(source):
    """検査用のプロジェクトを作り直す。2回目から速くなるように、Library だけは残す。"""
    for path in (PROJECT / "Assets", PROJECT / "Packages", PROJECT / "ProjectSettings", RESULTS):
        if path.exists():
            shutil.rmtree(path)
    shutil.copytree(source / "ProjectSettings", PROJECT / "ProjectSettings")
    # 導入済みのツールは写さず、このリポジトリのものだけを使う
    shutil.copytree(source / "Packages", PROJECT / "Packages", ignore=shutil.ignore_patterns("dev.colnatsu.*", ".git"))
    editor = PROJECT / "Assets" / "Editor"
    editor.mkdir(parents=True)
    for package in PACKAGES:
        shutil.copytree(package, PROJECT / "Packages" / package.name)
        for script in package.glob("Tests~/*.cs"):
            shutil.copy(script, editor)
    manifest = PROJECT / "Packages" / "manifest.json"
    data = read_json(manifest)
    data["dependencies"].setdefault("com.unity.test-framework", "1.1.33")
    write_json(manifest, data)
    # 「衣装の小物だけ動かすくん」のテストは、この目印があるプロジェクトでしか動かない
    (PROJECT / "SkinnedMeshAdjuster-P0-validation.txt").touch()


def missing_assemblies():
    """コンパイルされなかったasmdefの名前を返す。"""
    built = PROJECT / "Library" / "ScriptAssemblies"
    names = [read_json(path)["name"] for package in PACKAGES for path in package.rglob("*.asmdef")]
    return [name for name in names if not (built / f"{name}.dll").is_file()]


def run_test_runner(unity):
    """全ツールをコンパイルし、Test Runnerのテストを実行する。問題の説明を返す。なければ空文字を返す。"""
    TEST_RESULTS.unlink(missing_ok=True)
    code = subprocess.run([unity, "test", str(PROJECT), "--mode", "EditMode", "--output", str(TEST_RESULTS)]).returncode
    if not TEST_RESULTS.is_file():
        return f"コンパイルエラーなどで、テストを実行できませんでした（終了コード {code}）。"
    if missing := missing_assemblies():
        return f"コンパイルされていません: {', '.join(missing)}"
    result = ET.parse(TEST_RESULTS).getroot()
    print(f"Test Runner: 成功 {result.get('passed')}、失敗 {result.get('failed')}、スキップ {result.get('skipped')}")
    # テストが1つも見つからなくても成功扱いになるので、テストのあるツールがすべて実行されたかを確かめる
    ran = {suite.get("name") for suite in result.iter("test-suite") if suite.get("type") == "Assembly"}
    expected = {read_json(path)["name"] + ".dll" for package in PACKAGES for path in package.glob("Tests/**/*.asmdef")}
    if expected - ran:
        return f"実行されなかったテストがあります: {', '.join(sorted(expected - ran))}"
    failed = [f"FAIL {case.get('fullname')}: {case.findtext('failure/message', '').strip()}" for case in result.iter("test-case") if case.get("result") == "Failed"]
    if code or failed:
        return "\n".join([f"失敗しました（終了コード {code}）。詳細: {TEST_RESULTS}", *failed])
    return ""


def write_bridge():
    # 先に置くと、Test Runnerのテストと一緒に実行され、Unityが途中で終了する
    tests = [BRIDGE_TEST % (name, name) for name, _ in VALIDATIONS.values()]
    (PROJECT / "Assets" / "Editor" / "ValidationBridge.cs").write_text(BRIDGE % "\n".join(tests), encoding="utf-8")


def run_validation(unity, package):
    """Tests~ のテストを実行する。問題の説明を返す。なければ空文字を返す。"""
    name, filename = VALIDATIONS[package]
    log = WORK / f"{package}.log"
    with log.open("wb") as file:
        subprocess.run([unity, "test", str(PROJECT), "--mode", "EditMode", "--filter", f"ValidationBridge.Run{name}"], stdout=file, stderr=subprocess.STDOUT)
    # テストが自分でUnityを終了するので、合格してもCLIは失敗扱いにする。最後に書かれる結果のファイルで判定する
    result = RESULTS / filename
    if not result.is_file():
        return f"最後まで実行されませんでした。ログ: {log}"
    lines = result.read_text(encoding="utf-8").splitlines()
    passed = sum(line.startswith("PASS ") for line in lines)
    failed = [line for line in lines if line.startswith("FAIL ")]
    print(f"{package}: 成功 {passed}、失敗 {len(failed)}")
    if failed or not passed:
        return "\n".join([f"失敗したテストがあります。ログ: {log}", *failed])
    return ""


def main(source):
    unity = shutil.which("unity")
    if not unity:
        sys.exit("Unity CLIがありません。docs/TESTING.md の手順で入れてください。")
    unlisted = {package.name for package in PACKAGES if (package / "Tests~").is_dir()} - VALIDATIONS.keys()
    if unlisted:
        sys.exit(f"Tests~ の実行方法を、このファイルの VALIDATIONS に足してください: {', '.join(sorted(unlisted))}")
    check_source(source)
    prepare(source)
    errors = {"Test Runner": run_test_runner(unity)}
    if TEST_RESULTS.is_file():  # コンパイルできたときだけ続ける
        write_bridge()
        errors |= {package: run_validation(unity, package) for package in VALIDATIONS}
    errors = {name: error for name, error in errors.items() if error}
    for name, error in errors.items():
        print(f"\n{name}: {error}")
    print("\n不合格" if errors else f"\n合格: {len(PACKAGES)}ツールのコンパイルとテスト")
    sys.exit(bool(errors))


if __name__ == "__main__":
    if len(sys.argv) != 2:
        sys.exit(__doc__)
    main(Path(sys.argv[1]).resolve())
