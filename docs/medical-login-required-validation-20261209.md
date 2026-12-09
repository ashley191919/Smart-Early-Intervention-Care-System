# 07 醫療端 UI 恢復：第一批登入必填提示

## 基準與範圍

- 固定基準：`606b80c5b78694d758538e26b511edf13ebb3e3c`，為正式整合候選，不宣稱為 5191 部署版本。
- 分支：`fix/07-medical-ui-restoration`；獨立 worktree，後續核准批次沿用此分支累積 commit。
- 僅修改登入頁 HTML、登入 JS 與登入專用 CSS；另附本輪瀏覽器測試及此驗收紀錄。
- 依使用者提供的登入截圖保留醫院識別、配色、字型與原布局；無驗證錯誤時，1440×900 瀏覽器截圖與固定基準逐像素相同。

## 行為差異

- 修改前：空欄位雖不送出登入請求，仍會隱藏表單並切換登入失敗畫面。
- 修改後：單位代碼、帳號、密碼各有欄位下方必填提示；停留原表單並聚焦第一個未填欄位，其他輸入保留。
- 只含空白（含全形空白）視為未填。密碼通過必填檢查後仍原樣送出，不 trim 正式 payload。
- 第一次送出後，補填立即清除對應提示與 aria-invalid；再次清空則恢復提示。aria-describedby 關聯欄位與訊息。
- 不完整表單在本機驗證即返回，不呼叫 CSRF 或登入 API。
- 有效格式但帳密／單位錯誤仍走原 401 失敗畫面，統一顯示「登入資料有誤，請確認後重新輸入。」並清除密碼。
- API 路徑、payload、CSRF、Staff Session Cookie、角色／院所權限、登出及 Session 失效邏輯均未修改。

## 定向驗證

瀏覽器測試：

```powershell
# 環境已有 Playwright 時可直接執行；或用此環境變數指向既有套件。
$env:MEDICAL_PLAYWRIGHT_MODULE = '<既有 Playwright 套件路徑>'
# 選填：輸出截圖與 browser-results.json 至儲存庫外的目錄。
$env:MEDICAL_LOGIN_ARTIFACT_DIR = '<驗收產物目錄>'
node tests/MedicalStaffLoginBrowser.cjs
```

- 133 項瀏覽器檢查通過。使用實際產品 HTML／CSS／JS 與 Chrome，僅在隔離 `.invalid` HTTPS origin 攔截合成認證回應，不連線 5191 或資料庫。
- 覆蓋三欄分別留空、全空、純空白、保留輸入、首錯聚焦、補填／再次清空、Enter 重新送出、不完整表單零 API 請求。
- 覆蓋錯誤單位／帳號／密碼的相同安全訊息、401 清除密碼與重試；有效回應導頁、HttpOnly Cookie、既有 Session 登入 CSRF、登出 CSRF 及 Session 失效導回。
- 1440×900、390×844：檢查文件橫向溢出、提示位置、登入按鈕可操作、FAQ 開關與對話框邊界。桌面錯誤狀態可完整顯示；窄螢幕保留垂直捲動。
- 無 pageerror 或非預期 Console error。合成 401 的 Chromium 資源錯誤屬預期回應，與 JS 錯誤分開檢查。
- 每個隔離 context 結束前還原原始 1280×720 viewport，再關閉。

既有 Session 回歸：

```powershell
dotnet run --project tests/StaffSessionHarness.csproj
```

29 項離線檢查通過：角色限制、安全 Cookie、Bearer 優先順序、JWT 到期、CSRF fail-closed 與登出。未執行 case-edit 或其他無關測試。

本輪為合成認證及離線回歸，不宣稱完成正式帳號／MySQL 整合驗收。未修改後端、資料庫或 Migration，未 push、merge 或部署。

## 本機畫面操作

```powershell
node tests/StaffLoginEntryPreviewServer.cjs
```

開啟輸出位址下的 `/staff-login.html`，可操作必填提示與 FAQ。此伺服器只提供靜態資產，所有 `/api/` 回傳 503，不提供真實登入或保存功能；不將此技術限制加入產品畫面。

## 原工作區保留

本輪開始時記錄原工作區 HEAD、分支、完整狀態及 26 個異動／未追蹤檔案 SHA-256；完成前逐項核對：原 HEAD、19 筆 ahead commit、4 個已修改檔、22 個未追蹤檔及全部檔案內容均保留。
