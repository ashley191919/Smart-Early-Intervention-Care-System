# 三端前端整合候選交接

日期：2026-12-01。此版供前端驗收，尚未完成共同部署／三端 MySQL 閉環。

## 固定來源

- 醫療前端：feature/medical-backend，8c45deb4fd927ae01d3133aea4535467387dc7e5（已由提供者確認）。
- 家長與教師入口：codex/11-parent-mvp-contract-review，5957686c534104a9fd55c2c0599793bd9de06279。
- 採逐檔選取前端差異，未 merge 整個醫療分支。

## 整合內容

- `/` 主頁保留三端角色選擇，家長面板改用 parent-mvp 的 Email OTP 表單與 Client。移除舊手機模擬驗證及直接工作台捷徑。
- 切換角色會清除家長 OTP 挑戰、計時與欄位，使尚在等待的回應不能在切換後自動登入。
- 教師保留授權碼／QR、既有驗證跳轉與未授權直接進入的拒絕處理，未覆蓋先前修正。
- 醫療入口委派 `/staff-login.html`，採醫療來源的 Dashboard、個案管理、Guardian 選用、API Client、StaffAuth 與權限呈現。
- 保留 organizationCode、同源 Cookie JWT／CSRF、可信後端身分及權限檢查。移除舊醫療模擬登入事件攔截。
- 整合版 `js/medical-config.js` 預設 `caseSource: "api"`，同源 API 失敗不回退示範資料。這是與醫療原始 source 設定的明確差異；獨立測試主機的 Demo fixture 只在 tests 中啟用。
- 保留 `/parent-mvp-login.html` 獨立登入路徑以相容原有未登入／登出導覽；共用主頁與獨立登入頁共用相同 Email OTP Client。

## 驗證

- `node --test tests/*.test.cjs`：509 PASS、0 FAIL、0 SKIP。含醫療登入、Cookie／CSRF、Case／Guardian 契約、前端權限及家長／教師 Client；以 Node／VM／合成 HTTP fixtures 驗證，非共同 MySQL 驗收。
- `node tests/TeacherEntryBrowserAcceptance.cjs`：20 PASS、0 FAIL。Edge 無頭瀏覽器；1440×900、390×844、768×1024 主頁三端排列及 Email 入口，醫療登入跳轉，教師 code／QR 與未授權直接進入拒絕。API 401 為明確合成 fixture，非正式教師 Session 驗收。臨時 viewport 隨測試清除。
- `node tests/TeacherDraftBrowserSmoke.cjs`：PASS。合成 HTTP 下草稿保存、重開、衝突與提交回歸。
- 截圖與摘要：`docs/evidence/unified-frontend-20261201/`。
- 既有 .NET TeacherAccess 稽核 notice 測試問題沿用前次交接文件記載；本次沒有修改後端或重跑該 Harness，不宣稱全套 .NET 通過。

## 交接邊界

產品修改位於 `EarlyInterventionCare.Api/wwwroot/`。另外納入醫療 Node 測試、tools/medical-frontend 打包工具及其合成 fixture `Development/MedicalDemoFixture.json`（供測試讀取，不代表正式 Seed）。未修改 C# API、Program、Entity、DbContext、Migration、Snapshot 或連接組員資料庫。

共同後端沿用本工作樹既有版本，尚未宣稱與醫療全部進階 API 相容；分配、編輯、Workflow 等是否有可用後端仍依共同部署契約。不得因前端已有按鈕而解除後端權限。

## 後續核對

1. 醫療端驗收者確認本候選的登入、Dashboard、個案列表／詳細、新增／選用 Guardian 與錯誤提示；API 模式需配合後端合成環境，純靜態站不能完成登入。
2. 共同部署維護者選取本次前端差異，保留其後端與核准 Schema，提供實際部署完整 SHA、同源 HTTPS 網址及安全交接的合成帳號。
3. 共同 Host 實測醫療登入→Guardian 查詢→建案→MySQL 重查，以及家長 Email OTP→綁定→Consent→問卷草稿／提交／回執。
4. 目前本機 parent acceptance Host 為家長合成驗收專用，不提供共同醫療登入服務。正式 SMTP、同意本文、資格交易協定與共同 MySQL 結果依原交接狀態另驗，不因 UI 整合宣稱完成。

## 醫療來源小幅更新（2026-12-01）

- 新來源：feature/medical-backend，03d17b638ff0ea2d7e4343c38d79eaefbed96fb3，基於 8c45deb。
- 產品差異限 case-create.html、js/case-create-contacts.js、js/medical-contact-selection.js、response-detail.html 四檔。未修改左側導覽（包含總覽）、Dashboard HTML／CSS／JS、家長或教師入口。
- 沒有可用聯絡人來源時，停用既有聯絡人選項並提供提示；查詢 401／403／404／409 時顯示對應安全訊息、清除過期選取，避免使用舊 Revision 繼續建案。
- 移除 Word 匯出按鈕，Excel 保留；尚無正式下載 API 時保持停用，不宣稱已能下載。
- 更新來源的三份 Node 測試，新增 MedicalContactBrowserSmoke.cjs 與其驗收說明。
- 本輪 `node --test tests/*.test.cjs`：515 PASS、0 FAIL、0 SKIP。
- `node tests/MedicalContactBrowserSmoke.cjs`：PASS，涵蓋聯絡人來源不可用、分頁／搜尋／關係選擇、新增及既有兩模式、錯誤拒絕、桌面及手機對話框邊界、僅保留 Excel。使用明確合成 HTTP，不是共同 MySQL 驗收。臨時 viewport 清除，獨立瀏覽器程序結束。
- 本輪沒有修改或執行 Excel 後端 Harness，組員提供的 1,691 項結果不列為本輪重跑成果。共同 Guardian 與 Excel 下載端點仍需部署後驗收。
