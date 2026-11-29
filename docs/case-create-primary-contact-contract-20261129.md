# 個案與主要聯絡人一次保存契約

後續補強：選用既有 Guardian 的原子建案 Request、版本檢查與錯誤碼見 [UC-02 既有聯絡人交接](case-create-existing-primary-contact-20261129.md)。原九欄新增格式繼續相容；相同手機不會自動選用或覆寫聯絡資料。

舊資料相容：查詢回應的 `nationalId` 改為 nullable，新增與修改 Request 仍必填；詳見 [第六筆 Migration 欄位對接](case-legacy-national-id-revision-handoff-20261129.md)。

日期為 2026 年 11 月 29 日。程式基於 `codex/integration-parent-model-union` 的 `29708e13b11f90f2b7e556086737f020c1593ff6`，本輪工作目錄加入以下修改，尚待建立新的固定 Commit。

## 附件核對結果

已讀取 `07-parent-integration-handoff.zip` 並驗證 SHA256.json 內 11 個檔案的雜湊全部相符。ZIP SHA-256 為 `F49D0658A0D914A951BF3739B5460CEC2DC24B5BE1B90F05316852F28EC41F39`。附件基準為 `feature/medical-backend`／`170b08e3f362e37fc36e7bd42fdc3b1a8e69aabb`。

附件確認醫療端已有兩支 GET，Guardian／Invitation 有模型但缺正式業務 API，家長登入及填答模組需從家長端來源整合。本次補齊九欄建案後端與主要聯絡人回傳，沿用既有 CaseGuardianService 的單一實作。

## 新增個案

`POST /api/cases`，使用共同已驗證 JWT。醫療 Cookie reader、同源與 CSRF 由共同 Host 的既有設定處理。後端重新查有效帳號、角色及院所，新增只允許 `CASE_MANAGER`。

Request 型別為 `CaseCreateInput`，五個兒童欄位加上四個聯絡欄位。

```json
{
  "childName": "虛構測試孩子",
  "sex": "UNKNOWN",
  "birthDate": "2022-01-01",
  "nationalId": "A123456789",
  "address": null,
  "primaryContact": {
    "displayName": "虛構聯絡人",
    "relationship": "MOTHER",
    "phone": "0980000001",
    "email": null
  }
}
```

`childName`、合法國民身分證、有效生日及性別依原契約驗證。性別為 MALE／FEMALE／UNKNOWN。若提供 primaryContact，姓名、關係及手機必填，Email 選填。手機沿用台灣手機正規化規則。前端將聯絡人姓名對應至 `primaryContact.displayName`。

關係碼為 FATHER、MOTHER、GRANDPARENT、RELATIVE、OTHER，並保留既有 GUARDIAN、CAREGIVER 相容性。前端可依已確認需求呈現父親、母親、祖父母、其他親屬及其他。

地址及 Email 可省略、傳 null、空字串或空白，後端統一存為 NULL。非空 Email 仍須符合既有 EmailAddressIdentity 驗證，地址上限 300 字，Email 上限 254 字。

為保留既有單純建案呼叫，省略 primaryContact 時仍建立個案，回傳 primaryContact=null。九欄前端應完整送出 primaryContact 物件。UPDATE DTO 維持獨立，不透過 Case PUT 暗中更新聯絡人。

成功回 201 與 `/api/cases/{caseId}` Location，CaseDto 新增 nullable primaryContact。

```json
{
  "caseId": "11111111-1111-4111-8111-111111111111",
  "caseCode": "CASE-由後端產生",
  "childName": "虛構測試孩子",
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
    "displayName": "虛構聯絡人",
    "phone": "0980000001",
    "email": null,
    "relationship": "MOTHER",
    "isPrimaryContact": true,
    "linkStatus": "ACTIVE",
    "revision": 0
  }
}
```

時間、代碼、CaseId、GuardianId、院所及初始狀態皆由後端產生。建立聯絡資料時 ParentUserId 和 BoundAtUtc 維持 null，家長仍須依正式邀請完成綁定。

## 一致性及聯絡資料共用

Case、GuardianContact、CaseGuardian 以同一 scoped DbContext 的一次 SaveChanges 保存，使用 EF 關聯式預設交易。關聯列寫入失敗時三筆一起回滾，且清除本次失敗的 Added entries，避免後續重試時意外補寫。

同院所手機已存在時回 `409 CONTACT_ALREADY_EXISTS`，不建立半筆個案，也不覆寫或自動認領既有聯絡人。既有照顧者共用仍走既有建案加 Guardian link 流程。跨院同手機不會共用同一筆 Guardian。

## 詳細查詢與列表

`GET /api/cases/{caseId}` 對可讀的醫療身分回傳 CaseDto，增加該個案 ACTIVE 主要聯絡人的姓名、手機、Email、關係與識別碼。聯絡人須屬於同院所；尚未完成家長綁定仍可作為醫療聯絡人顯示。無主要聯絡人或關係已撤銷時回 null。

列表維持直接陣列、原本分頁參數及空陣列 `[]`。本版 CaseDto 增加的 primaryContact 在列表為 null，詳細 GET 再載入聯絡資料。家長孩子列表維持 ParentCaseDto，不把其他照顧者聯絡資料加進家長回應。

家長來源 CasesController 舊路由仍有範圍保護；整合到醫療共同 Host 時，兩支醫療 GET 繼續保留 CASE_MANAGER／MEDICAL_STAFF 的角色檢查。新版醫師／治療師分配 Scope 尚待其固定實作。

## 與家長邀請及綁定的銜接

聯絡人 Email 選填不代表可略過 Email 綁定資格。未補齊 Email 時，發邀請回 `409 CONTACT_EMAIL_REQUIRED`，也不建立邀請。醫療人員可先透過原 Guardian 更新功能補 Email，再發出指定 Email 的一次性邀請。

既有 Email 登入、指定信箱、一次性消耗、錯誤信箱、過期／撤銷拒絕、家長帳號及院所有效性檢查均納入回歸。家長登入及填答真 Gateway／MySQL 的驗收範圍見原家長固定交接文件。

## Schema 與共同檔案交接

| 位置 | 本輪差異 | 資料庫整合需求 |
| --- | --- | --- |
| cases.address | Entity／Mapping 改為 nullable，DTO 亦為 nullable | 既有 NOT NULL 結構須由共同 Migration 調整；新缺值存 NULL。 |
| guardians.email | Entity／Mapping 改為 nullable，Guardian DTO 亦為 nullable | 同上；邀請前仍驗證 Email。 |
| Case／Guardian／Link | 延續既有院所 FK、同院手機唯一及單一 ACTIVE 主要聯絡人約束 | 保留原 FK／索引及 Guid、UTC 契約。 |
| CaseAccessService | 將已發布 `2156c62` 的最小醫療查詢納入家長來源 | 共同版需逐方法核對，保留家長 Email 分支。 |
| CasesController | POST 使用 CaseCreateInput，Detail 載入 primaryContact | 不能與 MedicalCaseReadController 重複註冊相同 GET；逐 action 整合。 |
| CaseDto | 增加最後一個選填 PrimaryContact 參數 | 醫療端 CaseDto.cs 與家長端 CaseContracts.cs 保留單一型別宣告。 |

本輪未修改歷史 Migration、Snapshot、Program.cs 或既有資料庫。正式 MySQL Schema 更新與資料導入由共同資料層審查。新個案蒐集與 Consent 的正式作業順序仍待院方確認，本期驗證全部使用合成個資。

## 離線測試與後續驗收

- Case／Guardian／Email Harness 為 260 PASS，其中本輪增加 35 個檢查，涵蓋九欄保存、新 DbContext 重讀、選填 NULL、格式驗證、重複手機、跨院拒絕、建立角色、HTTP 201／Location／詳細查詢，以及關聯寫入失敗的整筆回滾。
- 家長 V5.3 Harness 為 254 PASS，問卷寫入仍為 Fake Gateway。API Release Build 通過，0 警告、0 錯誤。
- 驗證使用 SQLite／TestServer 與合成資料，未取得本輪真 MySQL 保存、共同 Cookie／CSRF Pipeline 及並行寫入驗收證據。

07 可依上述 Request／Response 串接九欄前端。16 須核對 cases.address、guardians.email 的 nullable 變更與原本 Case／Guardian 缺表／缺欄位，再提供相容 Schema。共同 Host 接線後實測個管師新增、醫療詳細查詢、失效身分 401、跨院 404、非個管師新增 403 及重啟後讀回。
