# 5191 中文同意書與個案代碼交接

`scripts/Seed-5191-ChineseConsentAndCaseCode.sql` 包含 11 原先在 5395 驗收的中文同意書全文，以及 11 的合成個案代碼資料更新。家長工作台使用 API 的個案代碼，首頁會顯示「個案代碼 CASE-2026-011」。

## 16 的部署步驟

1. 在 5191 的獨立合成 MySQL 連線確認資料庫及 server UUID。在同一個連線將 `@earlycare_preview_server_uuid` 設為核對過的值，再執行 SQL。確認 `target_verified = 1` 且回傳 `acceptance-zh-tw-1`。
2. 中文版供合成展示。若要在 5191 啟用，將該環境的 `ParentModule__DocumentVersionId` 設為 `375425f6-f604-48dd-96fe-6291050cc6dd`，並確認 `ParentModule__ScopeCode` 為 `CASE`、同意功能已啟用。這個設定會影響同一部署的家長。舊版同意紀錄會保留，切換後使用者需對新版本重新同意。請先安排版本切換時機。
3. 使用 11 合成帳號核對首頁代碼及同意書標題、正文與兩項選擇。確認個案 ID、綁定與問卷任務仍可讀取。正式使用前請由院方確認同意書內容及使用方式。

SQL 僅操作 5191 合成資料庫中的指定個案與新同意書版本，沿用現有資料表。既有同意紀錄與舊版正文都保留。
