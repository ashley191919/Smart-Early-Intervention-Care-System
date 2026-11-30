# 跨角色登入導覽檢查與驗收（2026-12-01）

## 結論與範圍

目前主工作目錄已含醫療入口修正，本機瀏覽器的醫療 → 家長 → 醫療、醫療 → 教師 → 醫療均返回 `/staff-login.html`。本次不重複修改已正確的產品 HTML／JS，只補醫療入口回歸測試及本報告。**不能宣稱共同 Staging 或整體跨角色登入已修正完成**：未取得 Staging 固定 SHA、對應部署資產與測試帳號，本機家長頁也不是任務所述的 Email OTP 版本。

工作目錄：`C:\Users\Sy\source\repos\Smart-Early-Intervention-Care-System`。
開始分支：`feature/medical-backend`。
開始及完成 HEAD：`349500767d598c65cf7d0cef76bb2f2584b582c8`。
未切換 worktree／分支，未 merge、rebase、cherry-pick、commit、push 或部署。

開始時已有以下變更，本次不讀取其敏感內容、不覆寫、不還原、不納入本次交付：

```text
 M docs/v5.3/integration-manifest.md
?? docs/database/init-0-to-04.generated.sql
?? docs/v5.3/07-01-medical-minimum-api-contract.md
?? git
```

## 版本與根因證據

本機含 `staff-login.html`、`index.html`、`js/login.js`、`js/parent-login.js`、`js/teacher-access.js`、`frontend-preview.html` 及相關工作台，不存在獨立 `parent-login.html`、`teacher-login.html` 或 `login.html`；家長／教師入口是 `index.html` 中不同分頁。沒有另一個獨立舊醫療登入 HTML，舊表單是 `index.html:75-84` 的隱藏 medical panel。

`git show fb14c1f3dd855b83d997674751b740b70b9dc31b` 提供實際行為證據：

1. 修正前 `login.js` 的 `selectRole()` 對醫療分頁與其他角色採相同切換方式，會顯示 `index.html` 內另一套單位代碼、帳號、密碼表單。這與獨立 `staff-login.html` 是不同 DOM／樣式，不是依檔名猜測。
2. 修正前該共用表單的「前往醫療人員工作台」直接連到 `/staff-dashboard.html`。現有 `staff-auth.js` 會在未登入的 401 情況返回醫療登入；這可解釋「按工作台後回到正式登入」的程式路徑，但本次沒有舊 Staging 的網路紀錄可證明當時確實收到 401。
3. 修正前 `system-demo-ui.js` 以 capture 事件攔截 medical submit／`.login-button`，接受硬編碼 Demo 資料後導向 dashboard。上述提交已移除攔截；本機專用醫療登入也不載入該 script。
4. 上述提交已將 medical 分頁、舊 medical submit、舊工作台連結與 frontend preview 統一至 `/staff-login.html`，並更新共用頁 script 版本參數。本次 HEAD 已包含此提交。

本機現況：`login.js:28-30` 在切換 panel 前先返回正式入口，因此舊 medical panel 不會經正常跨角色操作顯示。本次瀏覽器兩種往返均確認最終網址為 `/staff-login.html`。共同環境是否缺少上述提交、混用新舊靜態資產或受快取影響，仍須 16 提供部署證據，不能將其中任一假設寫成已確認根因。

## 登入與相關導覽盤點

下表路徑皆相對 `EarlyInterventionCare.Api/wwwroot/`；行號指本次 HEAD（產品檔未變）。「其他組員」依 `docs/login-prototype.md` 的醫療 A／家長 B／教師 C 分工與本次使用者限制判斷，共用檔須協調其對應角色區塊。

| 角色 | 檔案:行 | 名稱／觸發方式 | 目前目標 | 預期目標 | 舊版／原型 | 建議／處理 | 涉及其他組員 |
|---|---|---|---|---|---|---|---|
| 醫療 | staff-login.html:30 | 家長／照顧者，href | /?role=parent | 16 確認的家長正式入口；目前本機同左 | 專用登入連至共用家長頁 | 保留；等待正式家長版本 | 目的頁家長 B／11 |
| 醫療 | staff-login.html:31 | 幼兒園教師，href | /?role=teacher | 同左（待共同版確認） | 目的頁含開發驗證 | 保留 | 目的頁教師 C |
| 醫療 | staff-login.html:32 | 醫療行政，href | # | 本頁 | 否 | 保留 active tab | 否 |
| 家長／教師 | index.html:31、js/login.js:26-30,49-60 | 醫療行政，click／鍵盤 | assign /staff-login.html | /staff-login.html | 已修正舊 panel 行為 | 保留，既有 VM 測試及本次瀏覽器通過 | 共用檔，醫療邏輯 |
| 共用 | index.html:29-30、js/login.js:33-46 | 家長／教師分頁 | 原頁切換 panel，不導頁 | 同左 | 家長原型／教師混合模式 | 不改其流程 | B／C |
| 共用 | js/login.js:101-104 | ?role=medical／parent／teacher | medical 導向正式入口；其他選 panel | 同左 | 舊入口相容 | 保留 | 共用檔 |
| 舊醫療 | index.html:76-81、js/login.js:70-73 | 安全登入，submit | assign /staff-login.html，不呼叫登入 API | /staff-login.html | 隱藏舊表單 | 保留既有安全導向；移除 DOM 須先協調 | 共用頁 |
| 舊醫療 | index.html:82、js/login.js:75 | 前往醫療人員登入，href | /staff-login.html | 同左 | 原工作台捷徑已被既有提交替換 | 保留；未刪頁 | 共用頁醫療區塊 |
| 舊預覽 | frontend-preview.html:1 | meta refresh／備援 href | /staff-login.html | 同左 | 是 | 既有相容入口，保留 | 共用整合入口 |
| 舊預覽 | js/system-demo-ui.js:47 | location.replace | /staff-login.html | 同左 | 是，防禦性分支 | 保留；現 preview HTML 未載入此 JS | 共用 script |
| 醫療 | staff-forgot-password.html:46 | 返回登入，href | staff-login.html（解析為 /staff-login.html） | /staff-login.html | 無登入捷徑 | 保留，新增解析測試 | 否 |
| 醫療 | staff-reset-password.html:47 | 返回登入，href | staff-login.html（解析為 /staff-login.html） | /staff-login.html | 無登入捷徑 | 保留，新增解析測試 | 否 |
| 醫療 | staff-login.html:52 | 忘記密碼，href | staff-forgot-password.html | 同左 | 不屬跨角色入口 | 保留 | 否 |
| 醫療 | js/staff-login.js:153-154 | 真實 session 登入成功，assign | staffPagePath /staff-dashboard.html（可保留 source=api） | 同左 | 否 | 保留完整驗證流程 | 否 |
| 醫療 | js/staff-auth.js:54-55,191-202 | 未登入／失效／登出，replace | staffPagePath /staff-login.html（可保留 source=api） | 同左 | 否 | 保留 Cookie／CSRF／登出機制 | 否 |
| 家長 | index.html:43 | 前往家長工作台，href | /parent-workspace.html | 正式 OTP 驗證後的受保護工作台 | 未驗證直接入口 | 建議 B 移除此行；本次不修改 | B／11 |
| 家長 | index.html:57 | 驗證完成的前往家長工作台，href | /parent-workspace.html | 真實 OTP 驗證成功後目標 | 本機僅手機原型 | 不能直接套用到 Email OTP；請 B 確認正式版後保留真正成功流程 | B／11 |
| 家長 | js/parent-login.js:100-118 | 本機產生 OTP 比對成功，assign | /parent-workspace.html | 正式 Email OTP session 成功後目標 | 是，無 API／token | 不改；本機不是正式 Email OTP 實作 | B／11 |
| 教師 | index.html:72 | 前往教師工作台，href | /teacher-workspace.html（沒有 mode=authorized） | 授權驗證成功回傳的 workspaceUrl | 未驗證原型入口 | 建議 C 移除此行；不移除驗證按鈕／成功回呼 | C |
| 教師 | js/teacher-access.js:89 | DEMO- 碼分支，assign | /teacher-workspace.html?mode=demo | 正式導覽僅走授權 API 回傳目標 | Demo，使用 sessionStorage | 建議 C 與 16 評估正式入口排除此分支；不直接修改 | C |
| 教師 | js/teacher-access.js:100 | verify API 成功，assign | result.workspaceUrl | 同左，後端授權驗證決定 | 正常驗證分支，目前 /api/dev | 保留；實際 Session 驗證待共同版 | C |
| 教師 | js/teacher-access.js:31 | 開啟教師登入，動態 href | 經同源與 /?role=teacher 檢查的 invitationUrl | 同左 | 開發授權邀請 | 保留動態授權及 fragment 處理 | C |
| 家長 | js/parent-workspace.js:23 | 開啟教師登入，動態 href | teacherPreviewUrl | 正式家長授權產生的入口 | 本機 fixture | 請 B／C 比對正式版；不修改 | B／C |
| 教師 | teacher-workspace.html:38,63 | 返回教師登入，href | /?role=teacher | 同左 | 同頁含原型及 authorized 模式 | 保留；authorized 點擊有保存／登出攔截 | C |
| 教師 | js/teacher-workspace.js:177,241 | 授權模式登出／失效後返回入口 | /?role=teacher | 同左 | authorized Session 流程 | 保留 saveDraft、logout 與錯誤處理 | C |
| 家長／教師 | js/workspace-user-menu.js:34 | 身分選單登出，assign | /?role= + role | 對應角色登入 | 共用原型；authorized 教師有獨立處理 | 不改其登出機制 | B／C |
| 家長 | js/parent-workspace.js:109 | 工作階段失效返回，href | /?role=parent | 同左／待正式版本確認 | 本機狀態展示 | 不修改 | B |

已掃描全部 wwwroot HTML／JS 的 href、onclick、`.onclick`、`location.href`、`location.assign`、`location.replace` 及直接 location 指派。未找到其他跨角色登入入口或內嵌 onclick 導覽。`location.href` 出現處也包含 URL 解析基準，不能當成跳轉；`medical-case-create-adapter.js:136` 的 `location = new URL(...)` 是區域變數。其他實際跳轉為 `form-assign.js:125` 的個案詳情、`medical-case-create-api.js:31` 的建立後回呼、`parent-workspace.js:144` 的 Demo 問卷，皆非登入／跨角色切換，不更動。其他醫療工作台 HTML 的側欄 href 是個案、儀表板與問卷頁內導覽，不是登入入口。

未找到額外「前往工作檯／前往工作台」入口；文字搜尋同時檢查兩種寫法。`staff-login.html` 的 FAQ／服務條款／隱私政策 `href="#"`、共用頁資訊對話框與教師 scan／view 狀態按鈕不會導往另一角色或工作台。

## 其他組員待處理與舊頁建議

- 家長 B／11：建議刪除 `index.html:43` 未驗證工作台連結；`index.html:57` 與正式 Email OTP 成功轉址應以正式版本為準，不因文字相似直接移除。保留 Email OTP、Session、綁定檢查。
- 教師 C：建議刪除 `index.html:72` 未驗證工作台連結；保留 `teacher-access.js:100` 的成功回呼、QR／動態授權及 Session 驗證。正式導覽是否排除 Demo 碼分支請與 16 決定。
- 共用舊 medical panel：目前正常導覽不顯示，submit／href 亦不繞過登入。建議之後協調刪除舊表單 DOM 及其專用處理，或換成單一正式入口；本次不執行。
- `frontend-preview.html` 已是正式登入相容重新導向，不另刪除或改向。上述提議均未套用至他人檔案。

## 本次實際修改

1. `tests/StaffLoginEntry.test.cjs`：新增醫療頁兩個角色 href → 共用 panel → 正式醫療入口的組合測試；新增忘記／重設密碼相對 href 的標準 URL 解析測試。這些是 Node VM／原始碼測試，不冒充瀏覽器或正式登入。
2. 本報告。

沒有修改產品 HTML、JS、CSS、後端、Program.cs、資料庫、Migration、Tailscale、Staging 或 11 候選分支。

## 實際驗收

使用既有 `node tests/StaffLoginEntryPreviewServer.cjs` 在 `http://127.0.0.1:60587` 提供目前 wwwroot。這是僅綁 loopback 的靜態 fixture，**不啟動 API Program、不讀 secrets、不接資料庫、不建立 Session**；`/api/*` 固定回 503。不能將此 503 視為正式 API 的未授權保護證據。

使用真實 in-app browser 操作 role links／tabs，導覽完成後確認 URL。桌面 viewport 為 1440 × 900 CSS px，手機為 390 × 844；結束已 reset 臨時 viewport。未填入真實個資或帳號。

| # | 驗收項目 | 結果 | 證據／限制 |
|---|---|---|---|
| 1 | /staff-login.html 可開啟 | PASS | 本機瀏覽器顯示專用醫療頁，HTTP fixture 亦回 200 |
| 2 | 原登入欄位／畫面 | PASS | 瀏覽器顯示單位代碼、帳號、密碼、安全登入；產品檔未改 |
| 3 | 醫療 → 家長 | PASS | 實際點擊 href，顯示家長 panel／手機欄位 |
| 4 | 家長 → 醫療 | PASS | 實際點 medical tab，waitForURL 確認 /staff-login.html |
| 5 | 教師 → 醫療 | PASS | 教師驗證按鈕顯示後點 medical tab，確認 /staff-login.html |
| 6 | 整體跨角色不再導向舊頁 | BLOCKED | 本機兩個往返通過；共同 Staging SHA／資產不明，無法驗收部署版 |
| 7 | 正常登入／授權流程 | BLOCKED | 107 項相關 Node 測試及 162 項離線真實服務檢查通過；缺實際帳號、Email OTP 版本與教師 Session 環境，非端到端通過 |
| 8 | 本次未引入未登入捷徑 | PASS | 僅測試／文件變更；既存家長及教師捷徑仍待他人處理，不能宣稱已移除全部捷徑 |
| 9 | 未登入的受保護頁／API 存取限制 | BLOCKED | 未啟動正式 API；Node 的 me 401／403 等分支及離線驗證只能補充，不能代替真實 HTTP／瀏覽器測試 |
| 10 | 桌面／手機排版 | PASS | 僅登入入口範圍；1440 × 900 三角色無水平溢出，醫療／家長／教師文件高度 900；390 × 844 醫療／家長無水平溢出，教師允許垂直捲動。未變更 UI |
| 11 | Console 無新增非預期錯誤 | PASS | 上述本機導覽與 FAQ 操作後 error／warn log 為空；未驗收登入成功後頁面 |
| 12 | 醫療相關自動化測試 | PASS | 下列指定測試皆 exit 0，沒有宣稱全專案測試通過 |

附加範圍檢查：他人原型工作台入口移除為 **BLOCKED**（權責限制，本次未修改）；Email OTP 為 **BLOCKED**（本機缺少對應版本）。整體交付仍為 BLOCKED。

幾何實測：桌面醫療登入按鈕 x=512..928、y=511.4..559.4；手機 x=40..350.4、y=515.7..563.7，均完整可見。桌面共用 FAQ 對話框 x=500..940、y=243.6..656.4，完整位於 viewport；可關閉。教師手機可垂直捲動，沒有裁切表單。Console 檢查不包含瀏覽器工具執行指令本身的 locator 診斷。

已執行：

```text
node --test tests/StaffLoginEntry.test.cjs tests/StaffAuthenticationFrontend.test.cjs tests/MedicalApiClient.test.cjs tests/StaffPermissionPresentation.test.cjs
  修改前：105 PASS，0 FAIL
node --test --test-reporter=dot tests/StaffLoginEntry.test.cjs tests/StaffAuthenticationFrontend.test.cjs tests/MedicalApiClient.test.cjs tests/StaffPermissionPresentation.test.cjs
  修改後：107 PASS，0 FAIL，exit 0
dotnet run --project tests/StaffAuthenticationAcceptanceHarness.csproj --no-restore
  PASS: 162 offline real AuthenticationService acceptance checks
  使用 synthetic SQL reader，不連 MySQL；不包含 HTTP pipeline 或瀏覽器驗證
git diff --check
  PASS（僅 Git 既有 LF/CRLF 提示，無 whitespace error）
```

## 待 16／其他組員確認

1. 請 16 提供目前 HTTPS Staging 實際部署的完整固定 commit SHA、入口 URL 及靜態資產對應 SHA；確認是否包含 `fb14c1f3dd855b83d997674751b740b70b9dc31b`。不能只給分支名稱或假設 HEAD 等於部署版本。
2. 請提供問題發生時 `index.html`、`js/login.js`、`js/system-demo-ui.js`、`staff-login.html` 的部署內容／雜湊及 script query 版本；必要時提供舊頁 → dashboard → staff-login 的 Network redirect／401 紀錄，以區分缺少修正與混用／快取資產。
3. 本機缺少「正式家長 Email OTP 登入頁及其配套 JS／API 契約」這個版本；目前無法得知該版本的實際檔名，不能編造缺檔名稱。請 16／11 提供整合候選完整 SHA、檔案清單與正式入口路徑。已知本機同功能位置是 `index.html`、`js/parent-login.js`，目前為手機原型；不自行取得或修改 11 分支。
4. 請教師負責人確認共同版登入頁、`teacher-access.js`、workspaceUrl 與 Session 流程的固定 SHA，並評估上述原型入口移除提議。
5. 後續端到端需獨立安全測試環境、虛構醫療測試帳號、Email OTP 測試收件方式及教師動態授權測試資料；不能以靜態 fixture 替代。

建議 commit 訊息：`test(auth): audit cross-role login navigation and extend entry coverage`。
停在 commit 前，未 stage 或 commit。

## 完成時 Git 狀態

`git diff --stat`（原樣包含既有他人修改）：

```text
 docs/v5.3/integration-manifest.md | 16 ++++++++++++++++
 tests/StaffLoginEntry.test.cjs    | 23 +++++++++++++++++++++++
 2 files changed, 39 insertions(+)
```

其中 integration-manifest 的 16 行為開始前已存在；本次 tracked diff 僅測試新增 23 行。新報告尚未追蹤，不會出現在上述 stat；不得為了讓 stat 顯示它而混合 stage 既有變更。

`git status --short`：

```text
 M docs/v5.3/integration-manifest.md
 M tests/StaffLoginEntry.test.cjs
?? docs/database/init-0-to-04.generated.sql
?? docs/v5.3/07-01-medical-minimum-api-contract.md
?? docs/v5.3/07-cross-role-login-navigation-audit.md
?? git
```

本次靜態 fixture 已停止；未改動任何既有服務。HEAD 與開始相同。
