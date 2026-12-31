# AGENTS.md

VRChatアバター改変用のUnity Editor拡張を、ツールごとのVPMパッケージとして配布するリポジトリです。VCC / ALCOMに登録するURLは1つです。本ファイルは、このリポジトリで作業するAIエージェント向けのルールをまとめています。

## リポジトリ構成

- `Packages/<パッケージID>/`: ツールごとのVPMパッケージ（フォルダ名はパッケージIDと同じ）
  - `package.json`: バージョン・依存関係・移行設定（依存関係には、そのツールに必要なものだけを記載）
  - `CHANGELOG.md`: 更新履歴
  - `README.md`: ツールのドキュメント
  - `LICENSE.md`: リポジトリ直下の `LICENSE.md` と同じ内容
  - `Tests/`・`Tests~/`: 開発用のテスト（あるツールだけ。配布ZIPには入らない。動かし方は [docs/TESTING.md](docs/TESTING.md)）
- `docs/GOALS.md`: 開発方針・優先順位・進め方
- `docs/CHECKS.md`: 自動で検査すること、人間とAIが確かめること、検査しないことの分け方
- `docs/RELEASE.md`: 変更・PR・リリースの手順
- `docs/WRITING.md`: Issue・PR・レビューコメント・ドキュメントの書き方
- `site/`: 配布ページとVPMリポジトリ用 `index.json` の設定（公開先: `https://kakinatsu.github.io/random-avatar-editor-extension/` と `https://kakinatsu.github.io/random-avatar-editor-extension/index.json`）
- `scripts/build_release.py`: 配布ZIPの生成スクリプト
- `scripts/check_guid.py`: `.meta` の漏れとGUIDの重複・変更を見つけるスクリプト
- `scripts/check_csharp/`: C#の構文エラー、保存済みの設定を読み込めなくなる変更などを見つけるツール（`dotnet run --project scripts/check_csharp -- Packages origin/main`。型の間違いは見つからないため、Unityでの確認の代わりにはならない）
- `scripts/check_links.py`: Markdownにある、リポジトリ内のファイルへのリンク切れを見つけるスクリプト
- `scripts/check_dependencies.py`: 各ツールの依存パッケージがそろうかを、vrc-getで実際に導入して確かめるスクリプト
- `scripts/test_unity.py`: 全ツールのコンパイルとテストを、手元のUnityで実行するスクリプト（`python scripts/test_unity.py <プロジェクトのパス>`。Unity CLIが必要。準備は [docs/TESTING.md](docs/TESTING.md)）
- `.github/workflows/check.yml`: PRで、`.meta` とGUID、C#、リンク切れと、配布ZIPを生成できるかを検査するワークフロー
- `.github/workflows/dependencies.yml`: `package.json` か `site/source.toml` を変えるPRで、依存パッケージがそろうかを検査するワークフロー
- `.github/workflows/release.yml`: リリースの自動化ワークフロー
- `.github/workflows/pages.yml`: 配布ページと `index.json` をGitHub Pagesへ公開するワークフロー

## 事前確認ドキュメント

- **[docs/GOALS.md](docs/GOALS.md)**: 新規ツールや機能の実装を始める前に必ず読んでください。
- **[docs/CHECKS.md](docs/CHECKS.md)**: PRを出す前と、検査を追加・変更する前に必ず読んでください。
- **[docs/RELEASE.md](docs/RELEASE.md)**: コミット、PR作成、リリース作業の前に必ず読んでください。
- **[docs/WRITING.md](docs/WRITING.md)**: Issue、PR、レビューコメント、ドキュメントを書く前に必ず読んでください。IssueとPRの本文は、`.github/` のテンプレートに沿って書きます。

## Git・リリース運用

- `main` ブランチへの直接pushは禁止です。変更は必ずPull Request（PR）経由で行います。
- ブランチ名は `<種類>/<対象>-<短い英語>` にします（例: `fix/virtual-pivot-undo`）。**環境の制限でほかの名前のブランチをpushできない場合を除き、`claude/...` や `codex/...` は使わないでください。** 自動で付いた場合も、最初のコミットの前に作り直します。
- バージョンを更新したPRをマージすると、GitHub Actionsによりすぐに自動で一般公開されます。マージ前に承認を取るかどうかは、作業を依頼したユーザーの方針に従ってください。
- コミットのメールアドレスにはGitHubのnoreplyアドレスを使用します。作業前に `git config user.email` で確認してください。

## 変更時の制約

### Unityアセットと互換性

- `.meta` ファイルは必ず対象と一緒にコミットし、既存のGUIDを変更しないでください（利用者のシーンやPrefabの設定が外れます）。PRの **GUID check** が失敗したら、元の `.meta` に戻してください。わざと変える必要がある場合は、`GUID変更OK` を書く前に、作業を依頼したユーザーに確認してください。
- ファイルやフォルダを追加した場合は、Unityが生成した `.meta` も追加してください。
- 既存のクラス名、名前空間、asmdef名、パッケージIDを変更しないでください（利用者の設定が破損する原因になります）。
- PRの **Code check** が、保存される設定の変更で失敗したら、[直し方](docs/RELEASE.md#保存した設定の検査)に沿って直してください。わざと変える必要がある場合は、`保存データ変更OK` を書く前に、作業を依頼したユーザーに確認してください。
- `package.json` の `legacyPackages` と `legacyFiles` は旧バージョンからの移行用です。削除しないでください。

### Unityの起動

- AIは `Unity.exe` を直接起動しないでください。`scripts/test_unity.py` かUnity CLI（`unity` コマンド）を使います。理由は [docs/TESTING.md](docs/TESTING.md#まとめて実行する) にあります。

### 権利・表記・ライセンス

- 第三者のアセットや、権利関係を確認できないファイルをリポジトリに含めないでください（公開リポジトリのため）。
- 作者表記は「柿栖なつ」と「こるこると」を使用します（`kakinatsu` は使いません）。使う人に見える所に、作者名の `COLCOLCOLCOL` を新しく足さないでください。互換のために残している `COLCOLCOLCOL`（名前空間、asmdef名、以前のオブジェクト名、「for こまど」の以前のアイコンの保存先など）と、設定ファイル名の `Kakinatsu` は変更しないでください。
- 配布物の正式な名前は「VRCアバター改変ツール詰め合わせ」です。右クリックと「Tools」のメニューでは短くし、どのツールも `アバター改変ツール詰め合わせ` の中に置きます。項目名には、やりたいことを書きます。UnityやModular Avatarで使われている用語は、言い換えません。
- ライセンスは **MIT License + Commons Clause License Condition v1.0** です。「オープンソース」とは表記しないでください。
