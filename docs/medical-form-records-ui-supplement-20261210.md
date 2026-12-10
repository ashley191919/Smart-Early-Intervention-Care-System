# 第十批補充修正：表單紀錄操作入口（2026-12-10）

沿用 `fix/07-medical-ui-restoration` 與既有 worktree；起始 HEAD `aff011893501b3312c7e7dc166718b1ddfcaccb7`。

- 維持原六欄清單、正式日期、填答狀態與已提交任務的「查看結果」。只移除清單中的 Excel 按鈕及其清單下載器生命週期。
- 輪次按鈕改為「確認本輪指派完成」、「重新開放指派」，確認視窗標題與相關說明同步更新。仍在原精簡輪次區，按鈕仍依既有權限／狀態提供。
- 未修改正式輪次、必要問卷、取消、revision、409 恢復、自動狀態轉移或終態鎖定邏輯。指派頁的「確認指派」不變。
- 確認 `response-detail.html` 的底部 `.response-actions .response-export` 已有正式匯出，`response-detail.js` 沿用 `form.export` 與原下載器；本輪直接保留，沒有重建或修改。單份 Excel API、Source、Authorizer、DefinitionSnapshot、工作簿內容、後端及資料庫均未變更。
- 產品檔案僅 `medical-task-view.js` 及兩個 case-detail HTML 的該腳本 cache 版本。測試更新 `MedicalFormRecordsBrowser.cjs`，新增 `MedicalFormRecordsDetailExportBrowser.cjs`；本文件獨立記錄補充修正，不覆寫第十批交付紀錄。

## 定向驗證

```powershell
node --test tests/MedicalFormRecords.test.cjs tests/MedicalAssessmentRounds.test.cjs tests/MedicalExcelDownload.test.cjs
$env:MEDICAL_PLAYWRIGHT_MODULE='C:/Users/Sy/.codex/tmp/medical-wiring-browser/node_modules/playwright'
$env:MEDICAL_SCREENSHOT_DIR='C:/Users/Sy/.codex/tmp/medical-form-records-supplement-20261210'
node tests/MedicalFormRecordsBrowser.cjs
node tests/MedicalFormRecordsDetailExportBrowser.cjs
git diff --check
```

- Node：27 項通過。表單／輪次瀏覽器：119 項通過。既有詳細頁底部匯出：35 項通過。
- 驗證清單即使具有匯出權限也不顯示 Excel、不發出匯出請求，保留家長／教師的正確結果連結；原輪次確認、重新開放、下一輪、取消、409、權限、終態及必要問卷規則回歸通過。
- 詳細頁驗證家長／教師歷史結果來源、頁底唯一匯出、各 task 專屬 API、伺服器檔名、無匯出權限停用、僅有匯出權限不查閱答案。未驗證工作簿內容，這不在本輪範圍。
- 1440×900、1024×900、390×900 清單及 390×844 長名稱／空資料／權限案例；詳細頁 1440×900、390×844。無文件或主內容橫向溢出；確認視窗邊界與頁底按鈕均有驗證，視覺 context 結束前還原 1280×720。
- 合成結果測試初次因攔截規則涵蓋同名 JS 資產而失敗，縮限為正式結果 API 路徑後通過；沒有修改產品以配合測試。
- 全部為隔離合成資料及記憶體 API／Session 替身，未連 DB，不代表已驗證正式病患資料、院所權限或持久化。

## 人工畫面與預覽

完整圖：`C:/Users/Sy/.codex/tmp/medical-form-records-supplement-20261210/medical-form-records-full.png`；`medical-form-records-1440.png` 是實際 1440×900 viewport，另有 1024、390 圖。完整圖僅暫時展開捲動區匯出，隨後移除臨時樣式。

本機：`https://127.0.0.1:64736/case-detail.html?source=api&caseId=20000000-0000-4000-8000-000000000001&tab=forms`。已以瀏覽器確認六欄、無 Excel 按鈕及兩筆結果連結。自簽憑證可能需本機瀏覽器確認。沿用既有 `MedicalFormRecordsPreviewServer.cjs`，只操作合成記憶體輪次／指派資料，重啟重設；不提供真實登入、答案或正式保存，也不提供實際 Excel。詳細頁正式匯出以獨立隔離瀏覽器測試驗證。

## 保留與交付

原工作區與前十批及補充成果保留；Dashboard 未提交文件不納入本輪 commit，SHA256 仍為 `E11F2EA7D8B0FBE48AF1F4A47FBCACFDD887CCA82419345A5293302233D90E5C`。本輪無新增後端契約需求，終態重新評估未開放。不 push、不 merge、不部署，建立獨立補充 commit 後停止，等待人工驗收。
