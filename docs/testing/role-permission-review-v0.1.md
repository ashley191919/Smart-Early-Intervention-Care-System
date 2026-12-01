# 早療智慧動態照護系統三端角色權限與測試帳號確認文件

**v0.1 草稿｜待三方確認**

本文件供 07 醫療端、11 家長與教師端、16 共用後端查核程式、核對角色與規劃合成驗收。政策初稿沿用本次任務提供的確認表。各端最新開發分支須由負責人另附固定 SHA 比對。

本次查核分支為 `codex/16-three-way-integration`，實際 HEAD 為 `4be8ebc92c43ff38760d65dbe0025d4209c737c7`。開始時只有這份未追蹤草稿。本次只查核整合候選版本。07／11 最新開發分支及目前共同 Staging 部署內容須分別核對。

**狀態定義**：已實作表示有明確程式依據。部分實作表示流程只覆蓋部分範圍或尚待完整驗證。未實作限於已查核範圍。待確認表示證據不足或尚待決定。待院方確認用於醫療實務、病歷範圍與個資授權。前端顯示與控制只供介面核對，權限判斷須引用實際後端守衛。

程式路徑預設相對於 `EarlyInterventionCare.Api/`，行號以固定 SHA 為準。各負責人請在「確認結果」留下結論與證據。

## 角色與登入方式

| 角色或測試身分 | 預計登入方式 | 主要用途 | 狀態及程式依據 |
| --- | --- | --- | --- |
| 個管師 CASE_MANAGER | 醫療帳密、院所代碼、Cookie Session | 建案、查詢、Guardian 等 | 已實作。S、C。07／11 專屬帳號已建。 |
| 醫師／治療師 | 醫療端登入 | 授權個案及評估相關操作 | 部分實作。S 接受 MEDICAL_STAFF，醫師與治療師的角色映射及評估權限待確認。 |
| 家長 | Email OTP → Bearer → 個案綁定 | 同意、問卷及授權範圍資料 | 部分實作。P 有獨立流程，正式寄送及部署狀態待確認。 |
| 教師 | 授權連結／Token → Session | 指定教師問卷 | 部分實作。T 僅確認 Development。正式發行、驗證與撤銷待確認。 |
| 跨院醫療人員 | 另一合成院所的醫療帳號 | 跨院隔離測試 | 待確認。共同 Staging 新測試身分仍屬規劃。 |
| 未登入訪客 | 無 | 負向授權驗收 | 已實作。S、C、P 的受保護路由可供驗證，見 TC-02。 |

## 預期權限初稿與程式對照

「允許／禁止／限定」是待審查的規劃。醫療資料開放範圍、代理簽署、代填及教師結果例外須經院方確認。「未實作」只涵蓋表中所列的已查核範圍。

| 功能 | 個管師 | 醫師／治療師 | 家長 | 教師 | 程式實際狀況 | 實作狀態 | 依據 |
| --- | --- | --- | --- | --- | --- | --- | --- |
| 醫療端登入 | 允許 | 待確認 | 禁止 | 禁止 | Staff Session 允許 CASE_MANAGER、MEDICAL_STAFF，醫師／治療師如何映射待確認。 | 已實作 | S |
| 新增個案 | 允許 | 待確認 | 禁止 | 禁止 | POST /api/cases 只允許 CASE_MANAGER。 | 已實作 | C |
| 查看個案基本資料 | 限定院所及權限 | 限定授權範圍 | 限定本人綁定個案 | 禁止 | 醫療可讀同院個案。家長使用獨立 API，須符合綁定及 Consent。 | 已實作 | C、P |
| 修改個案基本資料 | 待確認 | 待確認 | 待確認 | 禁止 | 共用 CasesController 只提供清單、詳情、建立與 Guardian 目錄。另有個案狀態 PATCH。 | 未實作 | C、Q |
| 刪除個案 | 待確認 | 待確認 | 禁止 | 禁止 | 共用 CasesController 未提供刪除。 | 未實作 | C |
| 建立或管理家長資料 | 待確認 | 待確認 | 待確認 | 禁止 | 建案可建立或選用 Guardian，獨立的全面管理權限尚未確認。 | 部分實作 | C |
| 建立個案與家長關聯 | 待確認 | 待確認 | 依綁定流程 | 禁止 | 建案關聯 Guardian，家長本人存取另經邀請綁定。 | 已實作 | C、P |
| 發送或管理問卷 | 待確認 | 待確認 | 禁止 | 禁止 | 醫療 Task 指派只開放 Development 固定測試 Case。 | 部分實作 | Q |
| 填寫家長問卷 | 禁止，除非明確設計代填功能 | 禁止，除非明確設計代填功能 | 限定授權 | 禁止 | 家長有指定 PARENT Task 的草稿、提交及回執。代填尚未確認。 | 已實作 | P |
| 填寫教師問卷 | 禁止，除非明確設計代填功能 | 禁止，除非明確設計代填功能 | 禁止 | 限定指定授權 | 可查到 Development 教師流程，共同環境的正式操作尚未確認。 | 部分實作 | T |
| 查看問卷結果 | 限定權限 | 限定權限 | 待確認 | 原則禁止，例外待院方確認 | 同院醫療結果 API 與家長自己的回執已有程式。更廣的讀取範圍待院方確認。 | 部分實作 | P |
| 填寫知情同意書 | 禁止，除非明確設計代理流程 | 禁止，除非明確設計代理流程 | 限定合法授權 | 禁止 | 家長 Consent 有資格及版本檢查。代理簽署待院方確認。 | 已實作 | P |
| 產生教師授權連結 | 待確認 | 待確認 | 待確認 | 禁止 | Development 有授權建立入口，正式發行者待確認。 | 部分實作 | T |
| 撤銷教師授權 | 待確認 | 待確認 | 待確認 | 禁止 | Development 有撤銷入口，正式角色及撤銷後失效待確認。 | 部分實作 | T |
| 查看其他院所個案 | 禁止 | 禁止 | 禁止 | 禁止 | 已查核的醫療讀取與家長綁定查詢具有 OrganizationId 過濾。教師正式流程尚未確認。 | 部分實作 | C、P、T |
| 查看其他家長綁定的個案 | 限定職務權限 | 限定職務權限 | 禁止 | 禁止 | 家長查詢限制本人有效綁定。醫療依院所，個案指派是否必要待院方確認。 | 部分實作 | C、P |
| 使用管理員功能 | 待確認 | 待確認 | 禁止 | 禁止 | 權限服務依有效使用者與資料庫授權查詢，完整管理功能清單尚未確認。 | 待確認 | R |

### 程式依據索引

- **S 醫療身分** `Controllers/StaffSessionController.cs:19,34,42,52,76,91`、`Services/Authentication/StaffSessionAuthorization.cs:12`、`Services/Authentication/AuthenticationService.cs:32,63,74`。
- **C 個案與 Guardian** `Controllers/CasesController.cs:23–34`、`Services/Cases/CaseAccessService.cs:17–26`、`Services/Cases/CaseGuardianService.cs:38,55`。
- **P 家長身分、綁定、同意與問卷** `Controllers/ParentEmailAuthenticationController.cs:22–35`、`Controllers/ParentMvpController.cs:44–130`、`ParentModule/ConsentService.cs:44–67,152–160`、`ParentModule/ParentTaskWorkflow.cs:35–52,179–217`。
- **T 教師** `Controllers/DevelopmentTeacherWorkspaceController.cs:41–122`、`Program.cs:67–70`。
- **Q 任務與狀態** `Controllers/QuestionnairesController.cs:40–68`、`Controllers/CaseStatusController.cs:39`。
- **R 共用 RBAC** `Data/AuthorizationSeed.cs:12`、`Data/IdentityModelConfiguration.cs:89–95`、`Services/Authorization/PermissionAuthorizationHandler.cs:27–31`、`Services/Authorization/PermissionService.cs:23–59`、`Program.cs:180–181`。

## 07 醫療端

| 審查項目 | 規劃權限 | 程式實際狀況 | 狀態 | 程式依據 | 建議修正 | 負責人 | 確認結果 |
| --- | --- | --- | --- | --- | --- | --- | --- |
| 登入、Session 與登出 | 見預期權限初稿與測試身分規劃 | Staff Session 使用院所代碼、帳密、HTTPS 與可信 Origin。角色白名單為 CASE_MANAGER、MEDICAL_STAFF。Cookie 登出移除瀏覽器 Cookie。 | 已實作 | `Controllers/StaffSessionController.cs:19,34,42,52,91`、`Services/Authentication/StaffSessionAuthorization.cs:12` | 驗收兩角色各自的入口、401／403 與登出。 | 07、16 | 待確認 |
| Case 列表、詳情、建案與 Guardian | 見預期權限初稿與測試身分規劃 | 醫療讀取依 ACTIVE 帳號、ACTIVE 院所、醫療角色及同院所範圍。建案與 Guardian 目錄只允許 CASE_MANAGER。 | 已實作 | `Controllers/CasesController.cs:26,28,30,33`、`Services/Cases/CaseAccessService.cs:17,26`、`Services/Cases/CaseGuardianService.cs:38,55` | 分別驗收同院、跨院、MEDICAL_STAFF 建案拒絕及 Guardian 選取。 | 07、16 | 待確認 |
| Dashboard、表單任務與家長結果入口 | 見預期權限初稿與測試身分規劃 | API 模式的正式統計與提醒顯示未提供。舊醫療 Task 清單、完成度和指派受 Development 固定合成 Case 限制。家長結果讀取 API 已有，醫療前端操作入口尚未確認。 | 部分實作 | `wwwroot/js/staff-dashboard.js:24`、`Controllers/QuestionnairesController.cs:40,49,58,68`、`Controllers/ParentMvpController.cs:116` | 確認本輪是否包含 Dashboard、正式指派與醫療結果 UI。 | 07、16 | 待確認 |

## 11 家長端與教師端

| 審查項目 | 規劃權限 | 程式實際狀況 | 狀態 | 程式依據 | 建議修正 | 負責人 | 確認結果 |
| --- | --- | --- | --- | --- | --- | --- | --- |
| 家長登入 | 見預期權限初稿與測試身分規劃 | 產品候選有 Email OTP 申請與驗證、獨立家長 Bearer 身分，合成寄送受設定及 .invalid 限制。共同 Staging 家長 OTP 開放狀態尚未確認。 | 部分實作 | `Controllers/ParentEmailAuthenticationController.cs:22,26,32`、`Services/Email/EfParentEmailVerification.cs:126`、`wwwroot/parent-mvp/js/parent-session.js:5` | 確認正式入口與核准的合成 OTP 交付方式，驗收時使用家長身分。 | 11、16 | 待確認 |
| 家長邀請、綁定與同意 | 見預期權限初稿與測試身分規劃 | 有核發邀請、綁定及 Consent API。兒童查詢依家長已驗證身分、同院及有效綁定，另檢查指定 Consent 版本、內容雜湊及同意狀態。 | 已實作 | `Controllers/ParentMvpController.cs:44,51,61,109`、`ParentModule/ConsentService.cs:44,62,152`、`Data/Entities/GuardianContact.cs:22` | 確認多位照顧者、撤綁及撤銷同意是否屬本輪驗收。 | 11、16 | 待確認 |
| 問卷、草稿、提交與回執 | 見預期權限初稿與測試身分規劃 | 家長流程檢查指定 PARENT Task、綁定與 Consent。提交保存作者並核對冪等鍵。 | 已實作 | `Controllers/ParentMvpController.cs:79,83,87,91,95,105`、`ParentModule/ParentTaskWorkflow.cs:42,179,193`、`Data/Entities/QuestionnaireResponse.cs:16` | 使用單一合成 Task 核對作者、重送、未同意及跨個案拒絕。 | 11、16 | 待確認 |
| 教師 Token／授權工作檯 | 見預期權限初稿與測試身分規劃 | 可見邀請授權驗證、撤銷、登出與 Task 工作檯端點，均有 Development 限制。Development 註冊記憶體 Grant service。模型有 TeacherGrant、TeacherGrantTask 與 TeacherSession，正式 Staging 可用的授權流程尚未確認。 | 部分實作 | `Controllers/DevelopmentTeacherWorkspaceController.cs:41,53,66,74,81,90,102,109,119`、`Program.cs:67`、`Data/Entities/TeacherGrant.cs:4`、`Data/Entities/TeacherGrantTask.cs:4`、`Data/Entities/TeacherSession.cs:4` | 11 提供最新版與正式 Token 合約，確認發行者、範圍、期限、撤銷及拒絕條件。教師測試帳密需求尚未確認。 | 11、16 | 待確認 |

## 16 共用後端與測試帳號

| 審查項目 | 規劃權限 | 程式實際狀況 | 狀態 | 程式依據 | 建議修正 | 負責人 | 確認結果 |
| --- | --- | --- | --- | --- | --- | --- | --- |
| 共用身分與 API 授權 | 見預期權限初稿與測試身分規劃 | 共用登入包含 ADMIN 的院所驗證，醫療 Session 與 Case 存取仍依角色白名單。程式對醫療 Cookie 寫入啟用 CSRF middleware。其他 ADMIN／跨院授權需求尚未確認。 | 已實作 | `Services/Authentication/AuthenticationService.cs:63`、`Services/Authentication/StaffSessionAuthorization.cs:12`、`Services/Cases/CaseAccessService.cs:19`、`Program.cs:265` | 三方確認角色、API 與資料範圍，16 統一對核准情境做正反向驗收。 | 16 | 待確認 |
| 07／11 既有 Staging CASE_MANAGER | 見預期權限初稿與測試身分規劃 | 依使用者提供的建帳結果，07、11 的專屬 CASE_MANAGER 已建立。本輪僅文件審查。 | 已實作 | 既有操作紀錄。帳號列屬環境資料。產品角色門檻見 `Services/Cases/CaseGuardianService.cs:38,55`。 | 沿用既有帳號，分人記錄合成測試結果。 | 16 | 待三方確認測試範圍 |
| 其餘測試身分與環境 | 見預期權限初稿與測試身分規劃 | 新增測試身分需求、11 最新版與共同 Staging 的能力映射尚未確認。 | 待確認 | 尚未確認 | 先由 07、11 提供固定版本與測試情境，再由 16 統一執行核准的帳號或授權驗收。 | 07、11、16 | 待確認 |

## 待補的程式查核與權限差異

| 編號 | 規劃功能 | 實際程式狀態 | 程式依據 | 待確認事項 | 負責人 |
| --- | --- | --- | --- | --- | --- |
| M-01 | 醫療 CRUD 與個案範圍 | 共用 Case API 有讀與建，後端執行院所和角色檢查。基本資料修改與刪除在共用路由未提供。另有狀態 PATCH，不能視為基本資料修改。共用讀取條件為同院，個案指派限制尚未確認。 | C、Q。前端呼叫見 `wwwroot/js/medical-api.js:163–183`、`wwwroot/js/medical-case-create-adapter.js:126–151`。 | 待 07 確認職務限制、直接呼叫 API 的拒絕案例及正式驗收排除項。 | 07、16 |
| M-02 | 醫療登出與原 Session | 登出刪除瀏覽器 Cookie。原已簽發的 JWT 在到期前仍可有效。 | `Controllers/StaffSessionController.cs:91–99` | 待 07／16 確認驗收是否還要求伺服器端撤銷。 | 07、16 |
| P-01 | OTP 期限與錯誤次數 | 5 分鐘有效，同一信箱重送間隔 60 秒，第 5 次嘗試消耗 Challenge，成功也會消耗。 | `Services/Email/EfParentEmailVerification.cs:82–115` | 待 11 確認正式寄送、過期與重送驗收。 | 11 |
| P-02 | 家長授權狀態 | OTP 建立已驗證身分。綁定還須有效 Invitation 和 Guardian／Case 關聯。問卷操作另須符合現行 Consent 版本及 Task 資格。 | P、`ParentModule/ParentBindingService.cs` | 待 11 確認撤綁、撤銷同意與跨個案負向測試。 | 11、16 |
| T-01 | 教師連結、驗證、操作與撤銷 | 持有連結、驗證成 Session、依授權存取 Task 是分開的階段。候選中可確認到 Development 端點；無效 Grant／無 Session 可回 401，非 Development 回 404。正式連結產生者、到期時長、撤銷後失效、重複提交與病歷存取尚未確認。 | T、`Data/Entities/TeacherGrant.cs:4–17`、`Data/Entities/TeacherSession.cs:4–12` | 待 11 提供最新固定 SHA、正式合約與各狀態碼。 | 11、16 |
| R-01 | Role／Permission 與保護覆蓋 | Role、Permission、RolePermission 儲存於資料庫。操作 Policy 重新讀取現行授權。摘要已核對 C、P、T，各產品路由全面覆蓋尚未確認。 | R、`Program.cs:263–267` | 16 逐路由核對匿名、角色不足、跨院、跨個案及 ID 替換。前端按鈕只作 UX 線索。 | 16 |
| R-02 | Cookie、CSRF、拒絕與限流 | Staff Cookie 使用 Secure、HttpOnly、SameSite=Strict；可信來源與 CSRF middleware 用於 Cookie 寫入。家長有獨立 OTP Bearer 與 Origin 檢查。教師正式身分機制尚未確認。 | `Program.cs:76–88,123–179,265`、`Security/StaffCookieCsrfMiddleware.cs:24–58`、S、P、T | 真實 TLS、代理 Scheme／Host、瀏覽器 Secure／SameSite、來源及跨裝置登出待驗。 | 16、07、11 |
| R-03 | Audit Log、事件與使用者辨識 | 已註冊 MySQL Audit service，具 Actor 與持久化能力。可見 Development 讀取端點。醫療帳密登入、拒絕與各主要操作是否逐項產生紀錄，以及 07／11 可否逐筆區分，尚未確認。 | `Program.cs:66`、`Services/MySqlAuditLogService.cs:11–28,49–57`、`Controllers/DevelopmentAuditLogsController.cs:21` | 先定事件清單與最小欄位，再以兩個合成身分核對 Actor。 | 16 |
| R-04 | 自動測試與資料來源 | 已有 Staff、家長及教師測試檔。歷史隔離閉環使用合成資料；本輪僅查核程式與歷史報告。教師現行分支與共同 HTTPS 仍待驗證。 | repo 路徑 `tests/StaffAuthenticationAcceptanceHarness.cs`、`tests/ParentMvpOfflineChecks.cs`、`tests/TeacherAccessHarness.cs`、`docs/integration/three-way-testserver-mysql-acceptance.md` | 每次記錄固定 SHA、環境、合成身分與可重現證據。 | 16、07、11 |

## 測試身分規劃

| 測試身分 | 建議用途 | 是否現在建立 |
| --- | --- | --- |
| 07 CASE_MANAGER | 07 日常操作 | 已建立 `synth_staging_case_manager_07`，不需重建 |
| 11 CASE_MANAGER | 11 跨端操作 | 已建立 `synth_staging_case_manager_11`，不需重建。既有 Staging HTTPS 登入與 Cookie 身分查詢均為 HTTP 200 |
| 16 整合帳號 | 整合驗證 | 先確認既有帳號能否沿用 |
| 醫師／治療師 | 驗證醫療角色差異 | 整合後視實際角色建立 |
| 另一院所醫療人員 | 跨院越權測試 | 整合後建立 |
| 合成家長 | OTP、綁定及問卷測試 | 整合後準備 |
| 合成教師 | Token、授權及問卷測試 | 整合後準備 |
| 無效／撤銷授權情境 | 測試拒絕 | 整合後準備 |

兩組組員專屬帳號皆為 CASE_MANAGER、院所 SYNTH-SHARED-STAGING-A。組員各自使用專屬身分，共用測試規格及合成資料設計。密碼只經私下核准管道交付。家長與教師測試沿用各自的身分流程。所有資料使用合成資料，破壞性測試只在另行核准的隔離環境進行。

## 權限驗收案例

實際結果欄列既有證據或「未執行」。本輪沒有重新驗收。歷史 TestServer 記錄只作對照，工作表驗收狀態仍待三方填寫。HTTP 為候選已知契約；尚未確認的教師契約保留待決。

| 測試編號 | 測試身分 | 前置條件 | 操作步驟 | 預期 HTTP／行為 | 實際結果 | 程式或測試證據 | 負責組員 | 驗收狀態 |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| TC-01 | CASE_MANAGER | ACTIVE 院所與帳號，可信 HTTPS Origin | 登入並帶 Cookie 查 /me | 200／200 | 11 既有 Staging 200／200 | S、既有 HTTPS 記錄 | 07、11、16 | 待確認 |
| TC-02 | 訪客 | 無 Cookie／Bearer | 呼叫家長個案清單及醫療 Case API | 401 | 歷史家長清單 401 | C、P、隔離報告 | 16 | 待確認 |
| TC-03 | 同院醫療人員 | ACTIVE 且有同院合成 Case | GET 指定 Case ID | 200，顯示允許資料 | 本輪未執行 | C | 07、16 | 待測試 |
| TC-04 | 跨院醫療人員 | 另一合成院所，已登入 | GET 外院 Case 及 parent-result | 404 | 歷史 parent-result 404 | C、P、隔離報告 | 07、16 | 待確認 |
| TC-05 | 合成家長 | 可用合成 Email 與 Challenge | 取得 OTP 並驗證 | 200／200 | 歷史 200／200 | P、隔離報告 | 11 | 待確認 |
| TC-06 | 已驗證家長 | 未綁定或有其他兒童 Task ID | 查清單、嘗試直接讀他人問卷 | 未綁定清單為空，無權 Task 404 | 歷史清單空、未知 Task 404。其他兒童 ID 待測 | P、隔離報告 | 11、16 | 待測試 |
| TC-07 | 家長 | 有效單次 Invitation | 送綁定，再重送 | 200，重送 404 | 歷史 200／404 | P、隔離報告 | 11 | 待確認 |
| TC-08 | 合成家長 | 已綁定，有同意及 PARENT Task | 儲存草稿、GET 草稿、提交、GET 回執、以同鍵重送 | 200，草稿可重讀且只存一筆 Response | 歷史各步 200，Response 1 筆 | P、隔離報告 | 11、16 | 待確認 |
| TC-09 | 合成教師 | Development 指定有效 Grant，正式版本另核對 | 驗證後讀取指定 Task 並提交 | Development Task 可讀。提交狀態待 11 核對 | 本輪未執行 | T | 11 | 待測試 |
| TC-10 | 合成教師 | 到期、撤銷或無效 Grant | 分別驗證或持舊 Session 讀取 | 無效驗證或無 Session 401。撤銷／到期後實際狀態待測 | 本輪未執行 | T | 11、16 | 待測試 |
| TC-11 | 合成教師 | 有效指定 Task 授權 | 嘗試讀另一 Task、個案或病歷 | 不回傳無權資料。狀態碼依目標端點核對 | 本輪未執行 | T、C | 11、16 | 待測試 |
| TC-12 | MEDICAL_STAFF | 醫療登入正常但無建案角色 | 直接 POST /api/cases | 403，不新增資料 | 本輪未執行 | C | 07、16 | 待測試 |
| TC-13 | 醫療使用者 | 已登入且有 CSRF Token | 登出後用同一瀏覽器 Cookie 狀態查 /me，另區分原 JWT 重播 | 登出 204，Cookie 狀態查 /me 為 401。原 JWT 的撤銷需求待決 | 歷史 204／401。原 JWT 重播未驗 | S、M-02、隔離報告 | 07、16 | 待確認 |
| TC-14 | 家長或醫療使用者 | 有合法 Case／Task，再準備不同 Case 的 ID | 替換 TaskId、CaseId 或 Guardian 關聯 ID | 拒絕且不洩漏資料。家長不可讀 Task 為 404，其他路由按契約核對 | 歷史未知 Task、跨作者拒絕 404。其餘換號組合待測 | C、P、隔離報告 | 11、16 | 待測試 |
| TC-15 | 07／11 專屬合成帳號 | 已核定稽核事件清單 | 分別登入及操作，查核允許匯出的稽核結果 | 事件可區分 Actor，無敏感內容。覆蓋範圍待確認 | 本輪未執行 | R-03 | 16 | 待測試 |

## 三方共同確認

### 07 確認

- 醫療角色設定（含醫師與治療師映射）、個案 CRUD 與指派範圍是否正確？
- 尚未完成或需修改的醫療功能及本輪排除項為何？

確認狀態：待確認

### 11 確認

- 家長登入、綁定、同意與問卷權限是否正確？
- 教師授權與問卷權限、Development 限制及尚待修改功能為何？

確認狀態：待確認

### 16 確認

- 共用 RBAC、OrganizationId 與 Case Scope 是否完整且與需求一致？
- 需建立哪些測試身分？哪些權限項目已具備驗收條件？

確認狀態：待確認

### 共同決議

- 最終採用的角色：待確認
- 最終確認的登入方式：待確認
- 最終權限規則：待確認
- 需向院方確認的事項：病歷與問卷結果的可讀欄位、個案指派與跨院例外、代理簽署與代填、教師讀取或結果例外、授權撤銷與稽核留存要求
- 需要新增的測試身分：待確認
- 延後驗收的功能：待確認
- 確認日期：待填
- 文件版本：v0.1 草稿
