# UC-14：原始問卷呈現型 Excel 匯出

本階段沿用 ClosedXML、QuestionnaireExportDocument、QuestionnaireExportMapper、ExcelExportService 與離線 Harness。每份已提交問卷產生一個可編輯 XLSX，只有「問卷填答結果」一張工作表；未串正式 API、前端、資料庫或權限機制。

## 版面與勾選規則

由上而下：置中粗體問卷標題 → 填答基本資訊 → 快照內實際存在的說明 → 問卷填答結果／實際存在的分區 → 補充觀察。

- 相鄰題目的選項代碼、文字與順序完全相同時，共用矩陣表頭。題號與原始題目靠左側；全部選項表頭與可編輯的「☐／☑」文字置中。
- 不同選項組合另起對應表頭，不套用上一題的選項。選項順序及勾選依原始版本，不因選項名稱相同就混為同一值。
- 每組最多六個水平選項為列印可讀性門檻，並非問卷契約上限。超過六個選項，或題目／選項過長時，改用逐題縱向選項列，仍保留全部選項及勾選。
- 版面欄數由實際選項數決定，不固定為 SNAP-IV、特定題數或四個選項。六個以上選項已以九選項測試。
- 原始 questionId、答案代碼與依選項順序保存的完整代碼陣列，保留於同張工作表右側三欄，不隱藏、不另建工作表；紙本列印範圍不包含這些追溯欄位。矩陣表頭／縱向選項標籤與代碼陣列一一對應。
- 使用灰白文件樣式、清楚細框線、11pt 微軟正黑體，問卷標題 16pt；勾選文字使用 Segoe UI Symbol。未設定工作表或活頁簿保護，沒有巨集或 ActiveX 核取方塊。
- A4 橫向、固定一頁寬、不限制頁數。只有全卷選項完全一致且沒有分區時才跨頁重複該選項表頭；混合選項與分區改重複問卷標題，避免把錯誤選項印在另一題上方。僅凍結第一列標題，避免重現前 15 列約 605px 固定區遮住結果的問題。
- 長題目、說明與觀察依 Excel 409pt 列高上限拆為多個顯示列；拆分不插入、刪除或變更原始字元，串接儲存格可重建完整原文（含 CR／LF／CRLF）。單一原始文字超過 32,767 字元明確拒絕，不截斷。
- 非空白觀察原樣保存，null／空字串／純空白顯示「未填寫」，區塊永遠存在。顯示標記不改變來源資料。

## 資料模型與 Mapper

既有必填欄位及 QuestionnaireExportQuestion／QuestionnaireExportOption 保留。共用模型增加三個選填呈現欄位：

- Instructions：直接取 DefinitionSnapshot.instructions；不存在則不捏造。
- AuthorizedChildName：只能由呼叫端經授權後明確傳入。Mapper 不從快照或其他字串推導兒童姓名，不自行查 DB 或授權；未提供時不顯示姓名欄位。
- Sections：匯出 adapter 支援的選填分區資料。既有共用核心契約尚無統一分區欄位，因此這不是宣稱 16 已提供該接口。

可接受的選填快照分區格式為 sections 陣列，每項含 title、可選 instructions、questionIds 字串陣列。只依明確題目 ID 配對；重複、未知或在原始題序中不連續的分區拒絕。不憑題號或問卷名稱臆測分區。未確認的 groups 索引式格式明確回 QUESTIONNAIRE_FORMAT_UNSUPPORTED，等待 16 核定，避免悄悄遺漏或錯置。

Mapper 使用該次 Task／Response 指向的原始 Version.DefinitionSnapshot，依 order 排序，以 AnswersJson.questionId／optionValue 精確對應。僅支援既有單選契約，保留提交狀態、Case／Task／版本／問卷／角色／時間一致性、重複／缺答／非法答案等驗證。接受歷史 RETIRED 版本，不用目前目錄名稱取代舊快照。沒有修改 Entity、提交驗證器或計分核心，不計算總分或判讀。

## 安全與隔離

- ClosedXML 精確固定 [0.105.1]，MIT 授權，net8.0 Release Build 已驗證；套件未變更。來源：<https://www.nuget.org/packages/ClosedXML/0.105.1>。
- 所有外來文字以文字值與 quote prefix 寫入，不使用公式 API、不自動建立超連結、不載入模板或巨集。保留開頭單引號、前導零、Tab、原始換行及 OOXML 跳脫字樣。
- 既有記憶體 shared-string 正規化處理保留，解決 ClosedXML 0.105.1 存讀 rich text 的換行轉換。使用 XML 字元參照保留原文；Open XML Validator 與 ZIP 掃描持續驗證。
- 錯誤維持 QuestionnaireExportException 的固定 code／message：TASK_NOT_SUBMITTED、RESPONSE_DATA_INCONSISTENT、QUESTIONNAIRE_FORMAT_UNSUPPORTED、EXPORT_DOCUMENT_INVALID、EXPORT_TEXT_TOO_LONG、EXPORT_TEXT_INVALID、EXPORT_LIMIT_EXCEEDED。沒有回傳半成品或使用 Demo 補正式資料。
- 服務不負責 Authentication、RBAC、Permission、Case Scope、DB 或臨床計分；沒有正式下載 Controller 或 Program DI 接點。姓名能否揭露仍由未來正式呼叫端負責。
- 原始 Response、觀察、版本與來源 Entity 都不修改。編輯下載檔案不會匯回或覆蓋系統資料。

## 驗證與範例

```powershell
dotnet build EarlyInterventionCare.Api/EarlyInterventionCare.Api.csproj -c Release --no-restore
dotnet run --project tests/ExcelExportHarness.csproj -c Release --no-restore
# 以另一個 Repository 外的絕對路徑產生三份範例（CreateNew，不覆蓋既有檔案）
dotnet run --project tests/ExcelExportHarness.csproj -c Release --no-restore -- --samples C:/Users/Sy/.codex/outputs/uc14-paper-review
```

2026-11-26 驗證結果：

- API Release Build：0 警告／0 錯誤。
- ExcelExportHarness 含三份磁碟範例讀回：1,691 項通過。逐題從原始 JSON 獨立核對 Mapper、全部選項文字、代碼、原始題序及每個「☐／☑」。涵蓋不同題數、版本、角色、輪次、混合選項、重名標籤不同代碼、九個選項、長題目／選項／觀察、空白觀察、分區／說明、授權姓名輸入、公式注入與資料不一致。
- 檔案實際寫入後重新從路徑開啟，確認一張工作表、全部資料與非空白觀察。修改勾選文字及觀察後另存、重新開啟，確認可編輯；來源資料與原始輸出 bytes 不受修改。
- XML／ZIP 驗證：無公式、巨集、外部關聯、授權碼、hash 或工作表保護；Open XML schema 驗證通過。
- QuestionnairePhase21Harness：通過。
- QuestionnairePhase22Harness：仍於末尾「no pending schema/model changes」失敗（第 234 行），與本次改版前相同。未改原測試，未新增 Migration，不宣稱此回歸通過。
- 三份範例以已保存 XLSX 的值、樣式、合併區、列高與欄寬產生唯讀 PNG，檢視標題、選項表頭、所有勾選及觀察。這是版面預覽，不是原生 Excel 或實際紙張分頁驗收。

範例位於 Repository 外 `C:/Users/Sy/.codex/outputs/uc14-paper-questionnaires-20261126/`：

1. 家長生活參與問卷：2 題，各題 2／3 選項，含虛構授權姓名與非空白觀察。
2. 教師班級參與量表：5 題，共同四選項，呈現單一矩陣，含虛構授權姓名與非空白觀察。
3. 混合選項教師問卷：3 題，各題 3／2／4 選項，各自表頭，未提供授權姓名所以不顯示姓名欄位，含非空白觀察。

所有題目與人名完全虛構。先前各版範例保留，不覆蓋。未知分區契約及正式資料授權仍需 16／權限主責確認；目前不串接正式 API、MySQL 或醫療前端。
