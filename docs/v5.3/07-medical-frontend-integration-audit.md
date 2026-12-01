# 07 醫療端前端最終整合盤點與交付報告

盤點日期：2026-12-01（Asia/Taipei）。負責範圍：07 醫療端前端、Dashboard、個案管理、Workflow 與 API 消費端。

**交付結論：保留 07 現有 Dashboard、個案管理 UI、登入及操作流程，以逐檔更新接入 16 的共同後端；不能用舊 Staging 畫面整包覆蓋。現有成果可交付前端及契約測試，但不等於共同 Staging、正式登入、真 MySQL、Workflow 或 Dashboard 正式資料已驗收。**

本次只新增本報告；未修改產品 HTML／CSS／JS、後端、Migration、資料庫、部署或 Git 歷史。未執行 fetch、pull、commit、push、merge、rebase、cherry-pick，也未開啟 Staging 或取得真實個資。已閱讀 `AGENTS.md:1` 及 `docs/shared-contract-v1.md:1`；舊文件的日期、阻塞與通過紀錄皆只作歷史證據，當前程式優先。

## 證據讀法與驗收等級

- `W/` = `EarlyInterventionCare.Api/wwwroot/`；`B/` = `EarlyInterventionCare.Api/`。下列皆為專案根目錄相對路徑及一開始為 1 的行號。
- 無版本前綴的行號均屬本次 HEAD；`S:` 代表固定共同後端 `36a2207f399192802b8bf18dabf8be5d2a7e7e84` 的 **Git blob 行號**，使用 `git show SHA:路徑` 閱讀，未必存在於本工作目錄。
- Demo／fixture：HTML、JS 靜態陣列或開發資料；本頁操作：只處理已載入資料；Mock HTTP：真的發 HTTP 到 Node 合成服務，但未執行 ASP.NET Core 認證、Scope、MySQL。
- API consumer：前端已有正式路徑與回應驗證；API producer：固定後端存在 Controller／Service。兩者都不自動代表部署、持久化或共同驗收成功。
- 本次沒有共同 Staging 實際驗收項目可標為 PASS。既有入口報告也明示部署 SHA／資產未取得，見 `docs/v5.3/07-cross-role-login-navigation-audit.md:5,99,127`。本次使用者提供的「先前來源 SHA」只能證實來源樹，不能證實目前部署內容。
- 不存在的 API 沒有可引用的實作行號；負向結論是對固定版本 Controller／DTO／Program 的列舉結果，並引用相鄰實作邊界，不杜撰路徑或行號。

## 一、版本與 Git 確認

### 1.1 目前分支、HEAD 與遠端

|項目|本次查核結果|
|---|---|
|工作目錄|`C:\Users\Sy\source\repos\Smart-Early-Intervention-Care-System`|
|分支|`feature/medical-backend`|
|HEAD／先前固定 SHA|`8da655e4e2e69bcf010af5db83ea43ede3e70d75`，完全相同|
|共同後端 S|`36a2207f399192802b8bf18dabf8be5d2a7e7e84`，本機物件可讀|
|先前 Staging 醫療端來源|`349500767d598c65cf7d0cef76bb2f2584b582c8`，本機物件可讀|
|origin|`https://github.com/ashley191919/Smart-Early-Intervention-Care-System.git`|
|本機追蹤 ref|`origin/feature/medical-backend` = HEAD；`git rev-list --left-right --count HEAD...origin/feature/medical-backend` = `0 0`|
|即時遠端查詢|`git ls-remote origin refs/heads/feature/medical-backend refs/heads/staging` 回傳 medical 分支完整 SHA = HEAD；未回傳名為 `staging` 的分支，**不代表沒有其他分支或部署環境**|
|最新產品前端提交|`c4847cd3182c4410b40bae4f8a7e7ec350abd937`，`feat(medical): connect case creation to shared backend contract`|

上述為本次 Git 指令輸出，不是依文件推定。`git diff --name-only HEAD -- EarlyInterventionCare.Api/wwwroot` 及該目錄未追蹤清單均為空：**目前醫療端 HTML／CSS／JS 已提交，無未提交產品相依檔案**。HEAD 相對 `3495007…` 只新增跨角色盤點文件、修改 `tests/StaffLoginEntry.test.cjs`；整個 `wwwroot` 無差異。`3495007…` 本身修改五個測試／Preview Server 檔，提交訊息中的 integration 不能當作 Staging 真服務通過證據（`tests/MedicalPhase1Contract.test.cjs:12,33`）。

### 1.2 開始時 git status 與未提交相依

```text
 M docs/v5.3/integration-manifest.md
?? docs/database/init-0-to-04.generated.sql
?? docs/v5.3/07-01-medical-minimum-api-contract.md
?? git
```

`integration-manifest.md` 既有 diff 為新增 16 行。本次保留全部既有變動，不納入產品發布或一併暫存。未追蹤的 `07-01` 是契約文件，**不是已提交的交付依賴**，且其 `:35` 附近仍寫 nationalId/address 不接受 null，已被當前 `W/js/medical-api.js:49-60` 的 nullable 實作取代；不能照舊文件反向修改 consumer。SQL 為既有生成檔，不納入本次整合，不執行；名稱為 `git` 的未追蹤檔不是本次依賴，也未讀取內容。

新增本報告後預期只多一筆 `?? docs/v5.3/07-medical-frontend-integration-audit.md`。整合必要的程式相依詳見第七節及附錄 A。

## 二、Dashboard 功能與資料來源

入口 `W/staff-dashboard.html:216-220` 載入 config → API client → StaffAuth → Dashboard → Header。根設定仍為 `caseSource: "demo"`（`W/js/medical-config.js:2`）。登入 Session 與 Dashboard 資料來源是兩件事，不能因通過 `/me` 就將靜態資料當作正式統計。

|功能|目前 Demo／fixture 與函式|Mock HTTP／正式 API 現況|正式化缺口|
|---|---|---|---|
|個案狀態統計|`W/staff-dashboard.html:89-94` 四格寫死；未由 Case 清單計算|沒有 Dashboard Mock HTTP producer，沒有 Dashboard 摘要呼叫；API 模式在 `W/js/staff-dashboard.js:24-35` 全改「未提供」|需可信 Scope 的全量彙總及狀態口徑|
|個案總數|HTML `:90` 固定 24|非 Case GET total，不能用本頁長度代替|摘要 totalCount，含可見範圍與時間基準|
|待聯繫數量|HTML `:91` 固定 5|同上|先確認 NEW 是否算待聯繫|
|進行中數量|HTML `:92` 固定 8|同上|先確認 APPOINTED／WAITING_FORM／FORM_COMPLETED 等分組|
|已完成數量|HTML `:93` 固定 11|同上|「已完成」是否只指 COMPLETED，不得等同表單完成|
|近期追蹤與提醒|HTML `:115-205` 八列靜態提醒；JS `:40-63` 讀 dataset|不是 Mock HTTP；API 模式清空列表，沒有正式提醒 feed|需跨 Case 追蹤／預約／Task 等來源聚合、可讀 Scope、去重規則|
|優先程度|HTML `:115,127,151,163` 的 `data-case-priority`；JS `:43,57-58`|僅 Demo；沒有 Case priority API 欄位|個案／待辦優先程度定義、來源及修改權限待確認|
|最近更新時間|HTML 同列 `data-updated-at`；`calendarDate()`／初始化 `W/js/staff-dashboard.js:5-10,54-56`|靜態日期，非實際事件時間；CaseDto 有 updatedAtUtc 但未接 Dashboard|定義提醒更新與個案更新的差別|
|個案狀態篩選|HTML `:102-106`；`applyFilters()` `W/js/staff-dashboard.js:65-82`|只篩八列 DOM 的三種 Demo 狀態；API 模式停用|正式狀態保留六種，彙整分組待 ACK|
|提醒篩選|同一組按鈕依 **個案狀態** 篩提醒，沒有獨立「提醒類型／已讀／逾期」篩選|不送查詢；不可稱後端提醒篩選已完成|如需求含提醒類型／讀取狀態，需先定契約|
|排序|`sortReminders()` `W/js/staff-dashboard.js:12-17`：high 優先、updatedAt 新到舊、原序；completed 篩選不依 high|本頁純顯示排序，無排序 API|跨頁穩定排序、時間來源與優先口徑|
|查看個案入口|HTML `:124,136,148,160,172,184` 的靜態 href；`:195,205` 無詳細資料者 disabled|Demo 入口；API 模式清空提醒，尚無正式提醒到 caseId 的動態路由|正式 UUID、同源保留 source=api、Scope；Case GET 已有，見第三／六節|
|通知 Badge|`reminderSource()`／`attentionItems()`／`renderReminders()`，`W/js/staff-header.js:69-98,102-147`|Dashboard 讀 DOM，其餘讀 `:33-40` 六筆 snapshot；API 模式 `:88-89` 回 []，Badge 隱藏，非真實零通知|提醒 feed、總筆數及已讀規則|
|提醒／逾期 Badge|Header 依本機日曆日期與三天 horizon 算逾期／今日／即將到期，`:65-85,144-147`；Dashboard `todo-reminder-value` 在 HTML `:123,135,147,159,171` 寫死|不是伺服器提醒排程，兩種 Badge 也不是同一資料規則|確認時區、評估日前一月／一週／一天／當天的正式規則、去重及觸發時間|

Dashboard 在 API 模式的資料隔離是已存在的保護，應與 UI 一起保留。沒有正式資料時不得補回 24／5／8／11 或 Demo 提醒；Header API 模式的空陣列也不能對外解讀為後端確定沒有提醒。

## 三、個案管理功能與資料來源

|功能|Demo／本頁行為|API consumer 與共同後端 producer|目前驗收判斷|
|---|---|---|---|
|個案列表 GET|`W/js/case-demo-data.js:3-27` 24 筆；`cases.js:118-124` 只於 Demo 載入|`MedicalApi.createClient().cases()` `W/js/medical-api.js:163-169`；S:`B/Controllers/CasesController.cs:26-27`|已有 consumer、producer、Mock 契約測試；共同 Staging 待驗|
|搜尋|`selectRows()` `W/js/medical-case-model.js:72-75` 搜遮罩後姓名／編號|`W/js/cases.js:31-35,106` API 模式標示本頁搜尋；請求僅 page/pageSize|**本頁已載入資料操作**，不是全庫搜尋，原姓名關鍵字也可能因遮罩找不到|
|篩選|`cases.js:22-28` Demo 三種、API 六種；`selectRows():75`|無狀態 query；只篩本頁|不是伺服器篩選；不能用篩選筆數算全院統計|
|排序|`selectRows():76-82` 編號／更新新舊；Demo default 可依 high|S:`B/Services/Cases/CaseGuardianService.cs:29-33` 伺服器先以 createdAtUtc 新到舊分頁，前端再對本頁排序|**最近更新排序僅本頁**，跨頁不是 updatedAtUtc 全域順序|
|分頁|Demo 一次讀 24 筆、每頁 10 筆；`cases.js:6,87-103`|API 每頁 20，`cases.js:67` 發下一頁；`medical-case-model.js:109-113` 滿頁推測 hasNext；回應直接陣列無 total|沒有總數／總頁數；剛好滿頁可能下一頁為空，非錯誤；Mock 有覆蓋|
|處理狀態|Demo status 三值|`CaseDto.caseStatus` 六值；`medical-case-model.js:8-9,47-55` 保留原值與文字|只讀，不代表狀態 PATCH 已開放|
|優先程度|fixture priority high/normal；`cases.js:47-49`|API view model `priority:null`（`medical-case-model.js:52`），列表顯示未提供|僅 Demo 有值；正式來源缺少|
|聯絡人欄位|fixture 的 contactName|列表 producer `Dto()` 不取 Guardian，S:`CaseGuardianService.cs:11,29-33`；client `.cases()` 也只投影十一欄 `medical-api.js:169`|正式列表顯示未提供；不能靠 Guardian 全目錄猜測個案主要聯絡人，也不建議逐列 N+1 查詳細|
|最近更新日期|fixture updatedAt|CaseDto.updatedAtUtc → `toViewModel():52` → `cases.js:51` 轉 Asia/Taipei 日期|欄位已提供；不保證任一聯絡／Task 事件均同步更新此欄|
|個案詳細頁|舊 DOM／Demo client，靜態詳情與空資料頁|`medical-case-source.js:6-9` 先清 Demo 內容與 dialog；`medical-case-detail.js:36,89-96,98-106` 動態渲染；client `medical-api.js:171-183`|API 詳細頁 consumer 已有；共同 Host 需使用 S 唯一 Case producer|
|主要聯絡人|Demo 詳細及 fixture|S:`CaseGuardianService.cs:136-146` 查 ACTIVE、未撤銷、primary、同院所 Guardian，詳細回 primaryContact；前端 `primaryContactView()` `medical-case-model.js:15-35`|新增／既有 Guardian 契約有 Mock 證據；本地 MedicalCaseReadController 尚未回該欄，見下段|
|NULL 相容性|不以 Demo 補缺|`medical-api.js:40-60` 接受 nationalId/address 明確 null；缺 key 仍拒絕。`primaryContactView():18-26` 區分 null／省略／invalid，Email null 可顯示未提供|nullable／primary contact 測試通過，正式 legacy DB／序列化仍待驗|
|資料遮罩|Demo 本身多為遮罩值|`maskName/ maskNationalId/ maskAddress` `medical-api.js:35-47`；contact 姓名／手機／Email `medical-case-model.js:27-33`|前端投影遮罩，不能替代後端 Scope；API 回應與 Guardian 選取流程仍可能含原資料|
|新增個案|`case-create.js:4-5,42,121` Demo 僅驗證；沒有真保存|`medical-case-create-api.js:3-35` API 模式＋HTTPS＋CASE_MANAGER；`createPreparationClient().create()` `medical-case-create-adapter.js:124-139` POST /api/cases、驗 201／Location 後導詳細|Mock HTTP 及錯誤處理通過，非共同 Staging 成功寫入|
|新建 Guardian|前端輸入姓名、手機、Email、關係|adapter `:73-86` 組 primaryContact；S:`CaseContracts.cs:11-29`、`CaseGuardianService.cs:94-134` 隨 Case 建立 Guardian／link|沒有獨立 POST /api/guardians 的 consumer／producer；不要額外新增一筆 Guardian 再送 Case|
|選用既有 Guardian|`case-create-contacts.js:18,57,75,97` 對話框／選取／提交；`medical-contact-selection.js:1` 管選取狀態|`medical-case-create-adapter.js:141-147` GET /api/guardians；POST existingPrimaryContact 帶 guardianId、revision、relationship，`:73-84,131-134`|只對當頁目錄選取；S:`CaseGuardianService.cs:35-50` CASE_MANAGER＋同院所；Mock 通過、正式權限與持久化待驗|

**本地與共同版必須區分：**目前 HEAD 有 `B/Controllers/MedicalCaseReadController.cs:16-35,47-50` 提供兩支 Case GET，但只回兒童資料；沒有共同版的 `CasesController`／`CaseGuardianService` 新增與目錄功能。S 有完整 Case producer。後續整合不能同時註冊兩個相同 GET 路由，也不能以 07 的舊 Controller／DTO 蓋掉 S（S:`CasesController.cs:26-37`、`CaseContracts.cs:31-35`）。

另有 **Development Demo HTTP** 支線：`W/js/medical-demo-client.js:6,17-56,77` 可呼叫 `/api/medical-demo` 的 availability／合成 task／結果；`B/Development/MedicalDemoEndpoints.cs:10,39-54` 提供開發端點。它不同於 Node Mock，也不是正式 Case／Task producer；Dashboard 統計不取這個端點。詳細頁聯絡／預約／待辦的舊操作仍在頁面記憶體，見 `W/js/case-detail.js:114,338,968`。

`tests/MedicalPhase1Contract.test.cjs:12-31,33-74` 的建立後重查、Cookie client／CSRF、兩種 Guardian、錯誤不導頁及禁止 MEDICAL_STAFF 新增，是 **Node Mock HTTP**；`:21` 的 fetch 實際改送 loopback，不能因虛構 origin 寫 https 就當真 HTTPS Cookie 驗收。`tests/MedicalPhase1PreviewServer.cjs:1` 是合成 server，並非 S 的 ASP.NET Core Host。

## 四、三種與六種個案狀態差異

### 4.1 來源與儲存欄位

|來源|欄位／值|意義|
|---|---|---|
|07 Demo Dashboard|HTML data-case-status；`staff-dashboard.js:4` pending-contact / in-progress / completed|合成提醒的 UI 分類|
|07 Demo 個案列表|`case-demo-data.js:4-27` 的 status|合成個案的三種處理狀態|
|07 API 列表／詳細|`medical-case-model.js:8-9,49-51` 的 status＝CaseDto.caseStatus|仍保留正式六值，不曾把其資料值改寫成三值|
|共同後端 S|S:`B/Data/Entities/CaseRecord.cs:15` CaseStatus；S:`B/Data/CoreModelConfiguration.cs:10-18` 對應 cases.case_status ENUM；S:`B/DTOs/Cases/CaseContracts.cs:31` CaseStatus|同一個正式個案狀態來源；不是獨立三值 DB Enum|
|共用規格|`docs/shared-contract-v1.md:53` 個案狀態契約；`B/Services/Cases/CaseStatusPolicy.cs:10-15`|NEW / TO_CONTACT / APPOINTED / WAITING_FORM / FORM_COMPLETED / COMPLETED|

三值 Demo 沒有可證實的資料庫對應，因此**無法宣稱兩組讀的是同一個資料庫欄位**。六值是既定個案生命週期，與 Task 的 PENDING／IN_PROGRESS／SUBMITTED／CANCELLED 及提醒 todo-status 分屬不同層次（`B/Controllers/QuestionnairesController.cs:39-55`、`W/js/medical-api.js:62-81`、`staff-dashboard.html:115`）。

API 的 `statusClass` 已將 NEW／TO_CONTACT 指到 pending-contact、COMPLETED 指到 completed，其餘到 in-progress（`medical-case-model.js:50-51`），**只是 CSS 樣式分組**，status 與 statusLabel 仍為六值；這不是 Dashboard 三組統計的業務核准證據。三種 Demo 是否原本意圖「彙整顯示」只能作設計推論，需使用單位／11／16 確認。

### 4.2 呈現層候選映射（未套用、未核定）

|正式六值／文字|三組候選|風險與確認事項|
|---|---|---|
|NEW／新建|可另列「新建」，或核定後併待聯繫|新建不代表已進入聯繫隊列；漏算或錯算影響待辦|
|TO_CONTACT／待聯繫|待聯繫|最接近，但仍須確認統計是否只含可操作且有效個案|
|APPOINTED／已預約|進行中|預約取消／改期與個案狀態如何互動待定|
|WAITING_FORM／待填表|進行中|表單任務輪次、取消、必要性不能被掩蓋|
|FORM_COMPLETED／表單已完成|進行中（待核定）|只是當輪表單完成，不是整體結案，不能直接併「已完成」|
|COMPLETED／已結案|已完成（建議標題明確為已結案）|Demo「已完成」是否也含評估完成目前未知|

建議正式列表與詳細保留六種原文；Dashboard 如需三組，以另外的 displayGroup／經核定映射在呈現層彙整，保留原始 caseStatus，可下鑽看六值與定義。未知狀態顯示未提供／拒絕異常，不猜 normal 或 completed。不修改 Enum、Migration、DB 值。`CaseStatusPolicy` 還區分手動轉態與問卷完成轉態（`B/Services/Cases/CaseStatusPolicy.cs:38-58`），不得用三組畫面按鈕直接寫回流程狀態。

## 五、優先程度、Guardian 與個案資料來源

|欄位|分類與實際來源|整合處置|
|---|---|---|
|Dashboard high／normal|僅 HTML data-case-priority；另有 data-priority 是舊 todo 自己的值，`W/staff-dashboard.html:163` 兩者甚至不同|不可當同一欄位；不能拿任務 priority 覆蓋個案 priority|
|列表 priority|僅 `case-demo-data.js:4-27`；API `medical-case-model.js:52` 明確 null|S:`CaseContracts.cs:31-35` 沒 priority；需規則及正式來源，未提供時維持未提供|
|姓名／手機／Email|S Case 詳細 primaryContact 的 displayName／phone／email，S:`CaseGuardianService.cs:139-146`；目錄由 GET /api/guardians 提供|目錄不是某個 Case 的關係證據；已選 Guardian 不等於已綁家長帳號或已同意教師授權|
|關係／主要聯絡人|S:`CaseContracts.cs:33` relationship、isPrimaryContact、linkStatus；關係來自 CaseGuardian link，S:`CaseGuardianService.cs:141-144`|前端檢查 ACTIVE／primary，缺少或錯誤僅該區塊未提供，不以 Demo 填補|
|聯絡人顯示／遮罩|前端 `primaryContactView()` `medical-case-model.js:15-35`|不把遮罩結果拿去更新原始資料；實際讀寫授權仍由後端驗證|
|caseStatus|後端 CaseRecord.CaseStatus → CaseDto.caseStatus；S:`CaseGuardianService.cs:11`|前端只翻譯標籤，禁止以 completion 自動寫 COMPLETED|
|updatedAtUtc|後端 CaseRecord.UpdatedAtUtc → DTO；S:`CaseGuardianService.cs:11,74`；列表 `cases.js:51` 轉臺灣日期|不推定此時間是最後聯絡／最近任務／評估時間|
|評估日期、首次通知、提前一月／一週／一天、提醒文字|Dashboard HTML `:119-171` fixture；CaseDto 無對應欄|需預約與提醒聚合，不以出生日期、updatedAt 或固定日期推導|
|聯絡紀錄／預約／待辦|API 詳細頁 `medical-case-detail.js:92` 仍顯示未提供|本地後端模組存在也不代表頁面已串；共同固定版差異見第六節|

S CaseDto 已具 nullable nationalId/address、caseStatus、revision、createdAtUtc、updatedAtUtc；詳細另帶 nullable primaryContact。沒有 priority、assessmentDate、lastContactAt、reminderType、notification unread count、Dashboard totalCount（S:`CaseContracts.cs:31-35`）。列表無主要聯絡人是 **查詢投影與 consumer** 的雙重缺口，不應誤報整個後端完全沒有 Guardian 資料。

## 六、正式 API 缺口分析（固定共同後端 S 為準）

|API／能力|分類|固定版證據／現況|後續必要工作|
|---|---|---|---|
|POST /api/auth/staff-session、GET /api/auth/me、GET /api/auth/csrf、POST /api/auth/logout|已存在，consumer 可接；部署與權限待驗|S:`B/Controllers/StaffSessionController.cs:19,76,91`、`B/Controllers/AuthController.cs:49`；`W/js/staff-login.js:153-154`、`staff-auth.js:191-202`；S:`Program.cs:247-249` Cookie／CSRF pipeline|保留 16 身分驗證與 org code；真 HTTPS Cookie、過期、登出後重查待驗|
|GET /api/cases、GET /api/cases/{caseId}|已存在，可接既有 consumer；Scope 政策待確認|S:`CasesController.cs:26-29`、`CaseAccessService.cs:13-26`，有效使用者／院所、醫療角色、同院所可讀|院所是否足夠或需有效照護分配由 11／16／使用單位核准；不能宣稱所有正式權限已驗|
|POST /api/cases|已存在，可接 API 建立流程|S:`CasesController.cs:30-31`、`CaseGuardianService.cs:53-134`，CASE_MANAGER；NEW 初始值|新建／選用 Guardian、交易、衝突、201 Location、重查／重啟保留與越院測試|
|GET /api/guardians|已存在，權限／Scope 待正式驗收|S:`CasesController.cs:33-37`、`CaseGuardianService.cs:35-50`，**僅 CASE_MANAGER、同院所**|目錄原資料的必要可見範圍、分頁及已撤權清除待驗；不要採舊文件「多醫療角色皆可」|
|PATCH /api/cases/{caseId}/status|有正式路由，Scope 未接|S:`CaseStatusController.cs:39-63`；S:`Program.cs:193-196` 預設 DenyAll|不是「可直接操作」；需可信 Case scope、業務轉態與稽核，不解除 DenyAll 充當完成|
|GET /api/cases/{caseId}/status-history|有路由，Scope 未接|S:`CaseStatusHistoryController.cs:16,36`；S:`Program.cs:197-199` DenyAll|歷程讀取與院所／分配範圍待確認；不是 Dashboard 最近更新來源|
|GET /api/cases/{caseId}/tasks、/tasks/completion|路由已存在，但正式 Gate／Scope 不可用|S:`QuestionnairesController.cs:41-58,72-83` 仍 Development 固定 Case＋ADMIN／CASE_MANAGER；SharedStaging 非 Development，會拒絕|16 交付 GET 專用正式 Scope／角色接線；不能直接用 07 新 Controller 蓋共同版|
|POST /api/cases/{caseId}/tasks|存在但限 Development；業務規則先確認|S:`QuestionnairesController.cs:61-74`；consumer 正式寫入未在本次最小範圍|問卷版本、角色、輪次、必要性與撤銷規則另驗，不能連帶開 POST|
|Completion 統計|服務存在，但不是有效當輪完成度|S:`B/Services/Questionnaires/QuestionnaireService.cs:24-33` 全部 tasks 中的必要數，含必要 CANCELLED 分母、零必要為 false|不能當全院已完成數、個案結案或當輪結果；需 16 確認輪次／取消／必要集合|
|Workflow 自動轉態|有政策／契約，正式整合服務缺接線|S 有 `Services/Workflow/ICaseStatusWorkflowService.cs:1`、`CaseQuestionnaireWorkflowPolicy.cs:1`／`RoundCompletionEvaluator.cs:1`，無本地 `CaseStatusWorkflowService` 實作及 DI|本地另有 `CaseStatusWorkflowService.cs:23-63`，但 `Program.cs:163-175` 未註冊該服務／store；不能當正式 HTTP 工作流已啟用|
|Contact Record GET／POST|**S 缺少模組**；07 本地有 route/service，非共同正式 API|本地 `B/Controllers/CaseContactRecordsController.cs:10-30`；`ContactRecordServiceCollectionExtensions.cs:13-18` 預設 DenyAll；S Controller／Service tree 無此模組|需 16 核准版本、schema owner、Scope、稽核及資料定義，非只搬 UI|
|Follow-up Task／Appointment|**S 缺少相應模組**；07 本地存在但不是已交付共同服務|本地 `CaseFollowUpTasksController.cs:16-28`、`CaseAppointmentsController.cs:1`；`Program.cs:156-159` 註冊模組；tracking 預設 DenyAll|不能與問卷 Task 混用；整合規則及後端先核准|
|Dashboard summary、reminder feed、notification unread|固定版完全缺少對應 producer／DTO，亦無 consumer 呼叫|S Controller tree 無 Dashboard／notification 聚合；S:`CaseContracts.cs:31-35` 無摘要欄；前端 `staff-dashboard.js:24-35` 明確隔離|候選 GET /api/medical/dashboard/summary、/reminders（**只是建議路徑**）；先定 Scope、去重、統計時點與缺值語意|
|Case priority 讀寫|CaseDto 欄位與正式 API 均缺少，且業務規則未定|S:`CaseContracts.cs:31-35`、`CaseRecord.cs:6-17`|先決定個案／任務 priority、手動或演算法、權限、稽核，再定欄位與 API|
|全庫搜尋／狀態篩選／updatedAt 排序／totalCount|現有 Case GET 不提供這些 query／envelope|S:`CasesController.cs:26-27`、`CaseGuardianService.cs:29-33`|如需求要全庫行為，需擴充正式查詢契約；本頁功能不能改名冒充|

補充版本差異：07 HEAD 的 Task GET 已多 Permission 與 Case Scope 檢查（`B/Controllers/QuestionnairesController.cs:79-112`），但仍保留 Development 固定 Case Gate；S 還沒有該段額外 GET 接線。07 本地註冊 `IMedicalTaskCaseReadScope`（`Program.cs:164`）不代表 S 已註冊。兩版都不能直接宣稱正式 Task 已可用。

**必須保留的 16 基底：**S:`Program.cs:30-40,125-129,189-202,228-249`、`Options/SharedStagingOptions.cs:7-26,29-38,41-67`，包括 SharedStaging loopback listener、指定合成 DB 驗證、questionnaire isolation、HTTPS 邊界、Secure／HttpOnly／SameSite CSRF、Cookie token reader、認證授權中介層、CaseGuardianService DI。S 的 SharedStaging 使用 HTTP loopback 5188 並在該環境不套一般 HTTPS redirect，**不代表可將對外登入改成 HTTP**；外部 HTTPS 終止／代理及憑證設定須由 16 保留並確認。S:`Controllers/StaffSessionController.cs:34-35` 還會檢查 Request.IsHttps；外部 HTTPS 到 HTTP loopback 後如何可信傳遞 scheme，不能由現有前端證明，須 16 實測確認。未讀取 secret，未探測 DB、proxy 或主機。

## 七、最小更新檔案清單與相依順序

### 7.1 比較基準

1. **HEAD 對先前 Staging 醫療端來源 `3495007…`：產品 wwwroot 完全相同**，因此若實際部署資產確為該 SHA，沒有新的 HTML／CSS／JS 必須覆蓋；仍需 16 提供部署雜湊證實。這與「共同後端 S 的舊畫面需要保留 07 新 UI」是不同問題。
2. **HEAD 對共同後端 S：**下列為保留 07 成果的候選更新範圍；附錄 A 逐項標記差異與行號。已相同的依賴保留即可，不必複製；不一致才逐檔審查。不要直接複製整個 wwwroot，不從 07 反蓋 16 的 Program／DTO／後端。

### 7.2 P0：登入、列表、詳細、Guardian、登出

|類型|必要檔案（皆 W/）|理由與載入證據|
|---|---|---|
|HTML|`staff-login.html`、`cases.html`、`case-detail.html`、`case-detail-empty.html`、`case-create.html`|登入與資料入口；詳情兩頁共用 API bootstrap；`:81-83`、`:4-8,139-141`、`:4-11,523-528`、`:4-11,477-482`、`:4-10,206-209`|
|CSS|`css/auth-common.css`、`staff-login.css`、`staff-login-theme.css`、`system-interface.css`、`staff-dashboard.css`、`staff-header.css`、`cases.css`、`case-detail.css`、`case-create.css`、`system-demo.css`|保持醫院識別、登入版型、工作台／對話框；部分是相同相依不是必改；HTML stylesheet 證據見附錄 A|
|API Client／Adapter|`js/medical-config.js`、`medical-api.js`、`medical-case-model.js`、`medical-case-source.js`、`medical-case-detail.js`、`medical-case-create-adapter.js`、`medical-case-create-api.js`|相對 S 多數為新增；相對 349 已存在。不要重寫一套 fetch／Session owner；config 部署值要由 16 明確設為 api，不能把目前 demo 預設原樣當正式發布|
|JS 操作與 Session|`js/staff-login.js`、`staff-auth.js`、`staff-header.js`、`cases.js`、`case-detail.js`、`case-create.js`、`case-create-contacts.js`、`medical-contact-selection.js`|同源 Cookie／CSRF、登出、空資料、主要聯絡人、既有 Guardian 選取；前端 API 模式 guard 要成組保留|
|詳細頁直接依賴|`js/medical-task-model.js`、`medical-task-view.js`、`case-assignment-model.js`、`case-assignments.js`、`shared-demo.js`、`medical-demo-client.js`、`system-demo-ui.js`|現 HTML 仍引用或 API render 使用，不能漏檔；**隨包存在不等於開啟正式 Task／指派／Demo**；正式能力列 P2|
|靜態資源|`images/hospital-logo.png` 及 CSS 引用資源|例如 `staff-login.html:19`、`cases.html:59`，保持識別；附錄 A 記錄相同與否|
|共用登入相容入口|`index.html`、`js/login.js`、`frontend-preview.html`、`js/system-demo-ui.js` 的醫療導向區塊|`login.js:26-30,70-75,101-104`、`frontend-preview.html:1`；只能協調醫療區塊，不能整檔蓋家長／教師正式 OTP／授權|

### 7.3 P1：Dashboard UI 保留與資料來源隔離

保留 `W/staff-dashboard.html:89-220`、`css/staff-dashboard.css:1`、`css/staff-header.css:1`、`js/staff-dashboard.js:24-35`、`js/staff-header.js:6-20,87-98`，加上 P0 的 config／API／StaffAuth／logo。現有 API 模式以「未提供」隔離統計／提醒；應延續目前 UI 結構與操作，不因缺摘要 API 而退回舊畫面。未核准摘要 API 前，不增加假統計 Adapter。若未來核准，再新增摘要／提醒的獨立 consumer，名稱與路徑尚未定案。

### 7.4 P2：Workflow、Task、Completion、提醒、優先程度正式化

- 現有 UI 成果保留但不列正式 API 已驗收：`W/form-assign.html`／`js/form-assign.js`／`css/form-assign.css`；`response-detail.html`／`js/response-detail.js`／`css/response-detail.css`；`case-edit.html`／`js/case-edit.js`／`css/case-edit.css`；`invitation-success.html`／`js/invitation-success.js`／`css/invitation-success.css`。實際 script/style 依賴見各 HTML 尾端及附錄 A。
- Demo／角色預覽支線：`js/case-demo-data.js`、`case-assignment-demo-data.js`、`medical-demo-capabilities.js`、`medical-demo-role-ui.js`、`css/medical-demo-roles.css`，以及既有 `medical-demo-client.js`。只有執行對應支線才動態載入的檔案也要保留（見附錄 B），不可當正式授權或保存。
- Task client/model/view 已存在：`medical-api.js:185-191`、`medical-task-model.js:1`、`medical-task-view.js:1`。P0 保持直接依賴完整，P2 再驗正式 Scope／輪次完成度；不能以移入前端檔取代第六節後端工作。
- 後續提醒、priority、Workflow Adapter **尚無核定檔名或契約**；只列需求，不虛構「必須新增某檔」已完成。後端模組不列入本次前端拷貝包。

### 7.5 最小整合相依順序與禁止覆蓋

1. 16 固定實際 Host／部署 SHA，保留 S 身分、組織代碼、Case producer、DI、Schema／Migration 及 HTTPS／Cookie／CSRF／SharedStaging 設定；先處理 Case GET 重複路由風險。
2. 對照附錄逐檔保留 07 UI；依 config → medical-api → case/task model → source guard → 頁面與 Adapter → Session／Header 的既有 HTML 順序載入，不任意調換。新增頁的 StaffAuth 為動態載入（`medical-case-create-api.js:49-53`）。
3. 由整合者固定正式 API config，測登入 → Dashboard 資料隔離 → 列表 → 詳細／Guardian → 建立／重查 → 右上選單登出；首次正式接線後重做 1440×900 與窄螢幕驗收。
4. 再核准 P2：狀態／Task／completion／Contact Record／提醒／priority，分別驗證，不連帶解除安全 Gate。

不應直接覆蓋：16 的 `Program.cs`、`Options/SharedStagingOptions.cs`、Auth／StaffSession／Cases／Questionnaires Controller、`DTOs/Cases/CaseContracts.cs`、CaseAccess／CaseGuardianService、DbContext／model／Migration、部署設定與秘密；11 家長頁／正式 OTP／綁定、教師入口／workspace／授權、共用 `index.html`／`login.js` 的他人角色區塊。`git diff S HEAD` 顯示 07 **沒有 S 的 SharedStagingOptions** 且 Program 不同，整包覆蓋後端會遺失共同設定。這是保留基底的直接風險，不是要求本次合併。

## 八、必須由 11、16 或使用單位確認

|主責|待確認問題|程式依據／影響|
|---|---|---|
|16|目前實際 Staging 部署完整 SHA、醫療前端資產 SHA／雜湊、HTTPS origin、代理與 Cookie 邊界；是否確實使用 3495007 的 UI|`07-cross-role-login-navigation-audit.md:127`；來源 SHA 不能當部署證據|
|16|確認保留 07 Dashboard／列表／詳細／Guardian 操作；S 為後端基底，哪些前端檔已部署、避免混用快取|第七節與附錄 A；UI 與來源隔離必須成組保留|
|11＋16|唯一 Case GET producer／DTO、nullable 與 primaryContact 的省略/null 約定；列表是否需主要聯絡人投影|S:`CaseGuardianService.cs:11,29-33,136-146`；本地 `MedicalCaseReadController.cs:16-50`|
|11＋16＋使用單位|同院所全可讀是否最終政策；醫師／治療師是否需照護分配，CASE_MANAGER／MEDICAL_STAFF 的正式權限|S:`CaseAccessService.cs:13-26`；不能將 Demo 角色分配當正式 scope|
|使用單位＋11＋16|三組統計是否必要；NEW 與 FORM_COMPLETED 的歸屬；「已完成」究竟表單／評估／結案|`medical-case-model.js:8-9,50-51`；第四節候選映射未核定|
|使用單位＋16|個案 priority 與 follow-up priority 是否不同、可否手改、演算法與稽核、是否隨結案隱藏|`staff-dashboard.html:163`、`cases.js:47-49`；正式 CaseDto 無欄|
|16|Task GET 正式角色、Permission／Case scope；現 Gate 如何以核准版本整合，不能只移除限制|S:`QuestionnairesController.cs:41-83`；本地 `:79-112`|
|16＋使用單位|有效輪次、必要取消與零必要的完成政策；何時自動進 FORM_COMPLETED、是否永不自動結案|S:`QuestionnaireService.cs:24-33`；`CaseStatusPolicy.cs:38-58`|
|16＋使用單位|提醒來源、評估日來源、三天 badge 與提前月週日規則、已讀、跨 Case 去重、統計時區及 refreshedAt|`staff-header.js:65-98`、`staff-dashboard.html:123-171`|
|11＋16|Guardian 目錄可見個資、revision 衝突、是否需要別名／重複手機治理；Guardian link 與家長帳號綁定分開|S:`CaseContracts.cs:16-35`、`CaseGuardianService.cs:35-50`；共用契約家長綁定段|
|16／Schema 統整者|Contact Record／Appointment／Follow-up／Workflow 模組的核准 SHA、模型／Migration 相容與服務註冊|S tree 缺模組，本地 tracking DenyAll；不並行管理草案 SQL 與正式 Migration|

## 九、目前可整合範圍與尚未驗收範圍

### 9.1 本次可交付

已提交的 07 UI、登入／登出 consumer、Case GET／詳細、nullable／遮罩／primaryContact、安全清空與不回退 Demo、Case 建立與新建／既有 Guardian 的 API consumer，以及 Dashboard API 資料隔離。共同後端 S 已存在 Case／Guardian／Session producer，適合作為下一輪同源整合候選，不能因此改標「已共同驗收」。實作行號分列第二、三、六節。

### 9.2 本次實際檢查與測試

Git 工作樹／分支／完整 SHA／追蹤 ref、即時 `ls-remote`、兩組固定版本差異、HTML script/style 及 JS 動態依賴、Controller／DTO／Service／DI 的唯讀盤點已完成。沒有改畫面，因此本次未啟動瀏覽器、未改 viewport；既有 1440×900 證據只引用歷史紀錄，不標成今日重測（例如 `docs/v5.3/07-04-medical-case-read.md:84-88`）。

本次實際執行以下既有測試，**13 個測試檔，指令 exit 0**：

```powershell
node --test --test-reporter=dot tests/MedicalDashboardReminders.test.cjs tests/MedicalCaseFrontend.test.cjs tests/MedicalCaseGetContract.test.cjs tests/MedicalCaseNullable.test.cjs tests/MedicalPrimaryContact.test.cjs tests/MedicalCase16Contract.test.cjs tests/MedicalCaseCreatePreparation.test.cjs tests/MedicalExistingContact.test.cjs tests/MedicalPhase1Contract.test.cjs tests/MedicalApiClient.test.cjs tests/MedicalTaskFrontend.test.cjs tests/MedicalFrontendPackage.test.cjs tests/StaffLoginEntry.test.cjs
```

這些為原始碼／VM／fixture／Mock HTTP／發布包相依測試，不是 S 的 ASP.NET Core pipeline 或真資料庫驗收。沒有新增測試、沒有 dotnet restore/build/run、沒有執行 Migration／Seed。既有測試通過不消除本報告列出的正式 API 缺口。

### 9.3 仍待共同驗收

正式帳號登入與 org code、真正 HTTPS Secure Cookie／CSRF、失效／撤權／登出後拒絕；同院所與跨院所 Case GET；新建／既有 Guardian 寫入、重查、重啟保留、revision 409、錯誤不誤顯成功；真正 Task Scope／completion 規則；Case status／history；Workflow／Contact／Appointment／Follow-up；Dashboard summary／提醒／priority；實際部署資產一致性與正式資料下 1440×900、窄螢幕、捲動、關鍵按鈕／對話框邊界。不能將 Demo 送出或 Node fixture 的「成功」作上述任一項 PASS。

## 十、可直接貼給 16 號的交付摘要

> 07 醫療端前端目前固定於 `feature/medical-backend`／`8da655e4e2e69bcf010af5db83ea43ede3e70d75`，與即時遠端一致，HTML／CSS／JS 無未提交修改。請保留我目前 Dashboard、個案管理 UI 與操作流程，不用舊 Staging 畫面覆蓋。相對先前醫療來源 `349500767d598c65cf7d0cef76bb2f2584b582c8`，產品前端完全相同；實際部署仍請提供 SHA 與資產雜湊核對。
>
> 共同後端以 `36a2207f399192802b8bf18dabf8be5d2a7e7e84` 保留，其 Session、Case／Guardian producer、HTTPS／Cookie／CSRF／SharedStaging 設定不可被 07 舊後端反蓋。P0 逐檔接登入、Case 列表／詳細、nullable／主要聯絡人、新建／既有 Guardian 與登出；注意 Case GET 只能保留一個 producer。列表沒有主要聯絡人，詳細才有，正式列表缺值不能補 Demo。
>
> P1 保留 Dashboard UI 及 API 模式「未提供」隔離：24／5／8／11 與提醒目前是 Demo，沒有摘要／提醒正式 API。六種 CaseStatus 保留原值；三種 Demo 狀態不能直接當正式映射，NEW 與 FORM_COMPLETED 請三方／使用單位確認。
>
> P2 的 status／history 仍 DenyAll，Task／completion 仍 Development Gate；提醒、priority、Contact／Workflow 等需另核准規則及後端接線。本次 13 個既有測試檔通過，屬離線／Mock，沒有共同 Staging／真 MySQL 驗收。本報告只新增文件，未改程式、DB、部署或 Git 歷史。逐檔相依與缺口請看 `docs/v5.3/07-medical-frontend-integration-audit.md`。

## 十一、後續 Git 安全指令（僅提供，未執行）

目前分支已與遠端一致，**不需要為了現有產品前端再次 push**。若只交付本報告，由使用者自行檢查後執行以下精確暫存，不將既有 SQL、manifest 或未追蹤檔帶入：

```powershell
git status --short
Get-Content -Encoding UTF8 docs/v5.3/07-medical-frontend-integration-audit.md
git diff --cached --name-only
# 若 index 已有其他檔案，先停止，不把它們混入本次 commit。
git add -- docs/v5.3/07-medical-frontend-integration-audit.md
git diff --cached --check
git diff --cached -- docs/v5.3/07-medical-frontend-integration-audit.md
git commit -m "docs(medical): audit final frontend integration and handoff"
git push --dry-run origin HEAD:feature/medical-backend
git push origin HEAD:feature/medical-backend
```

不使用 force push；若遠端已前進／被拒絕即停止，再由使用者決定同步方式。本次沒有執行上述暫存或發布操作。


## 附錄 A：逐檔更新與相依證據（由本次 Git／HTML／JS 掃描產生）

下表的優先級是「最早使用此檔的整合階段」，不代表該檔所有功能都在該階段正式開放。`M`＝共同後端 S 已有但內容不同，`A`＝S 不存在、需隨 07 成果加入，`=`＝已相同只需保留。所有列相對 `3495007…` 都相同。引用欄皆以 W/ 為根；最多列三個引用位置，完整 script/style 組合以各 HTML 原碼為準。動態／Demo 相依為保留既有路徑完整性，不是正式能力驗收。

|優先級|檔案（W/）|對 S|引用／相依證據|
|---|---|---|---|
|P0|`case-create.html`|M|頁面入口|
|P0|`case-detail-empty.html`|M|頁面入口|
|P0|`case-detail.html`|M|頁面入口|
|P0|`cases.html`|M|頁面入口|
|P0|`css/auth-common.css`|=|staff-login.html:8|
|P0|`css/case-create.css`|M|case-create.html:16；case-edit.html:10|
|P0|`css/case-detail.css`|M|case-detail.html:17；case-detail-empty.html:17|
|P0|`css/cases.css`|M|cases.html:14|
|P0|`css/staff-dashboard.css`|M|cases.html:13；case-detail.html:16；case-detail-empty.html:16；case-create.html:15；staff-dashboard.html:8；case-edit.html:9；form-assign.html:13；response-detail.html:10；invitation-success.html:9|
|P0|`css/staff-header.css`|M|cases.html:15；case-detail.html:18；case-detail-empty.html:18；case-create.html:17；staff-dashboard.html:9；case-edit.html:12；form-assign.html:15；response-detail.html:12；invitation-success.html:11|
|P0|`css/staff-login-theme.css`|=|staff-login.html:11|
|P0|`css/staff-login.css`|=|staff-login.html:9|
|P0|`css/system-demo.css`|M|staff-login.html:10；cases.html:16；case-detail.html:19；case-detail-empty.html:19；case-create.html:18；case-edit.html:13；form-assign.html:16；invitation-success.html:12|
|P0|`css/system-interface.css`|=|staff-login.html:12；case-detail.html:20；staff-dashboard.html:10；form-assign.html:17；response-detail.html:13|
|P0|`images/hospital-logo.png`|=|staff-login.html:19；cases.html:59；case-detail.html:66；case-detail-empty.html:65；case-create.html:60；staff-dashboard.html:53；case-edit.html:56；form-assign.html:61；response-detail.html:57；invitation-success.html:55|
|P0|`js/case-assignment-demo-data.js`|A|js/case-assignments.js:121（條件式／資源引用）|
|P0|`js/case-assignment-model.js`|A|case-detail.html:525；case-detail-empty.html:479|
|P0|`js/case-assignments.js`|A|case-detail.html:526；case-detail-empty.html:480|
|P0|`js/case-create-contacts.js`|A|case-create.html:207|
|P0|`js/case-create.js`|M|case-create.html:208|
|P0|`js/case-demo-data.js`|A|js/cases.js:121（條件式／資源引用）|
|P0|`js/case-detail.js`|M|case-detail.html:524；case-detail-empty.html:478|
|P0|`js/cases.js`|M|cases.html:140|
|P0|`js/medical-api.js`|A|staff-login.html:82；cases.html:5；case-detail.html:5；case-detail-empty.html:5；case-create.html:5；staff-dashboard.html:217；case-edit.html:208；form-assign.html:5；response-detail.html:129|
|P0|`js/medical-case-create-adapter.js`|A|case-create.html:8|
|P0|`js/medical-case-create-api.js`|A|case-create.html:9|
|P0|`js/medical-case-detail.js`|A|case-detail.html:527；case-detail-empty.html:481|
|P0|`js/medical-case-model.js`|A|cases.html:6；case-detail.html:8；case-detail-empty.html:8；case-create.html:6|
|P0|`js/medical-case-source.js`|A|cases.html:7；case-detail.html:9；case-detail-empty.html:9；case-create.html:7|
|P0|`js/medical-config.js`|A|staff-login.html:81；cases.html:4；case-detail.html:4；case-detail-empty.html:4；case-create.html:4；staff-dashboard.html:216；case-edit.html:207；form-assign.html:4；response-detail.html:128|
|P0|`js/medical-contact-selection.js`|A|case-create.html:206|
|P0|`js/medical-demo-client.js`|A|case-detail.html:11；case-detail-empty.html:11；response-detail.html:5|
|P0|`js/medical-task-model.js`|A|case-detail.html:6；case-detail-empty.html:6|
|P0|`js/medical-task-view.js`|A|case-detail.html:7；case-detail-empty.html:7|
|P0|`js/shared-demo.js`|=|cases.html:8；case-detail.html:10；case-detail-empty.html:10；case-create.html:10；case-edit.html:4；form-assign.html:8；response-detail.html:4；invitation-success.html:4|
|P0|`js/staff-auth.js`|M|cases.html:139；case-detail.html:523；case-detail-empty.html:477；staff-dashboard.html:218；case-edit.html:209；form-assign.html:6；response-detail.html:130；js/medical-case-create-api.js:51（條件式／資源引用）|
|P0|`js/staff-header.js`|M|cases.html:141；case-detail.html:528；case-detail-empty.html:482；case-create.html:209；staff-dashboard.html:220；case-edit.html:212；form-assign.html:205；response-detail.html:132；invitation-success.html:165|
|P0|`js/staff-login.js`|M|staff-login.html:83|
|P0|`js/system-demo-ui.js`|M|cases.html:16；case-detail.html:19；case-detail-empty.html:19；case-create.html:18；case-edit.html:13；form-assign.html:16；invitation-success.html:12|
|P0|`staff-login.html`|M|頁面入口|
|P0共用|`frontend-preview.html`|M|共用醫療入口相容；須與他人協調|
|P0共用|`index.html`|M|共用醫療入口相容；須與他人協調|
|P0共用|`js/login.js`|M|共用醫療入口相容；須與他人協調|
|P1|`js/staff-dashboard.js`|M|staff-dashboard.html:219|
|P1|`staff-dashboard.html`|M|頁面入口|
|P2|`case-edit.html`|M|頁面入口|
|P2|`css/case-edit.css`|M|case-edit.html:11|
|P2|`css/form-assign.css`|=|form-assign.html:14|
|P2|`css/invitation-success.css`|=|invitation-success.html:10|
|P2|`css/medical-demo-roles.css`|A|角色預覽支線；非上述頁面直接引用|
|P2|`css/response-detail.css`|M|response-detail.html:11|
|P2|`form-assign.html`|M|頁面入口|
|P2|`invitation-success.html`|M|頁面入口|
|P2|`js/case-edit.js`|M|case-edit.html:211|
|P2|`js/form-assign.js`|M|form-assign.html:204|
|P2|`js/invitation-success.js`|=|invitation-success.html:164|
|P2|`js/medical-demo-capabilities.js`|A|角色預覽支線；非上述頁面直接引用|
|P2|`js/medical-demo-role-ui.js`|A|角色預覽支線；非上述頁面直接引用|
|P2|`js/response-detail.js`|M|response-detail.html:131|
|P2|`js/staff-permissions.js`|A|case-edit.html:210；form-assign.html:7|
|P2|`response-detail.html`|M|頁面入口|

## 附錄 B：動態依賴與正式開啟邊界

- `W/js/cases.js:121-124` 在 Demo 支線載入 case-demo-data；API 失敗不應轉此支線。
- `W/js/case-assignments.js:119-130` 條件載入 case-assignment-demo-data；這是 Demo 人員／分派，非正式指派保存。
- `W/js/medical-case-create-api.js:49-53` 只在 API 建立流程動態載入 staff-auth；新增頁只搬 HTML 會漏掉這個 Session owner。
- `W/js/medical-case-detail.js:9-22,95-96` 會在 Case 詳細成功後呼叫 Task／completion；即使 Case GET 正常，Task 仍可能被 S Gate 拒絕。整合應逐區塊驗收，不能因 Case 區塊顯示成功而把 Task 判為成功。
- `W/js/medical-demo-client.js:6,77` 的 Development Demo HTTP 及角色預覽注入不可替代正式登入、授權與持久化。角色支線檔案列為選配；不要為了正式 P0 主動載入它們。

## 附錄 C：本次唯讀查核指令

```powershell
git status --short
git branch --show-current
git rev-parse HEAD
git remote -v
git branch -avv
git ls-remote origin refs/heads/feature/medical-backend refs/heads/staging
git rev-list --left-right --count HEAD...origin/feature/medical-backend
git log -1 --format="%H %s" -- EarlyInterventionCare.Api/wwwroot
git diff --name-only HEAD -- EarlyInterventionCare.Api/wwwroot
git ls-files --others --exclude-standard -- EarlyInterventionCare.Api/wwwroot
git diff --name-status 349500767d598c65cf7d0cef76bb2f2584b582c8 HEAD
git diff --name-status 36a2207f399192802b8bf18dabf8be5d2a7e7e84 HEAD -- EarlyInterventionCare.Api/wwwroot
git ls-tree -r --name-only 36a2207f399192802b8bf18dabf8be5d2a7e7e84 EarlyInterventionCare.Api/Controllers
git show 36a2207f399192802b8bf18dabf8be5d2a7e7e84:EarlyInterventionCare.Api/DTOs/Cases/CaseContracts.cs
git show 36a2207f399192802b8bf18dabf8be5d2a7e7e84:EarlyInterventionCare.Api/Program.cs
git diff --check
```

本次 `git diff --check` exit 0，只有既有 manifest 的 LF／CRLF 提示。報告新增前後 HEAD 不變；最終產品 wwwroot 無未提交差異。未追蹤報告不出現在一般 git diff --stat 中，應以 git status 或直接開啟檔案查看。

## 附錄 D：共同後端完整路徑與函式定位

以下定位皆為 S 固定版本；正文使用同名短檔名時對應本表，不是目前 checkout 的另一套實作。

|完整路徑|函式／欄位|行號|
|---|---|---|
|`EarlyInterventionCare.Api/Controllers/CasesController.cs`|`public async Task<IActionResult> List(int page = 1, int pageSize = 20, CancellationToken ct = default)`|27|
|`EarlyInterventionCare.Api/Controllers/CasesController.cs`|`public async Task<IActionResult> Detail(Guid caseId, CancellationToken ct)`|29|
|`EarlyInterventionCare.Api/Controllers/CasesController.cs`|`public async Task<IActionResult> Create(CaseCreateInput input, CancellationToken ct) { var c = await service.CreateAsync(await access.MedicalActorAsync(User, ct), input, ct); return CreatedAtAction(nameof(Detail), new { caseId = c.CaseId }, c); }`|31|
|`EarlyInterventionCare.Api/Controllers/CasesController.cs`|`public async Task<IActionResult> Contacts(int page = 1, int pageSize = 20, CancellationToken ct = default)`|34|
|`EarlyInterventionCare.Api/Services/Cases/CaseGuardianService.cs`|`public static CaseDto Dto(CaseRecord c)`|11|
|`EarlyInterventionCare.Api/Services/Cases/CaseGuardianService.cs`|`public async Task<IReadOnlyList<CaseDto>> ListAsync(CaseActor actor, int page = 1, int size = 20, CancellationToken ct = default)`|29|
|`EarlyInterventionCare.Api/Services/Cases/CaseGuardianService.cs`|`public async Task<IReadOnlyList<GuardianDirectoryDto>> ContactListAsync(`|35|
|`EarlyInterventionCare.Api/Services/Cases/CaseGuardianService.cs`|`public async Task<CaseDto> CreateAsync(CaseActor actor, CaseCreateInput input, CancellationToken ct = default)`|53|
|`EarlyInterventionCare.Api/Services/Cases/CaseGuardianService.cs`|`public async Task<CaseDto> DetailAsync(CaseActor actor, Guid caseId, CancellationToken ct = default)`|136|
|`EarlyInterventionCare.Api/Controllers/QuestionnairesController.cs`|`public async Task<IActionResult> List(CancellationToken ct)`|34|
|`EarlyInterventionCare.Api/Controllers/QuestionnairesController.cs`|`public async Task<IActionResult> Tasks(Guid caseId, CancellationToken ct)`|41|
|`EarlyInterventionCare.Api/Controllers/QuestionnairesController.cs`|`public async Task<IActionResult> Completion(Guid caseId, CancellationToken ct)`|50|
|`EarlyInterventionCare.Api/Controllers/QuestionnairesController.cs`|`public async Task<IActionResult> Assign(Guid caseId, AssignQuestionnaireRequest request, CancellationToken ct)`|59|
|`EarlyInterventionCare.Api/Controllers/QuestionnairesController.cs`|`private bool CaseAllowed(Guid caseId)`|68|
|`EarlyInterventionCare.Api/Controllers/QuestionnairesController.cs`|`private async Task<IActionResult?> CheckUser(CancellationToken ct)`|70|
|`EarlyInterventionCare.Api/Services/Questionnaires/QuestionnaireService.cs`|`public async Task<CaseTasksCompletionResponse> CompletionAsync(Guid caseId, CancellationToken ct = default)`|24|
|`EarlyInterventionCare.Api/Controllers/CaseStatusController.cs`|`public async Task<ActionResult<ChangeCaseStatusResponse>> ChangeStatus(Guid caseId,`|47|
|`EarlyInterventionCare.Api/Controllers/CaseStatusHistoryController.cs`|`public async Task<ActionResult<CaseStatusHistoryPageResponse>> GetHistory(Guid caseId, int page = 1,`|23|
|`EarlyInterventionCare.Api/Services/Cases/CaseStatusPolicy.cs`|`public static bool CanManuallyTransition(string? currentStatus, string? targetStatus)`|38|
|`EarlyInterventionCare.Api/Services/Cases/CaseStatusPolicy.cs`|`public static bool CanTransitionFromQuestionnaireCompletion(string? currentStatus, string? targetStatus)`|57|
|`EarlyInterventionCare.Api/Data/CoreModelConfiguration.cs`|`entity.Property(e`|18|
