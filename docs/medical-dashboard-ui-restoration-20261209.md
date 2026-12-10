# 07 醫療端第二批：Dashboard 總覽 UI 恢復

## 工作區與範圍

- worktree：`C:/Users/Sy/.codex/worktrees/07-medical-ui-restoration/Smart-Early-Intervention-Care-System`
- 沿用分支：`fix/07-medical-ui-restoration`；起始 HEAD：`f3cc189df58304afe4e5eea584a352c2113f8a52`，起始工作樹乾淨。
- 整合候選基準：`606b80c5b78694d758538e26b511edf13ebb3e3c`。保留第一批登入 commit；登入 HTML、JS、CSS 皆無修改。
- 僅定向參考 `349500767d598c65cf7d0cef76bb2f2584b582c8` 的 Dashboard 程式與使用者截圖，未重跑完整歷史調查。
- 未修改其他功能頁、後端、資料庫或 Migration；未操作原工作區內容，未 push、merge 或部署。

## 修改檔案與恢復內容

- `EarlyInterventionCare.Api/wwwroot/staff-dashboard.html`：保留 Logo、Sidebar、單卡四列統計及四個篩選；移除 Dashboard 靜態 Demo 個案與統計數字，更新資產版本。
- `EarlyInterventionCare.Api/wwwroot/css/staff-dashboard.css`：恢復三欄列、圓形頭像、長識別碼換行及日期並排；查詢／下一頁與篩選同列，窄螢幕自然換列。
- `EarlyInterventionCare.Api/wwwroot/js/medical-dashboard-data.js`：正式資料以原樣的提醒標題與來源呈現；編號重複於姓名時顯示「姓名未提供」和人物圖示；有效姓名顯示遮罩與姓氏。識別碼原值、正式 caseId 導覽、cursor 分頁／過期重查、權限及 Session 隔離均保留。
- `EarlyInterventionCare.Api/wwwroot/js/staff-dashboard.js`：正式模式排序說明為「依最近更新時間排列」。
- `EarlyInterventionCare.Api/wwwroot/js/staff-header.js`：Dashboard 角色取正式 Session 的 CASE_MANAGER／MEDICAL_STAFF；正式姓名未提供時使用中性的「醫療人員」，不把帳號當姓名。鈴鐺及數量樣式保留，通知來源未提供時隱藏數量，開啟顯示「目前無可顯示的通知」。
- `tests/MedicalDashboardOfficialBrowser.cjs`：擴充定向驗收。
- `tests/MedicalDashboardPreviewServer.cjs`：只綁定 loopback 的唯讀合成資料驗收伺服器。

## 日期與待 16 接線項目

- 最近更新直接取正式 `updatedAtUtc`，以 Asia/Taipei 日曆日期輸出 `YYYY/MM/DD`，不顯示時分秒。
- 評估日期只取正式 `assessmentDate`；非空才顯示於更新日期右側，窄版換行。未用更新日期推測評估或期限。
- 定向核對 Producer：updatedAtUtc 來自預約、追蹤待辦或問卷任務的更新時間，並非個案本身最後更新；assessmentDate 目前來自預約。16 仍需確認對外欄位語意。
- 待 16：正式遮罩姓名（目前 Producer 重複 caseCode）、優先程度（目前只支援 NORMAL）、期限 DTO／狀態、跨分頁優先排序、登入者正式姓名、正式通知來源與數量。
- 一般優先程度沿用「—」。期限欄位缺值顯示中性「—」，輔助名稱「期限未提供」；不猜測已過期、今日到期或待處理。既有淺紅優先及期限標籤樣式保留，正式 Adapter 仍拒絕未約定的 HIGH，沒有擅自擴大契約。
- 缺少契約必填欄位仍 fail closed，顯示既有錯誤及重新查詢，不補假資料。

## 定向測試結果

使用 `MEDICAL_PLAYWRIGHT_MODULE=C:/Users/Sy/.codex/tmp/medical-wiring-browser/node_modules/playwright`，Chrome headless，隔離 HTTPS 攔截測試，不連線 MySQL 或啟動正式 API Host。

- `node tests/MedicalDashboardOfficialBrowser.cjs`：144 項通過，1440×900、390×844、1024×768。
- 檢查多筆與三種提醒來源、空資料、長遮罩姓名與未變更的長編號、缺少日期必填欄位、四個篩選、計數、末頁、cursor 原值、409 過期重查一次後停止、競態舊回應丟棄、混合 snapshot 拒絕、查看個案實際導覽、兩種正式角色、通知彈窗與鍵盤關閉、401／403／503、無權限不呼叫 API。
- 版面檢查文件無橫向溢出、主內容範圍、桌面分頁按鈕完整可見、通知視窗邊界、長識別碼換行。桌面正常三筆提醒與清單末端完整在一屏；長資料由主內容垂直捲動。隔離 context 結束前重設 viewport；關閉 context 不變更使用者原瀏覽器設定。
- `node --test tests/MedicalDashboardData.test.cjs`：14 項通過。
- `node tests/MedicalStaffLoginBrowser.cjs`：第一批登入瀏覽器回歸 133 項通過，含必填提示、CSRF、錯誤重試、Session 到期及登出。
- `StaffAuthenticationFrontend.test.cjs`：10 通過、2 既有失敗；舊登入 mock 缺少 `input.setAttribute`。已從起始 HEAD f3cc189 抽取相依原始檔於工作樹外重跑，重現完全相同兩項失敗；本輪未修改此測試或登入程式。
- 本機驗收伺服器另確認 Dashboard 成功顯示及 cursor 下一頁可操作。
- `git diff --check` 通過。

## 截圖及本機驗收

完整 1440×900 畫面（包含目前分頁的全部個案列）：
`C:/Users/Sy/.codex/outputs/medical-dashboard-20261209/dashboard-preview-1440.png`

三種尺寸及長姓名／編號截圖：
`C:/Users/Sy/.codex/outputs/medical-dashboard-20261209/medical-dashboard-{1440,390,1024}.png`
`C:/Users/Sy/.codex/outputs/medical-dashboard-20261209/medical-dashboard-long-{1440,390,1024}.png`

啟動：
```powershell
node tests/MedicalDashboardPreviewServer.cjs
```

開啟主控台輸出的 `/staff-dashboard.html?source=api`；可追加 `&fixture=long` 或 `&fixture=empty` 檢查長資料及空資料。可操作四個篩選、重新查詢、下一頁、身分選單及通知彈窗。

此入口為隔離的合成 Session／提醒回應，僅供視覺及互動驗收，並非正式登入、家長同意或後端保存成功。未提供正式 case-detail API，查看個案會導向原有正式詳細頁並安全顯示無法載入；不擴充本輪以外頁面。所有寫入與未定義 API 均回傳 503，沒有轉送後端或讀取帳密。正式操作仍須既有 API、Cookie、CSRF、角色權限及院所隔離驗收。


## 2026/12/10 確認：分頁樣式待後端接線

- Dashboard 每頁固定 10 筆提醒；個案管理每頁固定 10 筆個案。
- 兩頁採一致的底部數字頁碼樣式，分別保留各自的正式資料契約；Dashboard 不新增搜尋功能。
- 分頁位於清單最下方：左側顯示符合目前條件的正式總筆數，右側為上一頁箭頭、數字頁碼、下一頁箭頭；選取頁碼使用原設計綠色圓角背景。
- 數字頁碼可直接跳頁；第一頁停用上一頁，最後一頁停用下一頁。搜尋（僅適用既有搜尋頁面）或切換篩選時回第一頁。
- 空資料顯示「共 0 筆」，保留選取第 1 頁樣式，停用左右箭頭。
- 接線實作時移除可見的「重新查詢」及「下一頁」文字按鈕，保留必要的內部重查、錯誤恢復與分頁失效重查機制。
- Dashboard 任意數字跳頁的正式後端契約交由 16 確認；目前 cursor 契約僅有 nextCursor，不能製作假頁碼或以已載入資料前端切割取代正式分頁。
- 現階段保留既有正式分頁，不修改前後端、不繼續調查。個案管理的 10 筆與一致樣式需求一併列為後續項目，本輪不修改該頁。
- 保留 Dashboard commit `18972f0494703da07c71f5311b49a7f2b6fcf851`。本次僅追加需求紀錄，不重跑已通過測試、不單獨建立 commit；本輪停止，不 push、merge 或部署。
