# 醫療端第九批：評估人員分配 UI 恢復

## 起點與範圍

沿用 `fix/07-medical-ui-restoration` 與既有 worktree，起點 `26c68a162d5fd58fce8badf399e60f1a19f11ef0`。依使用者「評估人員分配.png」與原設計 `349500767d598c65cf7d0cef76bb2f2584b582c8`，僅定向比對原人員列／頭像與選擇介面，未重跑完整歷史調查。

本輪不修改前八批的基本資料、家長綁定、編輯個案、追蹤紀錄、表單紀錄或上方摘要內部功能。正式 API adapter、共用操作 core、後端、資料庫、Migration 及評估資格／角色規則均保持原樣。

## 修改檔案與呈現

- `EarlyInterventionCare.Api/wwwroot/js/medical-assessment-assignments-controller.js`：恢復淺綠色圓形姓氏頭像、姓名、下方職稱／專業文字、原人員列與右側解除按鈕。新增、更新、解除分別提示「新增評估人員分配成功」、「評估人員分配已更新」、「已解除評估人員分配」，不僅使用 store 通用保存提示。
- 新增 `js/medical-assignment-view.js`：僅將正式 Directory 資料投影為 UI，並依完整 `AssignmentSet.current` 計算總數。職稱使用正式 `professionalType` 的醫師／治療師語意標籤，專業名稱使用 `specialty`；沒有自行猜測主任、主治醫師等職級。
- `css/case-detail.css`：僅新增 assignment 範圍的頭像／換行／右側按鈕、候選分頁與精簡歷程樣式。原三項統計、灰底卡片、配色、間距、字型與主要按鈕沿用既有原設計。
- `case-detail.html`、`case-detail-empty.html`：只增加 assignment view script 與相關 controller／CSS 版本接線，兩個正式詳細頁入口一致。
- 新增 `tests/MedicalAssignmentView.test.cjs`、`MedicalAssignmentUiFixture.cjs`、`MedicalAssignmentUiBrowser.cjs`、`MedicalAssignmentUiPreviewServer.cjs`。既有 `MedicalAssignmentOfficialBrowser.cjs` 僅更新本輪恢復後的搜尋、分頁、歷程與解除按鈕定位，未更動其 API fixture 或業務規則。

## 資料、統計與缺值

正式 `AssignmentSetDto` 的 current/history 沒有分頁，因此總數直接使用完整 current 集合，沒有以候選人當頁筆數或搜尋結果冒充總分配數。醫師／治療師分類只取已授權 Directory 的 `professionalType`。

Directory 候選人介面分頁讀取；hydration 依正式集合 revision／會話確認，必要時讀取後續頁，直到所有需要的人員已找到或到達末頁。新 revision 或明確重查會清除舊 metadata，避免把先前快取繼續當成目前資格資料。搜尋／切換候選頁不改變完整統計。

失效、缺專業或歷史人員不一定仍在合格 Directory。此時姓名顯示「未提供」、頭像顯示中性缺值符號，職稱／專業類別顯示缺值；不以 UUID 當姓名，也不套用 Demo 人員。總人數仍為正式 current 數量；任一有效分配無法分類時，醫師與治療師數顯示「未提供」，不以 0 或部分人數假裝完整結果。零位集合則正式顯示 0／0／0。

## 選擇、解除及安全恢復

- 保留原「＋ 分配人員」、醫師／治療師兩類選擇、搜尋輸入與儲存／取消介面。搜尋由正式 Directory 提供，輸入 debounce 或 Enter 查詢；沒有額外搜尋按鈕。
- 候選人分頁只顯示必要上一頁／目前頁／下一頁，不製造總頁數或未支援的跳頁。跨頁與跨搜尋保留已選人員，Set 與正式 adapter 防止重複人員。沒有變更時不送出寫入，也不宣稱保存成功。
- 若已分配人員已不在 Directory，選擇視窗以小型缺值列保留這些既有選擇，只允許取消勾選，不能重新勾成新候選人。這使多位失效分配也能經既有 PUT 空集合及解除確認移除，不新增資格、不繞過後端對最終集合的驗證。
- 單筆新增仍使用正式 POST；多人集合更新／清零使用正式 PUT；單筆解除使用 `/{assignmentId}/revoke`。繼續傳 expectedRevision，不直接刪除歷史紀錄。正式候選來源、院所及資格仍由後端最後驗證。
- 解除與集合移除保留確認。HTTP 409 後只重新查詢，保留尚未套用的選擇供使用者重新確認；不自動重送舊 revision 或修改。候選來源也重新讀取，避免沿用衝突前的人員選項。
- 結果不明時再次送出先確認將關閉視窗、捨棄未存選擇並重查；取消則保留原選擇，同意只 GET，不重送。已確認保存但 GET 失敗，仍顯示對應操作成功並註明重查失敗。
- 移除常駐重新載入及查詢歷程按鈕。只有讀取／metadata 錯誤或結果不明需要恢復時提供必要的「重試」。分配／解除歷程直接使用已驗證完整 history，以預設收合的精簡歷程呈現，保留臺灣時間與解除時間。

## 權限契約核對

`AssignmentService.Authorize` 目前明確限制讀與寫皆為 CASE_MANAGER，寫入另驗證 ManagerQualified；再分別檢查 `case.assignment.read`／`case.assignment.manage`、個案與院所。前端沿用該限制，未因其他角色 token 含 read permission 就自行放行。Directory 由正式資格與同院所資料產生，沒有使用顯示名稱推斷資格。

分配與解除後，醫護個案存取仍由正式 `HasActiveAssignmentAsync` 與後端授權處理；前端不自行產生或快取個案授權。收到權限／個案存取失效回應時，繼續由 StaffAuth 清除會話與人員內容。合成測試另驗證了授權失效後 DOM 清空，不把已分配姓名留在失效畫面。

## 尚待 16

1. current/history 中失效或歷史人員的獲授權名稱、正式專業類別與職稱快照／查詢契約；目前只有 evaluatorUserId，合格候選 Directory 不保證可回查。若需缺值者仍可準確分類統計，須由正式資料提供，不能前端猜測。
2. 獨立正式職稱欄位（如院內職級）的定義；現有 `EvaluatorCandidateDto` 只有 userId、displayName、professionalType、specialty。本輪僅映射 generic 正式專業類別，不虛構職級。
3. 若日後要讓非個管師讀取分配分頁，須先確認並調整正式角色契約；現行服務明確拒絕，這不是本輪前端可自行放寬的項目。

## 定向驗證與限制

```powershell
node --test tests/MedicalAssessmentAssignments.test.cjs tests/MedicalAssignmentView.test.cjs
$env:MEDICAL_PLAYWRIGHT_MODULE='C:/Users/Sy/.codex/tmp/medical-wiring-browser/node_modules/playwright'
$env:MEDICAL_ASSIGNMENT_ARTIFACT_DIR='C:/Users/Sy/.codex/tmp/medical-assignment-ui-20261210'
node tests/MedicalAssignmentUiBrowser.cjs
node tests/MedicalAssignmentOfficialBrowser.cjs
git diff --check
```

- Node：11 項通過，涵蓋正式 adapter、revision 0、重複／過期版本、讀寫拒絕、歷程、身分變更與完整集合統計／缺值投影。
- 新介面瀏覽器：149 項通過，包含 1440×900、1024×768、390×844，零位、多人、跨頁 21 人（10 醫師／11 治療師）、新增／解除／空集合、對應成功提示、重複限制、只讀／不同角色、失效與缺專業、歷史缺姓名、多人失效解除、長姓名、候選空資料、409 重查保留選擇、結果不明取消／同意重查、成功後 GET 失敗及個案存取失效清空（包含已關閉確認視窗及搜尋欄位）。
- 既有正式分配瀏覽器回歸：35 項通過，涵蓋 1440×900、390×844、搜尋／分頁／完整集合、零位、解除歷程、409、read/manage 不同組合與失敗不寫入。
- 文件與主內容無橫向溢出，選擇與解除確認視窗在 viewport 內，長資料可垂直捲動；視覺案例結束恢復 1280×720 後關閉隔離 context。
- 圖片：`C:/Users/Sy/.codex/tmp/medical-assignment-ui-20261210/assignment-1440.png` 是實際 1440×900；`assignment-1440-full.png` 為相同寬度暫時展開捲動區的全內容匯出，截圖後立即還原。
- 全部使用隔離合成 API／Session／記憶體規則替身，未連線 MySQL 或真實病患／人員資料。測試中的授權效果是 fixture 模擬，不能宣稱已驗證實際 DB 的資格、院所授權、鎖定或持久化；生產服務未更改。

## 本機預覽及工作區保留

`node tests/MedicalAssignmentUiPreviewServer.cjs` 會輸出可操作入口，開啟後選「評估人員分配」。可加 `&fixture=empty`、`&fixture=paged`、`&fixture=inactive`、`&fixture=long`、`&fixture=readonly`。寫入僅更新該程序的合成記憶體資料，重啟重設，不是真實登入、同意或正式保存，未代理後端。

原工作區及前八批成果保留；Dashboard 未提交文件 `docs/medical-dashboard-ui-restoration-20261209.md` 不加入本輪 commit，SHA256 保持 `E11F2EA7D8B0FBE48AF1F4A47FBCACFDD887CCA82419345A5293302233D90E5C`。本輪建立獨立 commit，不 push、不 merge、不部署，交付後停止等待人工驗收。
