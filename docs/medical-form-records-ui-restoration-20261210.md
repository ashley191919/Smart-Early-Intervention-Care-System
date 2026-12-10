# 醫療端第十批：表單紀錄 UI 恢復（2026-12-10）

## 範圍與正式接線

沿用 `fix/07-medical-ui-restoration` 既有 worktree，起始 HEAD `234feae527ee5e7208a42dc673be2a063e856e25`。以使用者附件為主要版面依據；只調整表單紀錄及輪次入口移動所需的指派頁整合。

- 恢復標題、說明、右上「＋ 指派表單」與六欄清單：表單、填答者、表單狀態、指派日期、完成日期、操作。保留原有全頁指派捷徑。
- 正式 Task DTO 的名稱作為主標題，版本／輪次／必要性放輔助文字；家長、教師及四種填答狀態分別呈現。空資料使用原始空白狀態。
- 指派日使用 `createdAtUtc`、完成日只使用 SUBMITTED 的 `submittedAtUtc`，皆按 Asia/Taipei 顯示 `YYYY-MM-DD`，沒有提交時間不補日期。
- 當輪資訊由 `completion.currentRound` 提供；跨輪次統計預設收合，不代替當輪完成度，不以畫面筆數計算完成度。
- 確認指派／重開當輪／建立下一輪／取消問卷沿用 `medical-assessment-rounds.js` 的正式角色、權限、狀態與 API 驗證。輪次操作傳正式 `expectedRevision`；取消沿用正式 `{reason}` 契約，不杜撰 revision 欄位。
- 管理操作有必要確認；取消須實際輸入原因。已提交、歷史輪次、已確認指派及終態的取消／輪次限制依原有規則，沒有人工修改個案狀態的入口。
- 寫入確認成功與重查失敗分開呈現；409 重查不重送；結果不明時先阻止再次寫入，以錯誤情境內的查詢重試確認。正常畫面沒有常駐重新查詢按鈕。
- 指派頁只保留既有單一版本選擇及必要問卷設定，輪次管理返回表單紀錄；登入後以正式 caseId 更新返回連結。保留 HTTPS、正式版本目錄、院所與資格限制；多選設計不在本輪處理。
- 每份已提交任務保留自己的結果連結與 Excel 入口，`questionnaire.result.read` 與 `form.export` 獨立控制。未修改填答詳細頁、Excel Source／Authorizer／DefinitionSnapshot 或匯出內容。
- 未修改後端、資料庫、Migration，未修改基本資料、綁定、編輯個案、追蹤紀錄、分配功能內部邏輯。

## 檔案

產品：`medical-task-model.js`、`medical-task-view.js`、新增 `medical-form-records-actions.js`、`medical-case-detail.js` 的回傳 Promise／分頁定位／指派連結整合、`case-detail.css` 的限定區域樣式、兩個 case-detail HTML；指派頁的 `medical-assessment-rounds-controller.js`、`form-assign.js`／HTML，以及 rounds flow 可選擇略過指派頁不再呈現的狀態歷程讀取（預設行為不變）。

驗證：新增 `MedicalFormRecords.test.cjs`、`MedicalFormRecordsBrowser.cjs`、`MedicalFormRecordsFixture.cjs`、`MedicalFormRecordsPreviewServer.cjs`。原 `MedicalRoundsOfficialBrowser.cjs` 改為執行移動入口後的擴充回歸；`MedicalDetailUpperBrowser.cjs` 僅更新表單分頁的新精簡輪次及歷史統計定位。

## 定向測試

```powershell
node --test tests/MedicalFormRecords.test.cjs tests/MedicalAssessmentRounds.test.cjs tests/MedicalExcelDownload.test.cjs tests/MedicalParentResult.test.cjs tests/MedicalApiClient.test.cjs
$env:MEDICAL_PLAYWRIGHT_MODULE='C:/Users/Sy/.codex/tmp/medical-wiring-browser/node_modules/playwright'
$env:MEDICAL_SCREENSHOT_DIR='C:/Users/Sy/.codex/tmp/medical-form-records-20261210'
node tests/MedicalFormRecordsBrowser.cjs
node tests/MedicalDetailUpperBrowser.cjs
node tests/MedicalBasicTabBrowser.cjs
node tests/MedicalAssignmentUiBrowser.cjs
git diff --check
```

- Node 71 項通過：正式 API 安全、日期投影、輪次／取消規則、角色／權限、revision、409、成功後重查失敗、結果不明先查詢及 scope 清理；結果與 Excel 原有定向回歸。
- 表單瀏覽器 116 項通過：家長／教師、四種狀態、正式日期、當輪／歷史分離、必要完成度、下一輪→正式版本指派→返回當輪→取消→確認、零份必要問卷不完成、確認後由 fixture 自動轉狀態、終態鎖定、原因必填、409 不重送、403／404／503 安全恢復、每任務結果與獨立下載入口、獨立權限、非個管師、空資料與長名稱。
- 1440×900、1024×900、390×900；另有 390×844 長名稱／空資料／權限案例。文件及主內容無橫向溢出，確認視窗在 viewport 內；測試結束關閉 context，視覺案例先還原 1280×720。
- 受影響回歸：上方摘要 70 項、基本資料 120 項、評估人員分配 149 項通過；既有上方摘要測試曾因舊輪次標題定位失效，更新為新精簡介面定位後通過，未修改原有業務斷言。
- 全部使用隔離合成 Session／API／記憶體資料，未啟動正式 API Host 或連線 DB，不代表已驗證真實院所權限或持久化。下載測試只驗證每任務入口、權限與既有下載器接受的傳輸邊界，不驗證工作簿內容；Excel 內容不在本輪範圍。

## 圖片與本機入口

- `C:/Users/Sy/.codex/tmp/medical-form-records-20261210/medical-form-records-1440.png`：真實 1440×900 viewport。
- `medical-form-records-full.png`：相同寬度暫時展開捲動容器的完整內容截圖，截圖後移除臨時樣式。
- `medical-form-records-1024.png`、`medical-form-records-390.png`：其他尺寸。
- 本機：`https://127.0.0.1:54880/case-detail.html?source=api&caseId=20000000-0000-4000-8000-000000000001&tab=forms`。使用本機自簽憑證，瀏覽器可能需要確認該本機憑證；未調降產品 HTTPS 限制。
- 可操作輪次管理、取消、正式版本選擇及指派頁往返；僅修改該程序的合成記憶體資料，重啟重設。無真實登入、正式保存、DB、已提交答案或實際 Excel；預覽匯出回 503，結果詳細頁不提供假正式填答。
- 重啟指令：`node tests/MedicalFormRecordsPreviewServer.cjs <loopback-key.pem> <loopback-cert.pem>`，會輸出當次 loopback 連接埠。憑證只存於上述 tmp，不加入 Git。

## 尚待 16 與保留

本輪所需的 Task `createdAtUtc`／`submittedAtUtc`、`completion.currentRound`、revision、輪次管理及取消正式契約已存在，沒有為恢復此分頁新增後端欄位需求。FORM_COMPLETED／COMPLETED 的重新評估繼續遵守現有鎖定；若需開放，須由 16 確認正式規則，前端不自行解除。前批個案優先程度、聯絡人編輯／敏感查閱、歷史評估人員資料等待辦維持原文件，本輪未變更。

Dashboard 未提交文件 `docs/medical-dashboard-ui-restoration-20261209.md` 完整保留且不加入本輪 commit，SHA256 `E11F2EA7D8B0FBE48AF1F4A47FBCACFDD887CCA82419345A5293302233D90E5C`。原 source/repos 工作區及其既有變更、未追蹤檔案皆保留。沿用既有分支／worktree，前九批與第七批補充成果保留。不 push、不 merge、不部署，完成後停止等待人工驗收。
