# 07 醫療端第四批：個案詳細頁上方區域

## 範圍與檔案

沿用 worktree `C:/Users/Sy/.codex/worktrees/07-medical-ui-restoration/Smart-Early-Intervention-Care-System`、分支 `fix/07-medical-ui-restoration`，起始 HEAD `1ea2bb4fb600398a6c0d3214cc73564c8f8659b9`。起始只有已知 Dashboard 待接線文件修改，沒有其他非預期異動。

依使用者原設計截圖與定向參考 commit `349500767d598c65cf7d0cef76bb2f2584b582c8` 的既有上方樣式恢復，不重跑歷史調查。截圖的舊三卡含最近更新；本輪依使用者明確文字需求呈現「個案狀態、優先程度、表單完成進度」。

- `EarlyInterventionCare.Api/wwwroot/js/medical-case-detail.js`：恢復卡片圖示、標題、輔助說明與右上角指派表單快捷入口；沿用正式遮罩姓名、姓氏頭像、caseCode、返回導覽。僅上方狀態呈現三類，包含非同步狀態刷新；底層六種正式狀態與業務規則不變。
- 上方表單完成進度嚴格讀取正式 `completion.currentRound.requiredSubmittedCount / requiredTaskCount`，輔助說明指出輪次與必要問卷；missing、null 或讀取失敗安全缺值，不以跨輪歷史統計替代，不依 DOM 任務列自行計算。正式當輪零筆時呈現 API 的 0 / 0，不宣稱完成。
- 優先程度尚無正式契約，顯示「未提供」，沒有一般／優先預設或 Demo 填值。
- 快捷入口沿用原表單分頁入口的 CASE_MANAGER、form.assign 權限與 UUID 條件，傳入正式 caseId。沒有新增 API 或放寬後端權限。
- 原本 `MedicalTaskView` 與四個分頁內部渲染／功能保持原樣；只在該頁的外層回呼覆寫上方進度卡，保留 dispose 清理。
- `EarlyInterventionCare.Api/wwwroot/css/case-detail.css`：只對正式頁上方資訊、卡片及快捷入口補充樣式，修正長文字換行。四分頁導覽沿用原綠色圓角、間距及選取樣式，不調整分頁內布局。
- `EarlyInterventionCare.Api/wwwroot/case-detail.html`：更新這兩項資產版本。
- `tests/MedicalDetailUpperBrowser.cjs`、`tests/MedicalDetailUpperFixture.cjs`：隔離定向驗收。
- `tests/MedicalDetailUpperPreviewServer.cjs`：唯讀本機驗收入口。
- `tests/MedicalRoundsOfficialBrowser.cjs`：僅將詳細頁上方 FORM_COMPLETED 的畫面斷言由六狀態文字更新為三類顯示「進行中」，原正式 workflow 與後端狀態斷言仍保留。

## 定向驗收

使用獨立 Chrome headless context，`MEDICAL_PLAYWRIGHT_MODULE=C:/Users/Sy/.codex/tmp/medical-wiring-browser/node_modules/playwright`，合成 HTTPS 攔截回應，不讀取正式帳密，不啟動 API Host 或存取 MySQL。

- `node tests/MedicalDetailUpperBrowser.cjs`：70 項通過，1440×900、1024×768、390×844。
- 六種正式狀態在初次與非同步刷新後均呈現正確三類；三卡順序、圖示、缺少優先程度、四分頁順序與鍵盤切換；原表單分頁內容仍存在。
- 當輪 1 / 2 與全部輪次 2 / 4 分離，含歷史已提交及當輪取消任務；missing／null／404 缺值不回退歷史統計，正式當輪 0 / 0 原值呈現。
- CASE_MANAGER + form.assign 可見且可實際導覽；缺少權限、MEDICAL_STAFF 即使帶有 form.assign 均無快捷入口，沒有越權寫入。
- 長遮罩姓名、未變更的長識別碼、姓氏頭像、文件與主內容無橫向溢出；1440×900 上方標題、快捷入口、三卡及四個分頁均在視區內。窄版保留自然換行與垂直捲動。
- `node tests/MedicalRoundsOfficialBrowser.cjs`：54 項通過，含當輪指派／取消、取消不計入當輪必要數、確認／重開／下一輪、狀態鎖定、409 重查不重送及 form.assign 限制；未改寫正式業務規則。
- `node --test tests/MedicalAssessmentRounds.test.cjs`：13 項通過。
- 本機預覽另驗證當輪卡片與快捷入口實際導覽。
- 獨立 context 關閉不影響使用者原瀏覽器設定；主要尺寸與長文字場景在結束前還原 1280×720。
- `git diff --check` 通過。未執行 case-edit 或無關的全套測試，未重跑前三批已通過測試。

## 截圖與預覽

- 截圖：`C:/Users/Sy/.codex/outputs/medical-detail-top-20261210/detail-upper-preview-1440.png`。
- 其他尺寸：同目錄 `detail-upper-1440.png`、`detail-upper-1024.png`、`detail-upper-390.png`。
- 啟動：`node tests/MedicalDetailUpperPreviewServer.cjs`，開啟輸出的完整 case-detail URL。
- 可追加 `&role=MEDICAL_STAFF`、`&assign=false`、`&round=missing`、`&round=null`、`&round=zero`、`&status=COMPLETED` 或 `&long=1`。

此入口為 loopback 唯讀合成資料，不是正式登入、身分授權或保存成功。所有寫入及未定義 API 均回 503；不轉送正式服務、不讀取帳密。可操作原有分頁及指派快捷導覽，但未提供的追蹤／分配與寫入操作會安全失敗。產品畫面不加入開發通知。

## 待 16 與保留核對

- 待 16：正式個案優先程度 DTO。此輪上方完成進度已使用現有正式 currentRound，沒有以缺欄位為由補假資料。
- 登入、Dashboard、個案管理前三批程式、四分頁內部功能、共用 TaskView／資料模型／Cookie／CSRF 傳輸、後端、資料庫及 Migration 均未修改。
- Dashboard 待接線文件完整保留且不納入此輪 commit。SHA-256 維持 `E11F2EA7D8B0FBE48AF1F4A47FBCACFDD887CCA82419345A5293302233D90E5C`。
- 原工作區 HEAD、完整 Git 狀態及既有異動／未追蹤檔案雜湊在工作樹外記錄，交付前逐項核對。

完成獨立 commit 後停止等待人工驗收；不 push、merge 或部署。
