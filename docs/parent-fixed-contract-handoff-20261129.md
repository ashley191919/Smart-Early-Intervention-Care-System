# 家長端固定版本與共同接線交接

日期為 2026 年 11 月 29 日。本文件依固定原始碼整理，供醫療端與共用資料層接線。

## 固定來源

| 用途 | 分支 | 原始碼基準 |
| --- | --- | --- |
| 家長端、Guardian、Consent、讀題、HTTP Gateway 及隔離測試 | `codex/integration-parent-model-union` | `34a0498158fb12f31a876c2dc5df2245a6ff75e6` |
| 醫療 Case GET 與最小身分查詢修正 | `codex/g2-case-read` | `2156c621eeb193b516272f0a05c0120cad9fb869` |
| 醫療端比對來源 | `feature/medical-backend` | `170b08e3f362e37fc36e7bd42fdc3b1a8e69aabb` |

本交接文件所屬 Commit 是在家長原始碼基準上增加文件。新增文件不變更 API。

## 已有實作與驗證範圍

家長端已有 Email OTP、可信帳號查找、Guardian 邀請兌換、孩子清單、Consent 保存與 Gate、固定任務版本讀題，以及 Draft／Submit／Receipt Controller 與 Client。隔離測試使用合成資料、SQLite 與已簽章 JWT，問卷寫入使用測試 Fake Gateway。

正式 DI 目前註冊 `UnavailableParentQuestionnaireGateway`，四方法會回 `503 PARENT_GATEWAY_UNAVAILABLE`。Context 的 Evidence 仍可為 null，預檢未產生正式 Stamp，資格世代及共同鎖定仍待固定。正式共同 MySQL 的家長流程、重啟持久化及撤銷並行待驗收。

Email 登入預設關閉，啟用取決於核准測試帳號、Email Schema 與寄信設定。Consent 預設關閉，需確認本文、Scope、文件版本及相容資料表。Fake Gateway 只用於測試。

## 家長 HTTP 契約

| 方法與路由 | 輸入及輸出 | 來源檔案（相對 API 根目錄） |
| --- | --- | --- |
| POST `/api/parent/auth/email/request` | 輸入 email；回 challengeId、expiresAtUtc、resendAfterSeconds | `Controllers/ParentEmailAuthenticationController.cs`、`Services/Email/ParentEmailVerification.cs` |
| POST `/api/parent/auth/email/verify` | 輸入 challengeId、六位 code；回 userId、role、accessToken、expiresAt | 同上 Controller、`Services/Authentication/ParentEmailAuthenticationService.cs` |
| POST `/api/parent/bindings` | 輸入 invitationCode；兌換指定 Email 的邀請 | `Controllers/CasesController.cs`、`Services/Cases/CaseGuardianService.cs` |
| GET `/api/parent/cases?page=1&pageSize=20` | 回 `ParentCaseDto[]`，含 relationships；空列表 `[]` | 同上 Controller、`DTOs/Cases/CaseContracts.cs` |
| GET `/api/parent/profile` | 本人聯絡人清單 | 同上 Controller |
| PUT `/api/parent/profile/{guardianId}` | displayName、revision；成功 204 | 同上 Controller |
| GET `/api/parent/consent/context` | 回文件版本、本文、Hash、Scope 與同意目標狀態 | `ParentModule/ParentControllers.cs`、`ParentModule/ConsentService.cs` |
| POST `/api/parent/consent` | `RecordParentConsentRequest`；回 `ParentConsentReceipt` | 同上 |
| GET `/api/parent/cases/{caseId}/tasks` | 回家長任務，排除 CANCELLED | `Controllers/CasesController.cs` |
| GET `/api/parent/tasks/{taskId}/questionnaire` | 回 Task 指定版本的公開題目與選項 | `Controllers/ParentQuestionnaireDefinitionsController.cs` |
| GET／PUT `/api/parent/tasks/{taskId}/draft` | 回 `ParentDraftResponse`／輸入 `ParentDraftRequest` | `ParentModule/ParentControllers.cs`、`ParentModule/ParentQuestionnaireContracts.cs` |
| POST `/api/parent/tasks/{taskId}/submit` | `ParentSubmitRequest` 加 `Idempotency-Key` UUID Header；回 `ParentSubmissionReceipt` | 同上 |
| GET `/api/parent/tasks/{taskId}/receipt` | 回本人提交回執 | 同上 |

Email 取碼與驗碼為匿名端點，其餘使用已驗證 Bearer 身分。家長登入只接受資料庫中唯一且有效的既有 PARENT 帳號。OTP 目前存於單程序記憶體。此來源未提供獨立的家長孩子詳細 GET，孩子資料來自已授權列表。

綁定端點目前也會經 Consent Filter。整合時須連同 `ParentModule.ScopeCode` 確認實際順序，特別是 CASE Scope 首次尚無綁定的 bootstrap，不能僅憑路由清單判定已完成新使用者流程。

### Consent 範例

```json
{
  "documentVersionId": "22222222-2222-4222-8222-222222222222",
  "contentHash": "由context回傳的文件SHA256",
  "caseId": null,
  "dataUseDecision": "AGREED",
  "teacherParticipation": "DECLINED",
  "requestId": "33333333-3333-4333-8333-333333333333"
}
```

`caseId=null` 適用 ACCOUNT Scope，CASE Scope 使用目前有效綁定的 CaseId。資料使用決定為 AGREED／DECLINED；教師參與為 UNDECIDED／AGREED／DECLINED。不同意教師參與仍允許家長自己的問卷。RequestId 用於同意請求去重，與問卷提交 Key 各自處理。

### Draft／Submit 範例

```json
{
  "questionnaireVersionId": "22222222-2222-4222-8222-222222222222",
  "expectedRevision": "0",
  "respondentName": "虛構填表人",
  "filledOn": "2026-11-29",
  "respondentRelationship": "MOTHER",
  "answers": [{ "questionId": "Q1", "optionValue": "0" }],
  "observation": ""
}
```

題號及選項值以指定 Definition 為準。Revision 為十進位字串，拒絕前導零及超出 ulong 的值，無既存草稿採 `0`。草稿關係可為 null，提交必須選擇。關係碼支援 FATHER、MOTHER、GRANDPARENT、RELATIVE、GUARDIAN、CAREGIVER、OTHER。

Draft 輸出 taskId、questionnaireVersionId、revision、respondentName、filledOn、respondentRelationship、answers、observation、updatedAtUtc、taskStatus。提交及收據輸出 responseId、taskId、questionnaireVersionId、submittedAtUtc、taskStatus、replayed。

### 固定 Gateway 與可信 Context

`IParentQuestionnaireGateway` 位於 `EarlyInterventionCare.Api.ParentModule`，方法如下，CancellationToken 皆為最後一個選填參數。

```csharp
Task<ParentDraftResponse> GetDraftAsync(ParentRequestContext context, Guid taskId, CancellationToken ct = default);
Task<ParentDraftResponse> SaveDraftAsync(ParentRequestContext context, Guid taskId, ParentDraftRequest input, CancellationToken ct = default);
Task<ParentSubmissionReceipt> SubmitAsync(ParentRequestContext context, Guid taskId, Guid idempotencyKey, ParentSubmitRequest input, CancellationToken ct = default);
Task<ParentSubmissionReceipt> GetReceiptAsync(ParentRequestContext context, Guid taskId, CancellationToken ct = default);
```

`ParentRequestContext` 八欄為 Principal、ActorUserId、OrganizationId、CaseId、ConsentId、DocumentVersionId、GuardianId、nullable Evidence。Context 由後端預檢建立。Bridge 須轉入共用交易資格檢查，保留 Relationship、ExpectedRevision 與原提交 Key。作者來源使用可信 actor。

## 錯誤與前端行為

| HTTP／代碼 | 處理 |
| --- | --- |
| 400 INVALID_INPUT／INVALID_IDEMPOTENCY_KEY | 顯示欄位或提交識別碼錯誤。模型驗證亦可能回 ValidationProblem。 |
| 401 UNAUTHENTICATED／OTP_INVALID | 重新登入或重新取碼。 |
| 403 CONSENT_REQUIRED／EMAIL_VERIFICATION_REQUIRED | 引導取得有效同意或驗證身分。 |
| 404 CASE_NOT_FOUND／TASK_NOT_FOUND／RESPONSE_NOT_FOUND | 資源不存在或不可見。跨作者問卷存取以 404 遮蔽。 |
| 409 DRAFT_CONFLICT／CONSENT_VERSION_CHANGED／CONSENT_CONFLICT | 保留輸入，重新取得狀態後由使用者決定下一步。 |
| 409 ACCESS_PRECHECK_CHANGED | 重新確認資格，不自動提交。 |
| 409 IDEMPOTENCY_CONFLICT／IDEMPOTENCY_VERSION_UNSUPPORTED | 不自動換 Key 或重送；未知 Hash 版本提示聯絡服務人員。 |
| 503 EMAIL_LOGIN_UNAVAILABLE／CONSENT_NOT_CONFIGURED／PARENT_GATEWAY_UNAVAILABLE | 顯示服務暫不可用，不顯示保存成功。 |

家長模組業務錯誤使用 code、message、traceId。既有 Case 錯誤可能只有 code、message，JWT Middleware 可能只有狀態，Client 需能處理這些既存格式。相同提交的手動重試保留原 Key 與原內容，成功後以回執及伺服器任務狀態更新畫面。

## 相依與共同模型

- 登入依賴 User 的 Email、NormalizedEmail、EmailVerifiedAtUtc 及相關 Mapping、有效 PARENT Role 與 Organization。醫療用最小身分查詢採獨立固定版 `2156c62`，不能據此推定家長 Email Schema 已就緒。
- 綁定依賴 GuardianContact、CaseGuardian、ParentBindingInvitation、CaseAccessService、CaseGuardianService 與 `EmailAddressIdentity`。MailKit 版本為 4.18.1。邀請建立、兌換與撤銷須一起保留指定 Email、一次性及範圍驗證。
- Consent 依賴 ConsentDocumentVersion、ParentConsentRecord、配置、文件 Hash 與有效 Guardian 範圍。重新同意、唯一鍵與歷史保存仍須政策確認。
- 問卷依賴 QuestionnaireTask／Version、Draft／Response 的作者欄位、Relationship、HashVersion、正式 EF metadata Reader、共用 Evidence、Definition 核心及真交易 Gateway。
- `ParentModuleRegistration.AddParentV53` 同時註冊登入、Consent Filter、錯誤處理與預設拒絕 Gateway，需逐項審查後納入共同 Host。Definition 註冊會呼叫此 Extension，詳見 `Services/Questionnaires/GuardianQuestionnaireDefinitionAccess.cs`。

## 與醫療固定版的已確認差異

本輪已取得並比對 `170b08e` 原始碼。本機 Downloads 與專題目錄未找到對應交接 ZIP，附件內容仍待核對。

| 項目 | 原始碼比對結果與接線方式 |
| --- | --- |
| Case DTO | 醫療端 `CaseDto.cs` 與家長端 `CaseContracts.cs` 宣告相同 CaseDto 簽章。聯集時保留一份 CaseDto 宣告，另納入家長與 Guardian DTO。 |
| Case Controller | 醫療端有 MedicalCaseReadController，家長版 CasesController 也包含同路徑 GET。需提取家長／Guardian 所需端點，避免重複路由，並核對各自角色與 Filter。 |
| 醫療身分相容性 | `170b08e` 的醫療 Controller 仍呼叫 ActorAsync。套用 `2156c62` 時逐項合併 MedicalActorAsync 與呼叫點。 |
| 家長業務 | 醫療版缺 ParentModule 與家長登入／讀題 Controller；依固定來源與相依納入。已有模型與 Mapping 需逐欄聯集。 |
| 醫療狀態與登入 | 家長來源不涵蓋醫療端完整 Status 契約與共同 Host 功能。整合需保留醫療端來源，審查 Program、DbContext 與 DTO 的聯集。 |
| 九欄建案 | 同交易保存個案／主要聯絡人／關聯、地址／Email 選填及詳細 GET 的 primaryContact 仍待實作。既有 CaseInput.Address 與 GuardianInput.Email 為必填。 |

依目前規劃，Case／Guardian 醫療業務整合由醫療端接手，家長驗證、綁定入口、Consent 與填答入口沿用家長模組。共同 Schema、Migration 與問卷交易由資料核心固定交付。

## 測試證據與剩餘交付

固定來源已有家長 V5.3 254 項、Case／Guardian／Email 225 項及前端 72 項歷史通過紀錄。測試採 SQLite／TestServer／Fake Gateway 等隔離方式，實際範圍見 `docs/11-medical-read-acceptance-20261109.md` 與對應 Harness。醫療 `2156c62` 的 26 項測試為獨立檢查，不與家長測試數相加。

本輪重新執行家長 Harness，254 項通過。另執行 `--gateway-closed-check`，177 項檢查通過，其中包含 6 項預設 Gateway 的 HTTP 檢查。兩次執行包含共用檢查，計數各自呈現。測試使用 SQLite／TestServer，未連 MySQL／SMTP。

本輪新增交接文件並發布固定來源。共同 MySQL 保存、重啟查回、資格鎖與 T1／T2、真 Bridge、院方 Consent 本文／Scope 以及九欄建案仍須後續交付。

建議核對順序為 DTO／路由去重、共同模型相容性、Host 與 DI、安全 Gate，再接真 Gateway 與隔離 MySQL 驗收。各階段記錄固定 SHA、測試環境與預期錯誤。
