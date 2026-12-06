# 07 API 與 Schema 補充契約

2026-12-06；供 11/16 契約確認，**不代表未完成模組已部署或本次交付程式碼**。
基準：共同候選 `16289747828f1ddf40385aa7c60d527c8dbae0c3`、Preview `133126394a7b479170430c15a68474c0bd7ec373`；07 `feature/medical-backend`。
依據本次使用者提供的 A/B 分類與欄位、固定候選原始碼及既有 07 模組。該 Git tree 未含同名「共同開發API與Schema契約.md」或期末分工公告；此處不冒稱已讀到未提供的原檔。若另有核定版本，請提供路徑/SHA 以核對差異。

## 1. A/B 接線與版本邊界

| 功能 | 本輪接線／精確缺項 |
| --- | --- |
| A 家長邀請 | `POST /api/cases/{caseId}/guardians/{guardianId}/invitations`，無 body，200 `{invitationId,invitationCode,expiresAtUtc}`。沿用原 consumer/controller，僅 API 詳細頁、可信目前 CASE_MANAGER、API primaryContact.guardianId 可啟用；StaffAuth.cookieFetch 先取 csrf，再送同源 Cookie/CSRF。約一小時期限、409 防重、401/403/404/503、離頁/身分失效清碼。未自動操作共同環境 SYNTH-V2-001。 |
| 綁定狀態 | Case/primaryContact DTO 沒有正式 BoundAt/綁定狀態；核發成功不代表已綁定。請 11/16 提供狀態欄位與多家長語意。無自行新增撤銷/重發路由。 |
| A Case/Guardian | 沿用 GET cases、GET cases/{id}、POST cases、GET guardians 與既有 Session 初始化修正。GUID、Case/Guardian Revision 分離、Revision0、nullable 及兩種建案模式回歸通過；未重寫 Producer。07 本機 Host 不等於共同 7 Migration Host。 |
| A 家長結果 | `GET /api/cases/{caseId}/tasks/{taskId}/parent-result`，200 `{responseId,caseId,taskId,questionnaireVersionId,submittedAtUtc,answers:[{questionId,optionValue}]}`。只從已提交家長 Task 提供結果入口；維持 Preview 設定 Task 限制，不承諾所有一般案。 |
| 結果缺項 | 現回應無提交版本 DefinitionSnapshot/題目文字/選項標籤/填答人/補充觀察/計分；頁面忠實顯示 ID 與原始 value，不用最新靜態題庫補題。請 16 核定提交版本內容的授權讀取方式，教師醫療結果 API 另缺。 |
| B 問卷指派 | GET cases/{id}/questionnaire-versions → `QuestionnaireSummary[]{questionnaireId,questionnaireCode,title,versions:[{questionnaireVersionId,respondentRole,versionNumber,versionStatus}]}`；GET tasks → `CaseTaskResponse[]`；POST tasks body `{questionnaireVersionId,respondentRole,assignmentRound,isRequired}`，201 回 `taskId,caseId` 與四個輸入欄位、taskStatus=PENDING。 |
| B 限制 | 遵循 1628974 的 CASE_MANAGER、可信 Staff Cookie/HTTPS/Case 範圍。只選 PUBLISHED，role=PARENT/TEACHER，round=1..int.MaxValue，required=boolean；400/401/403/404/409 ASSIGNMENT_EXISTS/不明結果處理。逐張 POST 不宣稱批次原子性，成功 taskId 保留，不以名稱當鍵。候選尚未部署；本輪只 Mock HTTP/瀏覽器驗收，待 16 部署後驗共同 MySQL/三端。 |
| 前階段阻塞 | Case PUT 不在共同候選 CasesController；保留 1c44084 候選，須核定 nullable nationalId 更新與原始欄位授權。UC-06 仍缺共同表/可信 Tracking Authorizer，保留 8e86097，不正式掛載。 |

## 2. 評估人員分配（沿用 cefa3d4 / 5c9cf7d）

共同 prefix `P=/api/cases/{caseId}/assessment-assignments`；目前 `[NonController]`，以下是既有 HTTP 邊界，**不是已部署 API**。

| Method／路徑 | Request | 200 Response |
| --- | --- | --- |
| GET P | 無 body | AssignmentSetDto `{caseId,revision,current,history}` |
| GET P/candidates | search?、page=1、pageSize=20 | EvaluatorCandidateDto[] `{userId,displayName,professionalType,specialty}` |
| GET P/history | 無 body | `{caseId,revision,history}` |
| PUT P | `{evaluatorUserIds:Guid[],expectedRevision:uint}` | 新 AssignmentSetDto |
| POST P | `{evaluatorUserId:Guid,expectedRevision:uint}` | 新 AssignmentSetDto |
| POST P/{assignmentId}/revoke | `{expectedRevision:uint}` | 新 AssignmentSetDto |

`AssignmentItemDto`：assignmentId、evaluatorUserId、assignedByUserId、assignedAtUtc、assignedRevision、revokedByUserId?、revokedAtUtc?、revokedRevision?。無分配集合 Revision0 合法；集合 Revision 與 Case status revision 不共用。
沿用 AssignmentService/IAssignmentService、IAssignmentStore/IAssignmentTransactionCoordinator（Read/Open→Stage→Commit）、IAssignmentAccessAuthorizer.GetContextAsync、IAssignmentPersonnelDirectory.ListAsync/FindAsync；HasActiveAssignmentAsync 只是資格/有效區間條件，不能替代操作 Permission 或 Case Scope。
現核心讀取限可信 CASE_MANAGER + `case.assignment.read`；管理另需 ManagerQualified + `case.assignment.manage`。兩 Permission 尚未授予角色/正式註冊，ADMIN 不自動放行；醫師/治療師候選需同院有效 MEDICAL_STAFF + QualifiedEvaluator，不從顯示名稱推定資格。
**建議待核定的 Schema，未產生 SQL/EF/Migration**：每 Case 一筆分配集合（case_id、organization_id、revision），另保存分配區間（assignment_id、case/org/evaluator、assigned actor/time/revision、revoked actor/time/revision）；同案同 evaluator 最多一筆有效區間，保留解除歷史，索引 Case/有效狀態與 evaluator，FK 及同院約束由 16 統整。首次分配鎖 Case，整份集合/歷程/版本原子保存；資格/授權重查與 Store 交易協調。
缺正式 EF Entity/Mapping/Store、可信資格名錄、Authorizer、DI/Policy 接線及共同 Migration。預設允許零人/多人，人數上限與醫師/治療師是否可查分配名單待核定。
既有錯誤：400 輸入/不合格人員；401；403；404 不可見 Case/Assignment；409 Revision/重複/已解除；503 Directory/Scope/Store/保存不可用。HTTP envelope `{code,message,traceId}`，challenge 可能無 body。
歷史證據：AssignmentHarness 34 情境/167 checks；AssignmentHttpHarness 267 checks，均隔離測試。詳見 docs/assignment-core-phase1.md、docs/assignment-api-phase2.md。

## 3. Excel HTTP（沿用 bf26a5b / 1399ad2）

`GET /api/cases/{caseId}/tasks/{taskId}/export.xlsx`，無 Request body；200 XLSX bytes，Content-Type `application/vnd.openxmlformats-officedocument.spreadsheetml.sheet`、attachment、no-store、nosniff。目前 `[NonController]`，正式按鈕未啟用。
檔名 `{caseCode}_{questionnaireCode}_{role}_R{round}_v{version}_{UTC}_{responseId}.xlsx`；來源片段沿用32字ASCII allowlist，完整名稱<=240、無姓名/憑證/路徑/CRLF。不因整個個案尚有待填表單而拒絕單份已提交 Task。
沿用 QuestionnaireExportMapper、IExcelExportService/ExcelExportService、QuestionnaireExportDocument/QuestionnaireExportQuestion/QuestionnaireExportSection、QuestionnaireExcelFile；不是另寫產檔器。
**Source 必須讀真實已提交資料**：授權 Case/Org、Task、QuestionnaireResponse、Task/Response 對應的不可變 QuestionnaireVersion.DefinitionSnapshot 與 Questionnaire。核對 caseId/taskId/responseId/questionnaireVersionId、SUBMITTED 與時間/答案一致性，不用 draft/最新版本/靜態題庫/前端答案替代，不匯回修改原答案。
`IQuestionnaireExportAccessAuthorizer.AuthorizeAsync` → `{actorUserId,organizationId,caseId,taskId,includeChildName=false}`；`IQuestionnaireExportSource.ReadAsync(scope)` → scoped CaseCode、Questionnaire、Version、Task、Response?、另授權 ChildName?。兩介面無正式實作/DI。需可信當前帳號/院所/已核定匯出能力/個案所有權或有效分配/Task 歸屬；回傳前重查。兩次檢查不等於已解決真實交易撤權競態。家長/教師不得走醫療匯出讀教師答案。
錯誤 `{code,message,traceId}`：400 INVALID_INPUT；401；403；404 TASK_NOT_FOUND；409 TASK_NOT_SUBMITTED；422 QUESTIONNAIRE_FORMAT_UNSUPPORTED / EXPORT_TEXT_TOO_LONG / EXPORT_TEXT_INVALID / EXPORT_LIMIT_EXCEEDED；503 AUTHORIZATION_UNAVAILABLE / EXPORT_DATA_UNAVAILABLE / EXPORT_UNAVAILABLE。不得將422改成漏題成功。

| 共同五類表單 | 既有匯出能力 |
| --- | --- |
| SNAP_IV，26題 | forms-v2 完整單選、無條件、明確一致 order/section 的限定子集可匯出；每角色不同版本/Task/Response |
| CLANCY，14題 | 同上；本輪沒有共同 DB 實際匯出 |
| FJUH_INTAKE，141題 | 含其他題型/條件；不能宣稱整份已支援 |
| FJUH_SATISFACTION，38題 | 含其他題型/選填；不能宣稱整份已支援 |
| FJUH_SCHOOL，63題，教師 | 含其他題型/條件；不能宣稱整份已支援 |

單選限定子集及明確連續 section 已有；multiChoice、text/textarea、date、number、enableWhen、選填未填、分區來源衝突/未知 schema 尚未支援，整份422。需 11/16 ACK 複選順序、日期/數字原文、未啟用/選填表示及提交版本題號；未來擴充匯出專用 DTO，不另改共同答案格式。
匯出 DTO 現有 ResponseId，但尚未獨立帶 TaskId/QuestionnaireVersionId；如需檔內增加來源識別欄位，一併確認，不假稱既有檔案已含。
歷史證據：核心1413 checks；samples模式1691（包含重疊，勿相加）；HTTP/forms-v2 275 checks。詳見 docs/excel-export-http-phase2.md。需16提供可信 Source/Authorizer、匯出 Permission/角色/姓名揭露規則及共同資料讀取協定後才可解除 gate。

## 4. UC-06/07/08/09 已有路由與 DTO

共同 prefix `C=/api/cases/{caseId}`；下列沿用現有07模組，沒有重寫後端。UC-07/08/09 consumer 本輪完成隔離接線，產品未掛載。

| 模組 | Method／路徑 | Request／Response、Permission |
| --- | --- | --- |
| 聯絡 | GET/POST C/contact-records | GET page/pageSize→ContactRecordDto[]；POST `{contactDate,contactTime,contactMethod,contactTarget,contactResult,note}`→201 DTO；`case.contact_record.read/create` |
| 預約 | GET/POST C/appointments；PUT C/appointments/{appointmentId}；POST .../{id}/cancel | GET 陣列含 history；新增四欄 assessmentDate/time/type/note→201 AppointmentDto；編輯四欄+expectedRevision，取消只 expectedRevision→200 DTO；`case.appointment.read/write` |
| 待辦 | GET/POST C/follow-up-tasks；PUT .../{id}；POST .../{id}/complete 或 /cancel | GET page/pageSize/status?→FollowUpTaskDto[]；新增 taskName/type/dueDate/priority/note/sourceContactRecordId?→201；編輯前五欄+expectedRevision；完成/取消只 expectedRevision→200 DTO；`case.follow_up_task.read/write` |
| 狀態 | GET C；PATCH C/status；GET C/status-history | PATCH `{newStatus,reason}`→caseId/oldStatus/newStatus/changedAtUtc/historyId/reason；無虛構 Revision。歷程 page/pageSize→caseId/page/pageSize/totalCount/items；`case.status.update`、`case.status_history.read`；reason 可見性由 History Authorizer 判定 |

AppointmentDto：appointmentId/caseId、assessmentDate/time/type/note、SCHEDULED/CANCELLED、revision、created/updated actor/time、history。歷程每筆 changeId/appointmentId/changeType/before/after/changedBy/time/revision；取消後保留。單一有效預約規則須共同 ACK。
FollowUpTaskDto：followUpTaskId/caseId、taskName/type/dueDate/priority/status/note/sourceContactRecordId、revision、created/updated actor/time、isOverdue。類型 CONTACT/APPOINTMENT/FORM；PENDING→COMPLETED/CANCELLED 終止後不可再異動。舊逾期日不變可編輯，新增/改日期不可早於臺灣今天。
六 Case 狀態保留；人工只 NEW→TO_CONTACT→APPOINTED→WAITING_FORM，及 FORM_COMPLETED→COMPLETED；WAITING_FORM→FORM_COMPLETED 僅可由核驗當輪問卷完成的 Workflow 交易處理。不可表單一完成即結案。Workflow 正式 Store/提交交易 Adapter 尚缺。
共用錯誤400/401/403/404/409/5xx均拒絕成功；POST網路/5xx/不合法成功視為結果未知，不自動重送；已保存但重查失敗分開提示。UC07/08 Revision>=1，Case/Assignment Revision不混用。

## 5. 共同 Schema 差異與 16 決議項

已唯讀核對1628974：7筆Migration（不含Designer/Snapshot）、Snapshot 22張業務表。這是Git來源核對，不是讀取部署DB的結果。

| 表／範圍 | 與22表差異／待確認 |
| --- | --- |
| contact_records | 共同Snapshot沒有；本地Entity/Mapping/EF Store已有。確認case/actor FK、caseId+contactRecordId來源複合鍵、索引/備份/回填。 |
| appointments、appointment_changes | 共同沒有；確認Case有效預約computed unique、狀態/Revision CHECK、快照與歷程FK/版本unique、並行/回滾。 |
| follow_up_tasks | 共同沒有；確認source_contact_record_id+case_id複合FK、來源唯一（終止仍保留）、types/priority/status CHECK、revision及查詢索引。 |
| case_status_histories | 共同已有；仍需核對Mapping/原因可見性與可信讀寫Scope，不另重建表或Migration。 |
| 分配集合/區間 | 共同與07均無正式EF表；依第2節共同設計，不能把Domain Record直接當EF Entity。 |

對照本地Mapping，另有共同才具備的 parent_email_otp_challenges、parent_consents、consent_document_versions；本地Snapshot仍15表/4 Migration，不應直接把07啟動Host指向共同DB，也不能僅新增四表就宣稱完整對齊。須16統整模型、nullable Case/Guardian欄位、Snapshot與升級順序，07不新增/執行Migration。
UC06/07/08共同候選尚無Controller；07 Host Tracking Authorizer仍DenyAll，Status/History在共同候選及07亦DenyAll。請11/16提供當前有效User/Org/角色/Permission及Case ownership/分配的可信Authorizer，並決定醫師/治療師是否只能讀有效分配個案。僅同院或只有role claim不等於操作授權；不得直接解除DenyAll或註冊測試替身。
Dashboard全量統計/提醒feed/六狀態彙整/日期時區/去重契約仍缺；不以分頁Case或Demo數量代替。前端四按鈕與優先排序保持原樣。

## 6. 本輪證據與下一步

- 全工作樹前端：628 PASS / 0 FAIL / 0 SKIP（含原有未提交測試）；log TEMP/medical-next-node-results.txt。
- UC07 381、UC08 449、Status Controller 8、History Query 12、Workflow 66 checks本輪實際通過；全為隔離替身/SQL翻譯或離線核心，非共同MySQL驗收。
- 邀請、家長結果、B指派、預約、待辦、狀態：1440×900/390×844隔離Edge瀏覽器通過；邀請/B指派用真StaffAuth consumer驗CSRF，僅loopback Mock。不自動核發/消耗SYNTH-V2-001；共同測試Guardian/Email/時機須使用者確認。
- 請16先ACK分配/匯出ports、四張Tracking表與授權、部署B候選；11/16提供Case PUT、結果提交版本內容、綁定狀態/Email政策、同源HTTPS/隔離MySQL及可追溯測試資料。正式HTTP/MySQL/三端驗收均另列，不以本文件或Mock PASS代填。
