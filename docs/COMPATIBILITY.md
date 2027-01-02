# Microsoft製品・標準機能との競合確認

ClipNoteは「Microsoftのアプリと競合しない」ことを前提に設計しています。
初期値のキーと動作は、Windows標準・PowerPoint・Teams・PowerToysの
既存キーと重ならないよう選んでいます。競合が避けられないものは
「回避策」列のとおり設定で変更・無効化できます。

すべてWindows実機での最終確認が必要です（開発環境はLinux）。
確認結果は [MVP.md](MVP.md) のチェックリストに記録してください。

## キー競合表

| 相手 | 相手のキー／動作 | ClipNote側 | 競合 | 回避策・初期値の理由 |
|---|---|---|---|---|
| Windows クリップボード履歴 | Win+V | 呼び出し Ctrl+Alt+V | なし | Win+Vは奪わない。標準履歴と併用可 |
| Windows Snipping Tool | Win+Shift+S、PrintScreen | 範囲キャプチャ Ctrl+Alt+S | なし | 標準キャプチャはそのまま使える |
| PowerToys Advanced Paste | Win+Shift+V、Win+Ctrl+Alt+V | Ctrl+Alt+V | なし | 修飾キーの組み合わせが異なる |
| PowerToys ZoomIt | Ctrl+1（ズーム）／Ctrl+2（描画） | 注釈 Ctrl+Alt+P | なし | ZoomIt併用時も両方使える |
| PowerToys Mouse Utilities | 左右Ctrl 2回押し | 修飾キー2回押し（初期OFF） | あり得る | 両方有効だと同じ操作で両方反応する。どちらか一方を無効にする。ClipNote側は初期OFF |
| PowerToys Color Picker | Win+Shift+C | なし | なし | — |
| PowerToys Text Extractor | Win+Shift+T | 範囲キャプチャ Ctrl+Alt+S | なし | OCRは自前だがキーは重ならない |
| PowerPoint スライドショー | Ctrl+L（レーザー）／Ctrl+P（ペン）／Ctrl+E（消しゴム）／E（全消し）／Ctrl+A（矢印） | 注釈起動 Ctrl+Alt+P | なし | 注釈起動はCtrl+Alt付きで、PPTの単独Ctrlキーと重ならない。注釈内のE（全消し）はZoomIt方式で、PPTのEと意味も同じ |
| Teams PowerPoint Live | レーザー／ペン（Teams内UI） | 注釈オーバーレイ | なし | Teams内注釈と二重に出る場合はどちらか一方を使う |
| Office（Word/Excel等） | Ctrl+Alt+V（形式を選択して貼り付け） | 呼び出し Ctrl+Alt+V | **あり** | Officeの「形式を選択して貼り付け」と同じ。グローバルホットキーが優先されるためOffice側は開かない。気になる場合は設定で呼び出しキーを変更する（例: Ctrl+Shift+V） |
| IME | Ctrl+Space、変換キー等 | なし | なし | 注釈の色キー（R/G/B/Y/O/P）は単独キーで、IMEオン時は注釈画面にフォーカスがある間のみ効く |
| Windows クリップボード同期／履歴 | クラウド同期、Win+V履歴への登録 | 除外フォーマット尊重 | なし | パスワードマネージャ等の除外指示（ExcludeClipboardContentFromMonitorProcessing、CanIncludeInClipboardHistory=0）付きコピーは保存しない。自アプリの貼り戻しが標準履歴に残る点はWindows標準踏襲（要件3章） |

## 動作面の競合・注意

| 項目 | 内容 |
|---|---|
| 管理者権限アプリ（UIPI） | 管理者として実行中のアプリへは自動貼り付け（SendInput）と注釈のキー転送が届かない場合がある。その場合はコピー済み案内を出し手動貼付。ClipNoteを常時昇格させない |
| RDP | リモートデスクトップ内ではホットキーの届き方（ローカル／リモートどちらで処理するか）がRDP設定に依存する。注釈オーバーレイはローカル画面に出るため、RDP全画面の上にも表示される |
| 画面共有（Teams等） | 注釈オーバーレイはキャプチャ除外（WDA_EXCLUDEFROMCAPTURE）を**していない**ため、画面共有・録画にそのまま映る。これは「見せたい」用途では利点だが、映したくない場合は注釈を終了してから共有する。ツールバーも映る |
| スライド送り（PPT） | レーザー／スポットライト時はオーバーレイがクリック透過のため、クリック・ホイールでのスライド送りがそのままPPTに届く。描画モード中はPageUp／PageDown／矢印／スペースを背面アプリへ転送を試みる（フォーカスを一時的に移して送信）。実機未検証 |
| Escキー | 描画モードではEscで注釈終了。レーザー／スポットライト時はクリック透過のため、クリック後はフォーカスがPPT側に移り、EscはPPTに届く（スライドショー終了）。注釈を終わる場合はツールバーの「✕ 終了」か注釈キーの再押しを使う |
| 低レベルキーボードフック | 修飾キー2回押し有効時のみ使用（初期OFF）。EDR等に検知される場合がある。注釈機能はフックを使わない |
| 常駐・自動起動 | 自動起動は初期OFFのオプトイン（HKCU Run）。AppLocker／WDAC／SmartScreenで未署名exeが止まる場合がある。ポリシー回避はしない |
| クリップボード監視 | AddClipboardFormatListener方式で、他アプリのコピーを妨げない。大きな形式は上限（テキスト10MB／画像20MB）で保存しない |

## 初期値まとめ

| 機能 | 初期値 | 変更方法 |
|---|---|---|
| 呼び出し（ポップアップ） | Ctrl+Alt+V | 設定でキー記録／プリセット／空欄で無効 |
| 範囲キャプチャ | Ctrl+Alt+S | 同上 |
| プレゼン注釈 | Ctrl+Alt+P | 同上 |
| 修飾キー2回押し | 無効（対象Ctrl） | 設定で有効化、対象キー選択 |
