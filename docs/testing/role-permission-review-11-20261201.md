# 最新交付補充（2026-12-01）

此節對照 16 的 `db157cb641df19d46efd7bbf1112610e74808e74` 審查需求，適用於本文件同筆交付 Commit。下方原審查保留為歷史紀錄，教師正式接線狀態以此節為準。

| 項目 | 狀態 | 程式依據及差異 |
| --- | --- | --- |
| 家長 Email OTP | 已實作，共同 Staging 待驗收 | `EarlyInterventionCare.Api/Services/Email/EfParentEmailVerification.cs:74`，仍為 Email OTP，須有效 PARENT／院所及驗證 Email，不要求醫療 organizationCode。 |
| 綁定及家長存取 | 已實作，復原政策待確認 | `EarlyInterventionCare.Api/ParentModule/ParentBindingService.cs:16`、`ConsentService.cs:61`，單次邀請、同院、本人有效綁定。未新增帳號。 |
| 資料使用同意 | 已實作，正式本文待院方 | `EarlyInterventionCare.Api/ParentModule/ConsentService.cs:80`，保留核准版本、Hash、生效時間與 Scope 檢查。本機文件僅供合成驗收。 |
| 教師參與選項變更 | 已實作，共同部署待驗收 | `EarlyInterventionCare.Api/ParentModule/ParentTeacherService.cs:59`，獨立變更教師選項，確認原 Consent ID／舊選項，同交易保存稽核並撤銷舊教師授權。資料使用同意紀錄保留。 |
| 家長核發教師授權 | 已實作，共同部署待驗收 | `ParentTeacherService.cs:95`，已綁定家長及教師同意、明確允許的 TEACHER Task。僅存代碼 Hash，連結以 fragment 傳碼。重新核發使該 Case 舊授權失效，配合一位主責教師。 |
| 教師登入及指定問卷 | 已實作，共同部署待驗收 | `EarlyInterventionCare.Api/Controllers/TeacherWorkspaceController.cs:23`、`ParentTeacherService.cs:123`。HTTPS、同源、限流、Secure／HttpOnly／Strict Cookie，每次重新核對家長資格、Consent、Case、Task。原 Development 固定個案流程保留獨立入口。 |
| 教師草稿、提交與回執 | 已實作，共同部署待驗收 | `EarlyInterventionCare.Api/Services/Questionnaires/TeacherQuestionnaireWorkflowService.cs:19`，沿用既有儲存核心、Revision、Idempotency。指定任務全提交後授權失效；Session 8 小時，完成回執短期可讀。 |
| 家長查看教師資料 | 已限制為完成狀態 | `ParentTeacherService.cs:40`，回傳指定任務標題與完成狀態，排除教師答案、分數、摘要、觀察與草稿。 |
| 家長登出及 JWT 即時撤銷 | 部分實作 | 清除前端 Token 並回三端入口，家長既有 JWT 的即時伺服器撤銷仍需共同決策。教師登出會撤銷伺服器 Session。 |

## 給共同整合者

- 從本次固定 SHA 整合，避免與舊家長／教師 Controller 重複接線。新增家長 `/api/parent/cases/{caseId}/teacher-invitation`（GET／POST）、`teacher-participation`（POST），以及 `/api/teacher-workspace`。
- 設定 `ParentMvp:TeacherTaskIds` 為已核准且已存在的教師任務 ID；空清單不會開放教師任務。家長原有 `TaskId`／`AdditionalTaskIds` 設定繼續使用。
- 使用現有 TeacherGrant／TeacherSession／Consent／Audit 表，本批未新增或執行 Migration。共同 Staging 須核對這些表與 Mapping、服務註冊、HTTPS Origin 和 Cookie Path。
- 院方須確認正式同意本文、適用範圍、教師選項變更政策與稽核留存。此批採獨立教師參與變更，歷史變更寫入 Audit，不覆寫資料使用同意本文。
- 本機隔離測試使用合成家長、孩子與教師任務。共同 Staging、真實院方文件及跨裝置驗收由三方後續執行。

---

# 三端角色權限審查回覆｜11 家長與教師端

審查日期為 2026-12-01。規格來源為 [16 的 v0.1 草稿](role-permission-review-v0.1.md)（`db157cb641df19d46efd7bbf1112610e74808e74`）。程式查核基準為 `codex/11-parent-mvp-contract-review` 的 `3eebe34d02e34170718bf7083520f6580d9ac948`，本機與遠端 SHA 一致。下列行號以這筆程式版本為準。

「已實作」指查到後端有對應處理及守衛。「部分實作」表示現有入口受設定、測試環境或特定範圍限制。「未實作」指這個固定版本找不到符合規格的入口。「待確認」指需要共同環境、業務決策或院方資訊。本輪採程式審查與既有測試證據核對，Staging 的部署 SHA 和實際行為另待驗收。

## 11 確認結果

| 審查項目 | 狀態 | 最新版本行為與 v0.1 差異 | 程式依據 |
| --- | --- | --- | --- |
| 家長 Email OTP 與登入（P-01） | 已實作，Staging 待確認 | 申請與驗證要求 HTTPS、同源 Origin，並有限流。挑戰有效 5 分鐘，同信箱申請至少間隔 60 秒，第 5 次嘗試或驗證成功即消耗。驗證後須有唯一且有效的 PARENT 帳號及有效院所，才簽發 `parent_auth=email_otp` 的 Bearer JWT。11 已支援指定核准信箱的 SMTP 寄送，同時保留 `.invalid` 的合成模式。 | [OTP Controller 22–37](../../EarlyInterventionCare.Api/Controllers/ParentEmailAuthenticationController.cs#L22-L37)、[OTP 服務 75–120](../../EarlyInterventionCare.Api/Services/Email/EfParentEmailVerification.cs#L75-L120)、[寄送策略 9–39](../../EarlyInterventionCare.Api/Services/Email/ParentOtpDelivery.cs#L9-L39)、[登入服務 19–43](../../EarlyInterventionCare.Api/Services/Authentication/ParentEmailAuthenticationService.cs#L19-L43)、[JWT 23–44](../../EarlyInterventionCare.Api/Services/Authentication/JwtTokenService.cs#L23-L44)、[限流 76–85](../../EarlyInterventionCare.Api/Program.cs#L76-L85) |
| 家長登出及原 JWT 失效 | 部分實作 | 登出清除瀏覽器的家長 Bearer。受保護操作仍重查現行角色、帳號、院所及 Email 驗證。登出當下撤銷已簽發 JWT 的伺服器端機制未接入家長流程。 | [家長 Session 5–11](../../EarlyInterventionCare.Api/wwwroot/parent-mvp/js/parent-session.js#L5-L11)、[登出操作 153–155](../../EarlyInterventionCare.Api/wwwroot/parent-mvp/js/parent-account-workspace.js#L153-L155)、[家長識別 34–58](../../EarlyInterventionCare.Api/ParentModule/ConsentService.cs#L34-L58) |
| 個案邀請、綁定與讀取（P-02） | 已實作，撤綁管理為部分實作 | 同院個管師可以為有效、未綁定的 Guardian／Case 關聯核發 1 小時邀請，收件條件受核准信箱設定約束。家長需有 OTP 身分及有效、未消耗且與當前 Email、Guardian 和個案相符的邀請。綁定與消耗同一交易完成。讀取限本人有效綁定且同院，並查資料使用同意。已撤綁或撤銷的資料會被拒絕。當前家長 Controller 提供綁定入口，正式撤綁、重發及復原流程仍須定義。 | [邀請入口 109–113](../../EarlyInterventionCare.Api/Controllers/ParentMvpController.cs#L109-L113)、[綁定服務 16–74](../../EarlyInterventionCare.Api/ParentModule/ParentBindingService.cs#L16-L74)、[家長可讀個案 61–68](../../EarlyInterventionCare.Api/ParentModule/ConsentService.cs#L61-L68)、[個案與聯絡資料 55–85](../../EarlyInterventionCare.Api/ParentModule/ParentTaskWorkflow.cs#L55-L85)、[撤綁拒絕案例 279–280](../../tests/ParentMvpAcceptance/Program.cs#L279-L280) |
| 知情同意 | 已實作，院方文件與生命週期待確認 | 同意限定已驗證家長與允許的帳號或個案範圍。伺服器查核核准狀態、生效時間、內容雜湊、版本及目前同意。資料使用與教師參與分開記錄，同意資料使用並拒絕教師參與時，家長仍可填自己的問卷。同版本同範圍重送相同決定會取得原紀錄，改選則回 409。正式撤回、重新同意及撤回時同步撤銷教師 Grant 尚未接入。 | [同意 API 51–68](../../EarlyInterventionCare.Api/Controllers/ParentMvpController.cs#L51-L68)、[查核文件 79–91](../../EarlyInterventionCare.Api/ParentModule/ConsentService.cs#L79-L91)、[記錄與衝突 110–148](../../EarlyInterventionCare.Api/ParentModule/ConsentService.cs#L110-L148)、[存取檢查 152–161](../../EarlyInterventionCare.Api/ParentModule/ConsentService.cs#L152-L161)、[拒絕教師參與後仍可填答 30–48](../../tests/ParentMvpAcceptance/StructuredFormsChecks.cs#L30-L48) |
| 家長任務、草稿、提交與回執 | 已實作於目前 MVP 指定範圍 | `TaskId` 加上 `AdditionalTaskIds` 可指定多份 PARENT 任務。每次讀寫仍核對角色、綁定、Consent、版本與作者。草稿用 Revision 防止覆蓋，提交後不可改填。同鍵、同內容重送回原回執，回執無答案。獨立環境同一家長可看到 SNAP、克氏、基本資料及滿意度，本輪新表單的完整流程證據涵蓋基本資料與滿意度。 | [任務白名單 20–22](../../EarlyInterventionCare.Api/Services/Email/EfParentEmailVerification.cs#L20-L22)、[任務範圍 32–53](../../EarlyInterventionCare.Api/ParentModule/ParentTaskWorkflow.cs#L32-L53)、[任務清單 93–112](../../EarlyInterventionCare.Api/ParentModule/ParentTaskWorkflow.cs#L93-L112)、[草稿與提交 145–210](../../EarlyInterventionCare.Api/ParentModule/ParentTaskWorkflow.cs#L145-L210)、[Revision 與回執 241–272](../../EarlyInterventionCare.Api/ParentModule/ParentTaskWorkflow.cs#L241-L272) |
| 家長問卷結果可見範圍 | 部分實作 | 家長可查本人提交的回執。現有家長任務清單只列 PARENT，教師任務直接讀取回 404。共同合約要求的「僅看教師是否完成」專用 API 在這個版本尚未接入。教師的逐題答案、分數、判讀、觀察及草稿維持不對家長開放。 | [任務清單 93–112](../../EarlyInterventionCare.Api/ParentModule/ParentTaskWorkflow.cs#L93-L112)、[家長回執 204–209](../../EarlyInterventionCare.Api/ParentModule/ParentTaskWorkflow.cs#L204-L209)、[教師任務負向測試 54](../../tests/ParentMvpAcceptance/StructuredFormsChecks.cs#L54)、[共同合約 61–63](../shared-contract-v1.md#L61-L63) |
| 家長發行與撤銷正式教師授權（T-01） | 未實作 | 家長 Controller 尚無建立／撤銷教師 Grant 的路由。現有共同合約已指定由有效綁定且具適用同意的家長辦理，個管師目前不能代辦。開發用 Grant 建立與撤銷是固定合成個案的測試功能。 | [共同合約 90–100](../shared-contract-v1.md#L90-L100)、[家長路由 44–120](../../EarlyInterventionCare.Api/Controllers/ParentMvpController.cs#L44-L120)、[教師開發入口 41–78](../../EarlyInterventionCare.Api/Controllers/DevelopmentTeacherWorkspaceController.cs#L41-L78)、[合成個案門檻 33–39、127–138](../../EarlyInterventionCare.Api/Development/TeacherWorkspaceService.cs#L33-L39) |
| 教師授權驗證、任務與保存（T-01） | 部分實作 | 開發工作台驗證授權碼後建立 HttpOnly、SameSite=Strict Cookie，HTTPS 下加 Secure。Session 為 8 小時，授權本身無固定到期時間，全部指定任務提交後變 USED。撤銷會停用現有會話。工作台用 EF／MySQL 保存草稿與答案，學校問卷已驗收。另一路 `/api/dev/teacher-grants` 才使用記憶體服務。非 Development 的產品管線早期回 404。 | [程式註冊 66–74](../../EarlyInterventionCare.Api/Program.cs#L66-L74)、[環境閘門 5–24](../../EarlyInterventionCare.Api/Development/TeacherAccessMiddleware.cs#L5-L24)、[Cookie 與驗證 36–72](../../EarlyInterventionCare.Api/Controllers/DevelopmentTeacherWorkspaceController.cs#L36-L72)、[授權與會話 79–124](../../EarlyInterventionCare.Api/Development/TeacherWorkspaceService.cs#L79-L124)、[提交與回執 60–106](../../EarlyInterventionCare.Api/Services/Questionnaires/TeacherQuestionnaireWorkflowService.cs#L60-L106) |
| 教師可讀範圍與提交後結果 | 部分實作 | 開發 Session 只可讀該 Grant 所列 TEACHER 任務，工作台帶有限個案摘要。無效、撤銷或到期 Session 拒絕，合法 Session 存取未列入的 Task 回 404。提交後可在最長 15 分鐘且不超過 Session 原到期時間內查同一授權回執。回執無逐題答案。正式教師可讀資料及例外由院方確認。 | [教師工作台資料 106–124](../../EarlyInterventionCare.Api/Development/TeacherWorkspaceService.cs#L106-L124)、[回執期間及範圍 87–131](../../EarlyInterventionCare.Api/Services/Questionnaires/TeacherQuestionnaireWorkflowService.cs#L87-L131)、[回執 DTO 15–17](../../EarlyInterventionCare.Api/DTOs/Questionnaires/QuestionnaireWorkflowContracts.cs#L15-L17)、[既有負向測試 102–116](../../tests/QuestionnairePhase22Harness.cs#L102-L116) |
| 醫療端讀取家長答案（交界） | 部分實作，交 07／16 核對 | `parent-result` 會查有效醫療角色、指定 Case／Task、同院與已提交的 PARENT 答案。當前程式未見另外要求結果專用 Permission 或個案指派。新基本資料含家庭與病史欄位，正式開放前須定可讀職務、個案範圍與欄位。 | [醫療讀取入口 116–120](../../EarlyInterventionCare.Api/Controllers/ParentMvpController.cs#L116-L120)、[醫療身分查核 13–26](../../EarlyInterventionCare.Api/Services/Cases/CaseAccessService.cs#L13-L26)、[答案查詢 212–224](../../EarlyInterventionCare.Api/ParentModule/ParentTaskWorkflow.cs#L212-L224) |

## 建議納入 v0.2 的差異

1. **沿用 Email OTP 作家長登入。** 草稿補上 SMTP 單一核准收件人的現況。三方另定共用環境的寄信模式、同 Email 多院所的帳號歸屬、重複信箱處理、原 JWT 撤銷與測試方式。既有 CASE_MANAGER 供醫療操作。家長和教師各走自己的身分流程。
2. **區分兩種邀請和教師 Session。** 家長綁定邀請是短效、單次且鎖定 Email／個案。教師 Grant 依既有規格不限時，指定任務全部提交或撤銷時失效。Session 單獨到期，仍有效的 Grant 可重新驗證。正式建議從已綁定家長的可信身分推導發行者與同意紀錄，限制同一 Case 的指定 TEACHER Task。由 11／16 一起確認正式發行、撤銷、重新發行、連結與稽核的契約。
3. **核對同意與撤綁後的連動。** 目前寫入會重查資格。後續需定撤綁／Consent 撤回與教師授權同步失效的更新規則，保留已提交歷史。父母或多位照顧者共用一個個案時，須決定各自可以綁定、同意及填答哪個 Task。
4. **落實最小結果可見範圍。** 家長端另設僅回教師完成資訊的後端 DTO，依目前綁定及適用同意查詢。醫療端結果的角色、Permission、Case Scope、欄位及匯出範圍由 07／16 與 11 核對。空白表單「檢查內容」與指定任務「保存／提交」維持不同驗收情境。
5. **釐清問卷退役及跨版本資料。** 現有家長任務路徑僅接受 `PUBLISHED`，[共同合約第 70 行](../shared-contract-v1.md#L70) 則規定退役版仍可完成舊任務。建議保留指定任務的歷史版本可讀寫與可查回執，另於指派入口禁止建立退役版本的新任務。[家長版本條件 48–50、104–107](../../EarlyInterventionCare.Api/ParentModule/ParentTaskWorkflow.cs#L48-L50)

## 對應既有驗收與待測項目

| v0.1 案例 | 11 的既有證據 | 共同環境待補 |
| --- | --- | --- |
| TC-02、05 | 家長清單匿名 401，普通密碼 JWT 不能充當 OTP JWT，錯碼與 OTP 重用 401。合成收碼、登入及綁定已有 HTTP／瀏覽器證據。核准信箱的既有 SMTP 測試到寄信服務受理階段。 | 指定共同部署 SHA，從實際家長入口核對寄送、收件、過期、錯誤上限與重送。 |
| TC-06、07、14 | 未綁定時個案清單為空。邀請使用一次，重送 404。已有未知 Task、跨作者與撤綁後讀回執拒絕的證據。家長嘗試讀指定的學校任務回 404。 | 用兩個已綁定不同孩子的家長驗證指定 Task、CaseId、GuardianId 交叉替換，並補跨院、停用、撤回同意和重發情境。 |
| TC-08 | 已驗兩份新家長表單由「我的問卷」進入，草稿重開、提交、回執及原請求重送。獨立 MySQL 重啟後仍可查回。 | 以正式同意文件與共用指派流程重驗。確認未同意、版本變更、撤綁及持有舊權限的提交都被拒絕。 |
| TC-09、10、11 | 學校問卷已通過本機 HTTPS、固定合成 Grant 與隔離 MySQL 填答。既有離線測試涵蓋過期、撤銷與未授權 Task 拒絕，並驗證回執不回答案。 | 用正式授權發行流程重驗，核對同 Case 非指定 Task、不同 Case、跨院與通用病歷端點均拒絕。補測撤銷後的舊 Cookie 與授權連結。 |

既有結果見 [表單整合及 MySQL 驗收](../forms-integration-20261201.md#本輪驗證)、[SMTP 驗收](../parent-smtp-login-setup-20261201.md#本輪證據與限制) 及 [家長權限測試](../../tests/ParentMvpAcceptance/Program.cs#L214-L280)。本輪未重跑共同環境。建議共同清單分開記錄軟體程式狀態、隔離測試證據與 Staging 驗收結果。

## 需要共同決定或交院方確認

- **三方**確認整合 SHA、可用路由、測試身份及資料。家長用核准的 Email OTP，教師使用合成授權碼與會話，醫療沿用已核准的職務帳號。各自記錄角色、環境及 HTTP 結果。
- **11／16**確認多家長綁定的歸屬、撤銷與重新發行，並接入正式教師 Grant、教師完成狀態 DTO 及撤回連動。**07／16**確認醫療端結果權限、個案指派範圍與符合權限的欄位。
- **院方**確認同意本文與帳號／個案範圍、監護人資格與代理例外、教師可讀的個案摘要、醫療端可讀結果及匯出範圍，以及必要的撤銷與稽核保留要求。代理簽署、代填和額外結果存取在決議前維持待確認。
