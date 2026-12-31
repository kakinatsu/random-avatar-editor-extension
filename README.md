# VRCアバター改変ツール詰め合わせ

VRChatアバター改変用のUnity Editor拡張を、ツールごとのVPMパッケージとして配布しています。VPMリポジトリをVCC / ALCOMに追加すると、必要なツールだけを選んで導入できます。

**[配布ページを開く（「VCC に追加」ボタン）](https://kakinatsu.github.io/random-avatar-editor-extension/)**

VCC / ALCOM に手動で追加する場合のVPMリポジトリURL:

```text
https://kakinatsu.github.io/random-avatar-editor-extension/index.json
```

詳しい導入方法は[導入手順](#導入手順)を参照してください。

## 収録ツール

| やりたいこと | ツール | 開き方 | 作者 |
| --- | --- | --- | --- |
| 髪や小物を動かす | [小物を動かすくん](Packages/dev.colnatsu.accessory-mover/README.md) | Hierarchyで右クリック → 小物を動かす | 柿栖なつ |
| 衣装の大きさ合わせ、お着替えメニュー作り、軽量化をする | [for こまど お着替えアシスト](Packages/dev.colnatsu.for-komado-outfit-assistant/README.md) | 衣装を右クリック → 衣装をまとめて設定（for こまど お着替えアシスト）… | こるこると |
| 服の下の素体を消す、靴に合わせて足の形を変える | [MA Shape Changer ショートカット（非公式）](Packages/dev.colnatsu.ma-shape-changer-shortcut/README.md) | 服を右クリック → MA Shape Changerを付ける… | 柿栖なつ |
| 足元を床に合わせる | [MA Floor Adjuster Auto](Packages/dev.colnatsu.ma-floor-adjuster-auto/README.md) | アバターを右クリック → MA Floor Adjuster 自動設定 | こるこると |
| AnimationClipを別のアバターで使う | [AnimationClipの参照先をスワップする君](Packages/dev.colnatsu.animation-clip-reference-swapper/README.md) | AnimationClipを右クリック → AnimationClipの参照先を変える… | 柿栖なつ |
| unitypackageを取り込むときに、フォルダ名を変える | [フォルダ名を変えるくん](Packages/dev.colnatsu.folder-name-resolver/README.md) | Assets → Import Package → Custom Package... の画面 | 柿栖なつ |

右クリックの項目は、どれも **アバター改変ツール詰め合わせ** の中にあります。

「for こまど お着替えアシスト」と「MA Floor Adjuster Auto」の開き方は、アルファ版のものです。今の正式版では、右クリックの **COLCOLCOLCOL** の中にあります。「小物を動かすくん」は、「Virtual Pivot」と「衣装の小物だけ動かすくん」を1つにまとめたツールです。「小物を動かすくん」と「MA Shape Changer ショートカット（非公式）」の正式版は、まだありません。

## 導入手順

対象環境は **Unity 2022.3** のVRChatアバタープロジェクトです。  
※ **フォルダ名を変えるくん** は、VRChat公式が指定する **Unity 2022.3.22f1** 用です。ほかのバージョンとWindows以外では、動作を確認していません。

1. [配布ページ](https://kakinatsu.github.io/random-avatar-editor-extension/)を開き、「VCC に追加」を押します。VCCまたはALCOMにVPMリポジトリが登録されます。

   ボタンで開かないときは、次のURLをVCC / ALCOMに手動で追加してください。

   ```text
   https://kakinatsu.github.io/random-avatar-editor-extension/index.json
   ```

2. プロジェクトの管理画面から、使用するツールを追加します。追加・更新・削除はツールごとに行えます。

依存パッケージも同じVPMリポジトリに載せているため、ほかのURLの登録は不要です。必須の依存パッケージは、ツールの追加時に自動で導入されます。

| ツール | 依存パッケージ |
| --- | --- |
| フォルダ名を変えるくん | なし |
| AnimationClipの参照先をスワップする君 | なし |
| 小物を動かすくん | VRChat SDK、NDMF |
| for こまど お着替えアシスト | Modular Avatar、NDMF |
| MA Shape Changer ショートカット（非公式） | Modular Avatar、NDMF |
| MA Floor Adjuster Auto | VRChat SDK、Modular Avatar（一部のアバターではNarazaka Floor Adjusterも必要） |

- **Narazaka Floor Adjuster**: MA Floor Adjuster Autoは、これがなくても問題のないアバターなら動作します。通常のアバターには、Modular AvatarのMA Floor Adjusterだけで適用できます。必要になるのは、Hipsの位置がHumanoidのデータと0.05より大きくずれているなど、MA Floor Adjusterでは骨の座標が壊れる可能性があるアバターだけです。その場合、Narazaka Floor Adjusterがないと、エラーを表示して適用を中止します。自動では導入されないため、必要な場合はプロジェクトの管理画面から1.1.2以上を追加してください。

### 旧バージョンからの移行

移行前にプロジェクトをバックアップし、Unityを終了してください。

- **`.unitypackage` 版 `Assets/COLCOLCOLCOL/for こまど お着替えアシスト`**: 自動削除されません。導入前に手動で削除またはプロジェクト外へ退避してください。

## 開発

- 各ツールのパッケージ: `Packages/<パッケージID>`
- 開発方針・優先順位: [docs/GOALS.md](docs/GOALS.md)
- 変更・リリース手順: [docs/RELEASE.md](docs/RELEASE.md)
- 文章の書き方: [docs/WRITING.md](docs/WRITING.md)

`main` ブランチへの直接pushはできません。変更はPull Request経由で行います。

## ライセンス

[MIT License + Commons Clause License Condition v1.0](LICENSE.md)（著作権者: 柿栖なつ、こるこると）

- 無償での利用・改変・再配布が可能です。再配布時は `LICENSE.md` の内容を含めてください。
- 本ツール自体、または軽微な改変を加えたものの販売は禁止されています。
- 本ツールを使用して制作した成果物（改変アバター・衣装など）の販売、および有償の改変代行での利用は可能です。
