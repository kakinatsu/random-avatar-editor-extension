# 更新履歴

## 0.21.0

- テクスチャ軽量化を設定した後にマテリアルなどが変わっても、ビルドが止まらなくなりました。安全を確認できないメッシュの軽量化だけを飛ばし、Consoleに警告を出します。変更後のマテリアルも軽量化したい場合は、`詳細設定`の`衣装テクスチャの軽量化`で対象を選び直します。次に、`軽量化一括適用`と`衣装テクスチャ軽量化`をONにして、`まとめて設定を適用`を押してください。
- MA Blendshape Syncの追加・修復で、Bodyのほかに`BodyAll`メッシュのBlendShapeにも同期できるようになりました。同じBlendShapeが両方にある場合は、Bodyを優先します。
- `Body_base`や`Body_Base`がないアバターでは、`Body`、`BodyAll`の順にBodyを自動検出するようになりました。
- 設定済みの衣装に新しい同期を反映するには、`MA Blendshape Syncを追加／修復`を押し直してください。

## 0.20.3

- 統合パッケージから分かれ、単独のパッケージになりました。
- ツールの動作に変更はありません。
- パッケージIDを `jp.colcolcolcol.for-komado-outfit-assistant` から `dev.colnatsu.for-komado-outfit-assistant` に変えました。
