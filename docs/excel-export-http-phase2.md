# Excel 匯出 HTTP 邊界與 forms-v2 相容性

日期：2026-12-02（Asia/Taipei）。分支 `feature/medical-backend`，開工 HEAD `cefa3d4f6e763eacb4665cb27434a7ee52a7cbc5`。

## 交付範圍與啟用限制

本次沿用既有 `IExcelExportService`／`ExcelExportService`、`QuestionnaireExportMapper`、輸出 DTO。新增未啟用 Controller、正式授權與資料來源介面、隔離 HTTP／Mapper 測試；Mapper 僅增加有明確依據的 forms-v2 單選子集及明確拒絕條件，沒有另寫產檔服務。

`QuestionnaireExcelExportController` 保留 `[NonController]`。預設 MVC discovery 不會發現此 Controller，只有測試 Host 的 FeatureProvider 明確加入它。共用 Program、DI、Permission policies／seed、Schema、Migration、前端及登入沒有修改。沒有正式 Adapter、AllowAll 或正式記憶體 Store，不能把候選路由當成已可正式下載。

## HTTP API 契約（候選，尚待共同核定）

`GET /api/cases/{caseId}/tasks/{taskId}/export.xlsx`

- 路徑 ID 為 UUID；不接受前端提供答案、姓名、角色、院所、分數或檔名作為匯出來源。空 UUID 回 400；非 UUID 由 guid 路由限制回 404。
- 成功為 **200 XLSX 二進位**，Content-Type：`application/vnd.openxmlformats-officedocument.spreadsheetml.sheet`，Content-Disposition：attachment。
- 沿用 Service 產生的檔名：`{caseCode}_{questionnaireCode}_{role}_R{round}_v{version}_{UTC}_{responseId}.xlsx`。各來源片段採既有 32 字元 ASCII allowlist；不含兒童／填表者姓名。
- HTTP 邊界另確認完整檔名只能含 ASCII 英數字、底線、連字號與最後 `.xlsx`，總長不超過 240，拒絕路徑／CRLF／錯誤副檔名。透過 MVC FileResult 設定標頭，不自行串接 header。
- 成功及 MVC 操作錯誤禁止快取；成功另加 `X-Content-Type-Options: nosniff`。不設定 ETag／Last-Modified、不啟用 Range。沒有寫入、匯回或覆蓋原始答案。
- 沿用既有驗證 scheme 的 `[Authorize]`，沒有新增正式登入 scheme、角色白名單或未經確認的 Permission code。正式操作 Permission 與 Case Scope 由尚未實作的可信授權介面負責；不因已登入就授權下載。
- Cookie GET 為唯讀，不新增寫入／CSRF 例外；共用 Cookie／JWT／Session 安全機制保持不變。測試不代表真實 Session 撤銷及共同部署已驗收。

MVC 錯誤 envelope 為 `{code,message,traceId}`，固定公開訊息，不包含內部例外、題目或答案：

| HTTP | code／情境 |
|---|---|
| 400 | INVALID_INPUT：空 ID 或 MVC 輸入錯誤 |
| 401 | UNAUTHENTICATED：無法取得唯一有效 userId／目前帳號不可用 |
| 403 | FORBIDDEN：可信 Adapter 拒絕操作 |
| 404 | TASK_NOT_FOUND：不存在或不可存取的個案／任務 |
| 409 | TASK_NOT_SUBMITTED：尚未提交／已取消任務 |
| 422 | QUESTIONNAIRE_FORMAT_UNSUPPORTED：有效但目前不支援的匯出格式 |
| 422 | EXPORT_TEXT_TOO_LONG／EXPORT_TEXT_INVALID／EXPORT_LIMIT_EXCEEDED：無法無損產生 XLSX |
| 503 | AUTHORIZATION_UNAVAILABLE：授權 scope 與請求／身分不符或重查不同 |
| 503 | EXPORT_DATA_UNAVAILABLE：來源歸屬、原始答案、版本、文件或下載檔名不一致 |
| 503 | EXPORT_UNAVAILABLE：未預期的授權、資料來源或產檔失敗；不暴露原例外 |

無／壞／到期 JWT 的 challenge 在 MVC 前由驗證框架處理，401 可能沒有 JSON body；Controller 的錯誤 filter 不會改寫全域 challenge。本輪不改共同登入錯誤格式。

## 正式權限與資料讀取介面

`IQuestionnaireExportAccessAuthorizer.AuthorizeAsync(principal, caseId, taskId, ct)` 必須查目前有效醫療帳號、院所、已核定匯出 Permission、個案 ownership／評估分配及 task 歸屬。不得從前端 role／organization claims 或同院所關係單獨推定權限。家長、教師不能藉此取得教師答案。回傳 `QuestionnaireExportScope` 包含 ActorUserId、OrganizationId、CaseId、TaskId、IncludeChildName；姓名揭露預設 false。

Controller 核對 scope 與唯一 authenticated userId／路徑 ID／非空院所相符後才讀資料。產檔後、回傳前再呼叫授權，scope 必須完全相同；撤權／來源故障不回傳 bytes。

`IQuestionnaireExportSource.ReadAsync(scope, ct)` 僅讀指定範圍的 Case code、原始 QuestionnaireResponse、不可變 Version snapshot、Questionnaire 與 Task。使用 server-internal `QuestionnaireExportSource`，不是新增 EF Entity。找不到 task 回 null；尚未提交可回 Task 與 null Response，讓邊界回 409；已提交缺 Response 回 503。

Controller 先核對 Case／Organization／Task，Mapper 再核對 Response／Version／Questionnaire 歸屬、提交時間與答案一致性，使用原始版本而非目前目錄／新版題目。姓名只在 scope 額外核准時傳入 Mapper。所有接口皆傳遞 request CancellationToken。

兩介面均無正式實作、無 Program 註冊。正式 Adapter 必須協調一致的 detached 資料快照及新鮮授權檢查；兩次授權呼叫本身**不是**跨資料庫交易／鎖協定，也不等於消除所有撤權競態。不得把 Harness 的替身帶入正式 Host。

## 最新 main 契約核對

唯讀 `git ls-remote origin refs/heads/main` 結果為 `f7c563a3bc1f8f66a3a2a962aace115c02784942`，本機 origin/main 相同；沒有 fetch 或更動參照。來源包括：

- `Services/Questionnaires/StructuredFormValidator.cs`：forms-v2 支援 singleChoice／multiChoice／text／textarea／date／number；enableWhen 由先前單選題判斷。
- `QuestionnaireAnswerValidator.cs`／`ParentModule/ParentTaskWorkflow.cs`：保存的答案維持 `{questionId,optionValue}`，不是前端索引或選項文字。
- `wwwroot/parent-mvp/js/form-fields.js`：依題目陣列呈現並顯示原始 order；逐題 section 變更時加入分區標題。
- `wwwroot/forms/*.json`：SNAP-IV 26 題、克氏 14 題均為 forms-v2 單選且帶 section；基本資料、滿意度與學校表單另含其他題型／選填或條件題。

本次沒有複製 main 的 validator、表單、共同 Entity 或 Migration。main 的專業／權限／資料庫整合不因本次新增 Controller 而完成。

## forms-v2 題型支援狀態

| 題型／格式 | main 的答案表示 | 本次匯出 |
|---|---|---|
| 單選 singleChoice | optionValue 為一個選項 value 字串 | **支援限定子集**：完整答案、無 enableWhen、正整數 order 與陣列順序一致，原始 value／label 對應，不猜分數 |
| 複選 multiChoice | optionValue 是 JSON 字串，內容為選項 value 陣列；main 依選項順序正規化 | 尚未支援；422，不將 JSON 當成單選代碼 |
| text／textarea | optionValue 為原始字串 | 尚未支援；422，不另造 choice 或替代答案 |
| date | yyyy-MM-dd 字串 | 尚未支援；422，不轉成 Excel 序號或自行套時區 |
| number | 範圍內的十進位字串 | 尚未支援；422，不自行做格式化／四捨五入 |
| 條件題 enableWhen | 單選前題的 value／values 判斷；未啟用題目無答案 | 整份明確拒絕 422；不自行重算或顯示空值 |
| 選填單選已填 | 正常選項 value | 與完整單選相同支援 |
| 選填單選未填 | answers 中省略該 questionId | 尚未支援；422，不把省略視為否／零／空白選項 |
| 必填單選缺答案 | 非合法完整提交 | 來源不一致；503，不提供部分檔案 |
| 逐題 section | 非空字串標題，依相鄰題目區段呈現 | 支援全題皆明確 section 的連續分區；保留標題與題目歸屬 |
| 混合缺 section／同時有 root sections 或 groups | 不推定兩種分區來源優先序 | 422，等待契約確認 |
| 缺 order／order 與陣列順序不同 | main 驗證器沒有完整固定其一致性 | 422，不重排或重新編號 |
| 未知 schemaVersion | 非此次核對版本 | 422，不默默按舊規格解讀 |

沒有 schemaVersion 的舊版單選契約維持既有 explicit order、全題答案與 root sections 行為；原有 legacy tests 全部通過。舊版 required=false 的省略答案仍依原契約視為來源不一致，沒有擅自套用 forms-v2 的選填語意。

以上是**題型能力**，不是所有現行表單的匯出承諾。SNAP／克氏具備單選／完整答案／一致題號／分區時可使用此路徑；本次以合成同形資料驗證，未從共同 DB 匯出實際表單。基本資料、滿意度、學校問卷含未支援題型時，整份拒絕，不遺漏題目後回傳成功。

## 測試與結果

`ExcelExportHttpHarness` 清除測試設定來源、使用當次隨機 JWT 金鑰，只監聽 loopback 動態 port，不註冊 DbContext、不讀 production secrets、不連 MySQL。授權／資料替身只編入測試 executable；實際走 Controller → 既有 Mapper → 既有 ExcelExportService。

| 檢查 | 結果 |
|---|---|
| 新增 HTTP／forms-v2 Harness | 275 checks 通過 |
| 既有 ExcelExportHarness（預設） | 1413 checks 通過 |
| 既有 ExcelExportHarness（含 --samples） | 1691 checks 通過；含三份合成 XLSX 寫入全新 TEMP 目錄、重開及修改另存驗證 |
| AssignmentHttpHarness | 267 checks 通過 |
| RbacPolicyHarness | 43 checks 通過 |
| StaffSessionHarness | 29 checks 通過 |
| G4BProgramHostHarness | 94 checks 通過；實際 Program／TestServer，離線 ADO |

新測試涵蓋無／壞／到期／重複 userId JWT、Cookie GET、家長／教師／缺 Permission／停用／外院／錯 Case／錯 Task 拒絕、授權前不讀來源、scope／來源歸屬錯誤、Response／Version 錯配、缺答案、未提交、來源失敗、檔名注入、下載前撤權、姓名單獨授權與不揭露、固定錯誤及禁止快取。

XLSX 檢查包含 OpenXML 格式有效、原始題目與答案對應、歷史版本、分區、可開啟／修改／重開、公式字串仍為文字、無公式 XML／巨集／外部連結／外部 relationships。沒有原始資料變更或匯回。API／新 Harness Release build 皆為 0 警告、0 錯誤。

重跑命令（Repository 根目錄）：

```powershell
dotnet run --project tests/ExcelExportHttpHarness.csproj -c Release
dotnet run --project tests/ExcelExportHarness.csproj -c Release --no-restore
$samplePath = Join-Path ([System.IO.Path]::GetTempPath()) ('earlycare-excel-export-' + [Guid]::NewGuid().ToString('N'))
dotnet run --project tests/ExcelExportHarness.csproj -c Release --no-restore -- --samples $samplePath
```

預設與 samples 數字為同一 Harness 的不同執行模式，不能相加當成不同測試。合成檔案保留於工具建立的全新 TEMP 路徑，不納入 Git。正式資料庫、正式 Session／撤權競態、所有 forms-v2 題型、共同部署與前端下載尚未驗收；本次沒有 UI 修改。

## 11／16 待確認與正式啟用前置

1. **11／16**：固定匯出 Permission code、可用角色、醫療人員評估分配／個管師個案權限、家長與教師拒絕規則、姓名及其他識別資料揭露範圍。不得直接把 `[Authorize]` 當成完整下載權限。
2. **16**：以共同 User／Organization／Case／Task／Version／Response 提供可信 Authorizer 與 Source，協調新鮮授權與一致讀取，避免使用不同版本的共同模型或跨院查詢。
3. **07／11／16**：核定候選路由、422／503 錯誤、optional／未啟用題目的呈現、複選順序、數字與日期原文、逐題分區／root sections 衝突及題號規則。typed 匯出需要擴充匯出專用 DTO／版型，不能假裝既有單選 DTO 已足夠。
4. **16**：評估既有 audit 能否記錄下載、是否需要可靠性或其他共用調整；本輪不要求或產生 Migration，也不對共同 Schema 下結論。
5. **16**：正式 Adapter 與政策整合後才解除 `[NonController]`、註冊 DI，做獨立真實 DB／HTTP 權限及跨院驗收；其後 **07** 才接正式結果／下載 consumer。不能先為按鈕移除 gate。

目前已能獨立交付邊界、ports、HTTP 與格式相容性測試；可建立候選 Commit，不代表正式 API 已啟用。建議訊息：`feat(medical): add gated Excel export HTTP boundary and isolated tests`。

## 本次檔案範圍

- 新增 `EarlyInterventionCare.Api/Controllers/QuestionnaireExcelExportController.cs`
- 新增 `EarlyInterventionCare.Api/Services/Exports/IQuestionnaireExportAccessAuthorizer.cs`
- 修改 `EarlyInterventionCare.Api/Services/Exports/QuestionnaireExportMapper.cs`
- 新增 `tests/ExcelExportHttpHarness.csproj`
- 新增 `tests/ExcelExportHttpHarness.cs`
- 新增 `tests/ExcelExportHttpFakes.cs`
- 新增 `tests/ExcelExportFormsV2Checks.cs`
- 新增 `docs/excel-export-http-phase2.md`

既有未提交／未追蹤檔案另行保留；不要使用 git add .。本輪不 Commit、Push、Merge、Rebase、Reset、Cherry-pick，亦不改 main／origin/main 或其他 Worktree。
