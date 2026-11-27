# UC-08 後續待辦：後端離線階段

沿用 UC-06/07 CaseTracking 的 Controller / Service / Store / transaction / Permission / DenyAll，不重新建立授權架構。不修改前端、CaseRecord/User、Case Status、Workflow、預約、問卷、Excel、家長/教師端業務邏輯，不開發 Dashboard，不新增 Migration、不修改 Snapshot、不連線 MySQL。

## 資料表字典

新增 follow_up_tasks，14 欄。UUID 均 char(36)、ascii/ascii_bin、ValueGeneratedNever；文字 utf8mb4/utf8mb4_unicode_ci；代碼為 ascii/ascii_bin。沒有資料庫自動偽造的 actor/time。

| 欄位 | C# / MySQL | Null / 預設與限制 |
| --- | --- | --- |
| follow_up_task_id | Guid / char(36) | PK，伺服器 UUID |
| case_id | Guid / char(36) | required，FK cases.case_id |
| task_name | string / varchar(100) | required，非空白，最多 100 UTF-16 單位 |
| task_type | string / varchar(16) | required，CONTACT / APPOINTMENT / FORM |
| due_date | DateOnly / date | required，Asia/Taipei 業務日期 |
| priority | string / varchar(8) | required，NORMAL / HIGH；Create 未提供時服務設 NORMAL |
| status | string / varchar(16) | required，服務建立 PENDING；COMPLETED / CANCELLED 為終止 |
| note | string? / varchar(500) | optional，最多 500 UTF-16 單位 |
| source_contact_record_id | Guid? / char(36) | optional，建立後不可透過 API 變更 |
| revision | uint / int unsigned | required，服務從 1 開始，每次異動 +1，ConcurrencyToken |
| created_by_user_id | Guid / char(36) | required，FK users.user_id，server scope |
| created_at_utc | DateTime / datetime(6) | required，TimeProvider UTC |
| updated_by_user_id | Guid / char(36) | required，FK users.user_id，server scope |
| updated_at_utc | DateTime / datetime(6) | required，UTC，與 MySQL 微秒精度一致 |

日期輸入嚴格 yyyy-MM-dd，符合 MySQL date 範圍。TaskName / Note 不截斷，只 Trim 外圍空白，保留內部 Unicode/CR/LF；UTF-16 長度與既有 JS length 一致。Note null/純空白保存 NULL。沒有負責人、通知、百分比或 QuestionnaireTask ID。Task priority 不是 Case priority。

### FK / 索引 / CHECK

- PK_follow_up_tasks(follow_up_task_id)。
- ix_follow_up_tasks_case_due(case_id, status, due_date, follow_up_task_id)。
- uq_follow_up_tasks_source(source_contact_record_id, case_id) UNIQUE。索引次序同來源 FK，可支援其查找；NULL source 允許多個手動待辦。
- 建立人、更新人各一個 FK 支援索引。
- 四個 FK 均 Restrict：Case、CreatedBy、UpdatedBy、Source。
- Source 複合 FK：(source_contact_record_id, case_id) → contact_records(contact_record_id, case_id)，名稱 fk_follow_up_tasks_source_case。
- UC-08 必要跨模組增量：ContactRecord 增加 uq_contact_records_case(contact_record_id, case_id) Alternate Key；不新增聯絡欄位、不改資料/聯絡業務驗證。
- 五個 CHECK：類型、優先、狀態、revision>=1，以及 source IS NULL OR task_type='CONTACT'。

## 來源候選規則

手動新增不必指定 source。指定時須確認存在且同 Case，經可信 Case/Organization Scope，來源類型只能 CONTACT。

**仍待院方確認的候選規則：**

1. 只允許 NO_ANSWER / NEEDS_FOLLOW_UP 作來源。
2. 同一來源終生最多一筆待辦，已完成/取消亦不可重建。

本批依使用者要求實作候選規則。唯一索引不依 status 過濾，終止時不清來源。新增聯絡紀錄不會自動建立待辦；本模組只提供獨立 API。PUT 不接受 sourceContactRecordId，且來源待辦不可改成 APPOINTMENT/FORM。

## 日期與狀態

- TimeProvider UTC 轉 Asia/Taipei 計算今天，不使用瀏覽器/主機當地日期。
- 新增 dueDate 不得早於今天，等待 Case 鎖後再驗證一次。
- 更新僅 PENDING；逾期原日期可以原樣保留，變更為其他日期則必須今天或之後。
- PENDING → COMPLETED / CANCELLED；PENDING 編輯仍是 PENDING。兩個終止狀態都不可編輯、完成、取消或重新啟用。
- 每次成功異動 Revision+1；舊版本 409 REVISION_CONFLICT，版本用完不溢位。
- isOverdue = status=='PENDING' && dueDate<臺灣今天，僅 DTO 動態計算，不存 OVERDUE 狀態或額外欄位。
- 完成/取消只修改此待辦的 status/revision/updated actor/time，不代表 Case 完成，不改 Case.updatedAt、Workflow、預約或表單狀態。
- 不提供 DELETE/PATCH。

## API 契約

| Method / 路徑 | Request | 成功 |
| --- | --- | --- |
| GET /api/cases/{caseId:guid}/follow-up-tasks | page=1、pageSize=20、status? | 200 FollowUpTaskDto[]；空為 [] |
| POST /api/cases/{caseId:guid}/follow-up-tasks | taskName、taskType、dueDate、priority?、note?、sourceContactRecordId? | 201 DTO |
| PUT /api/cases/{caseId:guid}/follow-up-tasks/{followUpTaskId:guid} | taskName、taskType、dueDate、priority、note?、expectedRevision | 200 DTO |
| POST .../{followUpTaskId:guid}/complete | expectedRevision | 200 DTO |
| POST .../{followUpTaskId:guid}/cancel | expectedRevision | 200 DTO |

page 1..100000、pageSize 1..100。status 可省略；提供時必須是大寫 PENDING/COMPLETED/CANCELLED。PUT 業務欄位完整替換；Note 可清空。expectedRevision 必填且>=1。所有 Request 拒絕未知 JSON、client actor/time/status、新 revision、Questionnaire taskId 或修改來源。201 不建立指向不存在單筆 GET 的 Location。

FollowUpTaskDto 回傳 14 欄對應 camelCase 值及 isOverdue；actor 為 ID，不回傳 User Entity。caseId 使用共用 UUID，待辦 ID 命名 followUpTaskId，不與問卷 taskId 混淆。

### 排序

與現有 case-detail.js 一致：PENDING 在前；PENDING 內 HIGH 在前，再逾期在前；之後依 dueDate ASC、followUpTaskId ASC 穩定排序。終止列沿用日期/ID排序，不把優先級當成個案優先級。狀態篩選、完整排序都在 SQL 的 Skip/Take 之前，不對當頁重排。today 以同一個請求日期參數用於排序和 DTO。

### 錯誤

- 400 INVALID_INPUT / SOURCE_CONTACT_REQUIRES_CONTACT / SOURCE_CONTACT_RESULT_NOT_ALLOWED。
- 401 UNAUTHENTICATED；403 FORBIDDEN / CASE_ACCESS_NOT_INTEGRATED。
- 404 CASE_NOT_FOUND / FOLLOW_UP_TASK_NOT_FOUND / SOURCE_CONTACT_NOT_FOUND；不存在與不可存取採一致訊息，不回傳來源所屬 Case。
- 409 REVISION_CONFLICT / REVISION_EXHAUSTED / FOLLOW_UP_TASK_NOT_PENDING / SOURCE_CONTACT_ALREADY_LINKED。
- 503 SERVICE_UNAVAILABLE；500 INTERNAL_ERROR。模組錯誤含安全 message/traceId，不洩漏 SQL/憑證。
- authentication challenge/forbid、Cookie Origin/CSRF 沿用既有全域機制。

## 權限與交易

新增 case.follow_up_task.read / case.follow_up_task.write 的 Permission Policy，未 seed 或授予角色。

沿用 ICaseTrackingAccessAuthorizer，新增獨立 FollowUp Read/Write 方法與 operation；舊 Contact/Appointment Adapter 的新方法預設拒絕，不繼承授權。正式 Host 仍註冊同一 DenyAllCaseTrackingAccessAuthorizer；CASE_MANAGER/MEDICAL_STAFF 僅為必要資格，仍需 Permission+可信 Scope。ADMIN 未開放，家長/教師不允許。唯一已認證 identity/userId、scope actor、Case 及 operation 必須一致。

Store 寫入與 UC-07 一樣先檢查乾淨 UoW，再開始交易並以 CaseId+OrganizationId FOR UPDATE 鎖住 Case，序列化此模組寫入。指定 task 查詢還需 CaseId+FollowUpTaskId；來源查詢需 ContactRecordId+CaseId。來源與既有來源待辦使用目前值的鎖定讀取；不是單靠先查再新增。DB 複合 FK 和永久來源 UNIQUE 提供另一層保護。

更新/完成/取消在鎖內核對 Revision/PENDING，EF UPDATE 亦以原 Revision 比對。SaveChanges/Commit 失敗會 Rollback，僅 detach 本交易擁有的待辦，不清掉其他模組 tracking。拒絕保存其他 pending mutation。特定來源唯一鍵衝突轉 409，並行完成/取消只有一方能以同版本成功。Case/Contact 只做鎖定讀取，不更新它們。

## 離線驗收與 Schema 基準

```powershell
dotnet build EarlyInterventionCare.Api/EarlyInterventionCare.Api.csproj -c Release --no-restore
dotnet restore tests/FollowUpTaskHarness.csproj --source . -p:NuGetAudit=false
dotnet run --project tests/FollowUpTaskHarness.csproj -c Release --no-restore
```

Harness 使用合成 Store/交易/Semaphore 驗證來源競爭、終止競爭、失敗回滾及業務資料；HTTP 為獨立 loopback MVC 的測試身分/Permission/Scope。Factory 在 DB Open 前阻擋，EF 只做 Metadata / Differ / 真實查詢 SQL 翻譯。這不是 MySQL 的 FK/UNIQUE/行鎖/交易引擎驗收。正式 Program 不註冊任何 Fake。

UC-06/07 Harness 只調整 Metadata 基準投影，排除 UC-08 的新表/索引；不改原業務及授權測試。ContactRecord Alternate Key 另由 UC-08 Harness/離線 JSON 精確比對，不將它隱藏成「舊 Mapping 完全不變」。Phase22 原 pending model 檢查不修改。

目前 ContactRecord 尚未進 Snapshot，所以來源 AK 內含於既有 pending CreateTable(contact_records) 的 UniqueConstraints，不一定多出一個頂層 AddUniqueConstraint 操作。應區分頂層操作數與新增約束物件數；扣除此明確預期 AK 後，既有 38 操作需完整一致。若日後 ContactRecord 已套用共同 Migration，增量形式會不同，不能沿用本次操作數直接套庫。

### 2026-11-27 執行結果

- API Release Build、FollowUpTaskHarness Build：0 警告、0 錯誤；UC-08 Harness 449 項通過。
- ContactRecordHarness 328、AppointmentHarness 381 項通過；只調整 Metadata 的 UC-08 基準投影，原業務及安全測試保留。
- AuthenticationService 合成驗收 162、StaffSession 29、RBAC Policy 43、PermissionService 34、G4-B actual Program/TestServer 94 項通過；QuestionnairePhase21 通過。
- MedicalTaskCaseReadScope：48 PASS、1 BLOCKED、退出碼 2，正式 HTTP/MySQL/共同 Schema 仍未驗收。
- QuestionnairePhase22 仍於第 234 行 no pending schema/model changes 失敗，未修改該測試。
- EF Differ：Runtime 22→23 表、Snapshot 15 表、Migration 4 份，差異 38→43。新增一個 CreateTable(follow_up_tasks) 與四個 CreateIndex（Case due、兩個 actor FK、來源唯一）。建表另含 14 欄、1 PK、4 FK、5 CHECK。
- 原 38 項中只有 contact_records 的 pending CreateTable 增加 uq_contact_records_case UniqueConstraint；另外 37 項原樣不變。移除此預期 UC-08 AK 後，38 項完整 JSON 與原基準一致。既有 Entity Metadata 也僅 ContactRecord 多此 Alternate Key；其餘內容、Snapshot 與四份 Migration TargetModel/UpOperations 完全一致。
- 另測回應準備失敗在 Commit 前回滾，避免提交後再執行可能失敗的 DTO 時鐘取值。競爭與回滾是替身協調測試，不宣稱真 MySQL 引擎驗收。
- 完整 log、模型比對、patch 與 SHA-256 位於 Repository 外 C:/Users/Sy/.codex/outputs/uc08-validation-20261127-104021/。

## 正式整合與 Dashboard 後續

仍需院方核定兩項來源候選規則、全組 Role/Permission/讀寫 Scope、共同 Migration/回填/備份還原，以及隔離 MySQL 的來源 AK/複合 FK/NULL UNIQUE/競爭/Revision/rollback 驗收。不得因離線 PASS 解除 DenyAll。

未來 Dashboard 可讀取 taskName/taskType/dueDate/priority/status/updatedAtUtc、來源聯絡 ID、isOverdue 與 CaseId；統計需整個授權 Scope 查詢，不可用當頁列數推算。可區分 pending/high/overdue/terminal 數；不修改 Case priority，不把 FORM 視為 QuestionnaireTask，不在本批實作聚合、通知或畫面。
