# 醫療端第八批：追蹤紀錄原始 UI 恢復

## 範圍及起點

- 沿用既有 `fix/07-medical-ui-restoration` 與 worktree，起點 `f2a195b0ee971ff78646ed816b0b85a13cd151fc`。
- 依使用者兩張追蹤紀錄截圖與原設計 `349500767d598c65cf7d0cef76bb2f2584b582c8` 恢復既有 DOM／CSS。僅定向參考原設計的預約 before/after 與待辦結構，沒有重跑完整歷史調查。
- 僅改正式個案詳細頁的追蹤分頁。第七批編輯個案 PUT/PATCH、個案操作共用 core、API adapters、後端／資料庫／Migration、家長綁定及其他分頁內部功能均未更動。

## 修改檔案及結果

- `EarlyInterventionCare.Api/wwwroot/js/medical-case-detail.js`：保留原有 `detail-tracking-summary` 模板及原標題／說明，三欄為聯絡進度、預約進度、表單進度。表單只使用既有 `completion.currentRound` 的正式必要問卷數，不回退到歷史總數或當頁任務數；缺少 currentRound 顯示未提供。
- `js/medical-contact-records-controller.js`：恢復圓點時間軸、日期／時間、聯絡方式、結果標籤、聯絡對象及內容。純日期及聯絡時間直接顯示，不錯套 UTC。保留原新增視窗與正式 POST；未接／需再次聯絡可經原入口建立來源待辦。恢復原空資料樣式，後頁空資料不宣稱全個案沒有紀錄。
- `js/medical-appointments-controller.js`：恢復原欄位與新增／編輯／取消按鈕。完整呈現每筆預約的異動類型、臺灣時間、修改後日期／時間／類型／狀態／備註及修改前資訊，不只顯示 revision 摘要；跨預約以異動時間／revision 排列。同一預約完整歷程由正式列表 DTO 提供，沒有覆寫或刪除歷程。
- `js/medical-follow-up-tasks-controller.js`：恢復名稱、內容、類型、預計完成日期、優先程度、狀態、逾期標籤及「完成／編輯／取消」排列。優先程度取待辦自身 `priority`；逾期僅依正式 `isOverdue` 與 PENDING 狀態，不使用瀏覽器本地日期推算。純日期直接格式化。
- `js/medical-case-status-controller.js`：下方保留唯讀狀態異動歷程、原因、triggerSource 與正式分頁；使用較輕的歷程區，不新增第五張主要卡片。沒有 select、textarea、狀態送出按鈕或 mutation 呼叫；本頁不使用狀態寫入權限。
- 新增 `js/medical-tracking-ui.js`：共用原樣式的欄位結構、臺灣時間、純日期格式化與底部分頁。聯絡／預約／待辦使用既有正式 page/pageSize；只顯示上一頁箭頭、目前頁標示、下一頁箭頭，不新增數字跳頁。陣列接口只顯示本頁筆數；狀態歷程才使用正式 totalCount。首個短頁隱藏不必要的分頁，沒有常駐重新載入按鈕。
- `css/case-detail.css`：沿用原時間軸、卡片、狀態、待辦 CSS，只新增追蹤範圍的隱藏規則、分頁與唯讀歷程樣式，避免影響其他分頁。
- `case-detail.html`、`case-detail-empty.html`：僅追蹤 helper 與受影響 script／CSS 版本接線；正式空資料入口與一般入口一致。
- 新增 `tests/MedicalTrackingFixture.cjs`、`MedicalTrackingBrowser.cjs`、`MedicalTrackingPreviewServer.cjs`，用隔離合成資料驗證及人工預覽；不出貨到產品 wwwroot。

## 正式契約與限制

1. 目前只有分頁的 contact-records、appointments、follow-up-tasks 以及 tasks/completion；沒有完整追蹤摘要 DTO。聯絡進度與預約進度安全顯示「未提供」，不由 caseStatus、最新單筆、當頁數量或已載入陣列推定完整進度。這兩個摘要欄位待 16 提供正式來源／語意。
2. 預約列表依日期／時間／Id 排序，不保證有效預約位於第一頁。頁面顯示當頁正式資料；當頁沒有有效預約不等於全個案沒有，因此取消備註僅說明「此預約已取消，紀錄與異動歷程仍保留」。即使有效預約位於其他頁，正式新增仍須經後端單一有效預約檢查，409 不宣稱成功。全域目前有效預約查詢／摘要待 16。
3. 聯絡待辦來源仍只允許 NO_ANSWER／NEEDS_FOLLOW_UP，類型固定 CONTACT；最多一筆（包含終止待辦）由後端既有來源唯一限制負責。頁面不由當頁待辦猜測是否已有全域關聯，不放寬此規則。若需精確停用已有關聯的聯絡入口，待 16 在正式來源 DTO 提供關聯摘要。
4. 陣列接口沒有 totalCount／hasMore；滿頁依原契約可試讀下一頁，短頁停用下一頁，不虛構總頁數。頁面上顯示的目前頁數不是數字跳頁按鈕。
5. 所有寫入繼續使用 StaffAuth Cookie／CSRF transport、角色／個案 scope 與院所驗證；預約／待辦仍傳 expectedRevision，後端為正式業務權威。沒有新增後端欄位或 API。

## 內部重查與錯誤恢復

- 成功寫入沿用原 flow/store 重新 GET，成功後的重查失敗不被宣稱為寫入失敗，也不盲目重送。
- 讀取錯誤只在錯誤區顯示必要的「重試」，讀取恢復後即隱藏，平時不顯示重新查詢／重新載入文字按鈕。
- 預約／待辦 revision 衝突或結果不確定時，在原視窗保留輸入並提示再次送出會先確認重查；使用者取消確認保留內容，同意才關閉／重置視窗並讀取最新資料，該次不重新送出原操作。聯絡新增結果不明也只先重查，不直接重複 POST。
- 401／403 及會話／權限改變沿用既有清空與重新登入；不繞過院所或角色授權。

## 定向驗證

```powershell
node --test tests/MedicalContactRecordsCandidate.test.cjs tests/MedicalAppointments.test.cjs tests/MedicalFollowUpTasks.test.cjs tests/MedicalCaseStatusConsumer.test.cjs
$env:MEDICAL_PLAYWRIGHT_MODULE='C:/Users/Sy/.codex/tmp/medical-wiring-browser/node_modules/playwright'
$env:MEDICAL_TRACKING_ARTIFACT_DIR='C:/Users/Sy/.codex/tmp/medical-tracking-20261210'
node tests/MedicalTrackingBrowser.cjs
$env:MEDICAL_BASIC_ARTIFACT_DIR='C:/Users/Sy/.codex/tmp/medical-tracking-20261210/basic-regression'
node tests/MedicalBasicTabBrowser.cjs
git diff --check
```

- Node 40 項通過：既有聯絡、預約、待辦、狀態 client／flow 定向回歸，包含權限、revision、驗證、失敗及不重送。
- 追蹤瀏覽器 173 項通過：四主要卡片／時間軸、正式當輪摘要、聯絡新增及來源待辦、來源唯一拒絕、預約新增／修改／取消及 before/after 歷程、當頁和跨頁單一有效預約拒絕、待辦新增／修改／完成／取消、優先／期限／逾期、權限、預約／待辦衝突取消與重查、三類寫入成功但回應異常時只重查、錯誤限定重試、正式分頁、唯讀狀態歷程。
- 基本資料瀏覽器 120 項通過：共用詳細頁的既有基本資料、敏感遮罩、角色、編輯連結及頁籤回歸。
- 1440×900、1024×768、390×844 均無文件與主內容橫向溢出；原視窗邊界完整，內容可垂直捲動。長文字、空資料、一般／空資料 HTML 入口、美西及 UTC+14 時區均驗證。每個視覺測試結束恢復 1280×720 後關閉隔離 context。
- 圖片位於 `C:/Users/Sy/.codex/tmp/medical-tracking-20261210/tracking-1440-{top,bottom,full}.png`。top/bottom 為實際 1440×900 viewport；full 為相同寬度下暫時展開捲動區匯出的全部內容，截圖後立即恢復。另以本機 HTTP 預覽重新操作頁籤並產出三張截圖。
- 測試為隔離的合成 Session、API 回應與記憶體業務替身，未連線 MySQL、真實帳號或病患資料；不宣稱已重驗正式 DB 交易、院所授權或持久化。正式規則的生產程式碼未修改。

## 本機預覽與保留結果

執行 `node tests/MedicalTrackingPreviewServer.cjs`，開啟輸出的 case-detail 入口後選「追蹤紀錄」。可加 `&fixture=empty`、`&fixture=long`、`&fixture=readonly`。寫入只更新該程序的合成記憶體資料，重新啟動即重設；不是正式登入／同意或後端保存，沒有代理真實 API。

原工作區與前七批成果保留；Dashboard 文件 `docs/medical-dashboard-ui-restoration-20261209.md` 仍未提交且不加入本輪 commit，SHA256 保持 `E11F2EA7D8B0FBE48AF1F4A47FBCACFDD887CCA82419345A5293302233D90E5C`。本輪沒有 backend、Migration 或第七批編輯頁程式差異；不 push、不 merge、不部署，建立獨立 commit 後停止等待人工驗收。
