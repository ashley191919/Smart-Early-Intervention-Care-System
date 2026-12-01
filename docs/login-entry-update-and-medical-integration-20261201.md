# 登入入口修正與醫療版本整合邊界

日期：2026-12-01。分支：`codex/11-parent-mvp-contract-review`，基底 `f6042779354c9066c8bbeedbba5d7305abbcc1d9`。

## 本批交付

- 獨立家長登入 `parent-mvp-login.html`：沿用原醫院配色、欄位間距、資訊圖示及 FAQ；沒有驗證前直達工作台的連結。只有後端 Email OTP 驗證成功才由既有 Session 程式跳轉。
- 三端舊首頁 `index.html`：只移除教師分頁驗證前的「前往教師工作台」連結；授權碼輸入、QR 入口及驗證成功跳轉邏輯保留。
- `teacher-workspace.html` / `js/teacher-workspace.js`：內容初始隱藏；直接進入一般教師網址先查後端會話，失敗時清空任務區並顯示返回教師入口，不再回退到固定展示問卷。未確認會話前不顯示固定任務數。已驗證 `mode=authorized` 路徑保留。明確的 `mode=demo` 仍是隔離前端 fixture，不產生真正教師會話或 MySQL 授權。
- 手動驗收工具：`python tests/RunParentMvpAcceptance.py --interactive`。建立自己的 TEMP MySQL、合成帳號與 HTTPS Host，Ctrl+C 結束自己建立的程序；使用既有 ASP.NET localhost 開發憑證，不安裝/信任憑證。未修改產品 Program.cs 或資料庫 Migration。

家長獨立頁目前只呈現家長登入，不自行建立醫療/教師驗證邏輯。共同首頁家長區仍是舊手機 fixture，**本批尚未宣稱三端入口已統一**。後續由共同 Host 選取家長區必要差異，不能整檔覆蓋首頁或把舊手機示範當正式登入。

## 驗證結果

| 項目 | 結果 | 範圍 |
|---|---|---|
| 家長瀏覽器 | 40 PASS / 0 FAIL | 獨立 Kestrel + MySQL、合成 OTP 收碼器；含登入/FAQ 三種尺寸與完整填答。後續僅修改教師入口，未重跑此家長流程 |
| 家長 API / 新程序查回 | 42 PASS / 0 FAIL；新程序 3 PASS | 手動環境啟動前另行建立的 API 測試庫；來源實際 Controller / Service |
| 教師入口瀏覽器 | 13 PASS / 0 FAIL | 真實 Edge + Node 401 拒絕 fixture：無直達按鈕、保留 QR、直接網址/authorized 網址不呈現指派問卷、無假任務數、1440×900 |
| 教師草稿瀏覽器 | PASS | 原 TeacherDraftBrowserSmoke：已授權合成 HTTP fixture、保存/重載/衝突/提交；不是實際 MySQL 教師授權驗收 |
| 前端 Client | 14 PASS / 0 FAIL | ParentMvpFrontend + TeacherDraftClient |
| 舊教師後端腳本 | **未完整通過** | TestTeacherAccess.ps1 在 `Development query filter/limit/no-store and memory notice` 失敗，其後項目未執行 |

舊腳本仍要求稽核回傳含「尚非正式持久化稽核」，但目前未修改的 `DevelopmentAuditLogsController` 已回傳 MySQL 保存說明；本次不修改後端或放寬這個測試。此失敗必須另行修正測試/稽核契約後重跑，不能宣稱完整教師安全回歸通過。

教師後端目前仍是 `/api/dev/teacher-workspace/...` Development 路徑，既有 `TeacherAccessMiddleware` 在非 Development 環境直接回 404；Development 的 Task Controller 檢查可信會話，失效回 401。這是原碼核對；新增瀏覽器測試的 401 是替身，不當成共同 Host / 真 MySQL 教師服務通過。QR 入口保留也不等於相機掃碼與正式 Grant 完成驗收。

證據：[家長登入](evidence/login-entry-20261201/parent-login-1440.png)、[家長瀏覽器結果](evidence/login-entry-20261201/parent-browser-results.json)、[教師拒絕畫面](evidence/login-entry-20261201/teacher-denied-1440.png)。

## 醫療端版本其實已可取得

已 Fetch 並核對 GitHub：

- 07：`feature/medical-backend` / `8c45deb4fd927ae01d3133aea4535467387dc7e5`。
- 16 家長候選：`codex/16-parent-mvp-schema` / `951f5926e44950024b01003813e28731f39265b9`。
- 16 共用後端：`codex/16-shared-backend-delivery` / `36a2207f399192802b8bf18dabf8be5d2a7e7e84`，已是本分支的歷史基底。

沒有 Pull/Merge 07 整個分支。本分支缺少 07 的部分新版醫療 UI，而 07 分支未包含這套 `/parent-mvp/` 資產；不能用任何一方的整個 wwwroot 取代另一方。GitHub 的來源 SHA 也不代表 16 目前部署中的 SHA。

### 下一批醫療登入的逐檔範圍

以下為已可取得的 07 固定來源，**本批尚未搬入產品**：

1. `wwwroot/staff-login.html`：orgCode/帳密欄位與 API scripts。
2. `wwwroot/js/staff-login.js`：POST `/api/auth/staff-session`、organizationCode、既有 Session 的 CSRF、防止重複送出與錯誤處理。
3. `wwwroot/js/medical-api.js`：同源 transport、受控路徑與固定頁面導覽。
4. `wwwroot/js/medical-config.js`：部署設定；07 固定來源目前 `caseSource: "demo"`，正式 API 模式需由共同部署明確配置或受控 `source=api` 流程選取，不能登入後默默落入展示資料。
5. `wwwroot/js/login.js`：醫療分頁/舊表單導向專用 staff-login，清除舊密碼。選取其醫療相關差異，不覆蓋家長/教師入口修改。
6. `wwwroot/js/system-demo-ui.js`：核對舊的醫療登入攔截器；只搬 staff-login 不處理這支會讓舊 DEMO handler 攔截真正登入。與 07 固定來源一同審查。

登入後工作台的 `staff-auth.js`、角色/權限/頁面守衛及導覽依賴須成組核對，不能只複製登入頁後宣稱醫療整合完成。07 自己的交付報告位於 `docs/v5.3/07-medical-frontend-integration-audit.md`，已明示保留其 UI、不得由舊 Staging 覆蓋，以及共同 Staging 尚待驗收。

共同後端已具有 `/api/auth/staff-session`、HTTPS、TrustedOrigins、Cookie/CSRF 與 organizationCode 規則。下一批不應另造登入 API，不改成由 JavaScript 儲存醫療 JWT，不繞過這些限制。

### 只需再向組員確認的交付

- 07：確認上述 `8c45deb` 是否是本輪核定醫療前端來源；若有未 Push 修改，請提供新分支/完整 SHA，而不是只給截圖。明確交接 API 模式與登入後頁面守衛相依。
- 16：提供共同 Host **實際部署 SHA**、私人 HTTPS 網址、可測 API 範圍及合成醫療帳號的安全交接方式；確認納入此批家長/教師入口後的部署版本。
- 各自不整檔覆蓋 index/Program/DbContext/Migration；由共同整合分支逐批接醫療登入 → 家長 Email 入口 → 原 SMTP 接線，再驗收三種身分與未登入拒絕。

本機 5395 目前是獨立家長合成測試 Host，不是醫療 Cookie/教師正式授權的共同部署；不能用它代替 16 提供的 Staging 驗收網址。
