# 評估人員分配 HTTP 邊界與隔離驗收

日期：2026-12-02（Asia/Taipei）。工作目錄為本 Repository；分支 `feature/medical-backend`，開工 HEAD `dc8e3c6`。本次只新增獨立 HTTP 邊界、DTO、Harness 與文件，沒有重新實作 AssignmentService。

## 啟用狀態

**可編譯、可在隔離 Host 透過 HTTP 測試；共用 Program 尚未啟用，前端尚不能當成正式保存 API 使用。**

`CaseAssessmentAssignmentsController` 有 `[NonController]`，預設 MVC discovery 不會加入此 Controller，因而不會在共用 Host 產生缺少 DI／Policy 的端點。只有 `AssignmentHttpHarness` 的測試專用 FeatureProvider 明確加入它。沒有新增正式記憶體 Store、AllowAll、Demo 登入或靜默成功。這是第二階段 API 交付邊界，不代表正式後端整合完工。

正式啟用需由 16 號整合可信 Store、權限與人員目錄後移除此標記，註冊 IAssignmentService 及其相依、兩個 Permission Policies，並另外核准角色授權；不應把測試 FeatureProvider 或替身移入 Program。

## 第一階段：既有核心盤點

既有 `IAssignmentService`／`AssignmentService` 已有 Get、Candidates、Replace、Add、Revoke、HasActiveAssignment；DTO 有 ReplaceAssignmentsRequest、AssignmentSetDto、AssignmentItemDto、EvaluatorCandidateDto。既有 Store port 已定義範圍讀取、開啟交易、Stage、Commit、Dispose rollback。

已完成同院所與目前帳號驗證、可信 CASE_MANAGER、讀寫 Permission 分離、管理資格、人員資格及啟用狀態、候選搜尋與分頁、重複分配拒絕、整份集合 revision、no-op、異動區間歷程、多次授權重查、交易失敗與取消處理。沒有正式 Assignment EF Entity、DbSet、EF Store、Case ownership／資格 Adapter 或正式 Host 註冊。AssignmentRecord 是非 EF record；唯一記憶體 Store 原本即限測試。

本次沿用這些核心方法與錯誤，不新增第二套業務、角色或儲存架構。醫師／治療師是可信目錄的 professionalType／specialty，角色仍是 MEDICAL_STAFF；不以姓名推定專業。清單仍回傳 evaluatorUserId，不額外以即時目錄名稱覆蓋歷史；目前已分配人員可能停用而不在候選清單中，前端不得將候選清單當成完整歷史名冊。

## 與最新 main 的比對

本次以唯讀 `git ls-remote origin refs/heads/main` 核對遠端，結果為 `f7c563a3bc1f8f66a3a2a962aace115c02784942`；本機 origin/main 相同。local main 為 `a68ed6d`，不是最新參考。未 fetch 或變更 main／origin/main，也未操作其他 Worktree。

| 項目 | 最新 main 與目前分支 | 本次處理 |
|---|---|---|
| CaseRecord | 兩邊有 caseId、nullable organizationId、revision；main 的 Address／NationalId nullable，目前分支為非 nullable 空字串預設 | HTTP 邊界只依賴既有分配 DTO／interface，不引用 Case Entity |
| User | 共用 Id、OrganizationId、RoleId、Status；目前分支額外有 PhoneVerifiedAtUtc | 不新增專業欄位，不引用差異欄位 |
| Organization | 本次比對無差異；皆有 Id 與 Status | 不修改 |
| CaseAccessService | main 是 MedicalActorAsync／CaseActor 三欄及同院所查詢；目前分支為 ActorAsync、額外家長關係與驗證功能 | 不直接綁定任一版本；既有 IAssignmentAccessAuthorizer 等待正式 Adapter，不能只用院所相同推定個案授權 |
| 權限 | 沿用 IPermissionService、PermissionRequirement／Handler、AddPermissionPolicy；main 沒有分配 Permission 或政策 | Controller 宣告 read/manage 政策，僅隔離 Host 註冊；不修改共同角色／seed |
| DB | main 有本分支尚未整合的 CaseStatusHistories、CasePrimaryContactDraft、ParentMvpPersistence migrations 及家長填答相關模型差異；兩邊皆未提供分配 Store 與專業資格資料來源 | 不改 DbContext、model、SQL、snapshot、migration，不以現有 schema 能力宣稱正式可保存 |

本次新增檔案在 main 不存在，且未改共同檔案；新增 Controller 僅使用既有 service 契約及 ASP.NET Core 8 功能。此為靜態相容性比對及目前分支編譯結果，**未在 main 套用或編譯，亦未做整支分支合併驗證**。現有分支與 main 的共同模型差異不可隨本功能整包帶入。

## 第二階段：HTTP 契約

路由前綴 `P = /api/cases/{caseId}/assessment-assignments`。GET／PUT 沿用既有 `docs/v5.3/assessment-assignment-ui.md` 路由；其餘依既有 service 能力及醫療端 `/.../{id}/cancel` 操作型路由慣例補齊，仍待共同整合確認。

| 方法 | 路徑 | 輸入 | 成功 200 JSON | Permission |
|---|---|---|---|---|
| GET | P | caseId | AssignmentSetDto | case.assignment.read |
| GET | P/candidates | search 可省略；page=1、pageSize=20 | EvaluatorCandidateDto[] | case.assignment.read |
| PUT | P | evaluatorUserIds、expectedRevision | AssignmentSetDto | case.assignment.manage |
| POST | P | evaluatorUserId、expectedRevision | AssignmentSetDto | case.assignment.manage |
| POST | P/{assignmentId}/revoke | expectedRevision | AssignmentSetDto | case.assignment.manage |
| GET | P/history | caseId | AssignmentHistoryDto | case.assignment.read |

POST 新增回 200 整份集合及 revision，沿用 service 集合回應；沒有另造單筆 resource GET 或 Location。更新為整份集合取代；解除使用 assignmentId，不用 evaluatorUserId 代替區間 ID。GET 已含歷程，專用 history 端點只是同一查詢的投影，沒有額外儲存／查詢核心。

所有操作要求有效驗證身分及上述政策；Service 再讀可信目前角色／院所／個案 scope。讀取限 CASE_MANAGER；寫入另須 ManagerQualified。MEDICAL_STAFF／ADMIN／家長／教師不因角色或 UI 按鈕而獲得管理權。

JSON camelCase；UUID 使用含連字號字串；UTC 時間為 ISO 8601 Z。page 為 1..100000，pageSize 為 1..100，先過濾可信同院所合格人員，再搜尋排序分頁。

PUT P 首次分配範例（ID 僅為格式範例，不可作正式人員）：

```json
{
  "evaluatorUserIds": ["30000000-0000-4000-8000-000000000001"],
  "expectedRevision": 0
}
```

Replace 使用既有 DTO；新增 AddAssignmentRequest、RevokeAssignmentRequest，只含操作必要欄位，皆拒絕額外 JSON 欄位。expectedRevision 必填且為 uint；首次為 0。空 UUID 拒絕；PUT 空集合表示解除全部。actor、organization、資格、audit ID 及時間不能由 request 指定。

AssignmentSetDto 為 `{caseId, revision, current, history}`。每個 item 為 `{assignmentId, evaluatorUserId, assignedByUserId, assignedAtUtc, assignedRevision, revokedByUserId, revokedAtUtc, revokedRevision}`。AssignmentHistoryDto 為 `{caseId, revision, history}`。候選人為 `{userId, displayName, professionalType, specialty}`。

### 錯誤與快取

Controller 沿用 `{code,message,traceId}`；不回傳例外堆疊／內部訊息。MVC JSON、型別與必填驗證失敗會轉同一 INVALID_INPUT envelope。CancellationToken 傳入 service；客戶端取消不轉成一般錯誤。

| HTTP | code／意義 |
|---|---|
| 400 | INVALID_INPUT、DUPLICATE_EVALUATOR、INVALID_EVALUATOR、ASSIGNMENT_LIMIT |
| 401 | Service UNAUTHENTICATED；無效／到期 JWT 由既有驗證 challenge 回應 |
| 403 | Service FORBIDDEN；缺 Permission 由既有 authorization forbid 回應；Cookie Origin／CSRF 錯誤沿用 middleware code |
| 404 | CASE_NOT_FOUND（含不存在、未授權、外院）、ASSIGNMENT_NOT_FOUND |
| 409 | REVISION_CONFLICT、ALREADY_ASSIGNED、ASSIGNMENT_NOT_ACTIVE、REVISION_EXHAUSTED |
| 503 | AUTHORIZATION_UNAVAILABLE、DIRECTORY_UNAVAILABLE、STORE_UNAVAILABLE、SAVE_UNAVAILABLE、ASSIGNMENT_STATE_INVALID、CLOCK_REGRESSION |
| 500 | 非預期 Controller 例外：INTERNAL_ERROR，固定訊息 |

驗證／授權在 MVC 前執行，401／403 可能無 JSON body，不能假定 Controller filter 會包裝 challenge。Permission lookup middleware 既有 503 envelope 無 traceId，本次未改共用行為。非 GUID 路徑受 guid constraint 限制，為 routing 404；未通過內容型別選擇的請求仍由框架處理。有效端點回應使用 NoStore，沿用現有醫療 Controller 慣例。

沿用正式 JWT／Cookie pipeline；沒有新增登入 scheme。Cookie 寫入必須通過既有 StaffCookieCsrfMiddleware 的可信 HTTPS Origin 及 X-EarlyCare-CSRF 驗證；Bearer 使用標頭驗證規則。隔離 Host 使用自己的合成簽章金鑰，不讀真實密鑰，不建立正式 Session；正式 Session 撤銷／版本檢查仍由共用登入整合負責。

## 第三階段：隔離驗證

`AssignmentHttpHarness` 僅監聽 `127.0.0.1` 動態 port；清除設定來源，只用記憶體測試設定，不註冊 DbContext，使用既有測試 fakes。Harness 及 fakes 不編入 API assembly。Controller 預設 discovery 未啟用亦有檢查；無正式 DB 連線或寫入。

HTTP 驗證涵蓋六端點無登入／到期 JWT、無效 JWT、偽造角色、缺 Permission、管理資格、外院／不存在／同院所未授權個案、跨個案 assignmentId、候選過濾與分頁、未知欄位／壞 JSON／缺欄位、無效人員／重複指派、Replace／Add／Revoke、完整歷程、no-op、版本衝突、commit 回滾、各資料來源失敗，以及 Cookie 缺 Origin／錯 Origin／缺或錯 CSRF 與有效 Cookie+CSRF 寫入。

命令於 Repository 根目錄執行：

```text
dotnet run --project tests/AssignmentHttpHarness.csproj -c Release
dotnet run --project tests/AssignmentHarness.csproj -c Release --no-restore
```

HTTP Harness：267 項檢查通過。既有 AssignmentHarness：34/34 情境、167 項檢查通過，包含合成並行、rollback、EF metadata 不變、測試 Store 未編入正式 assembly、正式政策未註冊。

### 既有醫療端與授權回歸

| Harness | 通過檢查 |
|---|---:|
| ContactRecordHarness | 328 |
| AppointmentHarness | 381 |
| FollowUpTaskHarness | 449 |
| CaseStatusWorkflowServiceHarness | 66 |
| PermissionServiceOfflineHarness | 34 |
| RbacPolicyHarness | 43 |
| StaffAuthenticationAcceptanceHarness | 162 |
| StaffSessionHarness | 29 |
| MedicalRbacHttpHarness | 17 |
| G4BProgramHostHarness | 94 |

以上全部 exit 0。G4B 使用實際 Program／TestServer 與離線 ADO；其餘各依既有 Harness 範圍使用合成來源，不連線共同 MySQL。執行格式為 `dotnet run --project tests/<Harness>.csproj -c Release --no-restore`。

### 既有前端回歸

```text
node --test tests/CaseAssignmentsFrontend.test.cjs tests/MedicalCaseGetContract.test.cjs tests/MedicalCaseFrontend.test.cjs tests/MedicalTaskFrontend.test.cjs tests/StaffAuthenticationFrontend.test.cjs tests/StaffPermissionPresentation.test.cjs tests/MedicalFrontendPackage.test.cjs
```

160 項通過，0 失敗、0 跳過。API 與 AssignmentHttpHarness Release build 皆 0 警告、0 錯誤。新 Harness 重用核心 fakes，專案僅針對其未使用的選用故障 hooks 排除 CS0649；既有核心 Harness 仍驗證這些 hooks。

本次不將合成 Store／權限測試當成 MySQL FK、鎖、隔離級別、可靠持久化或真實 Case ownership 驗收。UI 沒有變更，沒有新增瀏覽器版面驗收範圍。

## 16 號需確認的正式整合項目

1. 核定 Case ownership 與每個案讀寫規則；正式 Adapter 必須查目前有效 user／org／role／資格及個案授權，不可僅憑 role/org claims 或同院所放行。
2. 核定個管師資格、醫師／治療師專業資料來源與人數限制；停用／失格既有人員處置、醫療人員是否可讀分配名單仍需決議。
3. 核定分配集合／區間 schema、revision 與 FK／唯一有效分配／索引、歷程保存及稽核要求。Assignment revision 不可逕用 Case status revision。
4. 由共同 schema 負責人設計 migration；EF Store 需原子保存集合及歷程，鎖住首次分配，並讓身份／資格檢查加入同一交易，使用乾淨 Unit of Work。
5. 整合可信三個 ports、IAssignmentService 與 policies；角色 Permission 授予須另行核准，再解除 Controller gate。不可註冊測試 fakes。
6. 確認新增端點與 200 集合回應契約、錯誤 envelope 的既有 challenge 差異；前端正式串接與 production Cookie/Session/CSRF 端到端驗證另做，不修改既有 UI Demo 為正式成功。
7. 使用獨立 MySQL 驗證首次並行、同案雙寫、全批回滾、跨院所、資格撤回、解除後 scope、死鎖／取消／提交結果未知。未完成前不開放正式操作。

本次 **不需要 migration**；未來正式持久化預期需要共同 schema 調整及 migration，由使用者／16 號統整，不在本次產生或執行。

## Commit 範圍

本次新增五個檔案：

- EarlyInterventionCare.Api/Controllers/CaseAssessmentAssignmentsController.cs
- EarlyInterventionCare.Api/DTOs/Assignments/AssignmentHttpContracts.cs
- tests/AssignmentHttpHarness.cs
- tests/AssignmentHttpHarness.csproj
- docs/assignment-api-phase2.md

共五個檔案；未修改既有 Service、前端、Program／DI、權限、schema 或任何 migration。測試 log／build 產物在被忽略的 tests/obj 與既有 bin/obj 中。

適合作為「未啟用的獨立 API 邊界」commit；不適合宣稱正式 API 已上線或整支 feature 分支可合併。不要把原本家長 UI、integration-manifest 或其他未追蹤檔案一起加入。建議訊息：`feat(medical): add gated assignment HTTP boundary and isolated tests`。本次沒有 Commit、Push、Merge、Rebase、Reset、Cherry-pick、部署或執行 Migration。
