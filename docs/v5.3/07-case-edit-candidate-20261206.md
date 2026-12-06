# 個案編輯候選 Consumer 與隔離頁面接線

日期 2026-12-06；feature/medical-backend，接續 7490c60。沒有新增或複製 Case 更新後端。

## 候選來源與差異

唯讀核對本機 origin/feature/case-guardian-management、4246ed17eb81c170f7072db7a3d4016fd2bfb353 及本機 origin/main。4246ed1 的 CasesController、DTOs/Cases/CaseContracts.cs、CaseGuardianService.UpdateAsync 提供 PUT /api/cases/{caseId:guid}；body 精確為 childName、birthDate、sex、nationalId、address、revision，成功 200 CaseDto。Revision 使用 uint，0 合法；更新以 CaseId/院所/Revision 條件原子 +1，失配 409。

候選 GET nationalId/address 可以 null；PUT nationalId 仍要求有效臺灣身分證字號，address 可 null/留白正規化 null。不能因 GET 可 null 就把 PUT 改成接受 null。其他較舊分支地址仍 required；目前本機 origin/main 僅保留建案/查詢，未提供同一 PUT。因此這是固定候選，不能宣稱共同 v2 已確認。

## 實作

medical-case-edit-api.js：預設 allowCandidateRequests=false，必須顯式注入 StaffAuth.cookieFetch 的既有 Cookie/CSRF/Origin/timeout 安全傳輸，隔離測試才以 loopback fetch 替身注入。使用既有 MedicalApi 驗證共用 DTO 外形，但不使用其遮罩後的 display model 編輯：專用 allowlist 保留服務回傳的原始姓名、字號、地址與 null；拒絕遮罩或「未提供」字串成為儲存內容。未來 producer 必須先核定原始欄位讀寫權限，不能靠前端自行解罩。

欄位檢核包含姓名長度、真實曆日/臺灣當日/120年、性別、字號檢查碼、地址長度與 revision 上限。PUT 不帶聯絡人、狀態、優先程度或 client actor。驗證回應歸屬、版本遞增及送出值相符，才呈現服務確認結果；不將 Demo 訊息當正式保存。

medical-case-edit-controller.js 沿用原 case-edit.html 表單/CSS/欄位，不重設計。顯式 enabled=true 才載入/綁定；載入時保留 null 顯示空白，僅兒童基本欄位可編輯。聯絡人、六狀態值與優先欄位保持唯讀/停用。錯誤保持輸入，409 鎖定重送直到人工重新載入；400 可修正；網路/5xx/不合法成功為結果未知，需重新查核，不自動重試。成功不重複 PUT，重新載入取得新 revision。

context 使用 caseId/CASE_MANAGER/session 世代；前端角色只為保守的候選 UI 限制，不改舊後端原本的醫療角色權限。切換身分/個案、pagehide/dispose 清表單與資料；晚到回應不寫入新 scope。document 與 window lifecycle 均處理。每次輸入不搶走鍵盤焦點，修正欄位時清除該欄錯誤。

正式產品未載入候選模組；case-edit.js 新增 source/caseId/部署 API 模式保護，不得以 id=DEMO-001 讓 API 路由落入 Demo；保留原返回個案管理導覽。Demo 原始行為保留。

## 驗證

- MedicalCaseEditCandidate.test.cjs 13 項：真 loopback Mock HTTP GET/PUT、nullable、六欄 allowlist/Revision0、400/401/403/404/409/503、防重送、回應歸屬、驗證/遮罩拒絕、身分切換/晚到回應、預設停用及產品路由隔離。
- MedicalCaseEditCandidateBrowser.cjs：PASS；真 case-edit.html、測試 Host 移除原 Demo/auth handlers 後顯式掛載候選。1440×900 與 390×844，空值載入、readonly 欄位、輸入焦點、必填錯誤、單次 PUT、服務回應、重查、409 保留輸入並鎖定、登出清除、儲存按鈕可捲入、無文件橫向溢出。已目視檢查截圖；TEMP/medical-candidate-browser-ccJk4D。
- 正式前端既有 MedicalCaseNullable 的返回導覽斷言保留並通過；未改測試放寬保護。
- 測試僅 Mock HTTP/隔離瀏覽器，未執行真 Case PUT/MySQL。Browser finally 還原 viewport 並關閉測試瀏覽器/Host。

## 下一步

11/16 核定 PUT Producer/SHA、原始欄位授權、角色/Case scope、nationalId=null 的編輯政策、Response/Revision/並行/失敗與重新查核策略後，再由產品頁面掛載。共同 schema/migration 仍由統整者處理；本輪不改 DB/後端/Permission/Gate、不 push。
