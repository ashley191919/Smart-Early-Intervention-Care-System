# 醫療端第十一批：指派表單 UI 恢復

## 起點與範圍

沿用 `fix/07-medical-ui-restoration` 與既有 worktree `C:/Users/Sy/.codex/worktrees/07-medical-ui-restoration/Smart-Early-Intervention-Care-System`，起點 HEAD `93654a90da878668665d5e4fb7be809501fbd2af`。確認基準 `606b80c5b78694d758538e26b511edf13ebb3e3c` 存在、輪次接線 `e83cbc9` 是 HEAD 祖先。僅定向參考原設計 `349500767d598c65cf7d0cef76bb2f2584b582c8` 的指派頁 CSS 與使用者兩張截圖，未重做歷史調查。

本輪不修改表單紀錄產品頁、問卷填答詳細頁、家長端、教師端、後端、權限、資料庫或 Migration。Excel 留在詳細頁底部。沒有 reset、重建分支、push、merge 或部署。

## 修改檔案

- `EarlyInterventionCare.Api/wwwroot/form-assign.html`：原卡片、表頭、雙欄多選清單及右下取消／確認指派；清除固定示範問卷及個案內容，日期欄保留並停用，補回日曆圖示，更新本頁資源版本。
- `EarlyInterventionCare.Api/wwwroot/css/form-assign.css`：沿用原設計，增加清單內必要問卷／版本文字、停用日期與狀態標籤的局部樣式，修正隱藏元素被按鈕 display 規則覆蓋的問題。
- `EarlyInterventionCare.Api/wwwroot/js/form-assign.js`：保留正式 HTTPS／caseId 路由、StaffAuth、Cookie 與原 API adapter；移除本頁舊 localStorage 示範指派分支。
- `EarlyInterventionCare.Api/wwwroot/js/medical-api.js`：僅將既有 questionnaire-versions DTO 的 `questionnaireId` 保留在前端版本投影，供並排及種類／角色／輪次重複判定；沒有增加 API 或變更既有傳輸防護。
- `EarlyInterventionCare.Api/wwwroot/js/medical-assessment-rounds-controller.js`：恢復正式資料雙欄勾選、獨立必要性、即時統計、單筆指派及多筆安全阻擋；移除指派頁多餘管理連結及完成度統計。
- `tests/MedicalFormAssignFixture.cjs`、`tests/MedicalFormAssignBrowser.cjs`、`tests/MedicalFormAssignPreviewServer.cjs`：新增隔離合成資料、定向驗收與本機預覽。
- `tests/MedicalFinalWiringFixture.cjs`：補上正式 DTO 原有 questionnaireId。
- `tests/MedicalFormRecordsBrowser.cjs`：僅更新穿越指派頁時的舊 select／返回連結定位；紀錄頁測試斷言與產品功能保留。
- 本驗收文件。

## 已恢復 UI 與正式機制

- 個案卡片呈現正式 API 遮罩姓名、淺綠色姓氏頭像、個案代碼；NEW／TO_CONTACT → 待聯繫，APPOINTED／WAITING_FORM／FORM_COMPLETED → 進行中，COMPLETED → 已完成。
- 以正式 `questionnaireId` 並排同種類的家長及幼兒園教師版本。角色完全取 `respondentRole`，不以名稱推斷；名稱、版本、版本 ID 均取正式 scoped catalog。未提供對應角色版本時顯示停用勾選框及提示，不虛構另一份版本。
- 同問卷可同時勾選家長與教師；各版本／角色有自己的必要問卷設定。保留原設定的必要性預設 true，但初始沒有任何已選問卷。若同角色有多個正式發布版本，均顯示，選擇另一版本會替換同種類／同角色的版本選擇，符合正式同輪唯一限制。
- 統計以目前有效選取任務計算，四個角色項目為 4 份、家長 2／幼兒園教師 2；取消勾選立即更新。保留勾選後鍵盤焦點。
- 精簡顯示目前輪次及是否可新增指派。無 form.assign、非 CASE_MANAGER、已確認指派、FORM_COMPLETED／COMPLETED、缺少正式問卷識別資料均不允許新增；重複判斷包含同輪已取消任務，與現有 AssignmentExistsAsync 一致。跨輪任務不阻擋本輪。
- 確認指派只允許恰好一筆有效選取，原 flow 經原 assignTask 與 StaffAuth.cookieFetch 寫入，維持 Cookie／CSRF、院所及個案授權的後端最終驗證。送出僅含 questionnaireVersionId、respondentRole、assignmentRound、isRequired。
- 多選立即提示尚未建立任務，按確認也不發 POST，不偷偷選第一份、不迴圈寫入。建立任務不會確認整個輪次。
- 成功及 409 使用原 flow 內部重查；錯誤不自動重送。只有錯誤恢復時顯示重試，沒有常駐重新載入按鈕。身分／權限／個案範圍變更清空選擇與個案 DOM。
- 取消及上方返回入口回正式個案詳細資料的表單紀錄分頁，未送出勾選不建立任務。
- 「套用常用問卷」依本輪第四節明確要求移除；驗收清單中提到套用的項目改驗證按鈕不存在、無預選組合，沒有硬編碼常用問卷。

## 尚待 16 接線

1. 正式批次指派契約及其交易／錯誤回應語意。現階段只使用既有單筆 API；多選僅選擇與統計，不進行多筆正式寫入。
2. 問卷填寫期限欄位與保存／驗證契約。現階段日期為空且停用，明確提示待接線，不送 API、不宣稱保存、不借用家長邀請期限或教師授權期限。
3. 常用問卷組合及角色情境仍待臨床確認；本輪不開發設定、管理或後端功能。

上述共同後端需求集中於本文件，未修改 Dashboard 待接線文件，也未增加 SQL 草案或 Migration。

## 定向測試

執行：

```powershell
node --test tests/MedicalAssessmentRounds.test.cjs tests/MedicalApiClient.test.cjs tests/MedicalFormRecords.test.cjs tests/MedicalPhase1Contract.test.cjs
$env:MEDICAL_PLAYWRIGHT_MODULE='C:/Users/Sy/.codex/tmp/medical-wiring-browser/node_modules/playwright'
$env:MEDICAL_SCREENSHOT_DIR='C:/Users/Sy/.codex/tmp/medical-form-assign-20261210'
node tests/MedicalFormAssignBrowser.cjs
$env:MEDICAL_SCREENSHOT_DIR='C:/Users/Sy/.codex/tmp/medical-form-assign-20261210/regression'
node tests/MedicalFormRecordsBrowser.cjs
git diff --check
```

- Node API／輪次／表單紀錄／既有 transport owner 定向測試：54／54 通過。
- 指派頁瀏覽器：79 項通過。1440×900、390×900，另包含 390×844 長標題；雙欄同問卷四選、取消選取、各角色必要性獨立、同角色多版本唯一性、正式單筆 POST、Cookie／CSRF、當輪數字、已取消任務仍阻擋同輪重複、已確認輪次、兩種終態、角色／權限、六對三狀態分類、403／409／503 不重送、範圍失效清空、日期停用與無額外 payload、取消不寫入。
- 表單紀錄回歸：119 項通過；1440×900、1024×900、390×900，輪次確認／重開／下一輪／取消管理與表單紀錄往返維持原功能，Excel 未移回清單。
- 本機 HTTPS 預覽另以真瀏覽器驗證可載入正式頁資源、合成 catalog 與家長／教師同時勾選，通過。
- 文件／主內容沒有水平溢出，長表單使用既有 main 捲動區；取消與確認按鈕可捲動至可見。未新增對話框；既有紀錄頁管理對話框邊界由回歸測試驗證。各版面案例結束恢復 1280×720 後關閉隔離 context。
- `git diff --check` 通過。

## 額外登入測試結果

另執行 `node --test tests/StaffAuthenticationFrontend.test.cjs`：10 通過、2 失敗。失敗為第 111、200 行兩項登入提交測試，測試替身沒有 `input.setAttribute`，在既有 staff-login.js 第 19 行發生 TypeError。使用 `git show 93654a90da878668665d5e4fb7be809501fbd2af:<path>` 供應全部頁面腳本與該測試，唯讀重跑同樣 10 通過、2 失敗，確認起始版本已有相同問題；本輪未修改登入、StaffAuth 或該測試，不將修補前十批內容混入本輪。

全部驗證皆為隔離合成 Session／API／記憶體替身，不連線或修改真實個案、MySQL 或正式資料庫。後端授權、院所隔離、實體 DB 鎖定及持久化未在本輪重新整合驗證，服務本身未變更。

## 截圖與可操作預覽

- 實際 1440×900：`C:/Users/Sy/.codex/tmp/medical-form-assign-20261210/form-assign-1440.png`。
- 完整指派頁：`C:/Users/Sy/.codex/tmp/medical-form-assign-20261210/form-assign-full.png`；以 1440 CSS px 寬暫時展開主內容匯出，之後移除截圖 style，並非將縮字或裁切當作 900 px 驗收。
- 窄螢幕：`C:/Users/Sy/.codex/tmp/medical-form-assign-20261210/form-assign-390.png`，為互動後捲至下方區域。
- 本次預覽入口：`https://127.0.0.1:63368/form-assign.html?source=api&caseId=20000000-0000-4000-8000-000000000001`。

重啟方式（輸出新的可用 port）：

```powershell
node tests/MedicalFormAssignPreviewServer.cjs C:/Users/Sy/.codex/tmp/medical-form-records-20261210/localhost-key.pem C:/Users/Sy/.codex/tmp/medical-form-records-20261210/localhost-cert.pem
```

預覽僅綁定 loopback HTTPS，使用本機自簽憑證。資料與單筆操作只存在該程序的合成記憶體，重啟重設；不是真實登入、家長同意或正式後端保存，不代理正式 API。此限制放在技術交付，未放進產品通知。

## 工作區保留

本輪只在既有修正 worktree 寫入。原工作區 `C:/Users/Sy/source/repos/Smart-Early-Intervention-Care-System` 的既有家長端等修改及未追蹤檔案未被本輪編輯、刪除、移動或提交。

Dashboard 未提交文件 `docs/medical-dashboard-ui-restoration-20261209.md` 從開始到交付 SHA256 均為 `E11F2EA7D8B0FBE48AF1F4A47FBCACFDD887CCA82419345A5293302233D90E5C`，保留未提交且排除本輪 commit。前十批成果保留，完成獨立 commit 後停止等待人工驗收，不進入第十二批。

## 第十一批補充確認：完整五種問卷（2026-12-10）

### 正式清單動態讀取確認

補充起點 HEAD `579018192afb254bf8371c933291197cad730e5a`；分支與 worktree 不變，開始時仍僅有原 Dashboard 文件未提交。

確認問卷顯示不足源於**合成測試資料不足**：原本 `MedicalFormAssignFixture.cjs` 只有 SNAP-IV、克氏量表及一份泛用「日常生活觀察問卷」，不是正式前端固定只列兩種或漏掉其餘正式問卷。

正式 `MedicalApi.questionnaireVersions` 逐筆映射 scoped `/api/cases/{caseId}/questionnaire-versions` 回應中的問卷及版本，保留 questionnaireId、title、questionnaireVersionId、versionNumber、respondentRole。指派 controller 依 questionnaireId 分組為獨立卡片，列出所有 API 提供版本，家長／教師資格依版本 respondentRole 決定；沒有名稱白名單、固定數量、固定問卷 ID 或前端切片。常用問卷按鈕及套用說明文字均不存在。

正式後端既有 `ListAssignableAsync` 只提供符合正式版本定義且至少有一份合格發布版本的問卷。此規則沒有變更；不保證主問卷目錄的所有項目都已具備正式可指派版本。本輪未連線正式資料庫，因此不能以合成清單宣稱正式 DB 已提供完整五種。若正式 API 本身回傳不足五種，需由 16 核對正式版本發布及可指派資格，前端不得以合成資料補齊。

### 五種合成清單與版面

只修改測試 fixture 及測試斷言，正式 HTML、CSS、JS、API、權限、輪次、必要性與完成度程式均未修改。預覽依原設計順序提供五種名稱：克氏行為量表、輔大醫院早期療育兒童家長對早期療育服務滿意度調查表、輔仁大學附設醫院 早療評估個案基本資料（家長版）、SNAP-IV 評量表、自編學校行為問卷。

fixture 中版本、角色組合與 ID 僅為隔離測試輸入，不宣告臨床適用角色，也沒有寫入或代替正式資料。保留雙欄、獨立卡片、原欄位間距、必要問卷、統計、單筆指派與多選安全阻擋。另用第六種任意 API 問卷及「名稱含家長版但 API 角色為教師」的對抗輸入驗證：顯示不受五種名稱／數量限制、角色不由名稱推測。

### 必要問卷：待 16 確認

本輪依使用者要求保留目前獨立必要問卷設定、isRequired payload 及當輪完成度規則，不將以下建議直接視為已核定的業務規則：

1. 臨床實務是否需要區分必要及非必要問卷。
2. 是否可將所有有效指派問卷預設為必要。
3. 是否可取消前端獨立必要問卷勾選框。
4. 問卷完成度是否應以當輪所有未取消的有效問卷計算。

使用者希望最終由個管師直接勾選問卷及填答對象，所有有效指派問卷全部提交才符合完成條件；此方向待共同後端確認後再調整。本次沒有變更現行必要性或完成度。批次指派及填寫期限仍待 16 接線。

### 本次定向測試與更新預覽

- `node tests/MedicalFormAssignBrowser.cjs`：**109 項通過，0 失敗**。使用 `MEDICAL_PLAYWRIGHT_MODULE=C:/Users/Sy/.codex/tmp/medical-wiring-browser/node_modules/playwright`，截圖目錄 `C:/Users/Sy/.codex/tmp/medical-form-assign-five-20261210`。
- 包含兩種 viewport 下五種完整標題／獨立卡片／API 順序與角色、沒有套用說明、第六種動態問卷、名稱不推導角色，以及原先單筆指派、獨立必要性、統計、批次阻擋、重複／角色／輪次／終態限制等定向檢查。
- 1440×900、390×900，另有 390×844 長標題案例，文件與主內容無水平溢出；保留主內容捲動與按鈕可達性，案例結束恢復 1280×720 後關閉隔離 context。
- 本機實際 HTTPS 預覽另以瀏覽器讀取，五種卡片與名稱確認通過；未呼叫正式後端，沒有真實資料庫或個案寫入。
- `git diff --check` 通過；正式檔案沒有差異，未重跑不受本次測試資料變更影響的整套歷史回歸。

**更新預覽**（取代上方舊 63368 入口）：`https://127.0.0.1:50166/form-assign.html?source=api&caseId=20000000-0000-4000-8000-000000000001`。舊預覽程序已停止；新程序仍只有 loopback 合成記憶體，不是真實登入或後端保存。重啟命令同前。

完整五種指派頁截圖：`C:/Users/Sy/.codex/tmp/medical-form-assign-five-20261210/form-assign-full.png`；實際 1440×900 及窄螢幕互動截圖為同目錄 `form-assign-1440.png`、`form-assign-390.png`。完整圖僅暫時展開捲動區匯出，隨即還原。

補充修改檔案僅 `tests/MedicalFormAssignFixture.cjs`、`tests/MedicalFormAssignBrowser.cjs` 與本文件。原工作區未寫入；Dashboard 文件 SHA256 仍為 `E11F2EA7D8B0FBE48AF1F4A47FBCACFDD887CCA82419345A5293302233D90E5C`，保留未提交且不納入補充 commit。未 push、merge 或部署。

## 第十一批補充修正：移除必要問卷操作（2026-12-10）

### 本次結論與範圍

起點 `cc767c7ddb10dd7aa8a736cc8f0beaccfdb39d1e`，沿用 `fix/07-medical-ui-restoration` 與既有 worktree。使用者已明確確認醫療端不提供獨立必要性設定；本節取代前節仍待確認的「是否取消前端必要問卷操作」方向，舊節僅作歷次交付紀錄。

指派頁移除必要問卷勾選框、每份問卷下方必要性設定及相關說明，僅保留「表單名稱｜家長｜幼兒園教師」三欄問卷清單與版本／不可指派的真實提示。五種合成問卷維持原樣；正式清單仍完全由 API 動態呈現。雙欄獨立選取、份數統計、日期位置及停用狀態、取消／確認指派均保留，沒有套用常用問卷按鈕。

本次修改：

- `EarlyInterventionCare.Api/wwwroot/js/medical-assessment-rounds-controller.js`：移除必要性 DOM／監聽與選取狀態中的 required 設定，提交時明確固定傳 `required: true` 給原正式 flow。
- `EarlyInterventionCare.Api/wwwroot/css/form-assign.css`：移除已無使用的必要性控制項樣式。
- `EarlyInterventionCare.Api/wwwroot/form-assign.html`：三欄表頭使用「表單名稱」，更新本頁 CSS／controller 快取版本。
- `tests/MedicalFormAssignBrowser.cjs`：改驗證無必要性操作及文字、家長及教師單筆 POST 皆帶 `isRequired: true`、歷史非必要任務不變；保留五種清單與原定向檢查。
- 本驗收／待 16 文件。

### 正式 API 相容性確認

`DTOs/Questionnaires/QuestionnaireContracts.cs` 的 `AssignQuestionnaireRequest.IsRequired` 為 `[Required] bool?`；`QuestionnaireService.AssignAsync` 要求欄位非 null，直接將 `input.IsRequired.Value` 保存到**新建立**任務。既有 `MedicalApi.assignTask` 驗證 boolean 並只送出正式四欄；`MedicalAssessmentRounds.createClient.assign` 原本就轉送 required 為 isRequired。因此固定 `true` 是現有契約明確支援的輸入，沒有猜測新欄位、修改後端或繞過驗證。

新指派皆經原 StaffAuth Cookie／CSRF 與正式單筆 API，送出 questionnaireVersionId、respondentRole、assignmentRound、isRequired=true。保留角色／form.assign、個案與院所授權、正式可用版本、同輪唯一限制、終態、內部重查及錯誤處理。沒有更新或回寫任何既有任務 isRequired，也不因建立任務而確認評估輪次。多選仍提示並阻擋所有 POST。

### 表單紀錄與個案完成度摘要檢查

僅定向檢查 `medical-task-view.js`、`medical-task-model.js`、`medical-case-detail.js` 的必要性呈現與正式契約；未修改這些產品檔案或第十批布局／操作。

目前紀錄頁「必要問卷完成度」、跨輪次必要統計、每筆必要／非必要標示、輪次確認中的任務必要性，以及個案上方當輪進度提示，均對應後端的 requiredTaskCount／requiredSubmittedCount 或任務 isRequired。正式完成評估仍依必要問卷處理；既有非必要任務及歷史輪次仍可能存在。即使可從 tasks 額外計算全部有效份數，該數字也不能代表現行後端自動表單完成條件，因此本輪保留這些真實資訊，不將必要問卷統計改名為全部有效問卷完成度、不修改計算或自動狀態異動。

新任務全部 true 並不會自動修正歷史 false。紀錄及摘要移除分類／改用全部有效任務的最終呈現，須等 16 統一完成度語意及歷史相容性後再接線。

### 07 明確介面需求及待 16 接線

1. **已確認介面需求**：醫療端不提供獨立必要問卷設定，本輪已移除指派頁操作。
2. **已確認新指派方向**：新指派的有效問卷統一視為需要完成的任務；本輪透過現有正式 `isRequired: true` 相容實作。
3. **待共同後端接線**：建議當輪所有未取消的有效問卷皆提交後，才符合自動表單完成條件。現行輪次確認、完成判定及狀態異動規則保持不變。
4. **待 16 確認**：後端是否仍需保留必要性欄位，以及相應 DTO、驗證、統計與正式完成度呈現方式。
5. **待 16 確認**：既有非必要問卷、已取消任務與歷史輪次的相容性／統計／狀態語意；不得由前端回寫歷史任務或以改名掩蓋差異。

批次正式指派與填寫期限仍待 16 接線，本輪未增加任何 API、資料庫欄位、Migration 或業務規則。

### 本次定向測試

- `node tests/MedicalFormAssignBrowser.cjs`：**121 項通過，0 失敗**。包含五種問卷與額外第六種動態呈現、無必要性 checkbox／文字／分類、三欄表頭、雙角色四選、取消選取統計、家長與教師正式單筆 POST 的 isRequired=true、既有非必要歷史任務 JSON 完全不變、輪次不自動確認、權限／版本／重複／終態與已確認輪次限制、未確認批次寫入阻擋及錯誤不重送。
- `node --test tests/MedicalAssessmentRounds.test.cjs tests/MedicalApiClient.test.cjs tests/MedicalFormRecords.test.cjs`：**51 項通過，0 失敗**，涵蓋原正式 adapter、Cookie／CSRF、輪次狀態、取消與完成度、紀錄操作及歷史隔離。
- 實際本機 HTTPS 預覽另由瀏覽器驗證五種卡片、無必要性操作／說明，通過。僅合成 API／Session／記憶體，未連線或寫入真實個案／正式 DB。
- 1440×900、390×900 與 390×844 長標題，無橫向溢出，長頁保持原主內容捲動及按鈕可達。沒有新增對話框；各版面案例結束恢復 1280×720 後關閉隔離 context。完整圖暫時展開捲動區匯出，隨即還原，沒有以縮字或裁切取代驗收。
- 測試初次新增三欄標題斷言以 innerText 分隔空白，因瀏覽器 grid 文字分隔方式失敗；已改為讀取三個 span 的文字後重跑通過，產品表頭無此問題。
- `git diff --check` 通過。未重跑本輪不受影響的完整歷史測試。

### 更新畫面、預覽與保留結果

- 完整指派頁：`C:/Users/Sy/.codex/tmp/medical-form-assign-required-20261210/form-assign-full.png`。
- 實際 1440×900：同目錄 `form-assign-1440.png`；窄螢幕：`form-assign-390.png`。
- **最新預覽入口**：`https://127.0.0.1:65114/form-assign.html?source=api&caseId=20000000-0000-4000-8000-000000000001`，取代上節舊入口；仍為五種合成記憶體資料，非真實登入或正式保存。重啟命令與上節相同，新 port 由程序輸出。
- 原工作區未寫入；前十一批與補充成果保留。Dashboard 未提交文件 SHA256 維持 `E11F2EA7D8B0FBE48AF1F4A47FBCACFDD887CCA82419345A5293302233D90E5C`，不納入本輪 commit。
- 獨立補充 commit 後停止等待人工驗收，不 push、不 merge、不部署。
