# G5-A 地端 HTTPS 與 MySQL 驗收準備

盤點基準為 `codex/v53-medical-minimum-1109` 的 `b537c779837a3908c56851a63cde8b1e10bb454f`。開始時工作樹及暫存區乾淨，遠端追蹤分支與 GitHub 的實際分支 HEAD 均與本機一致。

**G5-B 狀態為 BLOCKED。** 需要核准隔離 MySQL、共同 Schema 和 HTTPS Host，並確認既有 Task GET 環境限制如何適用於隔離驗收。G5-A 使用原始碼、離線 EF 模型、Windows 本機設定與監聽清單。正式 HTTP／MySQL 驗收未執行。

## 一、目前設定與隔離候選

| 項目 | G5-A 所見 |
| --- | --- |
| 連線鍵與優先順序 | `Program.cs` 讀取 `ConnectionStrings:DefaultConnection`。預設組態由高到低為命令列、環境變數（例如 `ConnectionStrings__DefaultConnection`）、Development User Secrets、環境 JSON、`appsettings.json`。啟動 profile 也會為程序設定環境變數。 |
| 本次設定來源 | 已提交的兩份 JSON 均無 DB 或 JWT 設定，盤點程序也沒有這些環境變數。Development User Secrets 有連線與必要 JWT 鍵。以 MySqlConnector 只解析連線設定，所得目標為 TCP `127.0.0.1:3306/earlycare_dev`。未測試憑證、資料庫帳密或連線。 |
| Provider 與生命週期 | EF Core 8.0.13、Pomelo 8.0.3、MySqlConnector 2.3.5。Runtime 與離線 Factory 固定 `MySqlServerVersion(8.0.46)`，這是 SQL 轉譯設定。Runtime 設定 UTC，`ApplicationDbContext` 預設為 Scoped，供登入、CaseAccess、Permission 與 Task Store 共用。 |
| 啟動副作用 | 一般 Host 啟動沒有 AutoDetect、Migration 或自動 Seed。模型內 `AuthorizationSeed.HasData` 由 Identity Migration 建立五種角色。Staff 登入目前只查資料。明確的 `--create-dev-user`、資料庫 Harness 和部分既有 Development 業務端點會寫入，不屬於 G5-A。 |
| 07 既有環境 | `127.0.0.1:3306/earlycare_dev`。本機清單看到 `mysqld` 監聽 `[::]:3306`，未核對服務端 UUID、版本、資料或 IPv4 連線。 |
| 16 候選環境 | `127.0.0.1:33326/earlycare_v53_synthetic`，與 07 是不同的目標埠與庫名。盤點時沒有看到 33326 監聽。16 的 `b4afb6e` 地端文件規劃獨立 datadir／帳號，Level 1 為 loopback HTTP 健康檢查，Level 2 MySQL 及共同 Schema 仍待核准。 |
| 環境限制 | 整合版 Development 僅接受 loopback host 與資料庫名 `earlycare_dev`，未固定 DB 埠，因此仍須確認連到哪個實例。16 候選庫名會被此 guard 拒絕。整合版 Task GET 只接受 Development 的固定 CaseId。16 分支的 IsolatedTest 工具與設定 guard 未接入本整合分支，既有 IsolatedTest HTTP 健康檢查也無法驗收 Secure Cookie。 |

`--verify-db-read` 只允許 Development／loopback／`earlycare_dev`，只查 `roles`、`permissions`、`users`。即使成功也無法證實 Case／Task Schema。既有 `--create-dev-user` 只允許明確 Development 的 `127.0.0.1:3306/earlycare_dev`，只能建立其預定的單一虛構院所與帳號，不能建立 G5 所需資料或作用於 16 候選庫。

## 二、Runtime Model 與 Migration

離線 Factory 固定 Provider 版本並攔截所有 DB Open。EF CLI 列出四份 Migration，沒有查詢已套用狀態。最後一份 Migration 的 TargetModel 與 Snapshot 之間為 0 項關聯式差異。Snapshot 為 15 張表，現行模型為 19 張表。Snapshot 到現行模型的 EF 差異為 **26 項**，包含新增欄位 8 項、新表 4 項、新索引 13 項及現有表新增外鍵 1 項。新表內建的外鍵包含在各自建表操作中。

| 物件 | 已有與待補的 Schema |
| --- | --- |
| `cases` | Snapshot 已有個案基本欄位。現行模型另需 nullable `organization_id char(36)`（ASCII／`ascii_bin`）、必填 `national_id varchar(10)`、`address varchar(300)`、`revision int unsigned`。尚缺院所索引與 Restrict FK。Revision 是 EF 並行控制欄位。CaseAccess 查詢依 `organization_id`，未歸屬的舊列會被同院所查詢排除。 |
| `users` | 基本帳號、角色／院所 FK、`phone`、狀態與時間已在 Snapshot。現行模型另需 nullable `email`、`normalized_email`（兩者 `varchar(254)`）、`email_verified_at_utc`、`phone_verified_at_utc`（兩者 `datetime(6)`）。`normalized_email` 為 `utf8mb4_bin` 且索引非唯一。Staff 登入會讀取完整 User，欄位不存在即可能使登入回 503。 |
| `organizations`、`roles`、`permissions`、`role_permissions` | Snapshot 與現行模型無關聯式差異。院所 code 唯一，角色與權限關聯為複合主鍵，並有各自的 Restrict FK。角色種子沒有權限資料及指派，G3 測試須另有核准指派。 |
| `guardians` | 只存在現行模型。外鍵指向院所及可選 Parent User，含院所＋手機唯一索引、院所＋Parent User 查找索引。 |
| `case_guardians` | 只存在現行模型。Case＋Guardian 為複合主鍵，兩者皆為 Restrict FK。`active_case_id` 是儲存的計算欄位，搭配唯一索引限制同 Case 的 ACTIVE 主要照顧者。 |
| `parent_binding_invitations` | 只存在現行模型。對 Case＋Guardian 複合 FK，並依賴發行／消耗使用者。Code hash 唯一，目標 Email 正規化值採 `utf8mb4_bin`。 |
| `case_status_histories` | 只存在現行模型。Case 與可選操作者有 Restrict FK，另有 Case＋時間＋HistoryId 及操作者索引。這是共用模型增量的一部分，本期 DenyAll 阻擋正式操作。 |
| `questionnaires`、`questionnaire_versions`、`case_questionnaires` | 已在 Snapshot，離線比對無差異。Task 查詢先檢查 Case，再以指定 CaseId 聯結問卷及版本。版本與 Task 角色由複合 FK 對應。 |
| `questionnaire_responses` | 已在 Snapshot，離線比對無差異。現行 Task／Completion 讀取不查 Response、Draft、Grant 或答案。 |

Migration 順序為 `20261005152359_InitialSharedCore` → `20261005180101_AddAuditLogs` → `20261005184434_AddSubmissionReceiptWindow` → `20261006074424_IntegrateIdentityAndAuthorization`。來源包括 [Runtime DbContext](../../EarlyInterventionCare.Api/Data/ApplicationDbContext.cs)、[院所與 Guardian Mapping](../../EarlyInterventionCare.Api/Data/GuardianModelConfiguration.cs)、[Identity Mapping](../../EarlyInterventionCare.Api/Data/IdentityModelConfiguration.cs) 和 [Model Snapshot](../../EarlyInterventionCare.Api/Data/Migrations/ApplicationDbContextModelSnapshot.cs)。

**Schema 風險**

- EF 差異未顯示刪表、刪欄或改欄，但這不代表可安全套用。舊 Case 的院所歸屬、必填欄位及 Revision 起始值須由 11 核定。以空字串或預設值填補會影響資料語意。
- 若目標庫已透過 SQL 草案或其他分支建立部分物件，可能發生表、欄位、索引或角色主鍵重複。Identity Migration 亦會為 `teacher_grants.issued_by_user_id` 增加 FK，舊非空引用需檢查孤兒資料。
- 共同 Migration 應核對版本、charset／collation、計算欄位、唯一鍵、外鍵、舊資料回填及還原。既有 SQL 草案不能與 EF Migration 分頭套用。實際 Schema 及 `__EFMigrationsHistory` 本次未讀取。

## 三、共同 Kestrel HTTPS 與前端

- 現有 Kestrel `https` profile 使用 Development，綁定 `https://localhost:7127` 與 `http://localhost:5177`。IIS Express 為另一個 profile。版本庫沒有自訂 Kestrel 憑證檔／端點設定。Windows 憑證庫可見一張有效且受信任、具有私鑰的 ASP.NET Core 開發憑證。盤點時沒有 7127／5177 的監聽，尚未確認實際憑證選用或 TLS 握手。
- Development 的 TrustedOrigins 為 `https://localhost:7127`。換成 IP、埠或其他 hostname 會改變 Origin。Cookie `__Host-earlycare-staff` 為 Secure、HttpOnly、SameSite=Strict、Path=/ 且無 Domain。Cookie 寫入需要可信 Origin 與 `X-EarlyCare-CSRF`。有效 Bearer Header 沿用原有優先順序。
- 此整合版的 Staff Session 是否啟用取決於有效的 HTTPS TrustedOrigins，沒有依 IsolatedTest 名稱直接關閉。目前沒有 `appsettings.IsolatedTest.json`，基礎 JSON 也無 TrustedOrigins，因此在沒有外部設定的情況下 Session 會停用。16 分支 Level 1 明確使用空 TrustedOrigins。即使另行啟用同源 HTTPS Cookie，整合版 IsolatedTest 的 Task GET 仍會被原 Gate 拒絕。
- Kestrel 可同源提供 `wwwroot` 與 `/api`，預設 API Base URL 為空字串。Medical Client 只接受同源且使用 `credentials: "same-origin"`。整合版沒有配置跨來源 CORS，這個驗收也不需要。獨立 Node 靜態站沒有 API proxy，API 請求會回 `503 API_NOT_CONNECTED`。
- 原始 `wwwroot` 預設 `caseSource: "demo"`。未標明來源的直接入口可能進入 Demo。G5-B 應從 `/staff-login.html?source=api` 開始，或使用配置為 API 模式的同源靜態包。API 模式會保留在既有導覽中，API 失敗會顯示錯誤。

| 證據類型 | 狀態 |
| --- | --- |
| TestServer 與離線 ADO | 既有 G4-B 94 項已驗證登入、Cookie、CSRF、Case／Task 授權及錯誤映射。G5-A 沿用該離線證據。 |
| 真實 Kestrel HTTPS | 未執行。待驗證 PID 與監聽、實際憑證與瀏覽器信任、TLS 握手、Cookie 跨頁、同源前端與 API。 |
| 真實 MySQL | BLOCKED。待核准實例、Schema、資料、帳號及可在隔離環境使用的 Task GET 條件。 |

## 四、最小合成資料清單

帳號密碼由經核准的操作者在本機交付，只存合成帳號的 BCrypt hash。下表的資料尚未建立。Fixture GUID 可採固定合成值，無真實姓名、身分證、地址、電話或問卷內容。

| 資料 | 表、必填或本期應明確設定的欄位 | 依賴與用途 | 安全建立方式現況 |
| --- | --- | --- | --- |
| ACTIVE 院所 A／B | `organizations` 的 `organization_id`、唯一 `code`、`name`、`status`、`created_at_utc`、`updated_at_utc` | 建立同院所與跨院所隔離。可另設停用院所 C。 | 既有工具只支援舊庫單一虛構院所。隔離 fixture 待核准。 |
| 角色、權限與關聯 | `roles(role_id,name)`、`permissions(permission_id,name)`、`role_permissions(role_id,permission_id)` | FK 連回 Role／Permission。正向 CASE_MANAGER 需要 `questionnaire.task.read`。缺權限須用核准的資料版本，因權限依 RoleId 共用。 | 既有 Migration 只宣告角色種子，權限及指派待 16 核定。 |
| 醫療與負向帳號 | `users` 的 `user_id`、`organization_id`、`role_id`、唯一 `username`、`password_hash`、`status`、建立及更新 UTC。Email／Phone 及其驗證時間可留 null。 | A 的 CASE_MANAGER 與 MEDICAL_STAFF。B 的 CASE_MANAGER 用於跨院所 Scope。另備停用 User 與 ACTIVE User／停用院所。ADMIN、PARENT、TEACHER 僅在需驗證 Bearer 角色拒絕時加入。 | 既有建帳工具有舊庫限制，完整隔離帳號方案待核准。 |
| 同院所／跨院所／不存在 Case | `cases` 的 `case_id`、`organization_id`、唯一 `case_code`、`child_name`、`birth_date`、`sex`、`national_id`、`address`、`case_status`、`revision`、建立及更新 UTC | A／B 各有虛構 Case，另留一個無資料的 GUID。現行 Task Gate 只准 `CoreDevelopmentSeed.CaseId`（`10000000-0000-4000-8000-000000000001`）。在核准可用此 Gate 的方案中，固定 Case 需明確歸屬 A。 | 舊 `CoreDevelopmentSeed` 未設定院所，不能直接作為 G5 正向 fixture。Case 寫入 API 未開放。 |
| 問卷及版本 | `questionnaires` 的 `questionnaire_id`、唯一 `questionnaire_code`、`title`、建立 UTC。 `questionnaire_versions` 的 `questionnaire_version_id`、`questionnaire_id`、`respondent_role`、`version_number`、`version_status`、`definition_snapshot`、建立 UTC。展示用版本標為 PUBLISHED，填發布時間。 | 至少一個問卷及版本，Task 引用相同問卷與角色。定義 JSON 用無醫療個資的虛構內容。 | 待 16 核准匯入方式及版本資料。 |
| Task 與完成統計 | `case_questionnaires` 的 `task_id`、`case_id`、`questionnaire_id`、`questionnaire_version_id`、`respondent_role`、`assignment_round`、`is_required`、`task_status`、建立及更新 UTC。SUBMITTED 設定 `submitted_at_utc`。 | 同一 Case 的三筆必要任務，分別 PENDING、IN_PROGRESS、SUBMITTED。可用不同輪次或問卷避免 `uq_tasks_assignment` 衝突。預期總數 3、必要 3、提交／待填／進行各 1，`allRequiredSubmitted=false`。目前是跨輪次統計，無有效輪次或封存推論。 | 待 16 核准 fixture，勿用 POST Assign 建立本次資料。Task GET 不需 Response、Guardian 或 History 資料列。 |

## 五、G5-B 執行檢查表

| 步驟 | 預期結果 | 失敗時核對與安全邊界 |
| --- | --- | --- |
| 1. 核准隔離實例 | 確認 loopback、獨立 datadir、實際版本、實例 UUID、port、庫名及最小權限帳號。 | 對照 PID 與核准資料。目標不符即停止，保留舊 3306 實例。 |
| 2. 核准 Schema／Migration | 由主責在專用還原環境先比對 `INFORMATION_SCHEMA`、Migration 歷程、26 項差異及回填方案。 | 查核重複 DDL、孤兒、型別、collation、索引、FK 與還原方案。未核准即停止。 |
| 3. 提供私人設定 | 受控程序使用已核准的 DB 設定與 JWT、精確 HTTPS TrustedOrigin。查詢用 DB 帳號以 SELECT 為限。 | 核對設定優先順序與有效目標。密碼、JWT、Cookie 與 CSRF 不記入 Git、輸出或驗收紀錄。 |
| 4. 啟動共同 HTTPS Host | 核對 PID、loopback 綁定與 TLS 憑證，使用同一 Origin 開啟 `/staff-login.html?source=api`。 | 查端口、憑證名稱與信任、環境 profile。不得跳過 TLS 驗證、開放跨來源 CORS 或改名繞過 Gate。 |
| 5. 驗證登入、Cookie、CSRF | Staff 登入與 `/api/auth/me` 回 200。CSRF GET 回 200。可信 Origin 但 CSRF 缺失／錯誤的登出回 403，有效登出回 204，之後 Cookie 請求回 401。 | 401 查虛構帳號、院所與角色。403 查 Origin／CSRF。503 查 TrustedOrigins、資料庫與 Schema。429 保留限流並等待。保持 Secure、SameSite 與 JWT 驗證。 |
| 6. 驗證 Case GET | 授權同院所列表 200 陣列、無資料 200 []、詳細 200。超界分頁回 400 `INVALID_PAGE`。 | 查目前 DB 角色、Case 所屬院所、分頁及完整 Case DTO 欄位。前端失敗應顯示錯誤。 |
| 7. 驗證 Task／Completion GET | 僅在核准且通過既有環境、角色、Permission、Scope 的情境期待 200，對照第 4 節計數。 | 先辨認原環境／Case Gate 的 403 `CASE_ACCESS_NOT_INTEGRATED`，再查角色、Permission 和版本關聯。維持 MEDICAL_STAFF 原有 Task 拒絕。 |
| 8. 驗證同院所／跨院所 | 跨院所或不存在的 Case 詳細回 404 `CASE_NOT_FOUND`，列表不可洩漏跨院資料。Task Scope 負向須先通過前置 Gate，例如 B 的 CASE_MANAGER 查 A 的固定 Case，才會回 404。 | 隨機 CaseId 可能先被 Task 固定 Case Gate 以 403 拒絕。以 HTTP 狀態及錯誤碼區分 Gate、路由 404 與 Scope 404。 |
| 9. 驗證停用帳號／院所 | 新 Staff 登入回 401 `LOGIN_FAILED`。以核准的合成有效憑證測 CaseAccess 時回 401 `UNAUTHENTICATED`。 | `/api/auth/me` 目前會重查 User 狀態與角色，沒有重查院所狀態。院所停用驗證以登入及 Case／Task 路徑為準。 |
| 10. 驗證缺 Task Permission | 通過角色與環境 Gate 的合成帳號缺權限時回 403 `FORBIDDEN`。 | 使用 16 核定的負向 fixture，勿調整舊庫權限。權限查詢故障應與缺權限區分，前者由安全邊界回 503。 |
| 11. 驗證 POST Assign 原 Gate | 用 MEDICAL_STAFF、合成格式有效的請求、可信 Origin 與有效 CSRF，預期原角色 Gate 回 403。 | 缺 CSRF 的 403 無法證明角色拒絕。不向 CASE_MANAGER 的可寫正向路徑送出指派請求。 |
| 12. 核對路由白名單 | 只驗收指定的 Case 列表／詳細與 Task／Completion GET，檢查 Case 基本資料寫入、Guardian、家長與 Consent 路由未開放。CaseStatus／History 保留 DenyAll。 | 依實際端點表／隔離 Host 驗證。完整紀錄標記 PASS／FAIL／BLOCKED，清除測試憑證資料後再分享。 |

## 六、需核定與下一步

- **16** 核定專用實例版本、UUID、資料目錄、綁定、最小權限及還原方式，提供共同 Schema／Migration 固定交付與預期歷程，確認合成角色權限、問卷與 Task 資料。共同確認如何讓 Task GET 可在核准隔離 Host 驗收，同時保留 GET 與 POST Assign、角色、Permission、Scope 的界線。
- **11** 核對 Case 所屬院所、舊 Case NULL 及 Revision／必填欄位回填策略。共同驗收同院列表／詳細、跨院／不存在相同 404、空列表、停用帳號／院所 401，及 ADMIN／PARENT／TEACHER 403。確認正向固定 Task Case 屬於 A。
- **07** 在環境核准前保留 G4 結果與安全限制。下一步由三方先固定「共同 Schema 交付 SHA、隔離實例識別、Task GET 驗收環境契約」，再安排僅讀 Schema 的 G5-B preflight。
