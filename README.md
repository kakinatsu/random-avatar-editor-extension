# アバター改変ツール詰め合わせ

VRChatアバター改変用のUnity Editor拡張を、ツールごとのVPMパッケージとして配布しています。VPMリポジトリをVCC / ALCOMに追加すると、必要なツールだけを選んで導入できます。

**[配布ページを開く（「VCC に追加」ボタン）](https://kakinatsu.github.io/random-avatar-editor-extension/)**

VCC / ALCOM に手動で追加する場合のVPMリポジトリURL:

```text
https://kakinatsu.github.io/random-avatar-editor-extension/index.json
```

詳しい導入方法は[導入手順](#導入手順)を参照してください。

## 収録ツール

| ツール | 概要 | 開き方 | 作者 |
| --- | --- | --- | --- |
| [Folder Name Resolver](Packages/dev.colnatsu.folder-name-resolver/README.md) | `.unitypackage` 取り込み先の最上位フォルダ名を変更し、履歴から自動適用 | Assets → Import Package → Custom Package... の画面 | 柿栖なつ |
| [AnimationClipの参照先をスワップする君](Packages/dev.colnatsu.animation-clip-reference-swapper/README.md) | AnimationClipのパスとブレンドシェイプ名を差し替えて新規保存 | Tools → Kakinatsu Unity Tools | 柿栖なつ |
| [Virtual Pivot](Packages/dev.colnatsu.virtual-pivot/README.md) | 仮想Pivotを中心に髪や小物を移動・回転 | Hierarchy右クリック → kakinatsu → Virtual Pivot | 柿栖なつ |
| [衣装の小物だけ動かすくん](Packages/dev.colnatsu.skinned-mesh-adjuster/README.md)（開発版） | 衣装の小物だけを非破壊で移動・回転・拡縮 | Hierarchy右クリック → kakinatsu → Skinned Mesh Adjuster | 柿栖なつ |
| [for こまど お着替えアシスト](Packages/dev.colnatsu.for-komado-outfit-assistant/README.md) | 衣装のスケール変換、お着替えメニュー生成、軽量化など | 衣装を右クリック → COLCOLCOLCOL | こるこると |
| [MA Floor Adjuster Auto](Packages/dev.colnatsu.ma-floor-adjuster-auto/README.md) | メッシュ最下点から床位置を自動設定 | Tools → COLCOLCOLCOL | こるこると |

## 導入手順

対象環境は **Unity 2022.3** のVRChatアバタープロジェクトです。  
※ **Folder Name Resolver** は、VRChat公式が指定する **Unity 2022.3.22f1** 用です。ほかのバージョンとWindows以外では、動作を確認していません。

1. [配布ページ](https://kakinatsu.github.io/random-avatar-editor-extension/)を開き、「VCC に追加」を押します。VCCまたはALCOMにVPMリポジトリが登録されます。

   ボタンで開かないときは、次のURLをVCC / ALCOMに手動で追加してください。

   ```text
   https://kakinatsu.github.io/random-avatar-editor-extension/index.json
   ```

2. プロジェクトの管理画面から、使用するツールを追加します。追加・更新・削除はツールごとに行えます。

依存パッケージも同じVPMリポジトリに載せているため、ほかのURLの登録は不要です。必須の依存パッケージは、ツールの追加時に自動で導入されます。

| ツール | 依存パッケージ |
| --- | --- |
| Folder Name Resolver | なし |
| AnimationClipの参照先をスワップする君 | なし |
| Virtual Pivot | VRChat SDK、NDMF |
| 衣装の小物だけ動かすくん | VRChat SDK、NDMF |
| for こまど お着替えアシスト | Modular Avatar、NDMF |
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
