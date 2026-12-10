# 醫療端第十二批：問卷填答詳細及 Excel 入口（2026-12-10）

## 範圍與檔案

沿用 `fix/07-medical-ui-restoration` 及既有 worktree，起始 HEAD `389d1cfd405b0ae0ef966a6aa3eacbe839f9a3b7`；確認 `606b80c5b78694d758538e26b511edf13ebb3e3c` 為祖先。不 reset、不重建分支。參照三張附件及原始／歷史設計的限定頁面內容，不重新調查完整歷史。

產品檔案：

- `EarlyInterventionCare.Api/wwwroot/response-detail.html`：保留頁首及卡片，填答對象欄位、底部 Excel 圖示；提醒說明不呈現開發文字。
- `EarlyInterventionCare.Api/wwwroot/css/response-detail.css`：沿用既有配色及卡片，答案換行、長內容及匯出按鈕可操作樣式；窄螢幕保留唯讀標籤。
- `EarlyInterventionCare.Api/wwwroot/js/response-detail.js`：使用正式 caseDetail 的遮罩 childName、同一 task 的 versionNumber；維持返回該 case 的 `#shared-tasks`，接原下載器後呈現下載說明及獨立匯出權限。
- `EarlyInterventionCare.Api/wwwroot/js/medical-parent-result.js`：依原歷史 DefinitionSnapshot 順序完整呈現題號、題目、選項標籤或原始文字；淺綠答案區塊；總題數與已回答題數分開。數字 0 是答案，空字串、缺答及空複選不是已回答。不再用 UUID 冒充版本號；不以主要聯絡人充當填答者。不顯示額外任務／回應 UUID 卡片。

驗證檔案：`tests/MedicalResponseDetail.test.cjs`、`MedicalResponseDetailFixture.cjs`、`MedicalResponseDetailBrowser.cjs`、`MedicalResponseDetailPreviewServer.cjs`。文件為本檔。

未修改指派頁、表單紀錄清單、完成度／輪次規則、家長端、教師端、後端、資料庫、Migration、Excel Source／Authorizer／欄位或產生方式。沒有新增結果寫入操作、必要性勾選、常用問卷或清單匯出。

## 正式資料及待 16／11 契約

- 家長結果與歷史 definition 沿用 `ParentMvpController` → `ParentTaskWorkflow.MedicalResultAsync/MedicalResultDefinitionAsync`。目前結果 DTO 只有識別資料、提交時間與 answers，未提供填答者姓名或 observation。
- 教師結果沿用 `TeacherResultController`，目前有 versionNumber、respondentRole、filledOn、observation；雖然 SubmittedQuestionnaireSource 內部有 RespondentName，Controller 未回傳，不繞過 DTO 取得。
- 問卷名稱、題型、選項、章節、順序來自該次 historical definition endpoint，不請求最新版本取代。版本號優先歷史 snapshot，其次已驗證相同 questionnaireVersionId 的 task.versionNumber；個案姓名沿用 MedicalApi 現有遮罩，不增加敏感資料範圍。
- **待16／11：** 對兩種結果提供實際填答者姓名的經授權 DTO；家長結果補充 observation 及 null／空字串語意。現在缺欄位／null 顯示「未提供補充觀察資料」，明確空字串才顯示「未填寫補充觀察」。
- **待16／11：** 正式計分結果及是否適用計分的明確契約。目前兩種結果 DTO 均沒有分數／適用性，歷史表單定義也沒有經確認的適用性旗標。本輪安全顯示「未提供／尚無可確認的計分資料」，不依問卷名稱、選項 score 或五種問卷分類推斷。正式計分、可計分但尚未計分、不適用計分三種狀態皆待契約後接線，未宣稱驗收；不新增自訂 DTO 或推測欄位。
- 若未來 snapshot 及 task 都無版本號，顯示未提供，待補正式 metadata。缺失／異常歷史定義依原正式錯誤處理隱藏結果，不改用最新版或假題目。
- 保留結果查閱 `questionnaire.result.read`、匯出 `form.export`、StaffAuth Cookie／CSRF、HTTPS、API case／task／version／response 一致性檢查。院所／個案範圍繼續由原正式後端 Authorizer 控制，本輪不改授權。

## 定向測試結果

```powershell
node --test tests/MedicalResponseDetail.test.cjs tests/MedicalParentResult.test.cjs tests/MedicalExcelDownload.test.cjs tests/MedicalApiClient.test.cjs tests/MedicalFormRecords.test.cjs
$env:MEDICAL_PLAYWRIGHT_MODULE='C:/Users/Sy/.codex/tmp/medical-wiring-browser/node_modules/playwright'
$env:MEDICAL_SCREENSHOT_DIR='C:/Users/Sy/.codex/tmp/medical-response-detail-20261210'
node tests/MedicalResponseDetailBrowser.cjs
node tests/MedicalFormRecordsDetailExportBrowser.cjs
git diff --check
```

- Node 合計 60 項通過，0 失敗；新題數測試涵蓋 0、空值、缺答、條件未符合、空複選、複選原提交順序、長原始文字及歷史題目順序。
- 詳細頁瀏覽器 186 項通過，0 失敗；五份定義 × 兩種合成角色路由、個案映射、歷史版本、題數／缺答、原始題目、補充觀察缺欄位／教師兩行內容、唯讀、返回 case／分頁、401／403／404／409／503 與缺歷史定義、下載 401／403／404／409／422／503 無假成功。
- 既有詳細頁 Excel 瀏覽器回歸 35 項通過：家長／教師正式路由、每份單一 footer 入口、正確 caseId／taskId、伺服器檔名、read／export 獨立授權、表單紀錄清單無 Excel。
- 首次詳細頁腳本在 401 驗證失敗：既有 StaffAuth 會導回登入頁，測試對不存在的結果節點取 textContent。修正測試等待登入導頁／結果隱藏後重跑通過，未修改正式授權行為。
- 真實瀏覽器 viewport 1440×900：document 1440×900；main client 1193×820，scroll 1193×3852（14 題本機預覽），僅主內容垂直捲動。使用者選單完整在 viewport 內；本頁無新增對話框。另測 1024×900、390×900 的長名稱、長題目、長答案及底部按鈕邊界，無橫向溢出。測試／擷取完還原 1280×720 並關閉 context。

## 五種問卷的實際驗證範圍

讀取倉庫既有 `clancy`、`fjuh_satisfaction`、`fjuh_intake`、`snap_iv`、`fjuh_school` 五份 JSON 的題目定義，透過隔離 fixture 的歷史 endpoint 回傳，使用合成已提交答案驗證通用呈現：單選、複選、文字／textarea、日期、數值、條件題、章節。沒有在產品程式硬編碼名稱、ID、題數或計分；兩角色交叉測試僅證明相同 renderer 能接收角色專用來源，不表示五種問卷正式皆適用兩種角色，也不建立正式任務。

沒有連正式 API Host／MySQL，沒有讀寫真實家長／教師答案；五份定義並非真實歷史資料庫驗收。未涵蓋正式契約尚未支援的附件、矩陣等題型，亦未驗證尚無正式 DTO 的計分狀態。

## Excel 的實際驗證範圍

沿用 `GET /api/cases/{caseId}/tasks/{taskId}/export.xlsx` 及原 MedicalExcelDownload。瀏覽器驗證單份入口、正確參數、獨立權限、瀏覽器接收下載／伺服器檔名及各錯誤；Node 驗證 Cookie consumer、GUID、防錯格式、附件檔名／MIME／ZIP signature 邊界與中斷失敗。合成成功回應僅為傳輸測試 bytes，**沒有驗證正式 Excel 工作簿內容、欄位、真實 Source／Authorizer 或 DB**。本機可操作預覽匯出刻意回 503，讓使用者檢查錯誤行為，不產生假正式檔案。

## 截圖與可操作預覽

圖片在 `C:/Users/Sy/.codex/tmp/medical-response-detail-20261210/`：`response-detail-1440.png`（1440×900）、`response-detail-full.png`（完整 26 題；僅截圖時暫時展開內容，隨後 reload 還原）、`response-detail-footer.png`、`response-detail-1024.png`、`response-detail-390.png`。

HTTPS loopback 合成預覽已啟動並實際用瀏覽器開啟兩入口，均成功呈現 14 題。僅合成 session／記憶體／資料，不是真實登入或保存；本機自簽憑證可能需瀏覽器確認，沒有降低產品 HTTPS 限制。

- 家長：`https://127.0.0.1:54892/response-detail.html?source=api&caseId=20000000-0000-4000-8000-000000000001&taskId=50000000-0000-4000-8000-000000000001`
- 教師：`https://127.0.0.1:54892/response-detail.html?source=api&caseId=20000000-0000-4000-8000-000000000001&taskId=50000000-0000-4000-8000-000000000002`
- 重啟：`node tests/MedicalResponseDetailPreviewServer.cjs C:/Users/Sy/.codex/tmp/medical-form-records-20261210/localhost-key.pem C:/Users/Sy/.codex/tmp/medical-form-records-20261210/localhost-cert.pem`。憑證及圖片均不加入 Git。

## 工作區保留

Dashboard 未提交文件 `docs/medical-dashboard-ui-restoration-20261209.md` SHA256 仍為 `E11F2EA7D8B0FBE48AF1F4A47FBCACFDD887CCA82419345A5293302233D90E5C`，不加入本輪 commit。原 `C:/Users/Sy/source/repos/Smart-Early-Intervention-Care-System` 的四個已修改與全部既有未追蹤項目未操作。只在指定既有 worktree 修改上述本輪檔案，前十一批與補充修正保留；不 push、不 merge、不部署。完成本輪 commit 後停止，等待人工驗收，不開始第十三批。
