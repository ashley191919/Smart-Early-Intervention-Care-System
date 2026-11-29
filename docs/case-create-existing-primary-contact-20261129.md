# UC-02 選用既有主要聯絡人：後端交接

日期：2026-11-29。以家長分支 `codex/integration-parent-model-union`／`ee64bf78dbf310d8269de391b72823e9dddc709d` 為基底的後續修改。固定版本為本文件首次加入 Git 的提交，可用 `git log --diff-filter=A -1 --format=%H -- docs/case-create-existing-primary-contact-20261129.md` 取得完整 SHA；供組員以該固定提交核對，不用舊基底代替新功能版本。

已閱讀 07 的 `UC-02-case-create-api-preparation.md`。本次處理其「同一家長多孩子、九欄建案遇既有手機 409」缺口，不接入或啟用醫療前端、共同 Host、家長真 Gateway。

後續第六筆 Migration 欄位對接另見 [舊個案 nationalId／Revision](case-legacy-national-id-revision-handoff-20261129.md)：查詢 DTO 可回傳 nationalId=null，新案仍必填；不改變本文件的既有聯絡人選用與每孩子綁定規則。

## 1. 路由與選用流程

沿用 `POST /api/cases`、`201 Created`、Location 及 CaseDto／primaryContact 回應，沒有第二套建案 Service。新增仍只允許後端確認的 `CASE_MANAGER`；登入、院所、Cookie JWT／CSRF 及個案可見範圍維持原契約。

1. 由有權限的個管師透過既有 `GET /api/guardians?page=1&pageSize=20`，取得同院所候選聯絡人（裸陣列，沿用既有分頁限制）。Response 的 `guardianId`、`revision` 是後端選取依據；不能以姓名或手機自行組出 ID。
2. 前端讓個管師核對並明確選取聯絡人，再另外選擇這名孩子的關係。人工核對不等於已驗證家長的 Email 或監護資格。
3. POST 選用 `existingPrimaryContact`，不送 `primaryContact`。後端重新依可信 actor 的院所、GuardianId 與 revision 查核。
4. 成功後依後端 caseId 導向並重新 GET 詳細／列表。不要從輸入資料自行顯示保存成功。

既有查詢是醫療聯絡人查詢；本次沒有新增公開的手機查人或家長查找他人聯絡資料的入口。若共同 Host 尚未接入該 GET，07 須依白名單另行整合，不能略過核對直接重送 POST。

後續權限收緊：上述 `GET /api/guardians` 僅允許 CASE_MANAGER；ADMIN、MEDICAL_STAFF、PARENT、TEACHER 回 403，詳見 [聯絡人目錄權限交接](guardian-directory-case-manager-access-20261129.md)。不以醫療角色身分放行整院清單。

## 2. Request：選用既有聯絡人

```json
{
  "childName": "第二名合成孩子",
  "sex": "UNKNOWN",
  "birthDate": "2022-01-01",
  "nationalId": "A123456789",
  "address": null,
  "existingPrimaryContact": {
    "guardianId": "22222222-2222-4222-8222-222222222222",
    "revision": 0,
    "relationship": "MOTHER"
  }
}
```

UUID 僅示意；必須替換為該環境 GET 取得的真實合成 GuardianId。`revision` 是 Guardian 的 uint 整數版本，必填且允許 0，不是 Case Revision、BindingGeneration 或問卷 Draft Revision。

DTO 為 `ExistingPrimaryContactInput`。`guardianId` 不得為空 Guid；`revision` 不得省略／null；關係接受原七碼，UI 繼續用父親、母親、祖父母、其他親屬、其他五選項。相容碼 GUARDIAN／CAREGIVER 不要求本次擴充 UI。

| Request 模式 | 行為 |
| --- | --- |
| 只有 `primaryContact` | 原九欄建案：建立新 Guardian；同院手機重複仍 409，不自動選用 |
| 只有 `existingPrimaryContact` | 明確選用同院 Guardian，建立新 Case 及一筆主要聯絡關係 |
| 兩者都非 null | 400 `INVALID_PRIMARY_CONTACT`，不建立任何資料 |
| 兩者皆省略／null | 保留舊的單純建案相容行為；不是前端繞過聯絡人衝突的方法 |

選用物件不提供姓名、電話、Email、ParentUserId 或 BoundAtUtc 的修改契約；既有 JSON serializer 的未知欄位行為不變，這些額外值不會被用來更新 Guardian 或綁定。修改聯絡資料須另走原本具版本檢查的更新 API。

## 3. Response 與錯誤

201 沿用原 CaseDto，`primaryContact` 回傳既有 Guardian 的實際姓名、手機、nullable Email、GuardianId、revision，以及此次新關係的 `relationship`、`isPrimaryContact:true`、`linkStatus:"ACTIVE"`。新孩子的關係不會覆寫其他孩子的關係。Location 仍由 CreatedAtAction 產生。

| HTTP | code／來源 | 前端處理 |
| --- | --- | --- |
| 400 | `INVALID_PRIMARY_CONTACT`，或 MVC ValidationProblemDetails | 擇一聯絡模式並補齊 ID、版本與關係；不能假設所有 400 都有 code |
| 400 | `INVALID_RELATIONSHIP`／既有兒童欄位驗證 | 修正輸入，不建立孤立個案 |
| 401 | 既有 challenge／`UNAUTHENTICATED` | 沿用醫療登入處理 |
| 403 | `FORBIDDEN` | 非 CASE_MANAGER 不能新增 |
| 404 | `GUARDIAN_NOT_FOUND` | 不存在與跨院 Guardian 同一回應，不洩漏外院資料；重新選取可用聯絡人 |
| 409 | `REVISION_CONFLICT` | 聯絡人自選取後已變更，重新查詢、人工核對版本後才可重新提交 |
| 409 | `CONTACT_ALREADY_EXISTS`／`DATA_CONFLICT` | 新增模式原規則保留；不可自動切換共用或猜 GuardianId |
| 503／網路失敗 | 原 `SERVICE_UNAVAILABLE` 等 | 不顯示成功、不自動重送；先確認是否已建立 |

本次沒有 POST 業務 Idempotency-Key。合法重送選用模式也可能建立另一個 Case，不能宣稱 exactly-once；同時點擊防重與結果不明時停止重送仍由前端保留。

## 4. 原子保存與綁定界線

選用模式使用同一個 ApplicationDbContext 的明確 `SERIALIZABLE` 交易，涵蓋同院 Guardian 查詢、revision 比對、新 Case／CaseGuardian 的一次 SaveChanges 與 Commit。Guardian 採 AsNoTracking 查詢，不修改／新增／刪除原 Guardian。失敗時交易回滾並清除本次新增的 tracked entries，避免後續 SaveChanges 偷存孤立個案。

這是獨立建案操作的交易，不是家長 Submit v0.3 全域文件／院所協調鎖協定，也不供 transaction Adapter 嵌套使用。MySQL 的實際鎖、死鎖與並行操作仍須共同環境驗收；未增加自動重試。

新 CaseGuardian 為 ACTIVE 主要聯絡關係，`BoundAtUtc=NULL`，**不代表家長已取得新孩子的權限**。即使同一 Guardian 已有 ParentUserId，或先前已綁定另一名孩子，也需新孩子專屬邀請及合法兌換。其他孩子既有綁定、Consent、答案均不移轉／不複製。

Email 仍可選填。既有 Guardian 沒有 Email 時可建案，但發綁定邀請仍回 `409 CONTACT_EMAIL_REQUIRED`；須走原本的聯絡資料更新及核對程序，不能由建案請求默默補入可信 Email。

## 5. 最小檔案與整合責任

- 產品：`EarlyInterventionCare.Api/DTOs/Cases/CaseContracts.cs`、`EarlyInterventionCare.Api/Services/Cases/CaseGuardianService.cs`。
- 測試：`tests/ExistingPrimaryContactChecks.cs`、`tests/CaseCreateIntegrationChecks.cs`、`tests/CaseGuardianHarness.cs`、`tests/CaseGuardianHarness.csproj`。
- 07：選用既有聯絡人 UI／Adapter、取得 GuardianId／revision、互斥 Request 模式、錯誤提示與重新 GET。原 399 項前端結果不代表已涵蓋本次新增模式。
- 16：共同 Schema 及 MySQL 驗收；本次沒有 Entity／Mapping／Migration／Snapshot 差異。

不整檔覆蓋共用 Controller、Program／DI 或醫療認證。Case GET 與醫療端 MedicalCaseReadController 同路由的整合衝突，仍沿用原白名單處理。

## 6. 驗證

本輪使用測試執行檔的 SQLite 與 HTTP TestServer，不連 MySQL、不寄實際 Email、不執行 Migration／Seed。

```powershell
dotnet run --project tests/CaseGuardianHarness.csproj --no-launch-profile -c Release -p:BaseOutputPath=C:/Users/ashle/AppData/Local/Temp/earlycare-existing-contact-20261129/
```

Case／Guardian／Email 共 **308 PASS**（原 265，加本次 43 項），同次讀題檢查 **76 PASS**。涵蓋：一 Guardian 多孩子、同院確認、角色拒絕、跨院／不存在 404、缺版本／混合模式 400、舊版本 409、原聯絡資料不變、關係各自保存、新 DbContext 重讀、依賴插入失敗整筆回滾及失敗後沒有 pending insert。

API Release Build 0 警告、0 錯誤；另重跑 ParentV53 **406 PASS**、Node 家長前端 **99 PASS／0 FAIL**。前端選用既有聯絡人的新操作由 07 接續實作，這 99 項不是該新增 UI 的驗收。

另實際走兩名孩子各自邀請兌換：第一名綁定不會開放第二名；第二名完成綁定後才出現在孩子清單。上述皆隔離測試，非共同 HTTPS／Cookie／MySQL 的正式驗收結果。共同 Host 尚未就緒；Task GET 的 Development Gate 與跨輪次 Completion 限制未修改。
