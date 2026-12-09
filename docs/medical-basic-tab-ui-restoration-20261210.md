# 07 醫療端第五批：基本資料分頁 UI 恢復

## 範圍與保留

沿用 worktree `C:/Users/Sy/.codex/worktrees/07-medical-ui-restoration/Smart-Early-Intervention-Care-System`、分支 `fix/07-medical-ui-restoration`，起始 HEAD `e4ca98ac4497681d4a9a8ac41930c842754395c5`。起始只有已知 Dashboard 待接線文件修改，無其他非預期異動。

依使用者截圖及定向參考 `349500767d598c65cf7d0cef76bb2f2584b582c8` 的基本資料標記，保留兩卡標題、原配色與欄位順序，恢復四個眼睛圖示及右上編輯入口；不重跑完整歷史調查，不重用 Demo 揭露邏輯。

## 修改檔案及行為

- `EarlyInterventionCare.Api/wwwroot/js/medical-case-detail.js`：只修改基本資料建構區塊，兩卡分別為「兒童基本資料」及「家長／主要聯絡人」。姓名、性別、出生日期、身分證、地址及聯絡人姓名／關係／手機／Email 均沿用正式 view model，不改共同欄位映射或遮罩規則。
- 地址恢復整列排列；四個敏感值有各自的 span、disabled button、眼睛 SVG、aria-controls、aria-pressed=false 與 aria-describedby。元件只取得現有遮罩值，無完整資料 attributes、揭露事件處理或揭露請求。
- 顯示原因：「目前未提供完整資料查閱授權，敏感欄位僅顯示遮罩。」；各按鈕亦附不可用的輔助名稱及說明。此說明為使用者明確要求的不可用原因，不加入開發版通知。
- 編輯入口仍以 CASE_MANAGER 與 case.update 同時成立為條件，傳入正式 caseId；加入原有 detail-basic-actions 容器恢復右上對齊，不改編輯頁內容與寫入流程。
- `EarlyInterventionCare.Api/wwwroot/css/case-detail.css`：新增只作用於正式基本分頁的樣式，保留兩卡原間距、長文字換行、固定眼睛圖示位置與窄版排列。
- `EarlyInterventionCare.Api/wwwroot/case-detail.html`：僅更新修改資產的 cache 版本。
- `tests/MedicalBasicTabBrowser.cjs`、`tests/MedicalBasicTabFixture.cjs`：隔離合成驗收；`tests/MedicalBasicTabPreviewServer.cjs`：本機唯讀預覽。

## 正式資料映射及敏感資料限制

- 現有 Case DTO／primaryContact view model 已正確映射 GuardianDto；本輪未改動。有效聯絡人保留遮罩姓名、正式關係標籤、遮罩手機及 Email；null Email 只顯示該欄缺值，不清除其他有效欄位。
- birthDate 只將日期字串的分隔符換成斜線，不經 Date／時區轉換。
- null 身分證或地址顯示「未提供」；缺少、null 或不符合正式驗證規則的主要聯絡人沿用既有安全缺值行為，沒有 Demo 回補。
- 定向檢視 `CaseGuardianService.Dto` 與主要聯絡人投影可確認：現有詳細 API 將完整 NationalId、Address、Guardian.Phone、Guardian.Email 放入回應，由前端 adapter／view model 遮罩。這不等於已具備獨立敏感揭露契約，需由 16 處理；本輪不擴大權限、不修改後端，也不宣稱前端遮罩能阻止網路回應中的完整值。
- 新恢復的元件不接收、不快取完整敏感值，不用 CSS 隱藏原值，不把原值放 DOM／data attributes／localStorage／sessionStorage，不新增揭露 API。

## 定向測試

使用獨立 Chrome headless context、隔離合成資料，不啟動 API Host 或連接 MySQL。環境變數：`MEDICAL_PLAYWRIGHT_MODULE=C:/Users/Sy/.codex/tmp/medical-wiring-browser/node_modules/playwright`。

- `node tests/MedicalBasicTabBrowser.cjs`：120 項通過，1440×900、1024×768、390×844。
- 驗證兩卡標題與欄位順序、主要聯絡人各欄映射、缺 Email 時保留其他正式資料、null／omitted／invalid 聯絡人、null 身分證與地址、四個停用眼睛及可見原因。
- 確認敏感值遮罩；完整身分證、地址、手機、Email 不出現在渲染後 DOM／attributes；無 data-demo-full，按鈕 click 不觸發任何請求，localStorage／sessionStorage 沒有保存資料。
- CASE_MANAGER + case.update 可見編輯鈕且導向正確 UUID；無 case.update 或 MEDICAL_STAFF（即使帶 case.update）均無編輯入口，無越權寫入。
- America/Los_Angeles 與 Pacific/Kiritimati 的出生日期均保持 2020/05/12；測試長姓名／Email／個案識別碼及窄版無文件橫向溢出。
- `node tests/MedicalDetailUpperBrowser.cjs`：第四批上方回歸 70 項通過，三張卡片、當輪完成度、缺值、六狀態分類、快捷入口、四分頁順序及鍵盤導覽均保留。
- `MedicalPrimaryContact.test.cjs`：10 項通過。`MedicalCaseNullable.test.cjs` 的 isolated HTTP 缺值往返測試 1 項通過。
- 一次執行上述兩個單元測試檔時，也執行到既有 case-edit VM 測試：mock 缺少 document.addEventListener，1 項失敗。case-edit 程式與該測試均未修改；未擴大修正。之後只以 `--test-name-pattern='isolated HTTP'` 跑本輪相關缺值測試並通過。
- 本機唯讀預覽另確認四個眼睛停用、編輯導覽及截圖。
- `git diff --check` 通過；主要尺寸及長文字獨立 context 結束前還原 1280×720，沒有修改使用者原瀏覽器設定。

## 預覽與截圖

啟動：`node tests/MedicalBasicTabPreviewServer.cjs`，開啟輸出的完整 case-detail URL。

可追加 `&role=MEDICAL_STAFF`、`&edit=false`、`&contact=contact-no-email`、`&contact=contact-none`、`&contact=omitted` 或 `&long=1`。

此入口為 loopback 唯讀合成資料，不代表正式登入或保存。不讀取帳密、不轉送正式服務；所有寫入及未定義 API 均回 503。可操作分頁與編輯導覽，但未提供的詳細功能會安全失敗，未更動其他頁面。

完整基本資料畫面：`C:/Users/Sy/.codex/outputs/medical-basic-20261210/basic-tab-preview-1440.png`。兩張卡片全部欄位、編輯鈕及不可揭露原因可完整看見，既有家長綁定內容在下方保留捲動。

## 待 16 配合及保留結果

- 定義敏感欄位獨立查閱權限、預設遮罩 DTO、完整資料的授權取得方式，以及隱藏／切換個案／離頁／Session 失效的完整值清除契約。
- 評估並移除一般 Case 詳細回應中不必要的完整敏感值；維持 Guardian 關聯與院所授權，不以本輪前端眼睛元件代替後端授權。
- 原工作區 HEAD、Git 狀態及 26 個異動／未追蹤檔案內容雜湊均核對一致。
- Dashboard 待接線文件 SHA-256 維持 `E11F2EA7D8B0FBE48AF1F4A47FBCACFDD887CCA82419345A5293302233D90E5C`，完整保留且不加入本輪 commit。
- 以起始 HEAD 比對：medical-case-detail.js 基本資料區塊之外的內容（含第四批上方、家長綁定、追蹤、表單及分配）在換行正規化後完全相同；本輪未改資料模型、API transport、case-edit、後端或 Migration。

完成獨立 commit 後停止人工驗收；不 push、merge 或部署。
