# UC-07 管理預約資訊：後端離線階段

本批沿用 UC-06 CaseTracking，只實作預約與獨立歷程，不修改前端、CaseRecord/User 業務欄位、Case Status、Workflow、Excel、問卷或家長端，不開發 UC-08。正式 Host 保持 DenyAll；沒有 Migration、Snapshot 修改或 MySQL 操作。

## 業務契約

- 四種評估類型：INITIAL / FOLLOW_UP / OTHER / EARLY_INTERVENTION。
- 預約狀態只有 SCHEDULED / CANCELLED。沒有預約是空查詢，不寫 UNSCHEDULED。
- **候選規則，仍待院方確認：每案最多一筆 SCHEDULED。** 本批依使用者要求實作服務、並行及資料庫唯一性保護；不代表院方已定案。
- 新增：Revision=1，建立一筆 CREATED。編輯：SCHEDULED→SCHEDULED，Revision+1、一筆 UPDATED。取消：SCHEDULED→CANCELLED，Revision+1、一筆 CANCELLED。
- 取消後不可編輯、再次取消或重啟。重新預約產生新 UUID，不覆寫取消資料及歷程。沒有 DELETE。
- 日期 yyyy-MM-dd、時間 HH:mm。業務今天由 TimeProvider UTC 轉 Asia/Taipei 計算；日期不得早於臺灣今天。允許今天已經過去的時間。不使用執行主機或瀏覽器時區。
- Note 選填，null/純空白保存 NULL；最多 500 UTF-16 單位（與 JS length 一致）。只 Trim 外圍，保留內部中文/CR/LF，不截斷。
- 歷史預約仍可查詢/取消；編輯也沿用日期不得早於今天規則。取消不要求重新提供評估日期。
- 不自動改 Case Status/updatedAt、不觸發 Workflow、不建立待辦、不改問卷或 Excel。

## 資料表

UUID 均為 char(36)、ascii/ascii_bin、伺服器產生、ValueGeneratedNever；一般文字 utf8mb4/utf8mb4_unicode_ci；代碼 varchar 為 ascii/ascii_bin。稽核時間 datetime(6) UTC，服務對齊微秒精度。全部 FK Restrict。

### appointments（13 欄，含一個技術計算欄位）

| 欄位 | C# / MySQL | 規則 |
| --- | --- | --- |
| appointment_id | Guid / char(36) | PK |
| case_id | Guid / char(36) | FK cases.case_id |
| assessment_date | DateOnly / date | 臺灣業務日期 |
| assessment_time | TimeOnly / time(0) | 臺灣業務時間 |
| assessment_type | string / varchar(24) | 四種白名單 |
| note | string? / varchar(500) | 唯一可空的業務欄位 |
| status | string / varchar(16) | SCHEDULED/CANCELLED |
| revision | uint / int unsigned | >=1、ConcurrencyToken，應用程式遞增 |
| created_by_user_id | Guid / char(36) | FK users.user_id |
| created_at_utc | DateTime / datetime(6) | 伺服器 UTC |
| updated_by_user_id | Guid / char(36) | FK users.user_id |
| updated_at_utc | DateTime / datetime(6) | 伺服器 UTC |
| active_case_id | Guid? / char(36) | STORED 計算欄位；非業務輸入 |

active_case_id = CASE WHEN status = 'SCHEDULED' THEN case_id ELSE NULL END。

索引：uq_appointments_active_case(active_case_id) UNIQUE、ix_appointments_case_time(case_id, assessment_date, assessment_time, appointment_id)，以及建立人/更新人 FK 索引。四個 CHECK：類型、狀態、00:00<=time<24:00、revision>=1。

### appointment_changes（8 欄）

| 欄位 | C# / MySQL | 規則 |
| --- | --- | --- |
| change_id | Guid / char(36) | PK，伺服器 UUID |
| appointment_id | Guid / char(36) | FK appointments.appointment_id |
| change_type | string / varchar(16) | CREATED/UPDATED/CANCELLED |
| before_snapshot_json | string? / json | CREATED 為 NULL，其餘必填 |
| after_snapshot_json | string / json | 不可空 |
| changed_by_user_id | Guid / char(36) | FK users.user_id；可信登入者 |
| changed_at_utc | DateTime / datetime(6) | 伺服器 UTC |
| revision | uint / int unsigned | 與該次 Appointment 新版本一致；穩定排序 |

索引：uq_appointment_changes_revision(appointment_id, revision) UNIQUE，以及異動人 FK 索引。三個 CHECK：類型、正版本、CREATED/其他動作的 before NULL 規則。

前後快照是伺服器產生的固定 AppointmentSnapshot JSON，欄位為 appointmentId、caseId、assessmentDate、assessmentTime、assessmentType、note、status、revision。不是前端可傳入的任意 JSON，也不是 appointments.change_history_json。讀回會驗證完整連續版本、事件類型/轉換、前後鏈、最後快照與目前預約、建立/最後異動稽核一致性；不一致安全回 APPOINTMENT_HISTORY_INCONSISTENT，不截斷或捏造歷程。

此為本階段固定快照契約；未來增加欄位或格式版本需共同制定向後相容遷移，不直接改掉歷史 JSON。

## API

| Method / 路徑 | Request | 成功 |
| --- | --- | --- |
| GET /api/cases/{caseId:guid}/appointments?page=1&pageSize=20 | page 1..100000、pageSize 1..100 | 200 AppointmentDto[]，空資料 [] |
| POST /api/cases/{caseId:guid}/appointments | assessmentDate、assessmentTime、assessmentType、note? | 201 AppointmentDto |
| PUT /api/cases/{caseId:guid}/appointments/{appointmentId:guid} | 上述欄位 + expectedRevision（必填且>=1） | 200 AppointmentDto |
| POST /api/cases/{caseId:guid}/appointments/{appointmentId:guid}/cancel | expectedRevision（必填且>=1） | 200 AppointmentDto |

只提供上述 API；不提供 DELETE/PATCH 或單筆 GET。201 不產生指向不存在之單筆 GET 的 Location。所有 Request 拒絕未知欄位、client actor/time/status/revision/history。PUT 只接 expectedRevision，不接受直接指定新 revision。

AppointmentDto：appointmentId、caseId、四個業務欄位、status、revision、四個建立/更新稽核欄位、history。History 每項含 changeId、appointmentId、changeType、before、after、changedByUserId、changedAtUtc、revision。API 不公開 active_case_id，不回傳 User Entity。

查詢依 assessment_date DESC、assessment_time DESC、appointment_id DESC 分頁。每筆歷程依 revision ASC 全部保留，含取消資料；不以分頁清單推算 Dashboard 總數。大量歷程的獨立查詢/分頁可後續規劃，本批不靜默裁切。

錯誤：400 INVALID_INPUT；401 UNAUTHENTICATED；403 FORBIDDEN/CASE_ACCESS_NOT_INTEGRATED；404 CASE_NOT_FOUND/APPOINTMENT_NOT_FOUND；409 ACTIVE_APPOINTMENT_EXISTS/REVISION_CONFLICT/APPOINTMENT_NOT_SCHEDULED/REVISION_EXHAUSTED；500 APPOINTMENT_HISTORY_INCONSISTENT/INTERNAL_ERROR；503 SERVICE_UNAVAILABLE。模組錯誤含 traceId，框架 challenge/forbid 與全域 Cookie Origin/CSRF 沿用既有處理。

## 安全與交易

- 新 Policy：Permission:case.appointment.read / Permission:case.appointment.write。只註冊，未授予/seed 角色 Permission。
- 使用同一 ICaseTrackingAccessAuthorizer，新增獨立 Appointment Read/Write 方法與 operation；舊聯絡 Adapter 的預設新方法拒絕，不能繼承聯絡權限。
- 正式 DI 保持 DenyAllCaseTrackingAccessAuthorizer；CASE_MANAGER/MEDICAL_STAFF 資格仍需 Permission+Scope，ADMIN 未開放，PARENT/TEACHER 拒絕。可信 Scope 必須符合唯一已認證 actor、Case 與操作。
- IAppointmentStore.OpenAsync 先檢查乾淨 UoW，再開始交易並以 CaseId+OrganizationId FOR UPDATE 鎖住 Case。所有預約寫入都先取得此鎖，空個案的並行新增也會序列化。
- FindAsync 再以 CaseId+AppointmentId 鎖定預約；read Scope 不可傳入寫入 Store。無/不可見 Case 相同 404；他案 appointmentId 與不存在預約相同 404。
- Create 在鎖內查有效預約，另有 active_case_id UNIQUE 防止其他寫入者繞過服務。不是單純先查再新增。
- Update/Cancel 同時檢查 expectedRevision、SCHEDULED，EF UPDATE 包含原 Revision。每次明確 +1；版本用完回 409，不溢位。
- 預約與一筆對應歷程由同一 Scoped DbContext、同一交易 SaveChanges/Commit。任何失敗 Dispose 會 Rollback 並 detach 本交易擁有的預約/事件，不清空他人的 tracking。不得在此 SaveChanges 偷存其他模組異動。
- 特定 active-case 唯一鍵衝突回 ACTIVE_APPOINTMENT_EXISTS；Concurrency/歷程版本唯一鍵衝突回 REVISION_CONFLICT；不把其他 DB 例外猜成相同業務衝突。
- GET 在 RepeatableRead 交易內讀取預約與歷程，避免兩次查詢間出現版本不一致；不寫 Case 或任何業務資料。
- 既有 UC-06 權限、DenyAll、JWT/Cookie/CSRF、CaseStatus/History DenyAll 與 Task Development Gate 不變。測試 Fake 僅在 Harness。

## 驗收方式及界線

```powershell
dotnet build EarlyInterventionCare.Api/EarlyInterventionCare.Api.csproj -c Release --no-restore
dotnet restore tests/AppointmentHarness.csproj --source . -p:NuGetAudit=false
dotnet run --project tests/AppointmentHarness.csproj -c Release --no-restore
dotnet run --project tests/ContactRecordHarness.csproj -c Release --no-restore
```

AppointmentHarness 用合成 Store/交易及 Semaphore 測試服務協調、競爭新增、版本衝突、回滾；HTTP 使用獨立 loopback MVC Host 的身分/Permission/Scope 替身。EF Factory 阻擋 DB Open，只做 Metadata、Differ、真實 Store 查詢 SQL 翻譯。這不是 MySQL 引擎的行鎖/唯一性/交易驗收。

UC-06 Harness 只調整 Metadata 的基準投影，排除 UC-07 兩張新表/索引；原 20 表與 30 個基準差異及所有 UC-06 業務/HTTP/權限測試保留，不修改它的業務邏輯。獨立 Differ 另比對原 30 項完整內容，不只核對數量。

### 2026-11-27 驗證結果

- API Release Build / AppointmentHarness Build：0 警告、0 錯誤；AppointmentHarness 381 項通過。
- UC-06 ContactRecordHarness 328 項通過；只調整其 Metadata 基準投影，原驗證/HTTP/Permission/CSRF 測試保留。
- AuthenticationService 合成驗收 162、StaffSession 29、RBAC Policy 43、PermissionService 34、G4-B actual Program/TestServer 94 項均通過；QuestionnairePhase21 通過。
- MedicalTaskCaseReadScope：48 PASS、1 BLOCKED，退出碼 2；不宣稱整組或 MySQL 驗收通過。
- QuestionnairePhase22：仍於第 234 行 no pending schema/model changes 失敗；沒有修改原測試掩蓋問題。
- Offline Differ：Runtime 20→22 表、Snapshot 15 表、Migration 4 份，差異 30→38。原 30 操作、20 個既有 Entity Metadata、Snapshot、四份 Migration TargetModel/UpOperations 與 UC-06 基準 JSON 逐項一致。
- 新增 8 個頂層操作：CreateTable appointments / appointment_changes；CreateIndex IX_appointment_changes_changed_by_user_id / uq_appointment_changes_revision / ix_appointments_case_time / IX_appointments_created_by_user_id / IX_appointments_updated_by_user_id / uq_appointments_active_case。
- 建表操作另內含 21 欄（含 active_case_id 技術計算欄位）、2 PK、5 FK、7 CHECK；不把它們誤算成僅有八個資料庫物件。
- 完整 log、前後模型與 JSON 比對、patch、SHA-256 保存於 Repository 外 C:/Users/Sy/.codex/outputs/uc07-validation-20261127-101344/。

正式放行仍需院方確認候選單一有效預約規則、全組 Permission/Scope、共同 Migration/Schema/回填、隔離 MySQL 的 computed UNIQUE/FK/CHECK/行鎖/Commit-Rollback/並行驗收，以及同源 HTTPS/JWT/Cookie/CSRF 端到端測試。前端、Dashboard、通知、UC-08 與 FHIR 不在本批。
