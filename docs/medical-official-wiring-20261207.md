# 07 醫療端正式前端接線（本機交付）

- 分支：`feature/07-medical-official-wiring`。
- 固定共同基準：`ed1903fab0925621cdf0083f36419ae28179aaa0`。
- 原目錄與 `feature/medical-backend` 不切換、不 stash、不修改；使用獨立 worktree，未 push。
- Fetch 時候選分支已到 `0f4b1e73d402c3cb5f63ef321f16fb968c144eed`；後續提交沒有混入本輪。

## 接線範圍

1. 啟用既有個案編輯；PUT 僅送姓名、生日、性別、revision 與選填 address。省略保留、null 清除；識別欄位唯讀且不回送。409 保留輸入；成功後 GET，重查失敗明確提示已儲存並阻止盲目重送。
2. 家長卡片 GET 正式主要聯絡人綁定狀態；三狀態、重新查詢、Guardian 一致性、明碼清除及既有邀請 consumer。Permission 依現有 case.read，核發依後端 CASE_MANAGER 與 Guardian 規則；未虛構邀請 Permission 或撤銷 API。核發不等於綁定。
3. 掛載既有聯絡、預約、待辦、狀態控制器；保存重查、分頁、revision／409、來源聯絡待辦、終止限制。管理操作限個管師及相應 Permission；醫療人員保留有權限的讀取。
4. 沿用正式版本／任務／指派 consumer，補重新載入及保存重查；任務保留 taskId、角色、版本與輪次。完成度明示為全部輪次，不推定當輪、評估完成或結案。
5. 依正式任務 respondentRole 選擇家長或教師結果路由；結果與 /definition 比對四個識別碼，再依 questionId 顯示歷史題目、分區、選項與答案。涵蓋五類表單的單選、複選、文字、日期、數字、條件及未填。未提供的姓名、計分或判讀不推算。
6. 每份已提交任務各自下載 Excel，獨立檢查 form.export；不要求 questionnaire.result.read。沿用後端版型、檔名與原始答案。下載不自動啟動。

共用 StaffAuth 僅新增正式權限代碼的辨識，沒有授予角色 Permission。400／404／409／422／429 保留登入供欄位修正、查核；401、403、503、傳輸錯誤及 CSRF 失敗仍清除失效授權。Cookie、JWT、CSRF 與後端 authorizer 均沿用。

## 定向驗證

- 14 組 Node 測試檔，共 155 項通過；涵蓋 DTO、Cookie／CSRF、失敗／衝突、保存重查、五類歷史問卷、結果／下載權限分離。
- `tests/MedicalOfficialWiringBrowser.cjs`：87 項通過，Chrome 1440×900 與 390×844；正常／無權限身分、管理防護、追蹤對話框、查閱、下載、編輯衝突、指派、FAQ 六項、兩個個案入口及無文件橫向溢出。關閉隔離 context 前還原臨時 viewport。
- 瀏覽器只攔截 `https://medical-wiring.invalid`，回應皆為測試檔內虛構資料；不啟動正式 Host、不連線 MySQL、不核發共同邀請碼、不修改正式授權。
- 瀏覽器腳本需要 Playwright 與 Chrome；可用 `MEDICAL_PLAYWRIGHT_MODULE`、`MEDICAL_BROWSER_EXE` 指定既有安裝，不將套件或瀏覽器加入正式產物。
- `dotnet build`：0 警告、0 錯誤。ParentMvpAcceptance 的 `--verify-staff-security-offline`、`--verify-controller-di-offline` 通過；前者為隔離 HTTP Cookie／Origin／CSRF 驗證，後者為 8 個 Controller DI。
- `dotnet publish --no-build --no-restore -p:Configuration=Debug` 成功；檢查變更靜態資產有包含於 publish 且內容一致。`git diff --check` 通過。

## 保留 Gate 與正式驗收依賴

- 不修改 Schema、Migration、正式角色授權、Dashboard Producer 或評估分配啟用設定。Dashboard 四篩選及既有 Adapter、分配核心與前端保留；本輪不啟用這些後續模組。
- 指定固定基準的 `CaseAccessService.ReadableCases` 與一般 Task 讀取仍以院所為範圍；結果與 Excel 才透過共同 Authorizer 檢查有效分配。不能把本輪前端測試宣稱成醫師／治療師完整 Case Scope 驗收。遠端後續 `d1cd64c` 已有一般讀取 Scope 修正，需 16 確認新的共同固定版本後另行整合，未擅自 cherry-pick。
- 仍需 16 提供／確認正式角色 Permission 集中授予、包含一般讀取 Scope 的新核定基準，以及安全隔離的跨模組驗收目標；Directory、Dashboard Producer、分配 Controller 的後續成果須依新基準明確核定後才啟用。
- 本機未發現既有隔離 MySQL 監聽目標，沒有執行 MySQL 持久化／交易及完整 Case Scope HTTP 驗收。共同 Preview 未部署，本輪不宣稱共同 Preview 驗收完成。
