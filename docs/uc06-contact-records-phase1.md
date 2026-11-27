# UC-06 聯絡紀錄後端：離線階段

本批只有聯絡紀錄。未開發預約、待辦、Dashboard、正式前端接線或自動 Workflow，未新增 Migration、修改 Snapshot 或操作 MySQL。

## 資料契約

新增 ContactRecord / contact_records，共 12 欄：

| MySQL 欄位 | C# 型別 | MySQL 型別 | 規則 |
| --- | --- | --- | --- |
| contact_record_id | Guid | char(36) | 伺服器 UUID、PK |
| case_id | Guid | char(36) | FK cases.case_id |
| contact_date | DateOnly | date | Asia/Taipei 業務日期 |
| contact_time | TimeOnly | time(0) | Asia/Taipei 業務時間；輸入 HH:mm |
| contact_method | string | varchar(16) | PHONE / SMS / OTHER |
| contact_target | string | varchar(24) | PRIMARY_CONTACT / OTHER_FAMILY |
| contact_result | string | varchar(24) | CONTACTED / NO_ANSWER / NEEDS_FOLLOW_UP |
| note | string | varchar(500) | 非空白，最多 500 UTF-16 code units，與既有 JS length 一致 |
| created_by_user_id | Guid | char(36) | FK users.user_id；取可信 server scope |
| created_at_utc | DateTime | datetime(6) | TimeProvider.GetUtcNow，UTC |
| updated_by_user_id | Guid | char(36) | 新增時等於建立人；本階段沒有更新入口 |
| updated_at_utc | DateTime | datetime(6) | 新增時等於建立時間 |

全部欄位不可空。UUID 為 ascii/ascii_bin、ValueGeneratedNever；選項代碼為 ascii/ascii_bin；內容為 utf8mb4/utf8mb4_unicode_ci。三個 FK 全部 Restrict。索引為 ix_contact_records_case_time(case_id, contact_date, contact_time, contact_record_id)，另有兩個 actor FK 支援索引。四個 CHECK 分別限制三組選項及 00:00 <= time < 24:00。

日期格式嚴格為 yyyy-MM-dd；MySQL date 可存範圍的下界為 1000 年。允許合法未來日期，不根據今天增加醫療規則。業務日期時間不當成 UTC 轉換，不依瀏覽器或執行主機時區變動。Note 拒絕超長，不截斷，只沿用既有 UI 外圍 Trim，保留內部中文、CR/LF、Tab 及文字。ContactRecord 不是 GuardianContact。

## HTTP 契約

- GET /api/cases/{caseId:guid}/contact-records?page=1&pageSize=20
  - page 1..100000、pageSize 1..100。
  - 200 ContactRecordDto[]；無聯絡資料為 []。
  - 依 contact_date DESC、contact_time DESC、contact_record_id DESC 排序。
- POST /api/cases/{caseId:guid}/contact-records
  - 六個必填字串：contactDate、contactTime、contactMethod、contactTarget、contactResult、note。
  - 201 ContactRecordDto；不產生指向不存在之單筆 GET 的 Location。
  - 拒絕未知 JSON 欄位，包括前端自行提供的 actor、audit timestamp、caseId 或 resourceId。
- 不提供 PUT/PATCH/DELETE（405）。不提供修改或刪除服務方法。

ContactRecordDto：contactRecordId、caseId、contactDate、contactTime(HH:mm)、contactMethod、contactTarget、contactResult、note、createdByUserId、createdAtUtc、updatedByUserId、updatedAtUtc。稽核時間為 UTC ISO 8601。

錯誤：400 INVALID_INPUT；401 UNAUTHENTICATED；403 FORBIDDEN / CASE_ACCESS_NOT_INTEGRATED；404 CASE_NOT_FOUND；503 SERVICE_UNAVAILABLE；500 INTERNAL_ERROR。已進入模組的錯誤含安全訊息與 traceId；框架 authentication challenge/forbid 沿用現有行為。Cookie 寫入的 ORIGIN_REQUIRED / INVALID_ORIGIN / CSRF_VALIDATION_FAILED 沿用現有全域 middleware。

## 授權與正式放行界線

- 新增兩個 Policy：Permission:case.contact_record.read、Permission:case.contact_record.create。只註冊，不 seed 或授予任何 role。
- Controller 限既有醫護入口角色 CASE_MANAGER / MEDICAL_STAFF；此為必要條件，不是授權放行。ADMIN 未核定，預設不開放；PARENT / TEACHER 不可操作。
- ICaseTrackingAccessAuthorizer 的讀取與新增為獨立方法；Scope 包含可信 ActorUserId、OrganizationId、CaseId、操作種類。Controller 驗證唯一已認證 identity/userId 及回傳 Scope 與路徑、登入者一致。不能拿 read scope 作 create。
- 正式 AddContactRecordModule 註冊 DenyAllCaseTrackingAccessAuthorizer。所有 Case 均回相同 403 CASE_ACCESS_NOT_INTEGRATED；不洩漏存在性。未提供任何正式授權放行 Adapter。
- 未來 Adapter 必須重新確認目前 ACTIVE 帳號/院所/醫療資格與操作範圍，且不存在/不可存取同為 404 CASE_NOT_FOUND；CaseAccess.ReadableCases 不等於可寫。不可由前端的 caseId、orgId、role 或 Case 存在性自行授權。
- Ef Store 另外限定 CaseId + OrganizationId。新增在同交易內鎖定這個 scoped Case，穩定院所歸屬後只 INSERT ContactRecord，不更新 Case。
- Ef Store 拒絕帶有其他 pending mutation 的 DbContext；失敗只 detach 本次新增的 ContactRecord，不清空別的模組 tracking、不假回 201。
- 測試 Fake 身分、Permission、Scope、Store 僅存在 Harness，未註冊到 Program。既有 CaseStatus/History DenyAll、Task Development Gate、JWT/Cookie/CSRF 不變。

## 架構與 Schema

CaseContactRecordsController → Permission + Tracking Authorizer → ContactRecordService → IContactRecordStore → EfContactRecordStore → ApplicationDbContext。

新增事件不建立待辦、不修改 CaseStatus/UpdatedAtUtc、不呼叫 Workflow、不修改問卷或 Excel。未修改 CaseRecord/User 業務欄位。

Runtime 預期 19→20 表；Snapshot 仍 15 表；4 份 Migration 不變。既有 26 項差異另與前次離線 JSON 逐物件核對。Contact 模組增加 4 個頂層 EF 操作：CreateTable(contact_records) 及 3 個 CreateIndex。建表操作內含 12 欄、1 PK、3 FK、4 CHECK；不是只新增 4 個資料庫物件。

## 離線驗收

```powershell
dotnet build EarlyInterventionCare.Api/EarlyInterventionCare.Api.csproj -c Release --no-restore
dotnet restore tests/ContactRecordHarness.csproj --source . -p:NuGetAudit=false
dotnet run --project tests/ContactRecordHarness.csproj -c Release --no-restore
```

Harness 包含 Service 驗證、所有代碼組合、文字/日期時間邊界、伺服器 actor/UTC、排序/分頁、權限分離、MVC JSON binding、CSRF、錯誤、安全拒絕、EF Metadata/實際查詢 SQL 翻譯。HTTP 是獨立 loopback Fake Host，不執行正式 Program、不載入 secrets、不連 MySQL。EF Factory 阻擋真實 DB 開啟。

正式 MySQL 的 INSERT/鎖定/Commit/Rollback、FK/索引/CHECK 引擎行為，以及正式 Scope/Permission/JWT 完整組合未驗收。QuestionnairePhase22 既有 pending schema/model 測試仍需獨立報告，不能修改它使其通過。

### 2026-11-27 執行紀錄

- API Release Build 與 ContactRecordHarness Build：0 警告、0 錯誤；UC-06 Harness 328 項通過。
- StaffAuthenticationAcceptance 162、StaffSession 29、RBAC Policy 43、PermissionService 34、CaseStatusController 8、CaseStatusHistoryQuery 12、G4-B actual Program/TestServer 94 項均通過；QuestionnairePhase21 通過。各組證據範圍不同，不加總成正式驗收。
- MedicalTaskCaseReadScope：48 PASS、1 BLOCKED、退出碼 2；完整 HTTP/MySQL/共同 Schema 仍未驗收，不列整組 PASS。
- QuestionnairePhase22：仍在第 234 行 no pending schema/model changes 失敗；未修改原測試。
- 現行模型離線 Differ：20/15 表、30 個頂層操作。相對本次之前的 19/15 表、26 個操作，逐項 JSON 比較證明原 26 操作、原 19 Entity Metadata、Snapshot 及四份 Migration TargetModel/UpOperations 完全一致。
- 首輪 SQL 翻譯測試攔下未關聯 Any() 的提前求值，Factory 在 DB Open 前拒絕；改為與 ContactRecord 關聯的 Case 子查詢後重跑通過。沒有連線或執行真實 SQL。
- 完整 Build/Harness log、前後模型、增量比較、diff 與來源雜湊存於 Repository 外 C:/Users/Sy/.codex/outputs/uc06-validation-20261127-094729/。

## 後續整合

1. 與 11 確認寫入 Scope、帳號/院所停用與 Case ownership 變更的交易政策；與全組確認角色權限及 actor ID 可見性。
2. 使用者統整共同 Migration 與既有 26 項差異，不直接執行 SQL 草案；準備隔離合成資料與備份還原。
3. 核定正式 Tracking Authorizer 後才替換 DenyAll；不以本離線 PASS 當作醫療端正式放行。
4. 在隔離 MySQL + 同源 HTTPS 驗收後，另批接 medical-case-detail.js 的聯絡紀錄載入/儲存。成功才顯示已保存，保留 API/Demo 隔離、textContent 安全呈現、錯誤保留輸入及 1440×900/RWD 驗收。
5. 預約、待辦、Dashboard、未接後的待辦提示、FHIR 與通知均不在本批。
