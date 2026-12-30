# 新しいバージョンに入れ替える

[English](#updating-to-a-new-version)

新しいバージョンは次のページに置きます。

https://github.com/Mako-th/Enmacho/releases

バージョンごとの変更点は、同じフォルダの`CHANGELOG.md`と、上のページのそれぞれのバージョンにあります。


## 起動時に更新を聞かれたら（自動で入れ替える）

`EnmaCho.exe`は起動したときに、上のページの最新のバージョンを1回だけチェックします。
今より新しいバージョンがあれば「新しいバージョンがあります。今すぐ更新しますか？」と聞きます。

1. 「はい」を押すと、このツールが閉じ、新しいバージョンをダウンロードして入れ替えてから開き直します（黒いウィンドウに進み具合が出ます）。
2. 「いいえ」を押すとそのまま使えます。上の帯のすぐ下に「新しいバージョンがあります。更新方法はdocs\UPDATE.mdを見てください。」と出ます。「閉じる」を押すと次に起動するまで出ません。

- 入れ替えの前に［再試行］を押すよう求められたら、表示に合わせて次のようにしてから押してください。
  - 「花映塚を終了してから」: 花映塚を終了します（ゲームに組み込んだDLLは、ゲームを終了するまで上書きできません）。
  - 「幻想閻魔帳が起動中です」: このツールのウィンドウをすべて閉じます。
  - 「ファイルに書き込めません」: ファイルが読み取り専用になっていないか、`Enmacho`フォルダが書き込める場所（Program Filesの下ではない場所）にあるかを確認します。
- 入れ替える前に、同じページの`Enmacho-manifest.txt`（開発者の署名つきの目録）を検証します。次のどれか1つでも合わない場合は何も書き換えずに止めます: 署名・バージョン（今使っているものより新しいこと）・zipの大きさ・SHA-256。この場合の理由とダウンロードに失敗した理由は画面に出るだけで、`data\logs\update.log`には残りません。署名のない更新や署名を検証できない更新は入れません。
- 入れ替えに失敗した場合は入れ替え前の状態へ戻し、元のバージョンを開き直します。経過と理由は`data\logs\update.log`に残ります。
- ダウンロード中に60秒間データが届かない場合は中止し、元のバージョンを開き直します。
- 入れ替えた直後に新しい`EnmaCho.exe`を開けない場合も同じです（例: ウイルス対策ソフトによる隔離）。
- 入れ替えの途中で停電や強制終了があった場合は、次の起動時に入れ替え前の状態へ戻してから開き直します。`update_pending.txt`は、入れ替えの途中であることを示すファイルです。
- 入れ替え前のファイルは`update_backup`フォルダに1回分だけ残します。`update_pending.txt`があるあいだは消さないでください。
- 自動で戻せなかったときは、表示される手順のとおりに`update_backup`の中身を`Enmacho`フォルダへ上書きでコピーし、`update_pending.txt`があれば削除してから起動してください。
- チェックするのはバージョンの番号とzipの場所だけです。記録や設定は送りません。オフラインの場合は何も出ません。


## 手動で入れ替える（自動でうまくいかない場合）

1. 上のページで、いちばん上（Latest）のバージョンの「Assets」にある`Enmacho-v〇.〇.〇.zip`をダウンロードします（〇はバージョンの数字）。
2. 監視と走査を止め、このツールと花映塚の両方を終了します（ゲームに組み込んだDLLは、ゲームを終了するまで使われたままなので上書きできません）。
3. ダウンロードしたzipを右クリックして「すべて展開」を選びます。
4. 展開してできた`Enmacho`フォルダの中身をすべて、今使っている`Enmacho`フォルダ（`EnmaCho.exe`のあるフォルダ）へ上書きでコピーします。
   `data`フォルダと`EnmaCho.ini`はzipに入っていないのでそのまま残ります。
   「ファイルの置換またはスキップ」と聞かれたら「ファイルを置き換える」を選びます。
5. `Enmacho`フォルダに`update_pending.txt`があれば削除します（残っていると、次の起動で入れ替え前の状態へ戻ります）。
6. `EnmaCho.exe`を起動します。


## 記録と設定について

zipには記録（`data`フォルダ）と設定（`EnmaCho.exe`と同じフォルダの`EnmaCho.ini`）が入っていません。
上書きしても、記録と設定はそのまま残ります。
新しいフォルダへ展開して使うときは、今まで使っていた`Enmacho`フォルダの`data`フォルダと`EnmaCho.ini`を、新しい`Enmacho`フォルダへコピーしてください（`data`フォルダの中に、記録のDB・毎フレームのデータ・バックアップがあります）。
念のため、4の前に`Enmacho`フォルダごと別の場所へコピーしておくと安心です。


## バージョンごとの注意

何が変わったかは、上のページのそれぞれのバージョンに書いてあります。
バージョンの案内に「走査し直してください」とあるときは、走査モード「再走査（走査済みも上書き）」で走査し直してください。


---


# Updating to a new version

New versions are published on this page:

https://github.com/Mako-th/Enmacho/releases

The changes in each version are in `CHANGELOG.en.md` in the same folder and on each version on the page above.

Some windows used during the update are shown in Japanese even when the app is set to English.
The Japanese text is quoted below.


## When you are asked at startup (automatic update)

When `EnmaCho.exe` starts, it checks the latest version on the page above once.
If there is a newer version, it asks "A new version is available. Update now?".

1. Press "Yes" to close this tool, download the new version, replace the files, and reopen it (the progress is shown in a black window).
2. Press "No" to keep using the current version. "A new version is available. See docs\UPDATE.md for how to update." appears just below the top bar. Press "Close" to hide it until the next start.

- If you are asked to press [再試行] (Retry) before the files are replaced, do the following according to the message, and then press it.
  - "花映塚を終了してから" (exit PoFV first): exit PoFV. The DLL loaded into the game cannot be overwritten until the game exits.
  - "幻想閻魔帳が起動中です" (this tool is running): close all windows of this tool.
  - "ファイルに書き込めません" (cannot write to the files): check that the files are not read-only and that the `Enmacho` folder is in a place you can write to (not under Program Files).
- Before replacing anything, it checks `Enmacho-manifest.txt` on the same page (a manifest signed by the author). If the signature, the version (it must be newer than the one you are using), or the size and SHA-256 of the zip do not match, nothing is replaced. In this case, and when the download fails, the reason is only shown on the screen and is not written to `data\logs\update.log`. An update without a valid signature is never installed.
- If the update fails, the files are put back as they were and the previous version reopens. The progress and the reason are written to `data\logs\update.log`.
- If nothing arrives for 60 seconds during the download, the update fails and the previous version reopens.
- If the new `EnmaCho.exe` cannot be opened right after the files are replaced (for example, it was quarantined by antivirus software), the files are also put back and the previous version reopens.
- If a power cut or a forced termination happens while the files are being replaced, the next start of `EnmaCho.exe` puts the files back as they were and reopens. `update_pending.txt` is the file that marks an update in progress.
- The files from before the update are kept in the `update_backup` folder (one update's worth only). Do not delete it while `update_pending.txt` exists.
- If the files could not be put back automatically, follow the steps shown on the screen: copy everything in `update_backup` into the `Enmacho` folder, overwriting the files, delete `update_pending.txt` if it exists, and then start the tool.
- Only the version number and the zip location are checked. Your records and settings are not sent. Nothing is shown when you are offline.


## Updating by hand (when the automatic update does not work)

1. On the page above, download `Enmacho-vX.X.X.zip` from "Assets" of the top (Latest) version (X.X.X is the version number).
2. Stop monitoring and scanning, and exit both this tool and PoFV (the DLL loaded into the game stays in use until the game exits, so it cannot be overwritten).
3. Right-click the downloaded zip and choose "Extract All".
4. Copy everything inside the extracted `Enmacho` folder into the `Enmacho` folder you are using now (the folder with `EnmaCho.exe`), overwriting the files. The `data` folder and `EnmaCho.ini` are not in the zip, so they stay as they are. When asked "Replace or Skip Files", choose "Replace the files in the destination".
5. If there is an `update_pending.txt` in the `Enmacho` folder, delete it (if it remains, the next start puts the files back to how they were before the update).
6. Start `EnmaCho.exe`.


## About your records and settings

The zip does not contain your records (the `data` folder) or your settings (`EnmaCho.ini` in the same folder as `EnmaCho.exe`).
Overwriting the files keeps your records and settings as they are.
If you extract the zip to a new folder and use that, copy the `data` folder and `EnmaCho.ini` from the `Enmacho` folder you used before into the new `Enmacho` folder (the record DB, the per-frame data and the backups are inside the `data` folder).
To be safe, copy the whole `Enmacho` folder somewhere else before step 4.


## Notes for each version

What changed is written on each version on the page above.
If a version's notes say to scan again, scan again with the run mode "Rescan (overwrite scanned replays too)".
