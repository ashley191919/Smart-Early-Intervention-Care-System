# 評估人員分配：第一階段離線核心

驗證日期：2026-11-28（Asia/Taipei）。基準分支 `feature/medical-backend`，HEAD `224958acb20886815f8481c0c3a3e1ea62cd108c`。本文件記錄候選契約，不代表全組或院方已核定正式業務、資料庫與 API。

## 範圍與架構

新增可編譯的獨立 DTO、Domain records、Service 與 ports；沒有正式 EF Entity、DbSet、Controller 或 Host 註冊。沒有修改正式 Authentication、Permission、Case Scope、DenyAll、前端或共用 Entity。

```mermaid
flowchart TD
  Caller[未來應用層；本階段僅 Harness] --> Service[IAssignmentService / AssignmentService]
  Service --> Permission[既有 IPermissionService]
  Service --> Access[IAssignmentAccessAuthorizer]
  Service --> Personnel[IAssignmentPersonnelDirectory]
  Service --> Store[IAssignmentStore]
  Store --> Coordinator[IAssignmentTransactionCoordinator]
  Coordinator --> Transaction[IAssignmentTransaction]
  Harness[AssignmentHarness] --> Fakes[測試專用授權、人員、Permission、Memory Store]
  Fakes -. 不註冊正式 Host .-> Service
```

| 檔案 | 責任 |
|---|---|
| `EarlyInterventionCare.Api/DTOs/Assignments/AssignmentContracts.cs` | 整份集合輸入、目前分配與歷程、候選人輸出；拒絕未宣告 JSON 欄位 |
| `EarlyInterventionCare.Api/Services/Assignments/AssignmentModels.cs` | 非 EF 不可變領域 records、可信身分與資格、可調人數規則、候選 Permission、具代碼例外 |
| `EarlyInterventionCare.Api/Services/Assignments/IAssignmentService.cs` | 查詢、候選人、Replace/Add/Revoke、有效分配判斷 |
| `EarlyInterventionCare.Api/Services/Assignments/IAssignmentAccessAuthorizer.cs` | 可信目前身分與個案院所 adapter、專業資格 directory ports |
| `EarlyInterventionCare.Api/Services/Assignments/IAssignmentStore.cs` | 同一 provider 的讀取、交易協調與整批 Stage/Commit/Dispose rollback |
| `EarlyInterventionCare.Api/Services/Assignments/AssignmentService.cs` | 驗證、授權、差異計算、稽核、Revision、交易協調 |
| `tests/AssignmentHarness.csproj` | .NET 8 獨立執行專案，明確列出測試來源 |
| `tests/AssignmentHarness.cs` | 業務、安全、交易、模型不變性離線測試 |
| `tests/AssignmentHarnessFakes.cs` | 合成人員與個案、可注入失敗的記憶體交易與授權替身；只編入 Harness |
| `docs/assignment-core-phase1.md` | 本技術與驗收說明 |

## Domain 與資料契約

`AssignmentSnapshot` 包含 CaseId、OrganizationId、整份清單 Revision、所有分配區間 History。`AssignmentRecord` 包含 AssignmentId、CaseId、OrganizationId、EvaluatorUserId、AssignedByUserId、AssignedAtUtc、AssignedRevision，以及 nullable RevokedByUserId、RevokedAtUtc、RevokedRevision。以解除時間為 null 判定有效；重新分配建立新的區間 UUID，保留舊區間。沒有改動正式共用模型，也沒有宣告資料表。

輸入僅接受 evaluatorUserIds 及 expectedRevision。操作人員、院所、角色、資格與稽核值來自可信伺服器 ports；輸出目前有效清單及歷程。UUID 不可為空，集合不可包含重複 ID。回傳歷程與目前分配為唯讀集合。UTC 來自 TimeProvider，精度為微秒，不接受時鐘倒退。

候選人輸出包含 UserId、DisplayName、ProfessionalType、Specialty。專業資料及資格來源尚待共同確認，不能由姓名、前端欄位或新造 DOCTOR/THERAPIST 正式角色推導。候選人查詢先依同院所、啟用帳號/院所、MEDICAL_STAFF、合格及完整專業資料過濾，再搜尋、排序及分頁；page 1..100000、pageSize 1..100。不是正式 API Request/Response 承諾。

## 候選 Revision 與重送語意

| 情境 | 本階段行為；均待核定 |
|---|---|
| 已存在個案尚無分配 | Revision 0、空集合及空歷程；不存在個案不建立空狀態 |
| 首次實際分配 | Revision 1 |
| 每次實際集合變更 | 整份集合 Revision +1，不因同批多個異動多加版本 |
| 未修改的人員 | 保留原 AssignmentId、建立人員、時間與版本 |
| 解除／重新分配 | 舊區間填入解除稽核；重新分配建立新 ID |
| 空集合／全部解除 | 預設允許；已有有效分配時變更一次版本 |
| 正確 Revision 且集合未變 | 重新驗證身分、Permission、所有保留人員資格後回傳原資料；不 Stage/Commit、不改版、不新增歷程 |
| 舊 Revision，即使集合與目前相同 | 409 REVISION_CONFLICT；不視為冪等重送成功 |
| 重複 Add 有效人員 | 409 ALREADY_ASSIGNED |
| 再次 Revoke 已解除區間 | 409 ASSIGNMENT_NOT_ACTIVE |
| uint Revision 上限 | 實際變更拒絕 409 REVISION_EXHAUSTED；合法 no-op 仍允許 |

預設允許零人及多人、不設定人數上限；AssignmentRules 可替換最少/最多人數，不將未決限制寫入資料庫。保留已停用／失格人員的 no-op 會被拒絕，但仍可移除其分配。是否需要特殊處置或提示，待院方確認。沒有新增 idempotency key 或重送 receipt。

## 安全與 Case Scope 邊界

讀取清單及候選人要求可信 CASE_MANAGER + `case.assignment.read`；寫入要求可信 CASE_MANAGER、ManagerQualified 及 `case.assignment.manage`。以上 Permission 僅為本模組常數，未註冊 Policy、未授予角色。讀取 Permission 不可代替管理 Permission；醫療評估人員、家長、教師及 ADMIN 不可透過角色名稱自行取得分配管理權。

沿用現有 IPermissionService；新的 Access port 是既有 CaseAccessService 目前身分/院所檢查的未來 adapter 邊界，不是另一套正式登入或授權系統。服務只從已驗證 principal 取得唯一 userId，再由可信 port 載入目前帳號、院所、角色及資格；不採信角色/院所 claims 或 JSON。停用帳號/院所拒絕；不存在與其他院所個案皆為相同 404。資料來源失敗為明確例外，不放行或假裝空清單成功。

`HasActiveAssignmentAsync` 僅驗證目前啟用同院所 MEDICAL_STAFF 的有效區間及可信資格。解除後為 false。它不授予個案讀取權、不取代操作 Permission，也未接入正式 CaseAccessService、問卷、Excel 或 Dashboard。未來所有正式讀取仍須組合相應 Permission、院所、帳號狀態與統一 Case Scope。醫療評估人員是否可查看其他負責人員，仍未核定；本階段清單查詢保守限個管師。

主要錯誤：400 INVALID_INPUT / DUPLICATE_EVALUATOR / INVALID_EVALUATOR / ASSIGNMENT_LIMIT；401 UNAUTHENTICATED；403 FORBIDDEN；404 CASE_NOT_FOUND / ASSIGNMENT_NOT_FOUND；409 REVISION_CONFLICT / ALREADY_ASSIGNED / ASSIGNMENT_NOT_ACTIVE / REVISION_EXHAUSTED；503 AUTHORIZATION_UNAVAILABLE / DIRECTORY_UNAVAILABLE / STORE_UNAVAILABLE / SAVE_UNAVAILABLE / ASSIGNMENT_STATE_INVALID / CLOCK_REGRESSION。這些是服務錯誤與建議狀態，尚無 Controller HTTP 映射。

## 交易與並行流程

1. 驗證輸入、目前登入者、管理 Permission 及同院所個案。
2. 由同一 Store 開啟個案範圍交易；首次分配也必須序列化。
3. 取得鎖後重新授權、讀取及驗證狀態，核對 expectedRevision。
4. 算出完整目標集合；全部驗證人員資格及人數，再比對 no-op。
5. 建立完整新歷程及 Revision，Stage；再次檢查授權與目標資格。
6. Commit 成功後才回傳；未成功 Commit 的 Dispose 必須回復所有 staged 異動。

Memory Store 以每個案 SemaphoreSlim 序列化、私有 Stage 複本、Commit 原子替換模擬交易；兩位個管師真正重疊執行時後者等待後收到版本衝突。可模擬開啟、讀取、部分 Stage、解除及 Commit 前失敗與取消；資料、歷程、Revision 一併回復。

這不是 MySQL 隔離、鎖定、唯一限制、死鎖、程序當機或網路中斷驗收。尤其沒有模擬資料庫已提交但回覆遺失的未知結果；正式方案必須處理重查、重送與使用者提示。未來資格/授權 adapter 必須與 Store 交易協調新鮮讀取及必要鎖定，單靠目前多次呼叫無法消除真實資料庫 TOCTOU。

## 2026-11-28 驗證

命令以 Repository 根目錄執行，均不連 MySQL：

```text
dotnet build EarlyInterventionCare.Api/EarlyInterventionCare.Api.csproj -c Release --no-restore
dotnet build tests/AssignmentHarness.csproj -c Release --no-restore
dotnet run --project tests/AssignmentHarness.csproj -c Release --no-build --no-restore
```

API 與 Harness Release Build：0 警告、0 錯誤。AssignmentHarness：34/34 情境、167 項檢查，全部通過。

涵蓋新增/查詢/替換/保留/解除/重新分配/全部解除、候選搜尋分頁、重複與非法輸入、JSON 稽核欄位拒絕、角色及院所偽造、停用與不合格人員、讀寫 Permission 分離、來源故障拒絕、相同個案並行與版本衝突、不同個案隔離、完整歷程、部分失敗及回滾、Stage 後資格/權限撤回、取消後鎖釋放、時鐘倒退及版本上限。失敗解除亦驗證有效資格與歷程未被改動。

| 既有 Harness | 結果 |
|---|---|
| ContactRecordHarness | 328 通過，exit 0 |
| AppointmentHarness | 381 通過，exit 0 |
| FollowUpTaskHarness | 449 通過，exit 0 |
| CaseStatusWorkflowServiceHarness | 66 通過，exit 0 |
| PermissionServiceOfflineHarness | 34 通過，exit 0 |
| RbacPolicyHarness | 43 通過，exit 0 |
| StaffAuthenticationAcceptanceHarness | 162 通過，exit 0 |
| StaffSessionHarness | 29 通過，exit 0 |
| G4BProgramHostHarness | 94 通過，exit 0；實際 Program/TestServer 搭配離線 ADO |
| MedicalTaskCaseReadScopeHarness | 48 項離線檢查通過；原程式第 184 行刻意 return 2，保留真實 HTTP/MySQL/共同 Schema 尚未驗收狀態，不列為 exit 0 |
| QuestionnairePhase22Harness | 保留既有失敗：第 234 行 no pending schema/model changes；未修改或略過檢查 |

新 Harness 的離線 EF Differ 確認 Runtime 23 表、Snapshot 15 表、Migration 4 份、43 項既有頂層差異，AssignmentRecord 未成為 EF Entity，連線維持 Closed；新增 Schema 差異 0。另確認未註冊管理 Policy，測試 Store 未編入 API assembly。以上不等於 MySQL 正式驗收。

## 尚待核定與後續階段

老師/院方：每案醫師及治療師人數限制、專業資格定義、失格既有人員處理、評估人員對其他負責人員的可見性、解除/重新分配歷程保留政策、空集合及 no-op/重送語意。

07 可先依核定結果擴充離線契約與測試。11 號須確認 Case API 統一存取入口、可信目前身分及 Permission 契約；16 號須共同確認專業資料來源、case/院所/使用者一致性、表與欄位、FK/唯一限制/索引、Revision 與 Migration 順序。第一階段新增個案共同整合範圍不擴大。

正式實作順序：核定業務與角色矩陣 → 共同模型與 Schema → EF Store 與真實交易 → 統一 CaseScope adapter/Permission 評審 → Controller/DTO 錯誤映射 → 前端正式 Adapter → 隔離 MySQL 及 HTTP/瀏覽器驗收。未核定前維持現有 Gate。

EF Store 必須使用乾淨 Unit of Work，不保存其他模組 tracked 異動；統一 Case→分配集合鎖定順序，確保首次分配鎖定；以同院所 FK/有效分配唯一限制及整份集合 Revision 支援並行，集合與所有區間在同筆交易提交。實際計算欄位、複合 FK、鎖型、隔離層級與死鎖重試需由共同 Schema 決定，尚未實作。不更新 Case.updatedAt、Case Status、Workflow、預約或問卷。

正式 MySQL 至少驗收同案雙寫、首次並行新增、重複有效人員、全批回滾、跨院所限制、鎖內資格撤回、解除後立即讀取拒絕、死鎖/取消/提交回覆遺失。正式 Host 的替身禁用與 Gate、Permission、CSRF、Cookie/Bearer 必須另外做端到端驗收。
