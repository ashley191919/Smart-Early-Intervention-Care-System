# UC-06 聯絡紀錄候選 Consumer 與隔離頁面接線

日期 2026-12-06；feature/medical-backend，接續既有 UC-06 模組與 1c44084。不新增聯絡後端或資料表。

## 沿用契約

CaseContactRecordsController、ContactRecordService、ContactRecordContracts、ContactRecord Entity/EF Store/Mapping 原樣保留：

- GET /api/cases/{caseId:guid}/contact-records?page=1&pageSize=20 → 200 ContactRecordDto[]，空 []；page 1..100000、size 1..100。
- POST 同一路徑 → 201 ContactRecordDto；六欄 contactDate、contactTime、contactMethod、contactTarget、contactResult、note。
- UI phone/sms/other → PHONE/SMS/OTHER；primary-contact/other-family → PRIMARY_CONTACT/OTHER_FAMILY；contacted/no-answer/needs-follow-up → CONTACTED/NO_ANSWER/NEEDS_FOLLOW_UP。
- 日期真實 yyyy-MM-dd，年>=1000；時間 HH:mm，00:00 合法；note raw 長度<=500、必填、只 trim 首尾，內部換行/Unicode 原樣保留。不擅自新增「未來日期不准」規則。
- 正式 Host 原 Permission Policies 與 DenyAllCaseTrackingAccessAuthorizer 不變。CASE_MANAGER/MEDICAL_STAFF 是既有角色必要條件，不是授權或可信 Case scope 的替代。

## 實作

新增 medical-contact-records-api.js：預設停用，顯式注入既有 StaffAuth.cookieFetch 的 Cookie/CSRF/Origin/timeout owner；隔離測試以 loopback Mock HTTP 替身注入。GET/POST 狀態碼、JSON、Case/Record UUID、日期/UTC、enum、actor/timestamp、頁大小/重複 ID 及 POST 回應值皆驗證。Request 只送六欄，不信任前端 actor、院所或時間戳。

createFlow 支援空值、分頁、失敗清舊資料、最新查詢勝出、POST 防重、成功後重查第一頁。201 已保存但重查失敗明確分開提示，不能再自動 POST；400/401/403/404/409 與網路/5xx/錯誤成功回應分開處理，結果未知鎖定再送。僅成功或明確失敗後人工開新表單才開始下一筆；結果未知不得以開關 dialog 自動重送。

新增 medical-contact-records-controller.js：沿用現有詳細頁 timeline、contact-modal、欄位/按鈕/CSS，增加原樣式上一頁/下一頁/重新載入與頁次回饋；移除靜態聯絡摘要的假定狀態，不從空列表推定已聯絡。安全 textContent 呈現，包含類 HTML note 的瀏覽器測試。輸入時清該欄錯誤；失敗保留輸入，401/403/404 或 context 失效則清表單/列表並關閉 dialog。

監聽 document/window 的權限、個案與 pagehide，scope 為 caseId/角色/session 世代，晚到回應不得污染新 scope。預設 attach enabled=false，產品頁面沒有載入或啟用兩模組，正式 DenyAll 下不提供成功操作。候選模組納入資產 manifest，準備後續核定後掛載，未改既有 Demo 操作。

## 實際執行

- dotnet run --project tests/ContactRecordHarness.csproj -c Release --no-restore：328 UC-06 checks PASS；真 Service/MVC 搭 Permission/Scope/CSRF 測試替身、Mapping/SQL translation，無 MySQL/真 EF 交易引擎驗收。
- MedicalContactRecordsCandidate.test.cjs：14 項 PASS；loopback GET/POST、六欄/enum、換行/午夜、分頁、空值、資料驗證、400/401/403/404/409/503、不明結果、防重、已保存但重查失敗、scope 切換、HTML/跨 Case/不合法 UTC、預設停用。
- node tests/MedicalContactRecordsCandidateBrowser.cjs：PASS。真 case-detail.html 經獨立測試 Host 移除原 Demo/auth handlers 後顯式掛載；1440×900/390×844 表單驗證/修正、dialog/儲存按鈕邊界、POST 防重、成功重查、純文字呈現、分頁、重整從 Mock 服務讀回、503 清舊資料與身分清除通過；已目視檢查截圖。最新輸出 TEMP/medical-candidate-browser-kFgoEH。
- node --test tests/*.test.cjs：最終完整前端工作樹 587 PASS/0 FAIL/0 SKIP（含原有未提交錄影/家長測試，不能把總數當成本次新增）。Log：TEMP/medical-stage23-node-results.txt。
- 靜態打包/資產/登入導覽/原 Dashboard 四按鈕/六狀態/排序、FAQ 及其他前端回歸保留；本輪未改 FAQ/原 Dashboard 程式。
- Browser finally 清除 viewport、關閉獨立瀏覽器/Host。此為 Mock HTTP/隔離瀏覽器驗收，不宣稱真 DB 已保存或共同 v2 已整合。

## 正式啟用前待確認

11/16 核定目前有效帳號/院所/角色與 Case ownership 的讀寫 Scope、Permission 授予、UC-06 Mapping 對應共同 Migration/Schema/DTO ACK、可信 Authorizer，再於共同 HTTPS/隔離 MySQL 驗證 FK/鎖/交易/回滾/並行與撤權。不得把測試替身放進 Program，不得只為通過 UI 移除 DenyAll。

後續可掛載到 medical-case-detail.js 的追蹤頁籤，但需先核定 Producer/Scope；預約與待辦不在本輪，仍沿用既有模組等待下一階段。本輪不修改 C#、Program、安全機制、DB/Migration、不 push。
