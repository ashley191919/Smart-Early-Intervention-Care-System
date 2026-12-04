# 家長綁定邀請候選 Consumer 與隔離驗收

日期：2026-12-04。分支 feature/medical-backend，階段來源 bf26a5b。沿用 5d6220b 卡片，不修改原卡片及後端。

## 固定候選契約

唯讀核對 951f592 的 ParentModule/ParentBindingService.cs 與 Controllers/ParentMvpController.cs：

- POST /api/cases/{caseId:guid}/guardians/{guardianId:guid}/invitations；無 Request body。
- 200 application/json：invitationId、invitationCode、expiresAtUtc。Service 產生 16 bytes 亂數的 32 字元大寫十六進位碼，保存 hash，建立時回傳明碼，一小時有效。
- Email 來自該 Guardian，不新增任意 Email 欄位；此固定版限制 SyntheticEmail。核發不代表已綁定。
- CASE_MANAGER、目前有效帳號／院所、同院 Case／Guardian、ACTIVE 未綁定關係；已有有效邀請為 409。需 ParentMvp 啟用及 TaskId 設定、HTTPS 與同源 Origin。
- 候選 Response 不回傳 caseId、guardianId 或綁定狀態。Consumer 只用當次請求 ID 建立內部 scope，不虛構後端已確認的 BOUND／UNBOUND。

## 實作與安全邊界

新增 js/medical-parent-binding-api.js，公開 createCandidateClient、adaptResponse、createFlow。模組納入資產清單，但沒有產品頁面載入，也沒有連接正式按鈕。

allowCandidateRequests 預設 false；即使手動載入也不能預設送出。未來核定整合時必須注入既有 StaffAuth.cookieFetch，由它持有 Cookie／CSRF／可信同源及 transport timeout，不能傳原生 fetch 取代安全控制。當前測試只注入獨立 loopback Mock HTTP，不取得正式 Session。

Adapter 嚴格驗證候選 200、JSON、UUID、固定碼格式與有效 UTC 期限，明確轉換 invitationCode → invitation.code、expiresAtUtc → invitation.expiresAt。非候選 201、HTML、壞 JSON、缺欄位、過期或格式不符均拒絕。未知欄位不帶入內部狀態；不持久化明碼、不輸出服務端原始錯誤。

Flow 依 caseId、guardianId、目前 Session 世代識別綁定 scope。getContext 必須來自可信 Session owner／目前選取個案，sessionKey 是非憑證的世代識別，不能使用 JWT／Cookie 值。前端 CASE_MANAGER 檢核不是後端授權替代。Context 變更時清除明碼並丟棄晚到回應；clear 用於離頁／身分改變，不應當作重試按鈕。

同一 scope 的 pending 不並送、成功不重複核發；409 及網路／5xx／成功回應不合法等結果不明時，不自動重送。重查／重發流程尚無核定契約，應先由醫護查核，不能用新建另一個 flow 自動重試。401／403／404／429 與其他失敗均不保留邀請碼。

既有 MedicalParentBinding.present／copyCode 直接接受 Adapter 內部狀態；複製時重新查 scope、目前狀態及有效期限。沒有將聯絡人存在當作已綁定。正式頁面仍顯示既有安全停用卡片，canGenerate 固定 false，零邀請 HTTP 請求。

## 實際測試

- node --test tests/*.test.cjs：最終 559 PASS、0 FAIL、0 SKIP。含新增 15 項候選測試、既有 Dashboard 10 項及綁定呈現 5 項；也含工作樹既有未提交錄影／家長測試，不能把 559 當作本次新增測試數量。輸出 TEMP/medical-stage1-node-results.txt。
- 新增 MedicalParentBindingCandidate.test.cjs 使用真 loopback Mock HTTP 驗證 POST 路由、200 Adapter、有效期限、成功與複製、409 防重、401/403/404/429/503、無效回應、網路結果未知、並送防護、身分／個案／Guardian 變更及晚到回應。
- node tests/MedicalParentBindingBrowserSmoke.cjs：兩張詳細頁 × Demo／API 來源 × 1440×900／390×844 共 8 組 PASS；原卡片、頁籤、捲動、兩張原資料卡與停用按鈕保留，零邀請 API 請求。截圖 TEMP/medical-binding-browser-4Sac56。測試 finally 清除 viewport 並關閉瀏覽器／Host。
- FAQ 桌面／手機完整驗收見 07-staff-login-faq-20261204.md。

這些測試不代表 ASP.NET 身分／權限、真 MySQL、家長兌換或共同 v2 已驗收。本輪沒有修改 C#、Program／DI、Permission、Gate、資料庫或 Migration。

## 下一階段前置

1. 11／16 核定 Producer 固定 SHA、候選 JSON／錯誤、Email allowlist 及角色／院所／Case scope。
2. 提供正式綁定狀態查詢契約、明碼僅一次政策、重發／撤銷／重複邀請的查核方式；目前未建立虛構 GET／重發路由。
3. 核定後才由既有頁面掛載 consumer、以可信 Session owner 提供 context，接成功呈現／複製並考慮期限到時的 UI 更新。
4. 共同 HTTPS 與隔離 MySQL 驗證核發→Email OTP 家長兌換→消耗→重查；同院未授權／跨院／撤權／逾期／並行另驗。

提交時只加入本輪 consumer、候選測試、資產清單及本文件。所有開始前已修改／未追蹤檔案逐一 SHA-256 比對保持不變，不執行 git add .，不 push。
