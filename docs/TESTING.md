# Unityのテスト

全ツールのコンパイルとテストを、手元のUnity 2022.3.22f1で確かめる手順です。GitHub上では実行されません。

## まとめて実行する

`scripts/test_unity.py` が、全ツールのコンパイルとテストを1コマンドで確かめます。

初回だけ、次の3つを用意します。

1. VCCかALCOMで、Unity 2022.3.22f1のアバタープロジェクトに、NDMFとModular Avatarを入れます。普段のプロジェクトを使っても、中身は変わりません。スクリプトは、必要なものを `unity-test/` に写して、そこで実行します。
2. Python 3.11以降を入れます。
3. PowerShellで、[Unity CLI](https://docs.unity.com/en-us/unity-cli/use-unity-cli)を入れ、ターミナルを開き直します。1行目は、Claude CodeなどのAIツールにUnityのスキルを追加させないための設定です。

   ```powershell
   $env:UNITY_CLI_SKIP_SETUP = "1"
   irm https://unity.com/install.ps1 | iex
   ```

ツールを変えたら、リポジトリの直下で実行します。

```sh
python scripts/test_unity.py <プロジェクトのパス>
```

最後に「合格」と出れば完了です。「不合格」なら、その上に失敗したテストか、ログの場所が出ます。`unity-test/` は消しても構いません。次の実行で作り直されますが、時間がかかります。

次の3つは実行されないので、関係する変更をしたときは個別に確かめます。

- [画面の操作のテスト](#画面の操作のテスト)
- Avatar Optimizerとの連携のテスト（渡したプロジェクトにAvatar Optimizerが入っていれば実行される）
- 「for こまど」のアイコンのテスト（渡したプロジェクトにAvatarMenuCreatorForMAが入っていれば実行される）

**AIは、`Unity.exe` を直接起動しないでください。** [Unityの利用規約](https://unity.com/legal/terms-of-service)（17.2(ff)、26条）は、AIからの利用を、Unity CLIなどUnityが指定した方法に限っています。

## テストの場所

テストは6つのツールにあります。

| ツール | 場所 | Test Runnerの画面で実行できるか |
| --- | --- | --- |
| 小物を動かすくん | `Packages/dev.colnatsu.accessory-mover/Tests/` | [できる](#test-runnerで実行する) |
| for こまど お着替えアシスト | `Packages/dev.colnatsu.for-komado-outfit-assistant/Tests/` | [できる](#test-runnerで実行する) |
| MA Floor Adjuster Auto | `Packages/dev.colnatsu.ma-floor-adjuster-auto/Tests/` | [できる](#test-runnerで実行する) |
| MA Shape Changer ショートカット | `Packages/dev.colnatsu.ma-shape-changer-shortcut/Tests/` | [できる](#test-runnerで実行する) |
| フォルダ名を変えるくん | `Packages/dev.colnatsu.folder-name-resolver/Tests~/` | できない |
| AnimationClipの参照先をスワップする君 | `Packages/dev.colnatsu.animation-clip-reference-swapper/Tests~/` | できない |

テストは配布ZIPに入りません。VCCやALCOMで入れたツールにはテストがないため、このリポジトリのフォルダを使います。

## Test Runnerで実行する

失敗したテストを、Unityの画面で1つずつ調べるときの手順です。

> **注意**: 必ずテスト専用のプロジェクトで実行してください。テストは、開いているシーンを空のシーンに置き換えます。

1. VCCかALCOMで、テスト専用のアバタープロジェクトを作り、NDMFを入れます。
2. 調べるツールのフォルダ（例: `Packages/dev.colnatsu.accessory-mover`）を、プロジェクトの `Packages/` へコピーします。
3. 「小物を動かすくん」では、プロジェクトの直下（`Assets` と同じ階層）に `SkinnedMeshAdjuster-P0-validation.txt` という空のファイルを作ります。普段のプロジェクトで誤って実行しないための目印で、ないと一部のテストが失敗します。
4. Unityで **Window → General → Test Runner** を開き、**EditMode** の **Run All** を押します。Test Runnerがメニューになければ、Package ManagerでTest Frameworkを入れます。

Modular Avatar、Avatar Optimizer、AvatarMenuCreatorForMAとの連携のテストは、それらが入っていないとスキップされます。連携に関わる変更では、入れてから実行します。

`PreviewInvestigationTests` は手動専用の調査用で、**Run All** では実行されません。このうち `PhysBonePresenceAndChangedUpstreamHierarchy` は、失敗することが分かっています。

## 画面の操作のテスト

フォルダ名を変えるくんと「AnimationClipの参照先をスワップする君」には、ウィンドウを実際に操作するテストがあります。画面を変えたときに、人が実行します。

1. [まとめて実行](#まとめて実行する)します。テストに使うプロジェクトが `unity-test/.ValidationProject` にできます。
2. リポジトリの直下で、PowerShellから実行します。`$unity` は自分の環境に合わせます。

   ```powershell
   $unity = "C:\Program Files\Unity\Hub\Editor\2022.3.22f1\Editor\Unity.exe"
   $project = "$PWD\unity-test\.ValidationProject"
   $method = "FolderNameResolverValidation.ProbeGui"
   $run = Start-Process $unity -Wait -PassThru -ArgumentList "-projectPath `"$project`" -executeMethod $method -logFile `"$project\..\editor.log`""
   $run.ExitCode
   ```

   「AnimationClipの参照先をスワップする君」では、`$method` を `AnimationClipReferenceSwapperValidation.ProbeGui` にします。

終了コードが `0` なら合格です。項目ごとの結果は、`unity-test/.ValidationResults` の `gui-results.txt` か `animation-gui-results.txt` に出ます。
