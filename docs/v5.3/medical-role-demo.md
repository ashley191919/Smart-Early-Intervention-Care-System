# 醫療端角色權限前端第一階段

日期：2026-11-29。基準為 Local `feature/medical-backend`，HEAD `5c9cf7d66f79ca33c998d4e0994327c9fc513ac1`。共同遠端基準仍為 `170b08e3f362e37fc36e7bd42fdc3b1a8e69aabb`。

此階段僅提供隔離的角色 Demo 呈現及操作檢查。正式 Session、Permission、Case Scope、醫療 API 與後端同院所全讀行為均未修改。原本醫療頁面、一般 Demo 與 API Gate 維持原有行為；只有測試 Host 注入 Fixture 的文件啟用新角色呈現。沒有新增角色選擇器至正式登入頁。

## 可操作驗收站

```powershell
node tests/MedicalRolePreviewServer.cjs
```

程式只監聽 `127.0.0.1`，輸出隨機 Port 的 `/__medical-role-preview` 入口。此次運行的驗收站為 `http://127.0.0.1:54827/__medical-role-preview`；停止程序後須重新啟動並使用新輸出的網址。入口提供個管師、醫師 A/B、治療師 A/B；切換只在此隔離入口進行。它不執行正式 Program、不建立 JWT、不連 MySQL，也不代表正式登入成功。

## 共用能力與 UI 分層

```mermaid
flowchart TD
  Host[tests/MedicalRolePreviewServer] --> Fixture[共用虛構個案／既有人員 ID／分配集合]
  Fixture --> Model[medical-demo-capabilities.createContext]
  Model --> UI[medical-demo-role-ui]
  UI --> Cases[原 cases 列表與詳細頁]
  UI --> Editors[原聯絡／預約／待辦／分配 Dialog]
  UI --> Results[原問卷結果頁]
  Model --> Guards[can / require / run]
  Guards --> Editors
```

`medical-demo-capabilities.js` 為可在 Node 或瀏覽器使用的純模型。注入 actor、院所、個案與分配 Fixture，提供 `can`、`owns`、`list`、`require`、`run`、分配快照與同頁分配更新。角色判斷集中於此，其他 UI 只詢問能力碼。未知角色、停用、院所不符、資格不符、未分配及未知能力均拒絕。`isolated=true` 與 `mode=demo` 都必須成立；這些參數不是正式授權證據。

`medical-demo-role-ui.js` 只接受隔離 Host 注入的 JSON 元素；產品 HTML 沒有載入或啟用它。建立後的 actor 與公開 facade 為唯讀。它負責頁面存取、統一入口隱藏、事件 capture guard、角色名稱、導覽與頁籤；新增的控制項也經 MutationObserver 處理。既有寫入函式與 submit／confirm callback 另有能力檢查，不能僅靠取消 hidden 或繞過 DOM capture 直接執行。

`MedicalRolePreviewRuntime.js` 只由隔離 Host 提供，替代該回應中的 SharedDemo／MedicalDemo 資料來源，使用記憶體及既有合成問卷。原 `shared-demo.js` 仍有歷史 localStorage Demo 功能，因此新角色測試文件不載入它；原檔及家長／教師程式均沒有修改。問卷指派、教師 grant、答題寫入等替身方法全部拒絕，避免借用其他端的 Demo 造成跨角色持久化。

未來正式能力 provider 可沿用 `can(capability, caseId)` 的呈現呼叫契約，但必須另接可信 StaffAuth Session／已核定 Permission 與後端回傳的可存取個案；不能把 `isolated=true`、Fixture actor 或本地分配拿來啟用正式權限。本階段沒有建立自動降級到 Demo 的正式 adapter。

## 能力矩陣

以下僅適用新角色隔離 Demo。DOCTOR／THERAPIST 只沿用人員 Fixture 分類，正式角色仍只有 CASE_MANAGER／MEDICAL_STAFF。

| 功能 | 個案管理師 | 醫師 | 治療師 |
|---|---|---|---|
| 個案列表／基本資料 | 同院所全部 Fixture | 有效分配給自己 | 有效分配給自己 |
| 新增個案 | 原九欄驗證頁；不假裝已保存 | 隱藏且直接存取拒絕 | 同醫師 |
| 編輯個案 | 原有支援的兩個詳細 Fixture | 隱藏且 callback 拒絕 | 同醫師 |
| 聯絡新增 | 可操作原記憶體 Dialog | 不開放 | 不開放 |
| 預約新增／編輯／取消 | 可操作原記憶體 Dialog | 不開放 | 不開放 |
| 待辦新增／編輯／完成／取消 | 可操作原記憶體 Dialog | 不開放 | 不開放 |
| 評估人員清單／調整／解除 | 可，保留原多選及解除確認 | 不開放 | 不開放 |
| 問卷進度／原始結果 | 可，須在個案 Scope | 自己的個案 | 自己的個案 |
| 問卷下載 | 僅沿用既有可用能力；目前結果頁無下載檔案 | 同個管師，且須在 Scope | 同醫師 |
| Dashboard／提醒 | 未核定，隱藏並拒絕直接頁面 | 同左 | 同左 |
| 個案狀態管理 | 未核定，不開放操作 | 同左 | 同左 |
| 問卷指派 | 未核定，不開放操作或直接呼叫 SharedDemo.assign | 同左 | 同左 |
| 評估人員讀追蹤／其他評估人員 | 個管師可讀管理資料 | 未核定，不載入對應頁籤／內容 | 同醫師 |

「questionnaire.download」是 Demo 能力條件，不是正式 Permission，也不會啟用原本 disabled 的下載按鈕。沒有新增假 Excel、Word 或正式下載路由。UC-02 Create 仍只做原有欄位檢查，不呼叫未確認的 POST，不把表單值當資料庫保存結果。

## Fixture 與個案 Scope

人員沿用 `case-assignment-demo-data.js` 的 ID、姓名及專業：

| 驗收角色 | Demo ID | 固定可見個案 |
|---|---|---|
| 個管師 | DEMO-MANAGER-001 | 原本 24 個同院所 Demo 個案 |
| 醫師 A／王醫師 | DEMO-STAFF-001 | DEMO-001 |
| 醫師 B／李醫師 | DEMO-STAFF-002 | DEMO-002 |
| 治療師 A／陳治療師 | DEMO-STAFF-003 | DEMO-001、DEMO-003 |
| 治療師 B／林治療師 | DEMO-STAFF-004 | DEMO-001、DEMO-004 |

原始 DEMO-001 三位分配與 DEMO-024 空分配保持不變；其餘新增分配只存在於測試 Fixture，沒有改動既有分配 Demo seed。列表先依同院所與分配過濾，再交給原搜尋、狀態、排序及分頁；不是只在本頁隱藏其他列。

直接輸入未分配個案、未知角色、新增／編輯／Dashboard／指派等不可用頁面，會移除詳細內容及 Dialog，顯示安全返回入口。兩個既有詳細 HTML 範本由 Host 依 Fixture Case 選取，避免以 previewCase 更換 Scope 卻沿用另一孩子的內容。

DEMO-001／024 繼續提供原有完整詳細資料、聯絡／預約／待辦例子。其他原列表個案只有摘要資料，新角色可讀的詳細頁僅顯示該筆既有姓名、代碼、聯絡人與摘要；未知生日、地址等顯示「未提供」，沒有複製另一個案的個資，也沒有假裝具備完整編輯資料。

目前只沿用既有 MedicalDemoFixture 的 DEMO-001 已提交教師問卷：完整 26 題、答案文字與多行觀察。其他 Fixture 沒有問卷時顯示空資料，不捏造填答。原始答案沒有改寫或重新計分。

所有分配與追蹤異動僅在當頁記憶體。管理師儲存分配會同步同頁能力 context；重新整理、換角色或跨頁會回復固定 Fixture。沒有 localStorage、sessionStorage、Cookie 或資料庫的分配同步，不宣稱解除後另一個已開啟頁面會即時更新。純模型測試另以更新後快照驗證解除即不再具備有效分配。

## Demo／API 隔離

- 正式醫療登入頁逐 byte 未變，沒有角色選擇器；StaffAuth、Cookie、CSRF、JWT 都沒有修改。
- 產品 HTML 未增加角色 Fixture、previewActor 或角色模組載入；只有獨立 Node Host 轉換測試回應。
- `source=api`、UUID CaseId、無效來源與非 Demo 設定不啟用角色 provider。隔離站 API 模式回應原有 API fixture，沒有角色腳本或 Demo 個案注入。
- Demo URL 的 previewActor 僅由隔離 Host 轉成虛構資料，不讀取或覆寫正式 Session。正式頁面忽略此參數。
- API client 與正式頁面仍走原 StaffAuth／醫療 API 程式。沒有以 Demo 分配裁切正式 API 回應，沒有開啟正式 Create、結果或下載功能。
- 後端 MEDICAL_STAFF 同院所全讀的問題仍存在，正式分配 Case Scope 尚未完成；前端這次測試不能作為其修正證據。

## 檔案

新增：

1. `EarlyInterventionCare.Api/wwwroot/js/medical-demo-capabilities.js`
2. `EarlyInterventionCare.Api/wwwroot/js/medical-demo-role-ui.js`
3. `EarlyInterventionCare.Api/wwwroot/css/medical-demo-roles.css`
4. `tests/MedicalRoleFixtures.cjs`
5. `tests/MedicalRolePreviewRuntime.js`
6. `tests/MedicalRolePreviewServer.cjs`
7. `tests/MedicalRoleDemo.test.cjs`
8. `docs/v5.3/medical-role-demo.md`

修改：`wwwroot/js/cases.js`（Demo 資料先過 Scope）、`case-detail.js`（頁籤及聯絡／預約／待辦函式）、`case-create.js`／`case-edit.js`（submit guard）、`case-assignments.js`（共用能力及同頁分配來源）、`response-detail.js`（結果 Scope）、`staff-header.js`（角色可及性名稱、未核定提醒不載入）。全部為條件式 Demo hook，沒有重複加入角色白名單。

沒有修改任何現有 HTML、其他既有 CSS、StaffAuth／MedicalApi、UC-02 Adapter 四檔、後端、Assignment 離線核心、共用 Entity 或家長／教師端。

## 測試與瀏覽器實測

```powershell
node --test tests/MedicalRoleDemo.test.cjs tests/CaseAssignmentsFrontend.test.cjs tests/MedicalCaseCreatePreparation.test.cjs tests/MedicalCaseGetContract.test.cjs tests/MedicalCaseFrontend.test.cjs tests/MedicalTaskFrontend.test.cjs tests/StaffAuthenticationFrontend.test.cjs tests/StaffPermissionPresentation.test.cjs tests/SharedFrontendDemo.test.cjs tests/MedicalFrontendPackage.test.cjs tests/ResponseDetailFrontend.test.cjs
node --test tests/MedicalApiClient.test.cjs tests/MedicalDashboardReminders.test.cjs tests/MedicalDemoEntry.test.cjs tests/MedicalDemoFixtures.test.cjs tests/MedicalV53Ui.test.cjs tests/StaffLoginEntry.test.cjs
```

結果：第一組 299 項通過（新增 62、既有 237）；第二組既有 92 項通過。共 391 項，0 失敗、0 略過。新增測試除能力模型／HTTP 注入外，直接執行原函式及 submit callback 的拒絕分支，不依賴按鈕隱藏或 capture guard；亦測 API 不注入、正式登入不變、無持久化／API 寫入、未知角色、外院、不同人員、來源撤回及範本 Case 對應。

瀏覽器使用現有醫療頁面實測：三種角色清單 × 1440×900、768×900、390×844，共 9 組；所有文件 scrollWidth ≤ clientWidth。個管師聯絡 Dialog 三尺寸均在可視範圍，手機 x=12、right≈363.2、top=12、bottom=832、內容可內部捲動。暫時 viewport 已還原。

另實際操作個管師新增多行聯絡、取消預約、完成待辦、調整分配；醫師只保留基本資料／表單頁籤，End 鍵可切換至表單；可讀 26 題及觀察，原下載仍 disabled。直接網址、醫師 B／治療師 B 不同清單、Dashboard 預設拒絕、API 模式未注入均有瀏覽器紀錄。

Browser 實測曾發現 Dashboard 沒有 shared-demo script，舊注入錨點未生效；已增加缺少該錨點時的注入路徑、補回歸測試並重驗為拒絕。沒有靠修改後端 Gate 或舊測試處理。

截圖、完整 patch、SHA-256、測試 log、瀏覽器 JSON 與來源保護紀錄在 Repository 外 `C:\Users\Sy\.codex\outputs\medical-role-demo-20261129-010722`。測試為合成前端／隔離 HTTP，不是正式登入、MySQL、跨瀏覽器或正式 Case Scope 驗收。

## 後續正式接線

1. 老師核定 Dashboard、Status、問卷指派、追蹤讀取、共同評估人員可見性及下載範圍。
2. 11 完成九欄一次建案、地址／Email 選填、nullable primaryContact 並交付固定 SHA；07 再接 UC-02，不在此搶先調整後端。
3. 16 統整共同模型／Migration，核定專業資格、有效分配及撤銷的交易／並行契約；不從 Demo ID／分類產生正式角色或 FK。
4. 後端統一 Permission 與 Case Scope：列表、詳細、問卷進度／結果／下載、Dashboard 都驗證目前帳號／院所／有效分配；解除後重新驗證，不能只改前端列表。
5. 正式 UI provider 接可信 Session／Permission 與伺服器可讀資料。失敗拒絕、避免快取舊資格，移除生產頁對不可信角色參數的任何依賴；保留目前隔離測試。
6. 真 HTTPS Cookie／CSRF、跨院所、未分配直接網址、解除後結果／下載、儲存故障及重新登入重查，另做共同環境驗收。核定前維持原 DenyAll／Development Gate。
