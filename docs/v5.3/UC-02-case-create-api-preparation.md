# UC-02 新版九欄 API 核對與離線串接準備

核對日期：2026-11-29。本文件取代先前候選欄位與空值政策；未啟用正式入口或正式 POST。

## 版本與工作樹隔離

| 來源 | 分支 | 完整固定 SHA | 用途 |
| --- | --- | --- | --- |
| 07 已發布 | feature/medical-backend | 170b08e3f362e37fc36e7bd42fdc3b1a8e69aabb | 可引用的醫療 Task／Completion／Cookie／Permission 基準 |
| 07 本機 | feature/medical-backend | 5c9cf7d66f79ca33c998d4e0994327c9fc513ac1 | 現有 UC-02 準備與分配 UI；不稱為共同交付 |
| 11 新固定交付 | codex/integration-parent-model-union | ee64bf78dbf310d8269de391b72823e9dddc709d | 本輪九欄契約，取代 29708e13b11f90f2b7e556086737f020c1593ff6 |

僅執行 `git fetch --no-tags --no-write-fetch-head origin ee64bf78dbf310d8269de391b72823e9dddc709d` 取得 objects，再以 `git show`／`git ls-tree` 唯讀檢查。沒有 pull、checkout、merge、rebase、commit、push 或暫存操作。

開始時未提交修改：case-assignments.js、case-create.js、case-detail.js、case-edit.js、cases.js、response-detail.js、staff-header.js、docs/v5.3/integration-manifest.md。另有未追蹤角色 CSS／JS、Role Fixture／Runtime／Server／Test、medical-role-demo.md、07-01-medical-minimum-api-contract.md、init-0-to-04.generated.sql 與 `git` 檔案。其既有文件記錄 391 項及瀏覽器驗收，但尚未 commit，本輪不代為認定已獲使用者驗收。

本輪只修改原有四檔：medical-case-create-adapter.js、MedicalCaseCreateFixtures.cjs、MedicalCaseCreatePreparation.test.cjs、本文件。未修改角色 Demo 重疊檔、產品 HTML／CSS、medical-api.js、medical-case-model.js、medical-case-detail.js、StaffAuth、後端、家長／教師或評估人員分配核心。開始時所有修改／未追蹤檔案已記錄 SHA-256，結束再比對。四檔的獨立 patch 與測試紀錄放在 repository 外的 TEMP/uc02-contract-review-20261129。

## 實際程式來源

11 SHA 下已閱讀：Controllers/CasesController.cs、DTOs/Cases/CaseContracts.cs（CaseCreateInput、CaseDto、PrimaryContactInput、GuardianDto）、Services/Cases/CaseGuardianService.cs、CaseAccessService.cs、CaseFieldValidation.cs、Services/Email/EmailAddressIdentity.cs、Data/Entities/GuardianContact.cs（含 CaseGuardian）、Data/GuardianModelConfiguration.cs、tests/CaseGuardianHarness.cs、其 csproj 與實際引入的 CaseCreateIntegrationChecks.cs，以及新版契約與 parent-local-delivery-20261129.md。

固定來源：[九欄契約](https://github.com/ashley191919/Smart-Early-Intervention-Care-System/blob/ee64bf78dbf310d8269de391b72823e9dddc709d/docs/case-create-primary-contact-contract-20261129.md)、[交付入口](https://github.com/ashley191919/Smart-Early-Intervention-Care-System/blob/ee64bf78dbf310d8269de391b72823e9dddc709d/docs/parent-local-delivery-20261129.md)、[HTTP／交易檢查](https://github.com/ashley191919/Smart-Early-Intervention-Care-System/blob/ee64bf78dbf310d8269de391b72823e9dddc709d/tests/CaseCreateIntegrationChecks.cs)。交付文件仍有前期「待新 Commit」及舊基底字樣；本輪固定以使用者指定完整 SHA 的實際 objects 為準。

## 九欄逐欄核對

| HTML name | 新版 JSON 欄位 | 必填 | 後端實際規則 | 本輪離線 Adapter |
| --- | --- | --- | --- | --- |
| childName | childName | 是 | Required、StringLength(100)；Service trim 後 1–100 | trim、必填、100 UTF-16 字元上限 |
| gender | sex | 是（九欄前端） | MALE／FEMALE／UNKNOWN；DTO 省略預設 UNKNOWN | male／female／unspecified 對應三碼，不由身分證推定 |
| birthDate | birthDate | 是 | DateOnly，非 default、非未來，Asia/Taipei 今日往前 120 年內 | 嚴格 YYYY-MM-DD、真實曆日、同時區／同下限；閏日下限截到 2/28 |
| nationalId | nationalId | 是 | Required、10 碼、^[A-Z][12][0-9]{8}$ 與檢查碼 | trim／轉大寫，再檢查格式與同權重檢查碼；不截斷 |
| address | address | 否 | 可省略／null／空白，trim 後 NULL；DTO 原文最大 300 | trim、300 上限、空值固定 null |
| contactName | primaryContact.displayName | 是 | 提供 contact 時 Required、最大 100；trim 後 1–100 | trim、必填、100 上限 |
| relationship | primaryContact.relationship | 是 | FATHER／MOTHER／GRANDPARENT／RELATIVE／OTHER，另相容 GUARDIAN／CAREGIVER | UI 原五選項映射大寫；讀取接受七碼 |
| phone | primaryContact.phone | 是 | trim、移除 ASCII 空格與連字號、+886 改 0；^09[0-9]{8}$ | 相同正規化；不再刪除任意字母／標點 |
| email | primaryContact.email | 否 | 原文最大 254；空白存 NULL；MimeKit 單一地址、無顯示名稱／控制字元，LookupKey 全部轉小寫 | trim、254 上限、空值 null；保留既有 HTML 基本語法檢查，後端為準 |

前後端差異：HTML／原 case-create.js 仍用既有九欄驗證，沒有本輪新增的長度、120 年及 +886 處理；產品頁未載入 Adapter。Adapter trim 後才檢查長度，HTTP DataAnnotations 先看原文，但 wire 已送 trim 值。後端不替 nationalId trim／轉大寫，Adapter 先正規化；性別省略後端有預設，前端仍必選。HTML Email regex 不等同 MimeKit，不能宣稱完整等價；大小寫在回應可能已正規化。居留證不在此國民身分證契約內。

```json
{
  "childName": "合成孩子",
  "sex": "UNKNOWN",
  "birthDate": "2022-01-01",
  "nationalId": "A123456789",
  "address": null,
  "primaryContact": {
    "displayName": "合成聯絡人",
    "relationship": "MOTHER",
    "phone": "0980000001",
    "email": null
  }
}
```

五個兒童欄位加一個聯絡人物件，聯絡人物件四欄，合計九欄。Adapter 不再輸出平面 contactName／relationship／phone／email，也不接受任意欄位別名或空字串政策；不傳入客戶端 CaseId、院所、狀態或稽核身分。

primaryContact 省略或 null：後端仍可單純建案，回 null；不自動建立 Guardian。這是舊呼叫相容，九欄前端一律送完整 primaryContact；不透過省略物件繞過重複手機。

## 成功、詳細及列表回應

`POST /api/cases` → `201 Created`。CasesController 使用 `CreatedAtAction(Detail, {caseId}, c)`，Location 指向該個案詳細 API（實際絕對網址／PathBase 由 Host 決定）。Body 是 CaseDto，不包 data：

```json
{
  "caseId": "11111111-1111-4111-8111-111111111111",
  "caseCode": "CASE-11111111111141118111111111111111",
  "childName": "合成孩子",
  "birthDate": "2022-01-01",
  "sex": "UNKNOWN",
  "nationalId": "A123456789",
  "address": null,
  "caseStatus": "NEW",
  "revision": 0,
  "createdAtUtc": "2026-11-29T00:00:00Z",
  "updatedAtUtc": "2026-11-29T00:00:00Z",
  "primaryContact": {
    "guardianId": "22222222-2222-4222-8222-222222222222",
    "displayName": "合成聯絡人",
    "relationship": "MOTHER",
    "phone": "0980000001",
    "email": null,
    "isPrimaryContact": true,
    "linkStatus": "ACTIVE",
    "revision": 0
  }
}
```

Case／Guardian／Link 在同一 DbContext 一次 SaveChanges；依賴 EF relational 預設交易。建立失敗後清除本次 Added entries。沒有業務冪等鍵，不能宣稱 exactly-once；未知結果禁止直接重送。

`GET /api/cases/{caseId}` 醫療可讀身分回上述 CaseDto 與 nullable primaryContact；必須 ACTIVE、主要聯絡人且 Guardian 同院所，不要求 BoundAtUtc 已設定。無主要聯絡人或已撤銷回 null。POST 建聯絡人不是家長綁定成功。

`GET /api/cases?page=1&pageSize=20` 仍是裸陣列（空值 []），page=1..100000，pageSize=1..100。列表的 primaryContact 為 null，不能據此推定詳細沒有聯絡人。列表不快取聯絡人 absence，每次詳細均重新 GET。

正式 consumer 缺口：medical-api.js 的 caseDto 要求 address 為 string，且只保留原 11 欄；medical-case-model.js 再投影一次並將聯絡人四欄固定為「未提供」。medical-case-detail.js 仍使用這條既有流程。故目前正式 consumer 尚不能完整消費新版 nullable address／primaryContact，沒有宣稱頁面已接好。

本輪只在離線 Adapter 中將 address=null 交給舊 DTO validator 前轉為空字串，仍沿用兒童遮罩，再直接讀原始 primaryContact。檢查八欄：guardianId UUID、姓名、七種關係、手機、nullable Email、isPrimaryContact=true、linkStatus=ACTIVE、uint revision；ViewModel 姓名／手機／Email 遮罩，另保留 guardianId、isPrimaryContact、linkStatus、contactRevision（避免與 Case revision 混淆）。Email 缺值／空字串相容顯示「未提供」。

完整聯絡人 state=provided；詳細 null=none；舊版省略=omitted；不合法物件=invalid 並移除聯絡人投影，保留合法兒童資料，後續正式接線需核定診斷／監控政策。個案 DTO 或 caseId 不符仍拒絕整份結果。201 對九欄新增則嚴格要求完整聯絡人、NEW、revision=0 及合法 CaseDto；Location 必須同源、同 caseId、無 query／fragment，否則結果 uncertain，不導向／不重送。

導向只使用後端 caseId：`case-detail.html?source=api&caseId=<UUID>`，不使用 caseCode、Location 作 UI 導頁或前端自造 Id。導向後重新 GET 詳細，返回列表也重新 GET，不以 POST 輸入偽造已保存資料。

## 實際錯誤格式與安全

| HTTP | 實際來源／格式 | 前端處理與限制 |
| --- | --- | --- |
| 400 | ApiController model binding／DataAnnotations：ValidationProblemDetails（type/title/status/errors/traceId，非固定 code）；CaseAccessException：{code,message}，例如 INVALID_NAME、INVALID_INPUT、INVALID_PHONE、INVALID_EMAIL、INVALID_RELATIONSHIP、INVALID_PAGE | 驗證失敗，保留呼叫端輸入，不呈現任意後端訊息；無 code 用前端內部 HTTP_ERROR，不冒稱後端碼 |
| 401 | [Authorize] challenge 可能無 body；CaseAccessService 的 UNAUTHENTICATED 為 {code,message} | StaffAuth 清除受保護內容與登入狀態並返回 API 登入；本輪沒驗真 Session |
| 403 | 新增角色非 CASE_MANAGER：FORBIDDEN {code,message} | Adapter 即使 canCreate 回 true，MEDICAL_STAFF 仍拒絕；permission callback 預設拒絕 |
| 403 | 07 Cookie middleware：ORIGIN_REQUIRED、INVALID_ORIGIN、CSRF_VALIDATION_FAILED，{code,message,traceId} | 只由 StaffAuth.cookieFetch 取得 CSRF，不自取 Cookie／JWT；這不是 11 獨立 Host 已整合的證據 |
| 404 | 詳細：CASE_NOT_FOUND {code,message}，不存在與 Scope 不符相同；無效 guid route 可是一般 routing 404 | 不降級 Demo，不查另一個案 |
| 409 | 九欄重複手機：CONTACT_ALREADY_EXISTS；MySQL 1062 競態由 filter 轉 DATA_CONFLICT；EF concurrency 轉 REVISION_CONFLICT | 不自建另一 Guardian、不覆寫／自動 link 或重送；1062 不保證回較具體的 CONTACT_ALREADY_EXISTS |
| 409 | 其他 Guardian／Link 操作：PRIMARY_CONTACT_EXISTS、LINK_ALREADY_EXISTS、EMAIL_CHANGE_REQUIRES_REVERIFICATION、CONTACT_EMAIL_REQUIRED、ALREADY_BOUND、INVITATION_UNAVAILABLE；更新還有 REVISION_CONFLICT | 這些不是九欄 POST 必然會出現的錯誤碼；分別屬主要聯絡人／共用／修改／邀請／綁定流程 |
| 503 | CaseErrors 遇 DbException、DbUpdateException、TimeoutException：SERVICE_UNAVAILABLE {code,message}；07 Permission middleware 也可能 503 | 已 dispatch 時視為未知結果，禁止直接重送 |
| 500／網路失敗 | 未捕捉例外／Host／transport，沒有已核定的通用 500 code 或 JSON envelope | 不虛構後端碼；網路／無效成功 DTO／非 JSON／錯誤成功狀態皆不可顯示成功 |

429 是通用 transport 可處理情境，未在九欄 POST action 找到 rate-limit attribute，不宣稱本路由已有特定 429 業務碼。前端 INVALID_RESPONSE、NETWORK_ERROR、INVALID_INPUT、SESSION_CHANGED、DUPLICATE_SUBMISSION 為 consumer 內部碼，不宣稱是後端枚舉。

同時點擊只 dispatch 一次；成功後禁止再次提交；斷線、5xx、回應不明或 POST 期間換人進入 uncertain。明確 400／409 回錯誤可讓使用者處理，但不做自動 retry。敏感表單不寫入 localStorage、sessionStorage、URL 或 log。正式新建 Permission 名稱未核定，11 實作是資料庫有效角色 CASE_MANAGER，不能虛構 case.create 為已存在權限。

## 需 11 確認的業務缺口

1. 同家長多孩子：同院所既有手機會在九欄 POST 建案前回 409。底層一 Guardian 多 Case 的模型與 Harness 有支援，但現有 API 需先單純建案，再 `POST /api/cases/{caseId}/guardians/{guardianId}/link`，body={relationship,isPrimaryContact:true}。這是兩次操作，沒有九欄單交易保證。請確認是否增加「選既有聯絡人」的原子建案契約／獨立流程；本輪不省略 contact、自動重試或實作這條多步流程。
2. Email 選填建案後，邀請仍會 409 CONTACT_EMAIL_REQUIRED。補 Email／核准／邀請／每個孩子重新綁定的作業順序需確認，不能把主要聯絡人存在當成已綁定家長。
3. GUARDIAN／CAREGIVER 僅讀取相容，UI 維持五種選項。是否需擴 UI 另核定；Email parser 與 HTML 的邊界需共同 HTTP 樣本驗收。
4. 11 CaseAccess 的 IsMedical 包含 ADMIN、CASE_MANAGER、MEDICAL_STAFF，同院全讀；07 MedicalCaseReadController 限 CASE_MANAGER／MEDICAL_STAFF。合併時需保留醫療 GET 角色限制，不能重複註冊相同 GET／重複宣告 CaseDto。
5. 同手機並行建立可能為 DATA_CONFLICT 而非 CONTACT_ALREADY_EXISTS；確認正式 UI 可接受的衝突提示及業務去重策略。後端目前未提供 POST 冪等契約。
6. primaryContact invalid 的詳細降級、201 Location 規則與完整成功 DTO 需共同 Host 再驗；不能用離線測試推定 MVC／PathBase／反向代理格式。

## Task／Completion 固定契約交接

可引用 07：`feature/medical-backend`／`170b08e3f362e37fc36e7bd42fdc3b1a8e69aabb`。本機 `5c9cf7d66f79ca33c998d4e0994327c9fc513ac1` 的 QuestionnairesController、QuestionnaireService、EfQuestionnaireStore、DTO、Authorization、CoreModelConfiguration 與該固定版 git diff 為 0；本輪未改。

| Method／Route | Request | Response／狀態 | 可用程度 |
| --- | --- | --- | --- |
| GET /api/cases/{caseId}/tasks | path UUID；無 JSON body／無輪次 filter | 200 CaseTaskResponse[]，空 [] | 僅通過目前 Gate 的開發個案 |
| GET /api/cases/{caseId}/tasks/completion | path UUID；無 JSON body | 200 CaseTasksCompletionResponse | 同上，跨輪次摘要 |
| POST /api/cases/{caseId}/tasks | questionnaireVersionId、respondentRole、assignmentRound、isRequired | 201 {taskId,caseId,taskStatus:"PENDING"} | 原 Development／角色 Gate；本輪不開放、不送出 |

實際 HTTP DTO 名為 `CaseTaskResponse`，不是 QuestionnaireTaskDto；`QuestionnaireTask` 是 persistence entity，不能直接回傳 entity。

GET Task 範例（全為合成資料）：

```json
[{
  "taskId": "33333333-3333-4333-8333-333333333333",
  "caseId": "10000000-0000-4000-8000-000000000001",
  "questionnaireId": "44444444-4444-4444-8444-444444444444",
  "questionnaireVersionId": "55555555-5555-4555-8555-555555555555",
  "questionnaireTitle": "合成問卷",
  "versionNumber": "test-1",
  "respondentRole": "PARENT",
  "assignmentRound": 1,
  "isRequired": true,
  "taskStatus": "PENDING",
  "createdAtUtc": "2026-11-29T00:00:00Z",
  "updatedAtUtc": "2026-11-29T00:00:00Z",
  "submittedAtUtc": null
}]
```

對應 Completion：

```json
{
  "caseId": "10000000-0000-4000-8000-000000000001",
  "totalTaskCount": 1,
  "requiredTaskCount": 1,
  "requiredSubmittedCount": 0,
  "requiredPendingCount": 1,
  "requiredInProgressCount": 0,
  "allRequiredSubmitted": false
}
```

POST Assign Request（契約盤點，非本輪執行）：

```json
{
  "questionnaireVersionId": "55555555-5555-4555-8555-555555555555",
  "respondentRole": "PARENT",
  "assignmentRound": 1,
  "isRequired": true
}
```

Scope 順序：唯一 authenticated identity／userId → DB ACTIVE 帳號且 ADMIN／CASE_MANAGER → Development 且 CoreDevelopmentSeed.CaseId=`10000000-0000-4000-8000-000000000001` → Permission:questionnaire.task.read → IMedicalTaskCaseReadScope → CaseAccessMedicalTaskCaseReadScope → CaseAccessService.CanReadAsync → 當前 DB 帳號、院所 ACTIVE 及 Case 同院 → Store where task.CaseId == caseId。不是只相信 JWT role，也不是所有同院 Case 都可查 Task。

MEDICAL_STAFF、Production／IsolatedTest、其他 Case 仍被原 Gate 拒絕。角色 Forbid 可能無 JSON；未整合 Case／環境回 403 CASE_ACCESS_NOT_INTEGRATED；缺 Permission 403 FORBIDDEN；Scope=false 404 CASE_NOT_FOUND；缺 DI 503 SERVICE_UNAVAILABLE；401 challenge 與 action guard 格式須 HTTP 重驗。Permission 查詢失敗不等於缺 Permission。

Store 聯結 questionnaire_versions、questionnaires，排序 assignmentRound／questionnaireCode／respondentRole／taskId，未篩輪次也未移除 CANCELLED。Task 狀態 PENDING／IN_PROGRESS／SUBMITTED／CANCELLED；submittedAtUtc 僅 SUBMITTED 有值。沒有答案、分數、判讀、草稿或完成百分比欄位。

Completion 實際算法：total=所有回傳 Task；required=全部 isRequired（含 CANCELLED、所有輪次）；submitted／pending／inProgress 各依必要任務狀態計數；allRequiredSubmitted=required>0 且 submitted==required。必要 CANCELLED 仍在分母、但不在三種狀態計數內，所以三者相加可能小於 required；零必要為 false。不能將此摘要當成有效當輪完成、教師 grant USED 或 Case 結案。

RoundCompletionEvaluator 是另一個純核心：要求明確 caseId／assignmentRound，必要取消回 CancellationPolicyRequired；不推定目前輪次。正式 Workflow 尚須核定有效輪次、取消政策及共同交易，不能直接拿上述跨輪次摘要觸發 FORM_COMPLETED／COMPLETED。

醫療端表單紀錄：medical-case-detail.js → medical-task-model.js／medical-task-view.js → MedicalApi.tasks／taskCompletion，兩個 GET 分別載入，顯示標題、版本、角色、輪次、必要性、狀態、提交時間及「必要已提交 x/y」。result 固定未提供，並非已接答案／匯出。清除 Session 時清資料，沒有 Demo fallback。Dashboard 的 staff-dashboard.js 在 API 模式將統計／提醒顯示未提供，目前無核定 aggregate producer；不從分頁列表或跨輪次 Task 摘要拼湊完成數。

必要 schema：cases 的 case_id／organization_id／狀態與 revision；有效 users、organizations、roles、permissions、role_permissions；questionnaires；questionnaire_versions（版本／角色／發布狀態）；case_questionnaires（四個 UUID、respondent_role、assignment_round unsigned、is_required、task_status、created_at_utc、updated_at_utc、submitted_at_utc、cancelled_at_utc）。uq_tasks_assignment=(case,questionnaire,role,round)，Scope／Version alternate keys、Case FK 及 (version,questionnaire,role) 複合 FK 均 Restrict；UUID char(36) ascii_bin、UTC datetime(6)。Task／Completion GET 不需要讀取 response／draft／grant 的答案資料。

已知歷史測試：MedicalTaskCaseReadScopeHarness README 記錄 48 PASS、0 FAIL、1 BLOCKED、exit 2（synthetic ADO 無 DB/socket）；QuestionnairePhase21 通過；RBAC 43、PermissionService 34、Authentication 162、StaffSession 29 為既有離線紀錄。本輪沒有重跑 11 Harness 或上述 .NET 測試，不能當成本輪新增真 HTTP／MySQL 證據。11 九欄文件記錄 260 PASS；交付入口後續 Case／Guardian／Email 總數 265 PASS，屬不同輪次且有重疊，不累加。已核對新增 CaseCreateIntegrationChecks 實際包含新 context 查三筆、NULL、角色／跨院拒絕、重複手機、SQLite trigger 回滾及 HTTP 201／Location／GET；共同 Cookie／CSRF 與並行 MySQL 仍未驗。

## 共同 Host 與 16 相依

目前可見資料沒有三人共同核定、已驗收的新整合 Host。舊 MedicalTaskCaseReadScopeHarness README 的「共同 Host 基準已存在」指既有程式整合候選，並且同段寫未啟動／Schema 未就緒；不能視為已含本次 11 SHA 的三人共同 Host。G5-A 與 07-08 亦記錄 HTTPS／MySQL 正式驗收仍 BLOCKED。

| 項目 | 本輪狀態 |
| --- | --- |
| 共同 SHA | 待確認 |
| 共同 HTTPS 網址 | 待建立 |
| 共同啟動方式 | 待整合 |
| 共同隔離 MySQL | 等待 16 |
| 正式可測 API | 尚未共同驗收 |

07 既有 HTTPS launch profile 僅為候選設定；11 的 5179／5182／5185 等靜態／Harness 也不是共同 Host。本輪未啟動 Host、未探測資料庫或讀取秘密設定。

16 需交付／確認：

1. 統一 Case／Guardian／User／院所 schema 與單一 migration 主責；cases.address 與 guardians.email 改 nullable，保留姓名、手機、Email 長度、uint revision、院所 FK、(organization_id,phone) 唯一及 ACTIVE 主要聯絡人 computed UNIQUE。核定舊資料回填；SQL 草案不與 migration 並行套用。
2. 核對 users 的 Email／normalized_email／驗證時間及 Guardian parentUserId；每孩子 case_guardians 的 bound_at_utc、revoked_at_utc 與邀請複合 FK。建聯絡人不得回填家長已同意／已綁定。
3. 提供隔離 MySQL、相容 schema 固定 SHA、啟動方式、合成帳號與權限資料；不在文件輸出任何密碼、Signing Key、Token 或真實個資。
4. 真 Gateway／Bridge 需重新驗證 taskId／questionnaireVersionId／caseId／角色一致、提交與 SUBMITTED／submittedAtUtc 同交易、重試回執、回滾、重啟後讀回；目前 Fake 答案成功不能推定 Task／Completion 已在真資料庫更新。
5. 核定資格世代／Stamp／鎖序／writer 與有效輪次、取消政策；Workflow 與 CaseStatus／History 整合另驗。不得解除 DenyAll 或 Development Gate 來讓本輪通過。
6. 共同 Host 逐 action 整合 CasesController／MedicalCaseReadController，單一 DTO，保留 StaffAuth Cookie reader／CSRF／同源 HTTPS／角色／Permission／Case Scope；醫師／治療師有效分配正式 Scope 另核定，不能沿用 Demo 分配作正式授權。
7. 重新驗收 Location／PathBase、401 challenge／Session 失效、403 角色與 CSRF 分開、跨院 404、1062 競態、500／503、兩個 GET 完成度與 Gateway 提交的即時一致性；共同驗收前不開正式新增。

## 本輪驗證與 diff

本輪僅離線前端準備，沒有畫面／CSS／DOM 路徑變動，因此未新增 1440×900 瀏覽器驗收，也未改 viewport。正式接線後仍須依 AGENTS.md 驗收 1440×900、窄螢幕、捲動、按鈕及對話框。

測試涵蓋九欄 nested Request／兩個 null、201 完整 DTO／Location／caseId、完整／null／省略／不合法 contact、列表 null 後重新詳細 GET、重複手機、非個管師、Session／CSRF、重複點擊、未知結果不重送、GET 詳細／列表及 Demo／API 隔離。Fixture 是測試注入的 cookieFetch 底層 fetch，沒有註冊到任何正式 Host。

第一輪相關五檔：155 PASS、0 FAIL。最終完整前端回歸：399 PASS、0 FAIL、0 SKIP（17 檔，約 16 秒），含 UC-02 66 項（原 58 加 8）、角色 Demo 與分配回歸。執行命令：

```powershell
node --test tests/MedicalRoleDemo.test.cjs tests/CaseAssignmentsFrontend.test.cjs tests/MedicalCaseCreatePreparation.test.cjs tests/MedicalCaseGetContract.test.cjs tests/MedicalCaseFrontend.test.cjs tests/MedicalTaskFrontend.test.cjs tests/StaffAuthenticationFrontend.test.cjs tests/StaffPermissionPresentation.test.cjs tests/SharedFrontendDemo.test.cjs tests/MedicalFrontendPackage.test.cjs tests/ResponseDetailFrontend.test.cjs tests/MedicalApiClient.test.cjs tests/MedicalDashboardReminders.test.cjs tests/MedicalDemoEntry.test.cjs tests/MedicalDemoFixtures.test.cjs tests/MedicalV53Ui.test.cjs tests/StaffLoginEntry.test.cjs
```

`git diff --check` 通過。既有全部 19 個未提交修改／未追蹤檔案 SHA-256 與開始時一致，HEAD、分支與 index 保持原樣。完整前端結果、保護檢查與四檔獨立 patch 見 repository 外 TEMP/uc02-contract-review-20261129。離線 Mock 不代表真 MySQL 端到端成功。git diff 僅本輪四檔與原有未提交 Demo 並存，請用四檔路徑限定檢視，本輪沒有 stage／commit。

## 可直接回覆 11 的摘要

已唯讀取得並核對 ee64bf78dbf310d8269de391b72823e9dddc709d 的 Controller、DTO、Service、Mapping 與 CaseGuardianHarness 實際引入檢查。07 已將隔離 UC-02 Adapter 改為五個兒童欄位加 primaryContact 四欄，地址／Email 空值 null，新增只允許 CASE_MANAGER；補齊長度、120 年生日及手機正規化，驗證 201／Location／後端 caseId，並能離線重新 GET 詳細／列表。未修改正式 consumer 或啟用 POST；角色 Demo 未提交檔案維持原樣。

需請確認同院所既有手機／同一家長多孩子的原子建案流程：目前九欄 POST 409 CONTACT_ALREADY_EXISTS，只有既有單純建案加 link 兩步流程；07 不會自動省略聯絡人／重送／覆寫 Guardian。Email 選填仍受邀請 CONTACT_EMAIL_REQUIRED，請確認補 Email 與每孩子綁定作業。

醫療 Task／Completion 固定引用 feature/medical-backend／170b08e3f362e37fc36e7bd42fdc3b1a8e69aabb，本機相關後端無差異。兩支 GET 是 /api/cases/{caseId}/tasks 與 /tasks/completion，目前仍 Development 固定 Case、ADMIN／CASE_MANAGER、questionnaire.task.read 及 Case Scope；Completion 為跨輪次、含必要取消、零必要 false，不能直接當當輪完成。真 Gateway／Bridge、共同 nullable Schema、有效分配 Scope 與 HTTPS／Cookie／CSRF／MySQL 共同驗收需 16 配合。共同 SHA 待確認、HTTPS 待建立、啟動待整合、隔離 MySQL 等待 16、正式 API 尚未共同驗收；本輪不合併、不改 migration／MySQL／Auth／RBAC／Gate、不 commit／push。
