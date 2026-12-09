# 07 醫療端第三批：個案管理 UI 恢復

## 範圍及保留

- 沿用 `fix/07-medical-ui-restoration`，worktree：`C:/Users/Sy/.codex/worktrees/07-medical-ui-restoration/Smart-Early-Intervention-Care-System`。
- 起始 HEAD：`18972f0494703da07c71f5311b49a7f2b6fcf851`；只有已知 Dashboard 驗收文件的 2026/12/10 待接線需求未提交，沒有其他非預期異動。
- Dashboard 文件 SHA-256：`E11F2EA7D8B0FBE48AF1F4A47FBCACFDD887CCA82419345A5293302233D90E5C`。本輪完整保留，排除於 commit 之外。
- 僅定向參考使用者兩張原設計截圖與 `349500767d598c65cf7d0cef76bb2f2584b582c8` 的 cases.css，未重跑歷史調查。
- 未修改登入、Dashboard、共用資料模型／認證傳輸、其他功能頁、後端、資料庫、Migration；未修正或執行 case-edit 既有錯誤測試。
- 原工作區的 HEAD、完整 Git 狀態及 26 個異動／未追蹤檔案的內容雜湊於工作樹外記錄，交付前逐項核對保留。

## 修改內容及檔案

- `EarlyInterventionCare.Api/wwwroot/cases.html`：搜尋欄左、四個篩選右；保留原排序下拉位置，明示本頁排序；新增搜尋清除按鈕；移除可見重新載入按鈕與通知內開發說明。七欄順序及底部分頁維持原設計。
- `EarlyInterventionCare.Api/wwwroot/js/cases.js`：正式搜尋固定傳入 pageSize=10；底部顯示正式 totalCount「共 X 筆」。沿用 page 直接跳頁、搜尋防抖／組字、競態處理、篩選及頁面失效內部重查，不切割目前頁面資料冒充後端分頁。
- 狀態僅於此列表畫面將 NEW／TO_CONTACT 顯示待聯繫，APPOINTED／WAITING_FORM／FORM_COMPLETED 顯示進行中，COMPLETED 顯示已完成。底層六種正式狀態未改。
- 姓氏頭像、遮罩姓名及正式識別碼保留，更新日期以 Asia/Taipei 顯示 YYYY/MM/DD。優先程度、聯絡人保留「未提供」，不補假資料或逐筆讀詳細資料。
- 移除文字重新載入按鈕後，保留內部 reload；錯誤狀態於 online／focus 事件恢復查詢，亦可透過搜尋／篩選重新讀取，沒有持續重試迴圈。既有結果縮減的超頁重查機制不變。
- `EarlyInterventionCare.Api/wwwroot/css/cases.css`：搜尋欄尺寸、清除鈕、固定七欄表格、文字換行及綠色圓角分頁。修正目前頁碼因 disabled 樣式變淡的問題；窄版仍保留卡片式閱讀，不產生文件橫向溢出。
- `tests/MedicalCaseSearchBrowser.cjs`、`tests/MedicalCaseSearchFixture.cjs`：擴充定向合成驗收。
- `tests/MedicalCasesPreviewServer.cjs`：本機唯讀合成資料驗收入口。

## 測試

- `node --test tests/MedicalCaseSearch.test.cjs`：18 項通過。共享 client／store 的預設 20 筆契約維持原樣；只有個案管理頁每次明確傳入 10。
- `node tests/MedicalCaseSearchBrowser.cjs`：159 項通過。使用 `MEDICAL_PLAYWRIGHT_MODULE=C:/Users/Sy/.codex/tmp/medical-wiring-browser/node_modules/playwright`。
- 0、1、10、11、24 筆：第一頁、末頁、直接數字跳頁、上一頁、總數、最多 10 筆、空資料第 1 頁與停用兩側箭頭；另保留 63 筆跨七頁無遺漏／重複驗收。
- 搜尋特殊字元、跨頁代碼與遮罩姓名、搜尋與分類組合、清除搜尋、搜尋／篩選回第一頁、防抖與延遲舊回應、分類底層六狀態、正式 caseId 導覽、結果縮減超頁恢復、不同授權範圍、無權限不呼叫、401／403／503 fail closed，以及 online 內部錯誤恢復。
- 1440×900、390×844，另以 1024×768 驗證長文字；檢查文件／主內容邊界、捲動後分頁可見、通知彈窗、長識別碼不變、日期格式、缺值及無逐筆詳細 API 呼叫。
- Chrome headless 使用獨立 context，不修改使用者瀏覽器；主要尺寸及長文字 context 結束前還原 1280×720。清單可垂直捲動，未縮小文字以塞滿一屏。
- 本機預覽另驗證 24 筆直接跳第 3 頁回傳 4 筆、0 筆空狀態與停用箭頭。
- `git diff --check` 通過。未連線正式 API／MySQL、不啟動後端 Host，不宣稱已完成正式帳號整合驗收。

## 本機預覽與截圖

啟動：`node tests/MedicalCasesPreviewServer.cjs`。

開啟輸出的 `/cases.html?source=api`，預設 24 筆；可追加 `&count=0`、`&count=1`、`&count=10`、`&count=11`、`&count=24` 或 `&fixture=long`。使用隔離合成認證與個案資料，僅供 UI 驗收，不代表真正登入或保存；不讀取帳密、不轉送正式 API，所有寫入與未提供 API 回 503。查看個案導向既有正式詳細頁，但此預覽不提供詳細 API。

截圖目錄：`C:/Users/Sy/.codex/outputs/medical-cases-20261210/`

- `cases-1440-viewport.png`：1440×900 實際 viewport，10 筆長清單正常垂直捲動。
- `cases-1440-full.png`：同一 viewport 下暫時展開捲動內容拍攝完整 10 列與底部分頁，拍攝後立即移除臨時樣式。
- `cases-empty-1440.png`：0 筆、第 1 頁綠色背景、兩側箭頭停用。

## 待 16 配合

- 個案列表正式優先程度與主要聯絡人摘要 DTO；目前安全缺值，不逐筆取得詳細資料。
- 跨頁全域優先排序的正式契約；本頁明示只有本頁排序，不宣稱全域。
- Dashboard 任意數字跳頁仍屬原待接線項目，本輪完全未修改 Dashboard 或其未提交需求紀錄。

本輪不 push、merge 或部署；完成獨立 commit 後停止等待人工驗收。
