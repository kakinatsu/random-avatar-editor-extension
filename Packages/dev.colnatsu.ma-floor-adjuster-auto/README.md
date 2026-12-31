# MA Floor Adjuster Auto

複数のアバターを選択し、メッシュの最下点から床位置を自動設定する Unity Editor ツールです。

## 使い方

1. Gesture Manager や Play Mode を終了した状態で、Hierarchy のアバタールートを選択します。複数選択にも対応します。
2. 右クリックの **アバター改変ツール詰め合わせ → MA Floor Adjuster 自動設定**、または **Tools → アバター改変ツール詰め合わせ → MA Floor Adjuster 一括設定** を開きます。
3. 名前を確認し、**アバターに適用**を押します。結果欄に適用方式と件数が表示され、完了通知が出ます。
4. 解除する場合は、対象を選択して **このツールの Floor Adjuster を解除** を押します。

Project のアバタープレハブに適用すると、元のプレハブを残して `Assets/アバター改変ツール詰め合わせ/MA Floor Adjuster Auto/Generated` にコピーを保存します。プレハブの解除は、選択したプレハブを更新します。

適用後の専用子オブジェクトには Transform と、選ばれた MA Floor Adjuster または Narazaka Floor Adjuster (by skeleton) だけが残ります。自動設定の補助コンポーネントは保存しません。旧版の補助コンポーネントも、再適用時に取り除きます。

解除・再適用は専用子オブジェクトの名前 `MA Floor Adjuster Auto` で識別するため、この名前を維持してください。以前の名前 `COLCOLCOLCOL Floor Adjuster` で適用済みのアバターも、そのまま解除・再適用できます。再適用すると、新しい名前に変わります。子オブジェクトや別の部品を追加した場合、解除ではその追加物を残します。既存の別の Floor Adjuster は変更しません。

床位置は適用時に計算します。衣装やメッシュを変更した後は再適用してください。

付属プレハブは `Packages/MA Floor Adjuster Auto/Runtime/Prefabs` にあります。プレハブ自体にも MA Floor Adjuster だけを付けています。手動配置した場合も、床位置の計算と MA / Narazaka の選択にはウィンドウの「適用」を使ってください。

## MA / Narazaka の選択

Humanoid データ内の Hips の位置と、現在の Hips のローカル位置の距離が 0.05 Unity unit を超える場合、Narazaka の **by skeleton** を使います。それ以下の場合は MA Floor Adjuster を使います。これは互換性の目安であり、すべての骨格についての保証ではありません。

Narazaka Floor Adjuster は必須ではなく、自動では導入されません。MA Floor Adjuster で対応できるアバターには、なくても適用できます。適用時に `Floor Adjuster 1.1.2+ required` と表示されたアバターには適用されていません。Hips の座標の不一致が原因の場合は、VCC/ALCOM に次のリポジトリ URL を追加し、Narazaka Floor Adjuster 1.1.2 以上を導入してから再適用してください。

```text
https://vpm.narazaka.net/index.json
```

既存の別の Floor Adjuster がある場合は、重複を避けてスキップします。床位置は表示中の MeshRenderer / SkinnedMeshRenderer の頂点から取得します。非表示メッシュを含めるオプションもあります。衣装や小物の最下点を拾うことがあるため、適用後の見た目を確認してください。

## 配布元

VCC/ALCOMに追加するリポジトリURL:

```text
https://kakinatsu.github.io/random-avatar-editor-extension/index.json
```

## ライセンス

[MIT License + Commons Clause License Condition v1.0](LICENSE.md)です。著作権者は柿栖なつとこるこるとです。

- 無料での利用、改変、再配布ができます。再配布するときは、LICENSE.mdの内容を必ず含めてください。
- このツールそのものや、少し変えただけのものを販売することはできません。
- このツールを使って作ったもの（改変したアバターや衣装など）の販売や、有料の改変代行での使用は問題ありません。
