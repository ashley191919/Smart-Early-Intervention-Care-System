# 07 醫療端匯出與聯絡人驗收（2026-12-01）

## Git 與範圍

- 分支 `feature/medical-backend`，起點 HEAD `8c45deb4fd927ae01d3133aea4535467387dc7e5`，與使用者提供的 SHA 相同。
- 開始時已有：`docs/v5.3/integration-manifest.md` 修改，以及未追蹤的 `docs/database/init-0-to-04.generated.sql`、`docs/v5.3/07-01-medical-minimum-api-contract.md`、`git`。本輪未修改這四個檔案。
- 僅修改醫療前端與本報告所在的測試目錄。修正階段未啟動正式 API Host、連資料庫、操作 Staging、stage、commit 或 push；後續依使用者明確指示整理為獨立 Commit，不推送。
- 已閱讀 AGENTS.md、shared-contract-v1.md、UC-02 與 UC-14 文件。另以唯讀 `git show` 核對文件所引用的共同後端 `36a2207f399192802b8bf18dabf8be5d2a7e7e84`；這不是當前 HEAD，也不代表目前部署版本。

## Excel 查核

目前醫療端只有 `response-detail.html` 的共用結果頁提供 Excel 入口，各問卷沿用此頁。按鈕原本即有 `disabled`，沒有下載事件；不是單純事件漏綁或 CASE_MANAGER 被誤擋。

已找到並核對既有 `Services/Exports/ExcelExportService.cs`、`IExcelExportService.cs`、`QuestionnaireExportMapper.cs` 及 `DTOs/Exports/QuestionnaireExportDocument.cs`。服務使用 ClosedXML 產生真正、未保護、可編輯的 XLSX；Mapper 檢查指定 case、task、version、response 與答案一致性。**服務本身不負責身分、角色、個案存取或資料讀取。**

當前 HEAD 沒有 Excel 下載 Controller、Program DI 接點或正式結果 consumer。`response-detail.js` 對 API source／正式 UUID 不讀 Demo，直接顯示不可用的結果狀態。不能因為服務可產檔，就啟用按鈕或以合成資料下載。

本輪保留 Excel disabled 與「目前無可下載檔案」。正式網頁尚不能下載 XLSX；離線 Harness 確實產生三份 XLSX，重新開啟及修改另存驗證通過。沒有建立第二套服務或使用 CSV。

### 需要 11／16 核定的匯出契約

以下是**建議，尚未存在的端點**，不得據此宣稱已串接：

```http
GET /api/cases/{caseId}/tasks/{taskId}/export.xlsx
Accept: application/vnd.openxmlformats-officedocument.spreadsheetml.sheet
```

- Request 只有明確的 caseId／taskId，身分憑證由既有 StaffAuth 管理；不接受前端提供答案、姓名、角色或分數作為匯出來源。後端從該 task 解析 responseId、questionnaireVersionId 與不可變原始快照，確認屬於指定 case 且 SUBMITTED。
- 200：XLSX 二進位；`Content-Type: application/vnd.openxmlformats-officedocument.spreadsheetml.sheet`、`Content-Disposition: attachment; filename="...xlsx"`（中文另帶 filename*）、`Cache-Control: no-store`。錯誤回固定 JSON code，不回半成品或 HTML 登入頁當檔案。
- 401：Session 無效；403：角色／匯出 Permission 不足；404：個案／任務不可存取或不存在；409：TASK_NOT_SUBMITTED；503：服務未可用。其他 Mapper 驗證錯誤的 HTTP status 與固定 code 須由後端核定。
- 11 確認匯出 Permission 與可用角色，包含 CASE_MANAGER 是否具資格；不能只看前端 role。16 接入可信 Session、DB 帳號／院所、個案 Scope、task／response／version 歸屬及同院／跨院負向驗證，再呼叫既有 Mapper／IExcelExportService 並註冊 DI。
- 原始答案保留；修改下載檔案不匯回。家長不能透過此端點取得教師答案。正式結果頁還需授權正確的結果讀取契約；現有 tasks/completion DTO 不含答案，不能拿它補成正式結果。

## Guardian 查核與修正

三種情境必須分開：

|情境|查核結果|
|---|---|
|一般 Demo／一般角色預覽|沒有 MedicalCaseCreatePreview.guardians；角色預覽的個管師原本可切換既有模式，之後卻遇到停用的選人按鈕。這是缺資料來源的介面狀態問題，不是安全限制可任意移除。|
|既有隔離聯絡人預覽|測試 Host 明確注入合成 transport；個管師可開啟清單、搜尋當頁姓名／手機、翻頁、選人、指定本次關係。正式產品 HTML 不注入此 fixture。|
|正式 API 模式|既有 consumer 經 StaffAuth.cookieFetch，要求 HTTPS 及 CASE_MANAGER。當前 HEAD 沒有 GET /api/guardians 或 POST /api/cases Controller；文件引用的共同 SHA 才有，且已註冊 CaseGuardianService。沒有真實服務／DB 驗收，不能宣稱正式 Guardian 選取成功。|

修正：沒有 guardians 來源時停用「選用既有聯絡人」，以一般操作訊息說明不可查詢，避免切入無法完成的模式；不移除角色、HTTPS 或 Session 限制。具授權的角色預覽仍可使用原本新增聯絡人的欄位驗證。

GET 失敗時區分 401／403／404／409 的安全提示，清除舊選取、關係與清單，避免失效 Guardian 繼續送出。POST 原有 GUARDIAN_NOT_FOUND／REVISION_CONFLICT 仍要求手動重新查詢、選人及選關係；不自動重送、不覆寫 Guardian。

### 現有 Guardian consumer 契約與整合相依

```http
GET /api/guardians?page=1&pageSize=20
```

200 為裸陣列，沒有 wrapper／total；每筆：

```json
{
  "guardianId": "20000000-0000-4000-8000-000000000001",
  "displayName": "合成聯絡人",
  "phone": "0912000000",
  "email": null,
  "revision": 0
}
```

此 UUID 僅為文件範例，不作正式資料來源。revision 必須是實際回應的 unsigned integer，0 合法。前端僅搜尋當頁；page 1–100000、pageSize 1–100，UI 每頁 20；不能假定已有全院模糊搜尋 API。

`POST /api/cases` 選既有模式的 body 為 childName、sex、birthDate、nationalId、address，加上：

```json
{
  "existingPrimaryContact": {
    "guardianId": "20000000-0000-4000-8000-000000000001",
    "revision": 0,
    "relationship": "MOTHER"
  }
}
```

不再送 primaryContact，也不複製姓名／手機／Email 或家長綁定狀態。新增模式仍傳 primaryContact={displayName,phone,email,relationship}；address／email 空白為 null。201 須回完整 Case DTO、primaryContact 及同源 `Location: /api/cases/{caseId}`；consumer 驗證既有 Guardian ID、revision、relationship 一致，之後導航正式詳細頁。未知新增結果會鎖定，不能盲目重試。

11／16 需將共同 SHA 的 CasesController／CaseGuardianService 與 GET producer 整合到共同 Host，處理與現有 MedicalCaseReadController 的路由重疊；保持 CASE_MANAGER、可信有效帳號／院所、同院所目錄 Scope、原子建案、Guardian revision 樂觀鎖。真正 HTTPS／Cookie／CSRF／MySQL、跨院與撤權、401／403／404／409／503 都須重新驗收。正式 schema 與 Migration 仍由整合者處理，本輪不更動。

## Word 查核與移除

醫療 HTML／JS 全文查核只有 `response-detail.html` 一個「匯出 Word」按鈕，原本 disabled，沒有專屬事件。本輪刪除這個按鈕並更新驗收斷言，保留 Excel。未刪除共用文件服務、套件或後端功能。

## 測試與重跑方式

```powershell
$medicalTests = (Get-ChildItem tests -Filter '*.test.cjs').FullName
node --test @medicalTests
node tests/MedicalContactBrowserSmoke.cjs
dotnet run --project tests/ExcelExportHarness.csproj -c Release --no-restore
git diff --check
```

需要保存 Excel 合成範例時，在 Harness 後加 `-- --samples <全新且位於 repository 外的絕對路徑>`。BrowserSmoke 沿用既有隔離 Node Host，使用獨立 headless Edge profile；可用 MEDICAL_TEST_BROWSER 指定瀏覽器。既有 Phase1 測試 Host 僅在測試回應內替換 logical HTTPS origin，產品 HTTPS 限制不變。

- 完整前端離線／Mock HTTP 回歸：最終 509 PASS、0 FAIL、0 SKIP。含 Guardian revision、格式驗證、各錯誤狀態、角色拒絕、原子 body、兩種聯絡人模式、Cookie／CSRF consumer、Demo／API 隔離及其他前端回歸。
- BrowserSmoke：PASS。一般角色預覽無來源時保留新增模式；隔離 picker 開啟、當頁搜尋、翻頁及關係；兩種模式合成建案；API consumer 經 loopback Mock HTTP 選取 revision 7 並合成建案，確實送出兩次帶 CSRF 的 POST，沒有 Demo fallback。**這不是正式 API 成功證據。**
- 1440×900 與 390×844：文件寬度等於 viewport，無橫向溢出。桌面 main 高 820、長表單與結果在 main 捲動；手機文件垂直捲動。picker 桌面 x=380..1060、y=16..884；手機 x=19.5..370.5、y=16..828。Excel 按鈕可捲入可視區，Word 已移除，瀏覽器無 JavaScript 例外；完成後清除臨時 viewport 並關閉獨立瀏覽器。
- ExcelExportHarness：1691 PASS。三份磁碟 XLSX 重新開啟、可編輯、原始內容一致及 XML／ZIP 安全檢查；完全離線，不啟動 API 或 DB。
- `git diff --check`：PASS。
- 正式 Excel 網頁下載、正式 Guardian API／DB：BLOCKED（缺當前 Host 整合與實際授權驗收），不列為 PASS。

瀏覽器截圖與離線 XLSX 僅存於執行者的系統暫存目錄，不納入 Git；實際輸出位置由測試命令回報。均為合成資料，非正式匯出。文件不保存個人機器的絕對路徑或身分憑證。

## 獨立 Commit 建議

依使用者指示，以本輪四個前端檔及五個測試／驗收檔建立獨立 Commit，訊息為 `fix(medical): clarify guardian availability and remove Word export`。不要以「啟用正式 Excel／Guardian」為訊息；這些能力仍待整合。不包含開始時既有四個修改／未追蹤檔，不推送。
