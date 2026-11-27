# UC-02 新增個案前端 API 串接準備草案

07 以固定版本 `170b08e3f362e37fc36e7bd42fdc3b1a8e69aabb` 為基準，準備九欄新增個案的 Adapter、提交協調與離線測試。11 已確認單一交易建立個案、主要聯絡人及關係，地址與 Email 選填，詳細 GET 提供 nullable primaryContact；正式 SHA 與 JSON 範例尚待交付。

目前沒有任何 HTML 載入新 Adapter，未改動原有九欄 UI、CSS、RWD、Demo handler、MedicalApi、StaffAuth 或 Case Model。新模組不提供預設 HTTP transport；測試明確注入在 VM 中執行的既有 StaffAuth.cookieFetch，其底層 fetch 完全由 tests 的虛構替身處理。這不是正式新增、資料庫保存或瀏覽器畫面驗收。

## 九欄 Mapping

| HTML name | 候選 Request 欄位 | 型別 | 必填 | 映射與驗證 |
| --- | --- | --- | --- | --- |
| childName | childName | string | 是 | trim 外側空白，保留內文及換行 |
| gender | sex | string | 是 | male → MALE；female → FEMALE；unspecified → UNKNOWN |
| birthDate | birthDate | YYYY-MM-DD | 是 | 真實曆日、非未來；參考日採 Asia/Taipei |
| nationalId | nationalId | string | 是 | trim、大寫、10 碼及檢查碼，不截斷 |
| address | address | string 或 null 待確認 | 否 | 非空 trim；空值須由 Adapter 明確指定候選政策 |
| contactName | contactName | string | 是 | trim 外側空白，保留內文及換行 |
| relationship | relationship | string | 是 | father/mother/grandparent/relative/other → 同名大寫 |
| phone | phone | string | 是 | 沿用表單移除非數字規則，09 開頭共 10 碼，不截斷 |
| email | email | string 或 null 待確認 | 否 | 非空 trim 並驗證基本 HTML Email 語法 |

Adapter 只輸出以上九個 API 欄位，忽略輸入中的 userId、organizationId、caseId、狀態及稽核欄位。後端仍須執行完整驗證及授權。最長長度與正式 Email 規則待 11 確認，不在本階段擅自新增 UI 限制。

以下僅為測試採用的一種候選，**不是正式 Request**：

```json
{
  "childName": "測試幼兒",
  "sex": "MALE",
  "birthDate": "2021-05-12",
  "nationalId": "A123456789",
  "address": "",
  "contactName": "測試家長",
  "relationship": "MOTHER",
  "phone": "0912000000",
  "email": null
}
```

`createContractAdapter` 必須明確設定 emptyAddress 與 emptyEmail。測試涵蓋空字串／null 兩種候選；沒有設定即拒絕，不默認某種格式已核定。若正式契約使用省略欄位或巢狀 Request，待範例確認後只修改 Adapter。

## 成功回應與重新查詢

測試候選是 `POST /api/cases` 回 201 與 `{ "caseId": "非空 UUID" }`。caseId 的欄位名稱集中在 createdIdField；不使用 Location、caseCode、Demo ID 或前端自行產生的 ID 猜測成功。

提交協調順序為：驗證 Session 與測試專用寫入授權 → 九欄驗證 → StaffAuth.cookieFetch → 驗證狀態及 Response → 再確認登入者未切換 → 導向 `case-detail.html?source=api&caseId=...`。詳細頁由 GET 重新取得資料；返回列表再 GET `?page=1&pageSize=20`，不以 POST 輸入建立假資料列。

成功狀態、Response 是否為完整 DTO、是否包裝 data、UUID 大小寫、Location 與錯誤格式均待 11 確認。現有 Case GET 的 11 欄及裸陣列仍沿用 MedicalApi；本模組不改寫正式消費者。

## nullable primaryContact

contactFields 集中處理 container/name/relationship/phone/email，測試候選為：

```json
{
  "primaryContact": {
    "displayName": "測試家長",
    "relationship": "MOTHER",
    "phone": "0912000000",
    "email": null
  }
}
```

上述物件是附加於既有 11 欄詳細 DTO 的候選。displayName 等子欄位尚未核定；測試亦涵蓋替換 name/container/createdIdField，避免把多個猜測名稱分散到頁面。

- 完整聯絡人：投影為既有 ViewModel 的 contactName、relationship、phone、email，沿用遮罩原則。
- Email 為 null、空字串或省略：顯示「未提供」，保留其他聯絡人資料。
- primaryContact 為 null 或舊 DTO 省略：四欄均顯示「未提供」，不載入 Demo。
- 聯絡人物件格式異常：僅聯絡人投影為未提供，標記 primaryContactState=invalid；有效兒童資料不因此消失。正式契約確認後再核定此降級政策及監控方式。
- 個案本身 DTO 或 caseId 不一致：拒絕整份結果，不容許跨個案混用。

目前沒有修改正式詳細頁，故不宣稱現有頁面已顯示新版 primaryContact。後續須在原始 JSON 被既有 MedicalApi.caseDto 丟棄額外欄位之前接入 Adapter。

## 安全與錯誤

Preparation Client 只接受明確注入的 cookieFetch、HTTPS origin 與 API source。測試使用既有 MedicalApi 同源 transport 與真實 StaffAuth JavaScript，驗證 `/api/auth/csrf`、X-EarlyCare-CSRF、same-origin Cookie、同源 prefix、redirect:error，以及跨來源先拒絕。正式接線仍必須使用 StaffAuth.cookieFetch，不提供自行讀取 Cookie／JWT 的替代方案。

提交協調的 canCreate 預設 false；醫療角色及 case.read 不會變成新增權限。測試允許的寫入回呼僅位於 tests，正式 Permission 名稱與配置由 11／16 核定；後端仍須檢查 Permission、有效院所與個案範圍。

同時點擊僅發送一次；已取得成功 ID 後拒絕再次提交。400、401、403（含 CSRF）、409、429、5xx、網路錯誤、非 JSON、錯誤成功狀態及無效 caseId 均不可顯示成功。POST 後遇 5xx、斷線或無法確認回應時，進入 uncertain，要求先查核結果，禁止直接重送；伺服器是否提供冪等鍵尚待確認，不自行聲稱 exactly-once。

失敗時本模組不修改、截斷或清空呼叫者輸入，也不將 SQL 或任意後端訊息顯示給使用者。既有 StaffAuth 的 401 仍清除受保護內容並導回登入；不以保留表單為理由繞過此保護。跨登入導頁恢復未送出資料的需求與生命週期待正式接線共同確認；不將敏感表單存入 localStorage、sessionStorage、URL 或 log。

## 測試與正式接線

```powershell
node --test tests/MedicalCaseCreatePreparation.test.cjs tests/MedicalCaseGetContract.test.cjs tests/MedicalCaseFrontend.test.cjs tests/StaffAuthenticationFrontend.test.cjs tests/StaffPermissionPresentation.test.cjs
```

2026-11-27 執行結果：149 項通過、0 項失敗，包含新增 58 項與既有回歸 91 項。HTML、CSS 與原有頁面 JavaScript 均未修改，本階段沒有新增畫面或進行 1440×900 瀏覽器視覺驗收；正式接線後必須再驗收實際頁面。

測試替身不註冊到 Host，僅驗證前端協調與回應消費，不證明 MySQL 交易、CSRF 伺服器中介軟體或正式 Permission 已驗收。

11 待交付：固定 SHA、正式九欄 JSON、空值政策、primaryContact 子欄位／角色代碼、成功及錯誤格式、建立 Permission、儲存衝突／重複手機規則、交易回滾與冪等策略、GET Address 是否允許 null。

16 待交付：共同 User／Case／Guardian Schema 與 Migration、選填值的資料庫表示、主要聯絡人關聯及唯一性、院所回填、隔離 MySQL、經核准 RolePermission、共同 HTTPS／JWT／可信 Origin 設定。

正式接線順序：核對三人固定 SHA → Adapter 對正式樣本測試 → 接入既有 MedicalApi 與 Case Model → 原新增頁載入 StaffAuth 及提交協調（維持九欄畫面）→ 核准後恢復 API 新增入口 → 共同 MySQL 保存／回滾／重新查詢驗收 → 1440×900 與窄螢幕、對話框及錯誤呈現驗收。追蹤、問卷、Workflow、Excel、DenyAll 與其他 Gate 均不在此階段改動範圍。
