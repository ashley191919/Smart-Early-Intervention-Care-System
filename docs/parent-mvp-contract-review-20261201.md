# 家長 MVP 固定版本核對與獨立 MySQL 驗收

日期：2026-12-01。來源：`codex/16-parent-mvp-schema` / `951f5926e44950024b01003813e28731f39265b9`。

交付分支：`codex/11-parent-mvp-contract-review`。本文件與修正一同提交，固定 SHA 以該提交為準。

## 結果與界線

本次已在**另行建立的 MySQL 8.0.46 程序與全新資料目錄**驗證單一 PARENT 問卷：Email OTP → 邀請綁定 → 同意 → 讀題 → 草稿 → 重新載入 → 提交 → 回執；重新啟動測試程序後仍能從 MySQL 讀回答案、填表關係及提交狀態。

答案保存沒有使用 Fake Gateway。HTTP 測試載入候選版本的實際 Controller、Service、EF Mapping 和七筆 Migration；HTTP TestServer 與瀏覽器測試用的 Kestrel Host 是獨立驗收 Host，**不是共同 Program.cs / Tailscale Staging 的部署驗收**。

OTP 使用候選的 `SyntheticParentOtpDelivery`，只接受設定的 `.invalid` 信箱，由測試收碼器取得一次性驗證碼；**不代表實際寄信或一般家長帳號已驗收**。合成同意文件只供測試，不是院方核准本文。

未連線或修改 16 的 Staging、既有 3306/33326 資料庫、憑證與資料。未修改 Program.cs、既有 Migration、Snapshot 或 main。

## 修正內容

| 問題 | 重現結果 | 修正 |
|---|---|---|
| OTP record 將驗證標註放在屬性 | MVC 驗證丟出 InvalidOperationException，正確與錯誤 OTP 都回 503 | 將 Required/StringLength 改放 record 建構參數；正確碼 200、錯誤碼 401、空值 400 |
| Task writer 的查詢受 ReadableCases 的 AsNoTracking 影響 | Response 已保存，但 Task 未變 SUBMITTED；回執與醫療結果因此 404 | 對外層 Task 查詢明確 AsTracking；Task/Response 在同筆交易保存 |
| 作者遮蔽晚於已提交狀態判斷 | 跨作者可先取得狀態回應 | 在 Task 操作前檢查 Draft/Response 作者與教師 Grant，未知作者或不同作者均 404 |
| Revision 接受 `00` / `01` | 非標準數字字串被當作有效版本 | 僅接受 ulong 的標準十進位字串；前置零、正號與空白回 400 |
| Email 與 NormalizedEmail 不一致仍沿用驗證 | 修改 Email 後，舊驗證仍可操作 | 每次解析家長身分核對正規化 Email；不一致回 403。此修正不等於完整帳號版本撤銷機制 |
| 登入頁含測試交付說明 | 不符合既有產品文字規範 | 改為中性登入提示；合成收碼限制記錄於本文件，未虛稱已寄信 |

## 契約核對

家長使用獨立 Bearer JWT，必須包含 `parent_auth=email_otp`，不要求 organizationCode。一般帳密 PARENT Token 不能取代 OTP 登入。Controller 要求 HTTPS；非 GET 需符合精確同源 Origin。

| API | Request / 輸入 | 成功與主要拒絕 |
|---|---|---|
| POST /api/parent/auth/email/request | email | 200 challengeId/expiresAtUtc/resendAfterSeconds；未設定服務 503 |
| POST /api/parent/auth/email/verify | challengeId、code | 200 userId/role/accessToken/expiresAt；錯誤或已使用 401 |
| POST /api/parent/bindings | invitationCode | 200；錯誤或重複邀請 404；權限由後端重查 |
| GET /api/parent/consent/context | 無 | 文件版本、Hash、Scope 及目標；同意前不回孩子姓名 |
| POST /api/parent/consent | documentVersionId、contentHash、caseId、dataUseDecision、teacherParticipation、requestId | 保存版本與決策；不同意教師參與仍可家長自填 |
| GET /api/parent/cases | page、pageSize | 裸陣列；未綁定空陣列；已綁定但未同意 403 |
| GET /api/parent/profile | 無 | 已授權 Guardian 聯絡資料陣列 |
| GET /api/parent/cases/{caseId}/tasks | caseId | 僅設定的已授權 PARENT Task；不可讀 404 |
| GET /api/parent/tasks/{taskId}/questionnaire | taskId | 固定版本 Definition；不明 Task 404 |
| GET /api/parent/tasks/{taskId}/draft | taskId | Revision 為字串；未知/不同作者 404；本人已提交時 409 |
| PUT /api/parent/tasks/{taskId}/draft | questionnaireVersionId、expectedRevision、respondentName、filledOn、answers、observation、respondentRelationship | 200 新 Revision；舊版本 409；輸入格式錯誤 400 |
| POST /api/parent/tasks/{taskId}/submit | 同上，另帶 Idempotency-Key GUID | 200 回執；同 Key 同內容回原回執；改內容 409；成功重送可忽略舊 Revision |
| GET /api/parent/tasks/{taskId}/receipt | taskId | 200 回執；撤綁/非作者 404 |
| GET /api/cases/{caseId}/tasks/{taskId}/parent-result | 醫療身分、caseId/taskId | 同院合成 CASE_MANAGER 200；跨院 404；尚不能代表分配制 Scope 已核定 |

前端沿用獨立入口 `/parent-mvp-login.html`、`/parent-mvp-workspace.html` 與 `/parent-mvp/` 資產，不覆蓋原家長頁及醫療登入。

## 實測結果

| 驗證 | PASS | FAIL | 方法 |
|---|---:|---:|---|
| API 與 MySQL | 42 | 0 | 真實 MySQL + Controller HTTP TestServer，非假儲存 |
| API 流程結束後新程序讀回 | 3 | 0 | 原 API 程序退出後，另啟動程序查詢答案、關係與 Task 狀態 |
| 實際前端 | 28 | 0 | 獨立 headless Edge，呼叫 loopback Kestrel HTTPS + 真 MySQL |
| 瀏覽器 Host 停止後新程序讀回 | 3 | 0 | 停止 Host 後另啟動程序讀取同一資料庫 |
| ParentMvpFrontend | 6 | 0 | Node 契約測試 |
| 既有登入回歸 | 89 | 0 | AuthenticationService 離線 Harness |
| 既有 Parent MVP 回歸 | 17 | 0 | 原候選離線 Harness |
| 既有 Staff Session 回歸 | 29 | 0 | Cookie/CSRF/角色離線 Harness |

Release Build：0 警告、0 錯誤。原始失敗重現後已修正；上表為修正後結果，不能與組員先前不同版本的測試數混為同一批。

API 情境包括未登入、一般 PARENT 帳密 Token 拒絕、異來源拒絕、錯誤/重用 OTP、邀請重用、同意前拒絕、不同意教師參與、固定任務、Revision 衝突、草稿重讀、作者遮蔽、成功重送、內容衝突、醫療跨院拒絕、撤綁後拒絕以及不重複建立 Response。

瀏覽器驗證包含錯誤 OTP 提示、真 API 登入與綁定、同意、草稿重整續填、提交、重整查回執、登出清除 Token；在 1440×900、390×844、768×1024 檢查同意、問卷、回執的水平溢出與對話框邊界，並還原臨時 viewport。長問卷允許垂直捲動。沒有未處理 JavaScript 例外。

瀏覽器僅在獨立測試 profile 忽略測試 Host 的臨時自簽憑證，未安裝根憑證或修改正式 TLS 設定；因此不以此取代共同網站的 TLS 信任驗收。

機器可讀證據：[API](evidence/parent-mvp-20261201/api-results.json)、[API 新程序](evidence/parent-mvp-20261201/api-restart-results.json)、[瀏覽器](evidence/parent-mvp-20261201/browser-ui-results.json)、[瀏覽器新程序](evidence/parent-mvp-20261201/browser-results.json)。

畫面證據：[桌面同意](evidence/parent-mvp-20261201/consent-1440.png)、[手機問卷](evidence/parent-mvp-20261201/questionnaire-390.png)、[平板回執](evidence/parent-mvp-20261201/receipt-768.png)。全部為合成資料。

## 重跑方式

需求：Windows、.NET 8 SDK、MySQL 8.0 binaries、Python、Node 22+、Edge。

```powershell
python tests/RunParentMvpAcceptance.py --browser
# 如 MySQL 安裝路徑不同：
python tests/RunParentMvpAcceptance.py --mysql-bin "C:/path/to/MySQL/bin" --browser
```

腳本會先確認 loopback 33376、5395 未使用，在全新 TEMP datadir 啟動自己的 MySQL，建立獨立 API/browser 資料庫及隨機 App 密碼，只授權這兩個測試庫；套用來源既有七筆 Migration 並建立合成資料。沒有正式/院方資料，不使用外部憑證。驗收 Host 的收碼/邀請輔助路由只存在測試專案，不加入產品 Program.cs。

腳本結束會關閉自己建立的 Host/MySQL；不刪除 TEMP 資料，不連線既有 MySQL，不改防火牆。臨時資料目錄含測試資料，留在本機，不應整包提交。密碼只存在程序記憶體/環境，不輸出至 Git 或群組。各種 JSON 與畫面可在腳本印出的 Evidence 目錄取得。

## 待共同完成，不能標成已通過

1. 共同 Program.cs、Tailscale HTTPS、組員跨裝置及共同部署後的相同流程仍需 16 驗收；本次不修改部署設定。
2. 目前仍為**單一設定的合成 Email 與單一 Task**，沒有實際 Email transport、一般家長多帳號/多孩子完整驗收。
3. 院方同意本文、Scope、撤回後重新同意與歷史保存政策未定；本次只使用清楚標記的合成文件。
4. 候選直接使用 ParentTaskWorkflow 的 Serializable 交易；未完成先前 v0.3 的持久 BindingGeneration、Consent Scope 世代、EligibilityStamp 及全域 S/院所 X 鎖 writer 協定。順序撤綁拒絕測試不等於撤綁/重綁 ABA 或並行競態已驗收。
5. 候選 HashVersion 為 `parent-v1`，與先前 guarded 核心的 canonical encoder 尚需 16 固定共同格式與測試向量；本次不替既有 Hash 改標版本。
6. 候選只允許 PUBLISHED 版本，對已指派後 RETIRED 版本/歷史回執的相容性仍須依 shared-contract-v1 固定處理；本次單份 PUBLISHED 問卷測試不能覆蓋此情境。
7. 醫療結果讀取目前為同院範圍；MEDICAL_STAFF 的評估分配 Scope 仍需與 07 的正式規則對齊。新登入與 JWT 全域撤銷亦不由這批變更解決。

下一步由 16 選取本分支修正、核對七筆 Migration 與共同模型，部署獨立候選環境後，再交接測試網址及合成帳號。不要直接合併 main 或以這份獨立驗收宣稱正式服務已全面開放。
