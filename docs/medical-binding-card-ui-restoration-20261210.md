# 07 醫療端第六批：家長帳號綁定卡片

## 範圍及檔案

沿用 `fix/07-medical-ui-restoration`、既有 worktree，起始 HEAD `a18c2284af91a139f6d300d0c69374a1f9f89f38`。起始只有已知 Dashboard 待接線文件未提交，無其他非預期異動。

- `wwwroot/js/medical-parent-binding-controller.js`：移除可見的「重新查詢綁定狀態」按鈕，保留原「產生邀請碼、複製邀請碼」排列。
- 進入頁面、核發結束、focus／online 及邀請過期時內部讀取正式綁定狀態。相同個案／Guardian 的狀態重查保留一次性碼及結果未知／409 保護，不重送 POST；狀態變成已綁定、無主要聯絡人或 Guardian 不一致時清除碼。過期只觸發一次狀態查詢，不能複製或自動重新核發。
- 若核發後需要重查時已有 GET 進行中，合併排隊一次後續查詢；既有 session／context 事件清理、晚到回應隔離及 dispose 清理維持。
- `wwwroot/case-detail.html`、`wwwroot/case-detail-empty.html`：只更新該 controller 資產版本。
- 卡片標題、說明、欄位、配色、間距、有效期限及底部提醒的 presentation／CSS 完全未修改；前五批頁面與 `medical-case-detail.js`、基本資料／上方卡片皆未修改。
- 新增 `tests/MedicalBindingCardBrowser.cjs`、`MedicalBindingCardFixture.cjs`、`MedicalBindingCardPreviewServer.cjs`。
- `tests/MedicalOfficialWiringBrowser.cjs`：僅將原兩個查詢按鈕操作替換成 focus 狀態查詢事件；本輪未執行含其他功能的整份測試，以新增專項測試覆蓋這些分支。

## 核發停用核對及待 16／11

未發現標準有效 DTO 的明確前端資料映射錯誤：CASE_MANAGER、有效主要聯絡人 Guardian ID、正式 UNBOUND 與相同 primaryGuardianId 時可核發；BOUND、NO_PRIMARY_CONTACT、ID 不一致、無有效 Guardian、非個管師或未知狀態均維持停用。缺少／不合法的主要聯絡人資料沿用原 view model 安全缺值規則，不借用狀態 API 的 ID 繞過既有驗證。

定向檢視 `ParentBindingService.IssueAsync` 確認後端還檢查同院所有效關聯、尚未綁定、Guardian Email、Email OTP 寄送政策及是否已有有效邀請；有效期由伺服器產生，現行為核發時起一小時。未修改這些條件或家長 Email OTP。

待 16／11 確認：

- 正式資格及停用原因、Email／OTP 寄送政策與實際帳號資料是否滿足資格。
- 綁定狀態 DTO 目前不含 canIssue、拒絕原因或有效邀請摘要，不能用 UNBOUND 推定一定可核發；404／409 必須由正式服務確認。
- 一次性核發結果查核方式，以及已核發／過期邀請的重新核發規則。前端保留原 ready、uncertain 與 401／403／404／409 保護，focus 不會解開這些保護；本輪不新增輪替或重發功能。

本輪沒有真實帳號／資料庫資格驗收，以上停用結論為程式與隔離契約核對，不代表已確認特定正式個案為何停用。

## 定向驗收

- `node tests/MedicalBindingCardBrowser.cjs`：54 項通過，1440×900、390×844。
- 驗證只剩兩按鈕、進入頁面查詢、正常 Guardian 映射、正式 URL／Cookie owner 與 CSRF header、核發後查詢、核發不等於綁定、一次性碼與有效期限、複製、BOUND／NO_PRIMARY_CONTACT 後清碼。
- 非個管師、無 Guardian、無效聯絡人與 Guardian ID 不一致不得核發；409／無法確認結果在 focus 重查後仍不重送；查詢失敗可由 online 恢復；模擬時鐘驗證過期只查一次、隱藏碼並停用複製、不自動重發。
- 檢查文件無橫向溢出、卡片捲動及桌面完整卡片／兩按鈕邊界。獨立 context 結束前還原 1280×720，沒有改動使用者原瀏覽器設定。
- `node --test tests/MedicalParentBinding.test.cjs tests/MedicalParentBindingCandidate.test.cjs tests/MedicalParentBindingController.test.cjs`：25 項通過，含過期／跨個案／越權碼拒絕、各 HTTP 錯誤、結果未知不重試、Session／Guardian 切換丟棄晚到回應。
- 本機預覽另確認兩按鈕、合成核發回應、有效期限及可複製狀態。
- 使用隔離合成資料、Chrome headless；不啟動後端 Host、不寄信、不連線 MySQL。`git diff --check` 通過。

## 預覽及截圖

啟動：`node tests/MedicalBindingCardPreviewServer.cjs`，開啟輸出的完整 case-detail URL。可追加 `&binding=BOUND`、`&noGuardian=1`、`&mismatch=1`、`&role=MEDICAL_STAFF` 或 `&issueCode=409` 檢查停用情境。

此入口只綁定 loopback，模擬正式格式的核發與 CSRF 回應，不是正式登入、真實邀請、Email 寄送或後端保存成功；不讀取帳密、不轉送服務。其他未提供的 API／寫入均回 503。產品畫面未加入開發通知。

截圖：`C:/Users/Sy/.codex/outputs/medical-binding-20261210/binding-card-preview-1440.png`；其他尺寸同目錄 `binding-card-1440.png`、`binding-card-390.png`。

## 保留結果

原工作區 HEAD、完整 Git 狀態及 26 個異動／未追蹤檔案 SHA-256 均核對一致。Dashboard 待接線文件 SHA-256 維持 `E11F2EA7D8B0FBE48AF1F4A47FBCACFDD887CCA82419345A5293302233D90E5C`，完整保留且不加入此輪 commit。

未修改正式 API adapter、Guardian 關聯、角色／院所規則、Cookie／CSRF、邀請有效期限、Email OTP、後端、資料庫、Migration、家長端或教師端。完成獨立 commit 後停止人工驗收，不 push、merge 或部署。
