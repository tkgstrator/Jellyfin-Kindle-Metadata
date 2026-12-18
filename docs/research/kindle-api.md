# Kindle / Japanese Book Metadata API Research

調査日: 2026-12-18

本プラグインは **HTML スクレイピングを行わない** 方針（`Jellyfin-AppleMusic-Metadata` と同様）で、ローカル OPF 抽出および JSON / XML API のみを対象に実測調査した。

## 1. 調査したエンドポイントと実測結果

| ソース | エンドポイント / 手段 | 認証 | 実測結果 | 採用方針 |
|---|---|---|---|---|
| **EPUB 内 `content.opf` / サイドカー `metadata.opf`** | ローカル ZIP / XML | 不要 | 100% オフライン、タイトル・全著者・ASIN・ISBN・シリーズ・巻数・埋め込み表紙を抽出可能 | **最優先（Local Provider + Dynamic Image Provider）** |
| **Amazon ASIN Image CDN** | `https://images-na.ssl-images-amazon.com/images/P/{ASIN}.{09\|01}.LZZZZZZZ.jpg` | 不要 | 実 ASIN `B0C42LDDR3` で `HTTP 200 image/jpeg (40,782 bytes)` を確認。存在しない ASIN (`B017I29M34`) は `image/gif (43 bytes)` の 1×1 プレースホルダを返す | **採用**（`HEAD` で `Content-Type != image/gif` かつ `Content-Length >= 1000` を検証） |
| **OpenBD API** | `https://api.openbd.jp/v1/get?isbn={ISBN}` | 不要 | `9784832246355`（ゆるキャン△ 1巻）で `HTTP 200 application/json`、ONIX + `summary`（タイトル・読み仮名 `collationkey`・著者・出版社・シリーズ・表紙）を取得確認 | **採用**（ISBN 判明時の最優先リモートソース） |
| **楽天ブックス API** | `https://app.rakuten.co.jp/services/api/BooksBook/Search/20170404` | Application ID（任意） | 公式 JSON API。日本の漫画・ラノベのカバレッジと `seriesName` / `titleKana` / `largeImageUrl` が強力 | **採用（オプトイン）**（設定画面で App ID 指定時に有効化） |
| **Google Books API** | `https://www.googleapis.com/books/v1/volumes` | 任意（API Key） | 共有 IP・未認証だと `HTTP 429` が返りやすい。API Key 指定＋スロットリング／クールダウンで安定 | **採用（フォールバック＋429 クールダウン付）** |
| **国立国会図書館サーチ (NDL OpenSearch)** | `https://ndlsearch.ndl.go.jp/api/opensearch` | 不要 | XML/RSS。連続アクセスで `HTTP 429` が発生するため直列ペーシングとクールダウンが必須 | **採用（最終フォールバック＋429 クールダウン付）** |
| **Amazon Autocomplete API** | `https://completion.amazon.co.jp/api/2017/suggestions?mid=A1VC38T7YXB528&alias=digital-text` | 不要 | `HTTP 200 JSON` だがキーワード候補のみで ASIN・著者・表紙を返さない | **不採用** |
| **Kindle Cloud Reader** | `https://read.amazon.co.jp/kindle-library/search` | Amazon セッション Cookie 必須 | ユーザーアカウントの Cookie（`session-id`, `ubid-acojp` 等）が必要。プラグイン内に個人認証情報を保持しない方針に反する | **不採用**（個人認証情報非保持） |
| **Amazon 商品ページ HTML** | `https://www.amazon.co.jp/dp/{ASIN}` | なし（Bot 対策あり） | CAPTCHA・DOM 変更で容易に破綻する | **不採用（HTML スクレイピング禁止）** |

## 2. 設計への反映

1. **ローカル優先**: Kindle 由来の EPUB は内部の `content.opf` と埋め込み表紙画像に一次情報が含まれていることが多いため、`ILocalMetadataProvider<Book>` + `IDynamicImageProvider` を `Order = 1` で動かす。
2. **Amazon ASIN Image CDN の 1×1 GIF 判定**: 43 バイトの `image/gif` を誤って表紙として保存しないよう、`HEAD` リクエストで `image/gif` および `< 1000 bytes` を除外する。
3. **429 クールダウンとキャッシュ**: Google Books / NDL はレート制限が厳しいため、ソース別のクールダウン（2 分）と正・負両方の TTL キャッシュを設ける。
4. **日本語正規化**: 実データで頻出する全角英数・全角スペース・NFD 濁点・共著区切り・レーベル括弧・コロン巻数（`： 4`）・前置巻数（`2集 ...`）をサーバー側で統一整形する。
