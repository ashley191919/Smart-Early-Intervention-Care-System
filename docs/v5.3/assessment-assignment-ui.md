# 評估人員分配介面與驗收

07 在 `eefae6cc84decb775440be37842599178feb9aea` 上新增個案詳細頁的「評估人員分配」，保留原有三個頁籤。此階段僅有 Demo 記憶體操作與 API 停用畫面，不提供正式存取權或資料庫保存。

## 操作與資料

`case-detail.html` 的 DEMO-001 初始有王醫師、陳職能治療師與林語言治療師；`case-detail-empty.html` 的 DEMO-024 初始為空。王／李醫師與陳／林／張治療師均為虛構，ID 為 DEMO-STAFF-001 至 005。DOCTOR／THERAPIST 是 Demo 人員分類，不是新增正式 Role 或 JWT Claim。

每個個案以獨立 Set 保存分配；編輯先複製成草稿。姓名／專業搜尋只篩選顯示，不刪除選擇；同一 ID 無法重複分配。取消、Escape、點擊背景或關閉按鈕皆不保存。儲存時若解除既有人員，必須先確認，取消確認則返回尚未保存的選擇畫面。直接解除也有確認，僅移除個案分配，不刪人員帳號或個案。

儲存後更新總數、醫師與治療師數量並顯示操作回饋。沒有任何人員時顯示「目前尚未分配評估人員」，不保留空白表格。資料不使用 localStorage、sessionStorage、SharedDemo 或 HTTP 寫入；重新整理恢復初始值。

暫採多選，可有多位醫師及治療師；每案實際人數上限、最低人數與是否要求特定專業尚待老師確認。

## 角色與隔離

Demo 檢查既有 StaffAuth 當前角色，僅 CASE_MANAGER 可讀取名單與操作；模型每次讀寫也重查角色，避免只依賴按鈕隱藏。MEDICAL_STAFF 不載入 Demo 人員、不呈現分配清單或操作按鈕；是否可查看其他共同評估人員尚待確認。

`case-assignments.js` 在非 Demo、無明確模式或無效來源時立即返回。Demo 人員檔案僅在 Demo 管理師情境動態載入；API 模式不載入此檔、不建立 Store、不提供 Dialog 或儲存按鈕，只顯示「目前無法使用此功能」。URL 或 Demo 分類不會成為正式寫入權限。

正式 Authentication、Permission、RolePermission、Case Scope、DenyAll、Development Gate 皆未修改。此次亦未將既有同院所 Case 查詢改為「僅自己評估個案」；老師新規則的正式落實仍需後端整合。既有其他功能的角色行為不因本 Demo 而改變。

## 檔案

- 修改兩個現有詳細 HTML：第四頁籤、內容與兩個原生 Dialog。
- 修改 case-detail.css：僅 assignment 元件的統計、清單、選項與窄螢幕樣式。
- 修改 medical-case-detail.js：API 的第四頁籤與停用內容，鍵盤循環改以頁籤數量計算。
- 新增 case-assignment-model.js、case-assignment-demo-data.js、case-assignments.js：純記憶體模型、虛構資料及 DOM 操作。
- 更新 tools/medical-frontend/assets.cjs：將新增依賴納入既有打包流程。
- 新增 CaseAssignmentsFrontend.test.cjs、CaseAssignmentsPreviewServer.cjs：獨立測試與隔離瀏覽器測試站。

原 case-detail.js 聯絡／預約／待辦／頁籤處理、medical-api.js、medical-case-model.js、staff-auth.js、UC-02 四檔、後端與資料模型均保持原內容。

## 驗收

2026-11-28 執行 10 份前端測試，共 237 項通過、0 項失敗；新增分配測試 22 項，其餘 215 項為 UC-02、Case GET／前端、問卷前端、登入、Permission、共用 Demo、打包及結果頁回歸。

```powershell
node --test tests/CaseAssignmentsFrontend.test.cjs tests/MedicalCaseCreatePreparation.test.cjs tests/MedicalCaseGetContract.test.cjs tests/MedicalCaseFrontend.test.cjs tests/MedicalTaskFrontend.test.cjs tests/StaffAuthenticationFrontend.test.cjs tests/StaffPermissionPresentation.test.cjs tests/SharedFrontendDemo.test.cjs tests/MedicalFrontendPackage.test.cjs tests/ResponseDetailFrontend.test.cjs
```

單元測試涵蓋頁籤連結、預選、多選、搜尋保留選擇、保存／調整／解除、取消、去重、空資料、計數、個案與 Store 隔離、角色變更、API 立即拒絕與無網路／持久化寫入。瀏覽器另實際操作上述互動、批次解除的取消、鍵盤切換、Escape 及焦點返回。

| Viewport | 文件寬度 | 結果 |
| --- | --- | --- |
| 1440 × 900 | 1440 | 清單及 Dialog 正常，無橫向溢出 |
| 768 × 900 | 753（保留捲軸） | 清單及 Dialog 正常，無橫向溢出 |
| 390 × 844 | 375（保留捲軸） | 清單換行，Dialog 內部捲動，無橫向溢出 |

手機 Dialog 邊界 x=12、right≈363、top=12、bottom=832，均在可視範圍；內容高度 848、可視高度 818，可用鍵盤到達底部按鈕。臨時 viewport 驗收後已還原。

截圖與瀏覽器操作紀錄存於 Repository 外 `C:\Users\Sy\.codex\outputs\assessment-assignments-20261128-002410`。測試站使用虛構 Session，不能視為正式登入、Permission 或 MySQL 驗收。新增元件不增加 Demo 通知；畫面上既有問卷 Demo 文字未在此範圍修改。

## 後續正式契約建議

以下為候選設計，尚未建立 API、Entity 或 Migration：

- 人員目錄查詢：同院所、有效帳號、允許評估的 MEDICAL_STAFF；回穩定 userId、允許揭露的姓名與專業分類，不以姓名或專業當權限主鍵。
- `GET /api/cases/{caseId}/assessment-assignments`：查個案有效分配及版本。
- `PUT /api/cases/{caseId}/assessment-assignments`：傳 evaluatorUserIds、expectedRevision；後端以同一交易取代集合，保存解除與新增稽核歷程，處理並行衝突。
- 回應至少核對 caseId、evaluatorUserId、專業、有效狀態、Revision；Request 不接受前端指定院所、建立人或稽核時間。
- 候選查詢／管理 Permission 需全組核准後配置，不以管理師角色或前端顯示自動授予。後端分別檢查操作 Permission、有效帳號、院所與資源 Scope。
- 醫師／治療師讀 Case、問卷進度、原始答案與下載 API 都要套用目前有效評估分配；不可只限制列表，亦不可沿用同院所全讀範圍。
- 解除後下一次查詢即重新檢查有效 Scope；歷史分配可稽核，不刪除帳號或個案。
- 資料庫可評估 case＋evaluator 的有效關係唯一性、外鍵、索引與樂觀鎖；共同 Migration 由 16 統整。

須與老師／11／16 確認：「所有個案」是否指院內全部或跨院所、每案人數上限、專業欄位來源、評估人員是否可見共同名單、可選人員的資格與停用行為、解除後既有任務／歷史答案權限、正式 Permission 與錯誤／並行契約。未確認前不擴大既有院所或個案存取範圍。
