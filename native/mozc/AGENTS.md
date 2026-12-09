`build-mozc-helper.sh` の Mozc のチェックアウト (1 つ目の引数。既定は `~/mozc`) は、ビルドのための作業場所で、Meltype のどのブランチにも属さない。
スクリプトはビルドのたびに `meltype_mozc_helper.cc` をそこにコピーし、`src/converter/BUILD.bazel` を戻して `BUILD.fragment` を足し、辞書の `BUILD.bazel` と `dictionary_ut.txt` を書き換える。
そこにある `meltype_mozc_helper.cc` と未コミットの変更は、最後にスクリプトを実行した Meltype のチェックアウトの版で、作業中の変更ではない。
ヘルパーを変えて試すときは、Meltype のチェックアウトの `meltype_mozc_helper.cc` を編集してスクリプトでビルドする。
