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
