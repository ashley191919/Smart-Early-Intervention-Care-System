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
| SNAP_IV，26題 | 固定候選家長版完整匯出；詳第7節 |
| CLANCY，14題 | 固定候選家長版完整匯出；無共同DB驗收 |
| FJUH_INTAKE，141題 | 固定候選家長版含各實際題型/條件，完整匯出 |
| FJUH_SATISFACTION，38題 | 固定候選家長版含選填/條件，完整匯出 |
| FJUH_SCHOOL，63題，教師 | 固定候選教師版含長文字，完整匯出 |

2026-12-06 本輪已擴充既有 Mapper/DTO/ExcelExportService：singleChoice、multiChoice、text/textarea、date、number、enableWhen、選填未填與連續 section 均支援，見第7節。未知 schema、含糊 order/分區仍整份拒絕，不漏題成功。原始答案格式未修改。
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

## 7. 本輪增量：五類匯出、分配及 Dashboard

### Excel 實際支援與驗證

既有匯出表格、字型、列印範圍、分區、可編輯勾選與文字防公式注入均沿用；未新增另一套產檔器。以下是1628974目錄的實際角色/版本，不能推論其他角色或部署資料已具備。

| Code | 角色 | 提交版本定義樣本 | 題數 | 本輪結果 |
| --- | --- | --- | --- | --- |
| SNAP_IV | PARENT | existing-source-v1 | 26 | 完整匯出 |
| CLANCY | PARENT | existing-source-v1 | 14 | 完整匯出 |
| FJUH_INTAKE | PARENT | source-undated-20261201 | 141 | 含複選、文字/長文字、日期、數字、條件題，完整匯出 |
| FJUH_SATISFACTION | PARENT | 20220831 | 38 | 含複選、日期、條件/選填，完整匯出 |
| FJUH_SCHOOL | TEACHER | 20260930 | 63 | 含長文字，完整匯出 |

以候選 StructuredFormValidator 與實際 Snapshot 為依據：multiChoice 的 optionValue 是 JSON 字串陣列，非新陣列欄位；顯示依定義選項順序勾選，追溯欄保留儲存原文，不重排原始 JSON。日期/數字仍保留字串原文。enableWhen 僅接受先前 singleChoice 的 value/values；未啟用題仍列出並標示「不適用（條件未啟用）」；啟用選填缺答列出「未填寫（選填）」，追溯欄為空，絕不捏造答案。啟用必填缺答、停用題卻有答案、未知/重複選項或多餘答案拒絕整份匯出。這些標示是匯出顯示，不變更共同提交格式；請16確認呈現文字即可。
每 Task 的 SUBMITTED 與歷史版本關聯獨立驗證，無「全案問卷完成」前置條件。正式 Source 只能讀提交版本，不能讀測試 fixture 或最新靜態定義。本輪未新增 Source/Authorizer/Permission，NonController 保留。
`medical-excel-download.js` 提供預設停用的 scoped GET consumer/按鈕控制器，沿用 Cookie consumer；防重點擊、載入與錯誤、附件檔名/Content-Type/ZIP檔頭驗證、失敗不下載、身分/個案變更不落地舊檔。需呼叫端傳入可信 exportAllowed 與 sessionKey，不能用角色或「已提交」自行推定匯出權限。產品按鈕未啟用。瀏覽器交付下載不聲稱已寫入使用者磁碟；隔離驗收另核對實際下載 bytes。
新增 ExcelExportCatalogHarness 使用 tests/fixtures/forms-v2-1628974 的五份固定定義及合成答案，含完整/選填省略兩組，共1538 checks；逐題核對題號、文字、原始值、勾選、分區，OpenXML格式驗證與 ClosedXML 編輯重開。五份原檔另以本機 Microsoft Excel COM 開啟、修改副本、儲存並重開驗證；未更動原始輸入。樣本 TEMP/medical-excel-catalog（*-native-edited.xlsx為編輯副本）。原匯出核心1413、HTTP285 checks本輪通過。不是正式 Source/MySQL 驗收。

### 評估分配前端

`medical-assessment-assignments.js` 與 `-controller.js` 沿用第2節六條路由/DTO，未另建候選後端。接線既有名單/兩組候選/確認對話框：候選搜尋與20筆分頁、跨頁保留選擇、單人POST、整組PUT（移除須確認）、POST revoke、歷程GET、保存後GET、Revision0/uint上限、409重新載入、防重送/未知保存鎖定及身分/個案清除。
已分配 DTO 沒有姓名，候選頁尚未提供的人員顯示 evaluatorUserId，專業統計顯示未提供；不抓全院目錄、不從GUID推定姓名/資格。請16核定 scoped 身分摘要欄位或查詢方式。現核心只允許可信 CASE_MANAGER 的 case.assignment.read/manage；前端亦如此，醫師/治療師未擴權。正式 Store/資格Directory/Schema/Scope仍待第2節確認，控制器/consumer均須顯式 enabled，產品未載入。既有167核心/267 HTTP checks本輪回歸通過。

### Dashboard 最小必要共同 API（提案，待16核定，未部署/未建立Producer）

建議一條 `GET /api/medical/dashboard?filter=all|pending-contact|in-progress|completed&pageSize=20&cursor=...`，回傳同一讀取快照的 `{summary,reminders}`，避免跨兩條API保留伺服器快照的額外需求。無 body、以可信 Staff Cookie 和院所/Case可讀範圍決定母集合，拒絕客戶端傳 orgId 或 userId 擴權。提議 `case.dashboard.read` 仍待核定，沒有註冊/授予；醫師/治療師母集合待確認。401/403、400無效篩選/cursor、409過期游標要求重新查詢、503不可用；JSON/no-store，錯誤不回傳其他院所識別。

| DTO | 欄位/口徑 |
| --- | --- |
| summary | snapshotId:非空opaque字串、generatedAtUtc:UTC、total:非負整數、byStatus:{NEW,TO_CONTACT,APPOINTED,WAITING_FORM,FORM_COMPLETED,COMPLETED:各非負整數}；total必須等於六者總和，涵蓋所有授權Case，不受提醒filter/分頁影響。刪除/停用Case納入規則待16 ACK。 |
| reminders | 同snapshotId/generatedAtUtc、filter、totalCount:該filter全量提醒數、nextCursor:string或null、items:最多20筆。不是個案數，一案可有多個來源提醒。 |
| item | reminderId:來源穩定唯一字串、caseId:GUID、caseCode/displayName:授權顯示文字、caseStatus:原六狀態、casePriority:NORMAL/HIGH（須正式來源）、kind:CONTACT/APPOINTMENT/FOLLOW_UP/QUESTIONNAIRE/OTHER、title:來源安全文案、updatedAtUtc:提醒來源更新UTC、assessmentDate:明確預約日或null。只由caseId產生頁面連結，不接受後端任意URL。 |

既有 ViewModel 分類維持 NEW+TO_CONTACT→待聯繫；APPOINTED+WAITING_FORM+FORM_COMPLETED→進行中；COMPLETED→已完成。僅四按鈕；需16 ACK全量分組，不改後端狀態。高優先僅排序/標記，已完成篩選不優先排序；各頁需伺服器依優先（適用時）、updatedAtUtc DESC、reminderId ASC穩定分頁，前端只驗/整理當頁，不能製造全量排序。游標應綁定授權母集合/篩選/排序與快照，過期重新查詢。
來源待共同確認：CONTACT 是既有聯絡進度/聯絡紀錄或提醒排程，不能把每筆已完成聯絡都當待辦；APPOINTMENT 來自有效預約/異動；FOLLOW_UP 僅待處理task，終止排除；QUESTIONNAIRE 依taskId/role/round/status，教師逐題答案不需要；OTHER須有核定來源ID。去重以 kind+來源ID，不以姓名/文案；Case Priority欄位、來源updatedAtUtc、預約時間窗、逾期待辦、已完成個案是否保留提醒及時區Asia/Taipei均需16核定。禁止以Case.updatedAt充當所有來源異動時間或把單頁Case當全量。
`medical-dashboard-data.js` 是無固定路由的資料 Adapter 與顯式啟用控制器；可注入單次snapshotReader（建議），或已對齊快照的summaryReader/reminderReader。拒絕缺狀態/不一致總和、跨快照、錯誤篩選/日期/ID；沒有正式預設HTTP Producer。載入/空資料/錯誤/重查、下一頁、四按鈕及身分清除已驗。既有預約/待辦/狀態控制器僅在服務確認保存後發布 medical-case-data-changed（caseId/action，不含答案），Dashboard監聽重新查詢，返回視窗focus亦重查；失敗不發布成功通知。不自行輪詢共同環境，正式頁維持安全空狀態。

本輪新增前端單元/Mock HTTP、三項真頁隔離瀏覽器（1440×900與390×844），逐張目視截圖且無水平溢出；下載驗收核對實際bytes。測試結束還原viewport、關閉Host/獨立瀏覽器；另重跑預約/待辦/狀態瀏覽器確認更新事件相容。正式HTTP、共同MySQL、三端權限與真實資料驗收仍未執行。FAQ保留在本分支最終交付範圍。

完整前端回歸651 PASS / 0 FAIL / 0 SKIP（包含原有未提交測試），log TEMP/medical-remaining-final.txt；Dashboard/Tracking/套件針對性回歸47 PASS，分配/舊畫面/套件37 PASS。這些數字不是互斥集合，不能相加。原有26檔案以先前基準SHA256確認未改動；未變更任何正式Controller、權限、Schema/Migration或共同DB，未切換分支或push。

## 8. 2026-12-06 正式整合及交付複核（取代前節的「本輪」時點）

### 共同版本檢查

本次實際執行 `git fetch origin`，`origin/codex/16-three-way-integration-v2` 仍為 `16289747828f1ddf40385aa7c60d527c8dbae0c3`，未更新；遠端07仍為 `dc8e3c6`。本次產品來源 HEAD 為 `4a3f61dde682bd3468751714cd9ddefe3395e26d`。另取得 `origin/codex/medical-ui-sync-1202`=`187ebad`，屬另一UI來源，不作為新共同契約或Preview部署證據。`133126394a7b479170430c15a68474c0bd7ec373` 僅保留為使用者提供的原Preview版本；本輪沒有部署端URL／實際執行SHA的證據，不能宣稱候選的動態指派已部署。

### 正式 API 啟用條件檢查

本輪沒有新增正式依賴，沒有可直接解除Gate的新功能；下表是共同候選原始碼核對，不是共同MySQL／HTTPS驗收。

| 功能 | 已有條件與仍須整合的項目 |
| --- | --- |
| 家長邀請／綁定 | 候選有邀請API、EF持久化與可信醫療身分／Case Scope；07 `56ab106` 已串接。仍須確認部署、ParentMvp啟用、HTTPS／Cookie／CSRF及測試Guardian；DTO缺綁定狀態，不能以邀請建立推定已綁定。 |
| 個案編輯 | 保留 `1c44084`；共同缺核定PUT、nullable nationalId更新及原始個資讀寫授權。 |
| 聯絡紀錄 | 保留 `8e86097` consumer及既有EF實作；共同缺contact_records、可信Tracking Authorizer／正式註冊。 |
| 預約 | 保留 `3314f69`；共同缺appointments／appointment_changes、授權及有效預約規則ACK。 |
| 後續待辦 | 保留 `34d1895`；共同缺follow_up_tasks、來源聯絡複合FK／唯一性及授權。 |
| 狀態／歷程 | 保留 `5847aa6`；共同已有歷程表，Status及History Authorizer仍DenyAll；自動FORM_COMPLETED仍缺提交Workflow交易Adapter。 |
| 問卷指派 | 候選有動態版本／指派API及EF Store，07 `dcde5d4` 已串接；仍須確認UseDynamicQuestionnaireTasks、實際部署與同源可信Staff Cookie／Case Scope，不能當作已在Preview啟用。 |
| 完成度 | 舊completion路由仍限Development固定Case，缺一般案正式Scope與完成度契約。 |
| 家長／教師結果 | 家長已提交結果API及EF已有，07 `31f88ee` 已串接；仍缺提交版本內容的授權讀取、一般案適用條件確認及教師醫療結果API。家長查教師僅可回完成狀態專用DTO。 |
| 評估分配 | `84e14af` 前端及既有核心／HTTP完整保留；缺EF Store／Entity／Mapping、資格Directory、可信Authorizer、Permission及共同Migration，NonController保留。 |
| Excel | `07ab059` 保留；缺正式Source／Authorizer、匯出Permission及姓名揭露規則，NonController保留。 |
| Dashboard | `279b71d` Adapter保留；第7節全量snapshot／提醒提案尚未核定或提供Producer，不能以分頁Case或Demo代算。 |

### Excel 最終檢查

五份fixture逐位元組比對候選 `wwwroot/forms/catalog.json` 所列定義全部一致，仍只涵蓋第7節的五個角色／版本組合，**不是正式DB全部PUBLISHED版本的清冊**。尤其不能由家長SNAP_IV／CLANCY推論所有教師版及歷史提交版本已驗收；16須提供正式版本清冊、不可變Snapshot與可追溯的已提交Response／Task，逐版本驗證，不支援者維持422整份拒絕。

重跑Catalog 1538 checks：完整／省略選填兩組、逐題原始值與文字／勾選／分區、無公式、OpenXML合法性、既有列印格式與ClosedXML編輯保存重開均通過。核心1413、HTTP285 checks通過，涵蓋Task／Response／Version歸屬、提交狀態、逐份下載及越權拒絕。Mapper讀傳入Version.DefinitionSnapshot；尚無正式Source，不能據此宣稱真實提交答案／歷史版本讀取正確。Microsoft Excel COM原生開啟為前輪證據，本輪未重跑。正式HTTP、撤權競態與共同MySQL須另驗。

### 最終畫面檢查

隔離Edge執行FAQ、可信邀請consumer、個案編輯、聯絡、預約、待辦、狀態、分配、問卷指派、家長結果、Excel下載、Dashboard共12支既有瀏覽器腳本，最終各自exit 0；1440×900／390×844、關鍵操作／對話框邊界依各腳本驗證。分配腳本首次在整批執行時exit 1且無診斷輸出，單獨重跑通過，保留為一次未解釋的程序不穩定，不稱零失敗執行歷史。

另以既有角色隔離Host檢查8頁×個管師／醫師／治療師共24個組合，以及登入／忘記密碼／重設密碼／邀請確認4頁，記錄document與main高度，1440×900均無橫向溢出。醫師／治療師不能直接編輯、分配或開啟管理頁；此Host使用既有候選能力，不能取代正式RBAC。舊角色Host的Dashboard／指派頁仍為拒絕狀態，對應新consumer由前述專用隔離腳本驗證。所有腳本清除臨時viewport並關閉獨立瀏覽器與Host。

FAQ六題及互動、綁定卡片、編輯／Tracking／分配／問卷結果／Excel入口均保留。Dashboard專用驗收確認只有「全部、待聯繫、進行中、已完成」四按鈕；後端六狀態不變，優先程度僅排序／標記。

**尚不通過正式產品畫面交付**：目視發現舊Demo路徑的case-detail／case-detail-empty仍有展示說明、Demo更新日期；其他舊編輯／指派／邀請頁亦保留展示文案及記憶體操作。這些不是新增正式頁面，也不能只刪文案後聲稱登入或保存成功。須16確認正式入口一律使用可信API路徑，排除舊Demo入口；未接正式API的操作維持停用。此輪依「不重複開發、保留既有成果」未重寫舊Demo模組，未把隔離畫面通過算成正式產品呈現通過。

### Commit 與檔案交付檢查

`dc8e3c6..4a3f61d` 共18筆、93個新增／修改路徑；增量是2個Controller、2個DTO檔、3個匯出Service／port檔、31個前端檔、8個文件、46個測試／fixture檔及1個打包allowlist；無新增Entity或Migration。完整清單用 `git diff --name-status dc8e3c6 4a3f61d` 取得，不複製另一份大型清冊。

| 16應納入的07 Commit（依序，整組審查） | 交付內容 |
| --- | --- |
| `cefa3d4`、`bf26a5b` | 分配／Excel gated HTTP與隔離測試 |
| `71b2ba7`、`7490c60`、`fd22467` | FAQ、綁定consumer與卡片 |
| `1c44084`、`8e86097` | 個案編輯／聯絡consumer |
| `56ab106`、`31f88ee`、`dcde5d4` | 核定邀請、家長結果、動態問卷指派 |
| `3314f69`、`34d1895`、`5847aa6` | 預約、待辦、六狀態／歷程consumer |
| `eca3ddd`、`07ab059`、`84e14af`、`279b71d`、`4a3f61d` | 契約、五類Excel、分配前端、Dashboard及補充契約 |

共同候選沒有07既有Tracking／Assignment／Export後端目錄；不能只取上述18筆而漏掉基準前相依。16另須按檔案核對 `1399ad2`（Excel核心）、`6d2bfd4`（聯絡Entity／Mapping／Store／Controller）、`a53f8c9`（預約與歷程）、`170b08e`（待辦）、`5c9cf7d`（分配核心）。保留共同Program／DbContext／Migration，由16統整必要Mapping及註冊，禁止整份覆蓋共同模型。

從共同祖先 `f642ec8` 比較兩側變動，有87個重疊路徑，其中本18筆增量涉及7個：`case-detail.html`、`case-detail-empty.html`、`form-assign.html`、`js/form-assign.js`、`js/medical-case-detail.js`、`js/medical-task-view.js`、`staff-login.html`（均在wwwroot）。另需審查既有Program／DbContext／Case／Guardian／Auth／權限及前端基礎差異。這是潛在整合衝突清單，未執行merge／rebase／reset／切分支，也未宣稱已解衝突。

### 原有26檔及打包／敏感資料檢查

| 分類 | 檔案與交付影響 |
| --- | --- |
| 家長端另案成果，須原負責人確認 | 已修改 `wwwroot/parent-workspace.html`、`css/parent-workspace.css`、`js/parent-workspace.js`；未追蹤 `js/parent-invite-modal.js`、`js/vendor/qrcode-generator/{qrcode-2.0.4.js,LICENSE}`，共6檔。三個已修改檔依賴新modal及QR資產／授權，若納入家長交付須成組提交；不是本醫療靜態包相依。 |
| 家長端另案驗收文件／工具 | `docs/parent-invite-modal-20261201.md`、`tests/ParentInviteModalBrowserSmoke.cjs`、`tests/ParentInvitePreviewServer.cjs`，共3檔，隨家長功能決定，非本醫療執行相依。 |
| Demo展示，排除正式交付 | `demo/medical-recording/`七檔、`docs/medical-recording-{demo,export,roles}-20261202.md`三檔、`tests/MedicalRecording{Demo,Export,Roles}.test.cjs`三檔，共13檔。含固定展示帳密與合成個資，不能當正式帳號／可信授權；本輪未在文件複製明碼。 |
| 既有整合工作文件 | 已修改 `docs/v5.3/integration-manifest.md` 及未追蹤 `docs/v5.3/07-01-medical-minimum-api-contract.md`，共2檔。前者引用後者，若另案交付需成組審閱；不作為本輪最新交付狀態，未代改／提交。 |
| 個人／本機產物，排除正式交付 | `docs/database/init-0-to-04.generated.sql`、零位元組檔 `git`，共2檔。SQL不納入共同Migration／不執行；均原地保留。 |

原26檔逐檔SHA256於本輪前後一致，未清除、覆蓋、暫存或提交。新增93路徑與未追蹤文字檔掃描未命中私鑰／常見token格式；不代表完整秘密或真實個資鑑識。檢視識別資料為既有合成fixture；沒有可用正式憑證的確認證據，固定Demo帳密與測試資料不得進正式資料庫。publish未發現pfx／pem／key檔。

82項靜態allowlist全部已追蹤且打包完整；由純HEAD `git archive` 解至TEMP後可獨立打包，無原26檔相依。工作樹與archive包16個檔案hash差異皆僅CRLF／LF，正式交付以同一乾淨來源重新產生manifest，不混用hash。
**直接ASP.NET publish目前工作樹會帶入前述6個未提交家長端檔案**；本輪TEMP publish僅驗證產物，不能交付。正式包須由16整合後的乾淨提交建立，部署設定使用API模式，不能直接使用本機 `medical-config.js` 的demo設定；打包器已將API模式設為預設。

### 實際測試與交付結論

- 目前工作樹 `node --test tests/*.test.cjs`：651 PASS／0 FAIL／0 SKIP；純HEAD archive同指令：624 PASS／0 FAIL／0 SKIP。差27項來自原未追蹤的三份MedicalRecording測試，不能將651視為乾淨提交可重現的測試數。
- Excel Catalog 1538、核心1413、HTTP285；分配核心34/34情境／167 checks、HTTP267 checks，全通過，各集合不相加。Catalog編譯有既有測試fake欄位CS0649警告。
- `dotnet publish --no-restore -c Release` exit 0；82項allowlist在publish均存在；API靜態包與乾淨來源包各82項。`git diff --check`通過。
- 本輪證據、完整93路徑／87個潛在重疊路徑／原26檔hash及測試logs位於 `%TEMP%/medical-delivery-20261206/`；Excel logs位於 `%TEMP%/medical-delivery-excel-{catalog,http,core}.log`，xlsx在 `%TEMP%/medical-excel-catalog/`。TEMP屬本機驗收產物，不加入正式包。
- 本機審查與交付清單準備完成；**共同整合、正式啟用與最終產品畫面驗收未完成，尚不能宣稱可正式交付**。沒有共用依賴可供新增接線，因此停止新增候選模組。本輪只更新此補充契約，既有功能與所有安全Gate保留。
- 以2026-12-10 23:59（臺灣時間）完成必要功能為目標，16須先確認：固定整合SHA與Preview URL／部署SHA；上表API／Schema／可信授權缺項及Migration；全部發布／已提交版本清冊與Source／Authorizer；分配Directory／資格／人數／顯示摘要；Dashboard口徑；角色Case Scope；同源HTTPS／隔離MySQL及經確認可操作的合成Case／Guardian。收到後才進行對應正式串接與可追溯驗收，不自行核發共同邀請碼。
