# CLAUDE.md

`Jellyfin-Kindle-Metadata` の設計指針（`tkgstrator/Jellyfin-AppleMusic-Metadata` 準拠）。

## 設計方針

1. **HTML スクレイピングは行わない。** ローカル EPUB/OPF 抽出と公開 JSON/XML API（OpenBD / 楽天ブックス / Google Books / NDL / Amazon ASIN Image CDN）のみ使用する。
2. **個人アカウントの認証情報（Amazon Cookie 等）をプラグインに保持しない。**
3. **マルチターゲット**: `net9.0`（Jellyfin 10.11 ABI）と `net10.0`（Jellyfin 12.0 ABI）を常に両方ビルド・テストする。
4. **リリース成果物**: `scripts/package.sh` + `scripts/meta.template.json` + `scripts/manifest.py` を使い、ABI 別・チャンネル別の `manifest.json` を GitHub Pages に配信する。
5. **設定画面の UI 文言は英語**。README / docs / コミット本文は日本語可。
6. **Strict Analyzers**: `TreatWarningsAsErrors = true`、`jellyfin.ruleset`、`dotnet format --verify-no-changes` をすべて通過させる。
