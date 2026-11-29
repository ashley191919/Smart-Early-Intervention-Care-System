# UC-02 契約更新：Guardian GET 個管師限制與舊案 nullable 讀取

日期：2026-11-30。本節為最新核對結果；下方兩模式 UI／九欄紀錄為前輪歷史證據，涉及「Guardian GET 權限仍待修正」與「MedicalApi 拒絕 nullable」的描述以本節取代。新增／PUT Request 必填、正式接線與安全 Gate 界線不變。

## 版本與成果保護

- 本機分支：`feature/medical-backend`；目前 HEAD：`0f4e63f5838df28190af2337f2ae432f58d994fe`。選用既有聯絡人十二檔已獨立提交，並非使用者訊息中的較早 HEAD e3f1c9d；開始時工作目錄只有原四項成果。
- 07 遠端分支即時查得：`170b08e3f362e37fc36e7bd42fdc3b1a8e69aabb`。本機領先 6、落後 0。
- 11 遠端 `codex/integration-parent-model-union` 查得並取得 objects：`4246ed17eb81c170f7072db7a3d4016fd2bfb353`；短 SHA 4246ed1 完整解析相符。比較基準 `5034b3dd648beac2e7f36bffbfc29c90fb98a567`。只 fetch，不 pull／merge／rebase／checkout。
- 原四項成果：docs/v5.3/integration-manifest.md、docs/database/init-0-to-04.generated.sql、docs/v5.3/07-01-medical-minimum-api-contract.md、git，開始時記錄 SHA-256，結束比對一致。本輪沒有 stage／commit／push。

## Guardian GET：實際程式及證據

已唯讀核對 11 SHA 的 CasesController.Contacts、CaseContracts、CaseGuardianService.ContactListAsync、CaseAccessService.MedicalActorAsync、GuardianDirectoryAccessChecks.cs、CaseGuardianHarness.cs／csproj 與交付文件。

| 項目 | 5034b3dd → 4246ed17 | 核對結論 |
| --- | --- | --- |
| GET /api/guardians | Controller 從 ActorAsync 改 MedicalActorAsync；Service 從 Medical(actor) 改為 actor.Role 必須 CASE_MANAGER | 後端已有實際角色拒絕，不是僅前端隱藏 |
| CASE_MANAGER | DB users／roles／organizations 重新查詢，User／Organization 都須 ACTIVE | 成功 200，仍僅當前可信院所 |
| MEDICAL_STAFF／ADMIN／PARENT／TEACHER | 明確 403 FORBIDDEN {code,message} | 四種 HTTP 拒絕測試確認回應沒有 Guardian metadata；PARENT 不先載入 Email 驗證資料 |
| 同院所 | Where(g.OrganizationId == actor.OrganizationId) 完整保留 | 兩院互斥查詢測試保留，不以 caller 傳入院所 |
| 未登入／無效帳號／院所 | [Authorize] challenge 或 MedicalActorAsync 的 401 UNAUTHENTICATED | 不存在、停用帳號已有目錄 HTTP 測試；失效／不存在院所由 inner join＋ACTIVE 條件拒絕。新目錄檢查檔未見獨立的停用院所 HTTP 案例，不能宣稱該情境已在共同 Host 實測 |
| DTO | ParentProfileDto 裸陣列，guardianId／displayName／phone／nullable email／uint revision | 無欄位變更，現有 Adapter 相容，revision=0 仍合法 |
| 分頁 | page 1..100000、pageSize 1..100，預設 1／20 | 無 total／search，非法分頁仍 400 INVALID_PAGE |
| 其他錯誤 | CaseErrors 原 503 SERVICE_UNAVAILABLE 等格式保留 | 未新增權限 Permission 名稱，不虛構新錯誤碼 |

11 的 GuardianDirectoryAccessChecks 含 Service 與 TestServer HTTP：非個管師拒絕、無聯絡資料洩漏、同院所、兩院互斥、未認證／不存在／停用帳號、分頁。交付文件記錄新增 20 項、Case／Guardian／Email 359 PASS、Definition 76 PASS、ParentV53 406 PASS。這是 11 已交付的 SQLite／測試認證證據，本輪沒有重跑 11 .NET Harness，也沒有共同 Kestrel／Cookie／MySQL 驗收。

07 的選擇 model／UI／Mock 已只允許 CASE_MANAGER；角色能力模組未改。此次增加四種後端角色的 403 consumer／能力拒絕測試，沒有將前端能力視為正式授權。正式 Guardian GET 仍未接入或啟用；待共同 Host 合入最新 action／Service 並驗證實際 Cookie／Session 及院所失效情境。醫師／治療師的個案分配 Scope 不因目錄收緊而完成。

## nationalId／address nullable 核對與最小修正

已閱讀 11 CaseDto／ParentCaseDto、CaseInput／CaseUpdateInput、CaseGuardianService.Validate／UpdateAsync、CaseRecord／Mapping、LegacyCaseIdentifierChecks.cs。新回應 NationalId 為 string?，舊案可明確回 null；Address 已為 nullable。新增與 PUT 仍用 CaseInput 的 Required、10 碼格式、檢查碼與 Service 驗證，沒有 nullable 寫入例外。revision Mapping 另明確為 int unsigned、NOT NULL、DEFAULT 0、ConcurrencyToken；舊非零版本必須保留。

| 本機檔案／路徑 | 修正前 | 本輪結果／限制 |
| --- | --- | --- |
| medical-api.js caseDto／mask | nationalId 與 address 限 string，null 導致整頁拒絕 | 接受 string 或明確 null；null 投影「未提供」。省略欄位、number／boolean／array／object 仍拒絕，不以假證號補值、不修改原始 JSON |
| medical-case-model.js | toViewModel 再驗證／投影；搜尋姓名／caseCode、排序 updatedAt | 共用 validator 修正後直接相容；搜尋排序不碰 nationalId／address，無需增加不必要 coercion |
| medical-case-detail.js | 用 textContent 顯示 ViewModel 值 | 顯示「未提供」，不出現 null／undefined；不改 DOM／UI／RWD |
| cases.js | API 列表依共用 store、model.selectRows 與頁碼處理 | mixed list 保留所有合法 row，null 不使整頁失敗；無需改動 |
| case-detail.js | API mode 開頭 return，僅 Demo 行為 | 不讀正式 Case DTO；原 Demo／角色限制保留 |
| case-edit.js | 僅 DEMO-001／024 合成表單，非正式 API PUT consumer | 不新增正式編輯入口。未來舊案 PUT 仍須補合法 nationalId 並送實際 Case revision；缺值不能只改其他欄位。不可把遮罩／未提供送回後端或將 revision 歸零 |
| medical-case-create-adapter.js | 只有 address 的局部轉空字串 workaround | 移除該轉換，直接用共用 nullable read validator；兩種新增模式的身分證必填保持，201 回應另要求有效證號，讀取放寬不影響新案成功驗證 |
| primaryContact | MedicalApi 仍只投影原 11 欄；Case Model 固定聯絡人未提供 | 本輪不擴大正式聯絡資料接線。離線 Adapter 直接讀 raw primaryContact，完整／null／省略與列表 null／詳細重查測試保留；正式 contact projection／頁面接線仍待共同 Host |

因此本輪修正 nationalId:null 與 address:null 的讀取相容性，沒有修改新增／PUT 契約、正式角色／Permission／Case Scope 或啟用聯絡人 API。primaryContact 正式資料流仍是明確待辦，不因 nullable 修正而宣稱完成。

11 LegacyCaseIdentifierChecks 實際涵蓋 legacy NULL 保存／fresh context／列表／詳細、跨院／未認證拒絕、POST 缺值／非法證號 400、PUT null 400、不變更舊 revision=7、合法 PUT 7→8 及 stale 409、nullable／revision EF metadata；仍非真 MySQL 驗收。

## 本輪檔案與驗證

只修改五個既有檔案，沒有新增 repository 檔案：

1. EarlyInterventionCare.Api/wwwroot/js/medical-api.js：讀取 nullable 與遮罩空值處理。
2. EarlyInterventionCare.Api/wwwroot/js/medical-case-create-adapter.js：共用讀取處理、維持有效新案 201 證號。
3. tests/MedicalCaseFixtures.cjs：新增合成 mixed legacyRecords export，不改原 records。
4. tests/MedicalCaseGetContract.test.cjs：調整舊有 null 斷言為新契約，新增 10 項 nullable／mixed list／詳細／搜尋排序／新案必填／Guardian 拒絕測試。
5. docs/v5.3/UC-02-case-create-api-preparation.md：本節交接。

完整回歸 **455 PASS、0 FAIL、0 SKIP**（原 445 項依新 nullable 契約修正兩項舊斷言欄位，另新增 10 個 test）。兩種建案模式、Revision 0／衝突、Session／CSRF、防重與 Demo／API 隔離全部隨既有完整前端組執行。這些是離線 Mock／JavaScript 測試，沒有執行正式 Guardian GET／POST、Migration 或資料庫存取。

瀏覽器另以現有 MedicalCasePreviewServer 的 null-fields 合成情境執行原詳細頁，1440×900：nationalId 顯示「未提供」、詳細頁正常、文件 clientWidth=scrollWidth=1440、height=900，main clientHeight=scrollHeight=820；沒有 dialog／新增按鈕，本輪也沒有修改 HTML／CSS。address:null 與混合列表由離線測試驗證，沒有宣稱此既有 browser fixture 已提供 address:null。暫時 viewport 已還原。這是隔離 Node HTTP／Mock 身分，非正式 Host。

證據位於 repository 外 `C:/Users/Sy/.codex/outputs/uc02-nullable-contract-20261130/`：frontend-tests.log、browser-result.json、legacy-null-detail.jpg、uc02-nullable-contract.patch、verification.json、commit-list.txt。git diff --check 與原四檔 SHA-256 檢查通過，HEAD／index 不變。

## 固定版本發布準備

從共同基準 170b08e3 到目前已提交的 07 HEAD：

```text
eefae6cc84decb775440be37842599178feb9aea feat(medical): prepare case creation API integration
224958acb20886815f8481c0c3a3e1ea62cd108c feat(medical): add case evaluator assignment demo
5c9cf7d66f79ca33c998d4e0994327c9fc513ac1 feat(medical): implement offline evaluator assignment core
862c52d64b0e19d823b8864f0b968f9d60c14672 feat(medical): align case creation adapter with nine-field API contract
e3f1c9d90135a7b7395c5f95b9dd716851468a22 feat(medical): add role-based frontend demo controls
0f4e63f5838df28190af2337f2ae432f58d994fe feat(medical): support existing primary contact in case creation
```

前端／離線核心增量：UC-02 初版準備、評估人員分配 Demo／離線核心、九欄固定契約、角色能力 Demo，以及雙聯絡人模式 UI／Adapter／測試。分配 Demo 與核心未成為正式醫師／治療師 Case Scope。最新 nullable 相容與此文件尚未提交，不包含於 0f4e63f。

可立即引用的已提交醫療候選 SHA 是 `0f4e63f5838df28190af2337f2ae432f58d994fe`，具有已核定雙模式與 445 項離線證據；但它仍有舊 nullable 讀取限制。若交付目的是涵蓋 4246ed17 的最新契約，應待使用者確認本輪五檔、另建獨立 Commit 後再引用其完整 SHA；目前不存在該新 SHA，不可用未提交工作樹冒稱固定版本。具備「本輪修正可審查與待提交」條件，尚不具備最新相容版已發布或共同正式 Host 可用的條件。

本輪未提交功能只有這五檔；原四項未提交成果另保護，不應混入新版 Commit。暫不 Push；完成獨立 Commit 後，發布若要包含全部增量會推送本機先前未推的六筆加新 Commit，仍待使用者確認，不能當本輪已授權。

共同 SHA 待確認、HTTPS 網址待建立、共同啟動方式待整合、隔離 MySQL 等待 16、正式可測 API 尚未共同驗收。16 需依 4246ed17 的 national_id nullable、address／email nullable、revision unsigned/default／非零保留與 Guardian 唯一索引等重新比對共同 Schema／Migration／Snapshot，不沿用舊差異數；本輪不新增或套用 migration。共同 Permission／實際醫護分配 Scope、Gateway／Bridge、同源 Cookie／CSRF／失效身分與院所、跨院 404、並行 Revision／交易鎖與重啟讀回仍待驗證。保留所有 Gate。

## 可直接回覆 11 的技術摘要

已取得並核對 `4246ed17eb81c170f7072db7a3d4016fd2bfb353`。Guardian GET 現以 MedicalActorAsync 查有效 DB 帳號／院所，再由 Service 僅允許 CASE_MANAGER；ADMIN／MEDICAL_STAFF／PARENT／TEACHER 拒絕，DTO／同院所／分頁未變，07 雙模式 Adapter 相容。新版 nationalId:null／既有 address:null 會被原 consumer 拒絕，07 本輪已做最小讀取修正，顯示未提供；mixed list、詳細、搜尋排序與兩種新案必填維持，新增成功 DTO 不接受 null 證號。PUT 仍必須合法證號及既有 Case revision，不自行提供 nullable 編輯例外。正式 primaryContact 接線仍待共同 Host，未啟用 Guardian GET 或 Case POST。

本機雙模式已固定於 `0f4e63f5838df28190af2337f2ae432f58d994fe`，本輪五檔相容修正尚未 commit；原 445 加新增 10 共 455 PASS，另有 1440×900 隔離 null 證號頁面實測。共同 HTTPS／MySQL、實際 Cookie／CSRF、目錄停用院所 HTTP 情境及有效分配 Scope 待 11／16 共同驗收。本輪沒有修改後端／Auth／RBAC／Gate／Schema 或原四項未提交成果，也未 commit／push／merge。使用者確認後再產生包含本輪修正的固定 SHA。

---

# UC-02 選用既有主要聯絡人：UI 與離線串接準備

更新：2026-11-30。最新契約固定 `codex/integration-parent-model-union`／`5034b3dd648beac2e7f36bffbfc29c90fb98a567`，取代前次 `ee64bf78dbf310d8269de391b72823e9dddc709d`。實際 DTO／Service／Controller／ExistingPrimaryContactChecks 已於前輪唯讀核對，本輪不修改後端。下方保留前次九欄核對紀錄作歷史證據；其中「同家長多孩子缺口」已由本節的新契約取代。

## 本輪基準、完成範圍與限制

本機 `feature/medical-backend`，起點及結束 HEAD 均為 `e3f1c9d90135a7b7395c5f95b9dd716851468a22`（角色 Demo 獨立 Commit）；UC-02 前次四檔為父 Commit `862c52d64b0e19d823b8864f0b968f9d60c14672`。遠端已知共同交付基準仍為 `170b08e3f362e37fc36e7bd42fdc3b1a8e69aabb`，本機領先 5 筆。本輪不 stage／commit／push／merge。

完成：原九欄預設新增模式、既有聯絡人選擇／唯讀摘要、原生 dialog 清單、分頁、目前頁姓名／手機搜尋、重選及獨立關係；切換模式不改動兒童欄位，隱藏模式欄位 disabled 且不參與驗證／Request。聯絡人相關動作與 Mock 提交都重新檢查已提交角色 Demo 的 `case.create` 能力，只有個管師可操作。醫師、治療師、未知角色直接進頁仍由原角色模組拒絕，不提供選擇清單。

未啟用正式 Guardian GET／Case POST。產品 HTML 只載入無預設 transport 的選擇狀態／UI，不載入 preparation Adapter 或 Mock；HTTP 請求不因切換模式而發生。只有新的隔離 Node Host 注入合成 transport，所有 HTTP `/api/*` 均回 503 API_NOT_CONNECTED；Mock request 只在當頁 JavaScript 記憶體處理，沒有呼叫正式 API。正式 MedicalApi／StaffAuth、Authentication／RBAC／Case Scope、Development Gate、DenyAll、Entity／Migration／MySQL、家長／教師端與分配核心均未修改。

`case-create.js` 原角色能力檢查保留，並排除 disabled 欄位；原本 Demo 提示文字改為「資料檢查完成」，不宣稱正式保存。產品頁的選人入口沒有預設 transport；隔離驗收站可完整操作。未取得可信個管師 Demo context 時，選擇能力預設拒絕。

## 最新契約核對表

| 項目 | 5034b3dd 實際契約 | 本輪 UI／Adapter |
| --- | --- | --- |
| Guardian 查詢 | GET /api/guardians?page=1&pageSize=20；裸陣列 ParentProfileDto[] | createPreparationClient.guardians，明確注入 cookieFetch 才能查詢；正式頁未接入 |
| Guardian 欄位 | guardianId、displayName、phone、nullable email、revision | 嚴格驗證與白名單投影；Email=null 顯示未提供；不從姓名／手機造 ID |
| 分頁 | page 1..100000、pageSize 1..100；無 total／search | 預設 20；上一頁／下一頁；滿 20 才允許試查下一頁，尾頁若正好滿頁可能再遇空頁，沒有虛構總頁數 |
| 搜尋 | 無姓名／手機後端搜尋參數 | 僅目前頁本地篩選，畫面清楚標示；換頁清空 query，不多發搜尋 Request |
| 新增聯絡人 | primaryContact，四欄 displayName／relationship／phone／email | 保留原九欄；空地址／Email=null，原格式、長度、生日／身分證驗證沿用 |
| 選用聯絡人 | existingPrimaryContact，三欄 guardianId／revision／relationship | contactMode=existing 明確分支；不送姓名／手機／Email／ParentUserId／BoundAtUtc，不送 primaryContact |
| 版本 | Guardian uint revision 必填，0 合法 | 不用 truthy 判斷；缺值／null／字串／負值／小數／溢位拒絕；不混 Case revision |
| 關係 | 仍接受原七碼；UI 原五選項 | 每次選人、換模式均清除關係，必須人工重新選擇本次兒童關係 |
| 模式互斥 | 兩物件非 null → 400 INVALID_PRIMARY_CONTACT；皆省略仍是後端舊相容行為 | 前端不使用無聯絡人建案；缺選取／缺版本／缺關係或雙物件均拒絕 |
| 成功 | 201、Location、CaseDto／primaryContact | 沿用完整成功 DTO／同源 Location／caseId 驗證；既有成功回應另比對所選 Guardian ID／revision／關係，成功後模擬導向目標並重新 GET 詳細／列表，顯示後端形狀資料 |
| 保存／綁定 | 選用模式 SERIALIZABLE；不更新 Guardian；新 CaseGuardian 未綁定 | Mock 證明 Request／流程消費，不能證明 MySQL 交易；不複製 Consent／問卷／綁定 |
| 角色差異 | Case POST 只有 CASE_MANAGER；Guardian GET 仍是 ADMIN／CASE_MANAGER／MEDICAL_STAFF | Demo 僅個管師；正式 Guardian GET 角色限制仍需 11／16 核定，前端沒有解決正式後端授權 |

選用模式 Request（全合成）：

```json
{
  "childName": "合成孩子",
  "sex": "MALE",
  "birthDate": "2022-01-01",
  "nationalId": "A123456789",
  "address": null,
  "existingPrimaryContact": {
    "guardianId": "20000000-0000-4000-8000-000000000001",
    "revision": 0,
    "relationship": "MOTHER"
  }
}
```

Guardian GET 裸陣列範例：

```json
[{
  "guardianId": "20000000-0000-4000-8000-000000000001",
  "displayName": "合成聯絡人 01",
  "phone": "0980000001",
  "email": null,
  "revision": 0
}]
```

成功 CaseDto 欄位沿用下方前次回應；primaryContact 的 GuardianId／姓名／手機／nullable Email／Guardian revision 為既有實值，relationship 為本次新選的關係，isPrimaryContact=true、linkStatus=ACTIVE。新 Case revision=0 不代表 Guardian revision=0。列表 primaryContact=null 不作詳細聯絡人缺失判定，詳細重新 GET。

## 本輪錯誤與人工確認

- 400 INVALID_PRIMARY_CONTACT／INVALID_RELATIONSHIP：安全固定提示；本地缺欄位不 dispatch。MVC ValidationProblemDetails 沒有 code 時仍保留 HTTP 400，內部使用 HTTP_ERROR，不虛構後端碼。
- 404 GUARDIAN_NOT_FOUND：清除選取與關係，要求重新查詢並人工選人；後端不存在與跨院同一回應，Mock 不宣稱驗證真跨院 SQL。
- 409 REVISION_CONFLICT：清除舊 ID／版本選取及關係；重新查詢後必須人工選取，再選關係才能 dispatch，沒有默默刷新版本或重送。
- 409 CONTACT_ALREADY_EXISTS：「此聯絡人手機已存在，請確認是否要選用既有聯絡人。」個管師可手動換模式，不自動選人／合併／改寫或重送。
- 409 DATA_CONFLICT：要求先查核資料，保留表單，沒有隱藏重試。
- 401／403／503：沿用 preparation submission 的 Session／授權／未知結果分流。真 StaffAuth／Cookie／CSRF 仍由原 399 項回歸驗證；新瀏覽器站用合成拒絕，不是假裝真 Session／CSRF Pipeline。
- 5xx／網路／不合法成功格式：進 uncertain，鎖住新增與模式操作，先查核結果，不重送。並行點擊只有一個 POST；成功後也鎖住新增。API 沒有業務冪等鍵，不能宣稱 exactly-once。

每名孩子仍須各自完成家長邀請綁定；已綁其他孩子不等於新孩子可見。沒有 Email 的 Guardian 可以建案；後續邀請仍可能 CONTACT_EMAIL_REQUIRED，須另走既有更新／核對程序，不從選用 Request 偷補 Email。

## 隔離站啟動與操作

目前站點：[UC-02 隔離驗收](http://127.0.0.1:54828/__uc02-existing-contact)。程序持續執行期間有效；若停止，重新開 PowerShell 執行：

```powershell
Set-Location -LiteralPath 'C:\Users\Sy\source\repos\Smart-Early-Intervention-Care-System'
node tests/MedicalExistingContactPreviewServer.cjs --port 54828
```

保持此終端機開啟，在瀏覽器開 `http://127.0.0.1:54828/__uc02-existing-contact`。停止只在原終端按 Ctrl+C。若 54828 已被占用，不停止不明程序，改用：

```powershell
node tests/MedicalExistingContactPreviewServer.cjs --port 0
```

使用終端印出的新網址。僅監聽 127.0.0.1，不會啟動 Program／正式驗證或資料庫。

操作：進入「個管師」→預設新增模式可填原九欄；或切換「選用既有聯絡人」→選擇聯絡人→清單可搜尋目前頁／翻頁→點選→核對唯讀摘要→重新選與本次兒童關係→填兒童資料→建立。成功會顯示測試 Host 專用「隔離測試收據」，記錄模擬導向目標的合法 caseId，重新 GET 後顯示遮罩聯絡人。此站沒有跳到正式詳細頁或改寫正式 consumer；實際詳細頁導向仍待共同 Host 接線。重新整理即重置記憶體，不保存於 localStorage／sessionStorage／Cookie。

入口另提供 empty、query-failure、invalid-response、duplicate、stale、missing、expired、csrf、unavailable、network、validation、data-conflict。stale 第一次提交會更新合成版本並拒絕，人工重新查詢／選人可恢復；missing 第一次移除合成選取，重新選其他可用者可恢復。切換角色請從入口操作，醫師／治療師／未知角色直接進頁均拒絕。

## 測試、畫面與保護結果

最終 **445 PASS、0 FAIL、0 SKIP**，原 399 項全部通過，加新增 46 項（非僅將舊數字相加）。包含兩種 Request／互斥、Revision 0 與缺版本、Guardian DTO 異常／重複／包裝／過長陣列、分頁／目前頁搜尋、關係重選、同 Guardian 多孩子、資料未覆寫、原錯誤碼安全提示、404／409 後人工重選、角色拒絕、Session／CSRF／網路／5xx、並行提交、防重及重新 GET／API 隔離。

```powershell
node --test tests/MedicalExistingContact.test.cjs tests/MedicalRoleDemo.test.cjs tests/CaseAssignmentsFrontend.test.cjs tests/MedicalCaseCreatePreparation.test.cjs tests/MedicalCaseGetContract.test.cjs tests/MedicalCaseFrontend.test.cjs tests/MedicalTaskFrontend.test.cjs tests/StaffAuthenticationFrontend.test.cjs tests/StaffPermissionPresentation.test.cjs tests/SharedFrontendDemo.test.cjs tests/MedicalFrontendPackage.test.cjs tests/ResponseDetailFrontend.test.cjs tests/MedicalApiClient.test.cjs tests/MedicalDashboardReminders.test.cjs tests/MedicalDemoEntry.test.cjs tests/MedicalDemoFixtures.test.cjs tests/MedicalV53Ui.test.cjs tests/StaffLoginEntry.test.cjs
```

瀏覽器實測為 1440×900、768×900、390×844 CSS px，新增／既有模式及選擇清單共九組截圖。文件 scrollWidth 不超過 clientWidth；桌面 main 820 高／995 捲動高可捲，平板與手機隨文件垂直捲動；建立按鈕經鍵盤聚焦後各自落於 viewport 內。dialog 桌面 bottom=884（900 高）、手機 x=16、right≈359.2、bottom=828（844 高），長清單內部可捲，不縮小原表單文字。已實際操作目前頁搜尋、第二頁 3 筆、模式切換兒童值保留、缺 Email 摘要、兩模式成功、409 衝突與人工恢復、404、503 鎖定、空清單／失敗／異常回應、角色拒絕與 API 文件不注入 Fixture；暫時 viewport 已還原。

輸出在 repository 外 `C:/Users/Sy/.codex/outputs/uc02-existing-contact-20261130/`：final-tests.log、browser-results.json、browser-scroll-buttons.json、各模式／尺寸／錯誤 JPG、uc02-existing-contact.patch、verification.json、index.html。過程一次額外邊界檢查的瀏覽器操作逾時，重新綁定原分頁後補完三尺寸按鈕／捲動檢查並重設 viewport；不將逾時當產品失敗或略過驗收。

修改六檔：case-create.html、css/case-create.css、js/case-create.js、js/medical-case-create-adapter.js、本文件、tools/medical-frontend/assets.cjs（把兩個純 UI 模組加入原靜態包相依）。新增六檔：js/medical-contact-selection.js、js/case-create-contacts.js、tests/MedicalExistingContactFixtures.js、tests/MedicalExistingContactPreviewRuntime.js、tests/MedicalExistingContactPreviewServer.cjs、tests/MedicalExistingContact.test.cjs。

原四項未提交成果（integration-manifest.md、init-0-to-04.generated.sql、07-01-medical-minimum-api-contract.md、git）以開始時 SHA-256 比對保持一致；角色能力／角色 UI 模組及分配核心無差異，case-create.js 原能力檢查仍保留。Git diff 僅本輪十二檔，與原四項成果分開輸出；未做 commit。

## 待共同整合及可直接回覆 11 的摘要

共同 SHA 待確認、共同 HTTPS 網址待建立、共同啟動方式待整合、共同隔離 MySQL 等待 16、正式可測 API 尚未共同驗收。需核定 Guardian GET 的個管師角色限制，整合時保留院所／角色／CSRF／Case Scope；核對 SERIALIZABLE 鎖、並行 Revision 更新／重複建案、nullable schema／索引、重啟保存、201 Location／PathBase、真 Cookie／Session 失效與成功後正式詳細頁接線。既有跨輪次 Task Completion 與 Development Gate 不變，不由新聯絡人模式推定完成度。

可回覆 11：07 已依 `5034b3dd648beac2e7f36bffbfc29c90fb98a567` 完成新增／既有主要聯絡人兩模式的醫療 UI 及離線 Adapter。既有模式只傳 GuardianId、必填且允許 0 的 Guardian revision，以及重新選擇的本次兒童關係；不覆寫姓名／手機／Email，不複製綁定或 Consent。清單使用裸陣列契約、20 筆分頁與目前頁本地搜尋；404／409 清除舊選取後人工重查，重複手機只提示手動切換，未知結果禁止重送。原 399 項加新增 46 項共 445 PASS，三尺寸 UI／dialog／錯誤與角色拒絕實測完成。正式 Guardian GET／Case POST 仍未啟用，沒有 MySQL 端到端證據；Guardian GET 目前仍允許多種醫療角色，請與 16 核定正式授權後再接共同 Host。本輪不 commit／push／merge，待使用者畫面驗收。

---

# 前次九欄契約核對紀錄（2026-11-29）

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
