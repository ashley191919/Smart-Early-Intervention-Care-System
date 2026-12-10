# 醫療端第十三批補充：通知鈴鐺 Demo 殘留（2026-12-10）

## 影響範圍與修正

起始 HEAD `4385d906dba894f4879abf7b1ba47c5d628f23b1`，沿用 `fix/07-medical-ui-restoration` 與指定既有 worktree。

9 個醫療端 HTML 使用同一 `staff-header.js`：`staff-dashboard.html`、`cases.html`、`case-create.html`、`case-detail.html`、`case-detail-empty.html`、`case-edit.html`、`form-assign.html`、`response-detail.html`、`invitation-success.html`。新增個案、空資料個案詳細及舊邀請完成頁模板仍含「前端 Demo」說明；其餘頁面也共用尚未接線時的通知空狀態及數量標籤邏輯。

本輪只修正共用通知元件，不逐頁修改 HTML，不修改新增個案表單、九欄契約、聯絡人、CASE_MANAGER 限制或正式建案流程。舊邀請完成頁的其他展示內容不在本輪範圍。

- `EarlyInterventionCare.Api/wwwroot/js/staff-header.js`：正式 API 模式及未配置來源的頁面集中移除通知面板的舊描述，清空通知列與數字，顯示「通知功能尚未啟用」。可及性標籤不再宣稱 0 項／其他數量，沒有未讀或逾期數字。既有鈴鐺、圖示、導覽、開關／鍵盤操作及登出委派保留。
- 固定合成提醒陣列及合法 fixture 並未移除；只有明確啟用 MedicalDemoAccess 且非正式 API 模式才維持原合成路徑。未配置來源時不再自動回退到固定假通知。
- `EarlyInterventionCare.Api/wwwroot/css/staff-header.css`：新增狀態 class 沿用原說明的字級、間距及顏色，避免正式產品 CSS 隱藏舊 demo class 而看不到未啟用訊息；未變更鈴鐺與 Header 幾何。
- `tests/MedicalHeaderNotificationBrowser.cjs`：新增通知元件定向驗證。
- `tests/MedicalDashboardOfficialBrowser.cjs`：僅更新舊通知文字斷言。本輪未重跑完整 Dashboard 業務測試。

## 正式通知契約待16確認

查閱目前 Controllers／Services 及 Header consumer，未找到正式鈴鐺通知 API 或已接入的正式通知來源。Dashboard 的正式待辦查詢不等同通知 feed，本輪未將待辦轉成通知，也未修改原 Dashboard 待辦接線。

待16提供／確認：正式通知來源與路徑、角色／院所／個案可見範圍、通知識別碼／內容／時間／導覽目標、未讀與總數語意、分頁／更新方式、已讀操作及 Cookie／CSRF／錯誤契約。在此之前維持「通知功能尚未啟用」，不將未接線呈現為零通知或目前沒有任何通知。不新增 API、後端機制、資料表或 Migration。

本補充取代舊 Dashboard 驗收文件中「目前無可顯示的通知」描述；原 Dashboard 文件因有使用者未提交更新，本輪未編輯。

## 必要定向測試

```powershell
$env:MEDICAL_PLAYWRIGHT_MODULE='C:/Users/Sy/.codex/tmp/medical-wiring-browser/node_modules/playwright'
node tests/MedicalHeaderNotificationBrowser.cjs
node --test --test-name-pattern='header delegates logout|登出錯誤提示' tests/StaffAuthenticationFrontend.test.cjs
git diff --check
```

- 通知瀏覽器 274 項通過：9 份真實 HTML／CSS 的共用 Header，1440×900 及 390×900；不顯示 Demo、固定通知、數字或零項可及性訊息；未啟用說明可見；彈窗完整位於 viewport；開關前後鈴鐺邊界相同；Escape 還原焦點、ArrowDown 開啟、選單互斥、登出錯誤回饋及不新增 API 請求。
- 額外檢查未配置來源的舊模板安全缺值、明確啟用的合成 fixture 仍可呈現原提醒。本測試隔離不相關頁面 controller，只驗證通知 Header，不宣稱重新驗收九頁的業務流程。
- 登出共用委派與提示的定向 Node 2 項通過。未重跑全部建案、問卷、Dashboard 或歷史回歸。
- 初次通知測試發現舊 `.header-demo-note` 在正式 CSS 下被隱藏，導致未啟用文字不可見；新增專用狀態 class 後重跑 274 項全通過。最終 0 失敗。
- 實際新增個案頁使用現有隔離合成 HTTPS 預覽、完整載入產品 scripts，確認 1440×900／390×900 通知顯示。彈窗邊界分別為 `(968,74.75,440,93.75)`、`(17,142.5,356,93.75)`，均在 viewport 內。擷取後還原 1280×720 並關閉 context。
- 沒有正式登入、資料庫、通知服務或持久化驗收。

## 截圖與本機預覽

- `C:/Users/Sy/.codex/tmp/medical-header-notification-20261210/notification-1440.png`
- `C:/Users/Sy/.codex/tmp/medical-header-notification-20261210/notification-390.png`
- 已啟動入口：`https://127.0.0.1:54893/case-create.html?source=api`，點右上鈴鐺。沿用上一輪僅存在記憶體的 HTTPS 合成預覽，無新增產品 API／檔案；本機自簽憑證可能需要瀏覽器確認。只有合成身分及聯絡人，所有寫入不可用，不回報建案成功。

## 保留與停止

Dashboard 未提交文件 `docs/medical-dashboard-ui-restoration-20261209.md` SHA256 仍為 `E11F2EA7D8B0FBE48AF1F4A47FBCACFDD887CCA82419345A5293302233D90E5C`，排除於本輪 commit。原 source/repos 工作區四個已修改項目及全部既有未追蹤檔案未操作；指定 worktree 的原有未提交變更保留。前十二批及補充成果保留，家長／教師端及後端未變更。不 push、不 merge、不部署；建立本補充 commit 後停止等待人工驗收。
