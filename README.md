# Jellyfin Kindle Metadata Plugin

Kindle 由来および日本語の漫画・ライトノベル・書籍ライブラリ向けに、メタデータ抽出・正規化・表紙取得を行う Jellyfin プラグインです。`net9.0`（Jellyfin 10.11 ABI）と `net10.0`（Jellyfin 12.0 ABI）の両方をサポートします。

## 主な機能

- **EPUB / OPF ローカル抽出** (`ILocalMetadataProvider<Book>` / `IDynamicImageProvider`)
  - EPUB 内の `content.opf` および Calibre サイドカー `metadata.opf` からタイトル・全著者・シリーズ・巻数・出版社・出版日・あらすじ・ジャンル・ASIN・ISBN を抽出
  - Jellyfin 標準スキャナが取りこぼしやすい日本語 EPUB の埋め込み表紙を直接供給
- **日本語メタデータ正規化**
  - 全角英数・全角スペース・NFD 濁点（`で` → `で`）を正規化（カタカナは半角化せず保持）
  - 共著（`,` / `、` / `＋` / `/`）を個別著者に分割（外国人名の `・` は保持）
  - 末尾レーベル括弧（`（まんがタイムKRコミックス）` 等）をジャンルに抽出し、シリーズ名・巻数（`女の解体新書 2`、`中学性日記 ： 4`、`2集 ...` 等）を正確に統合
  - フォルダ名由来の雑誌号・作品タイトル誤認を排除
- **リモート補完 & 高解像度表紙取得**（HTML スクレイピングなし）
  - **Amazon ASIN Image CDN**: パス／OPF の ASIN（`B0...`）から高解像度 JPEG 表紙を取得（1×1 GIF プレースホルダを自動除外）
  - **OpenBD**: ISBN から日本語書誌・読み仮名（`ForcedSortName`）・表紙を取得（API キー不要）
  - **楽天ブックス API**（任意で Application ID 設定）
  - **Google Books API**（任意で API キー設定）
  - **国立国会図書館サーチ (NDL OpenSearch)**

## インストール（Plugin Repository）

Jellyfin 管理画面 → **プラグイン → リポジトリ** に以下を追加してください（リリース公開後に利用可能）：

- **Jellyfin 12.0.x**: `https://tkgstrator.github.io/Jellyfin-Kindle-Metadata/manifest.json`
- **Jellyfin 10.11.x**: `https://tkgstrator.github.io/Jellyfin-Kindle-Metadata/manifest-jellyfin-10.11.json`

## 開発・テスト

```bash
dotnet restore
dotnet build --configuration Release
dotnet test --configuration Release
./scripts/package.sh
```

調査記録は [docs/research/kindle-api.md](docs/research/kindle-api.md) を参照してください。
