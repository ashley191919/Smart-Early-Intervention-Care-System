# 11/09 醫療查詢驗收與 11 交接

2026/11/08。10/20 會議原規劃包含家長完整填答。依後續團隊對話，本次共同驗收先做醫療登入、個案列表／詳細、Task／基本完成狀態查詢。家長正式填答仍列後續整合。

## 固定版本與交付

| 成員 | 目前交接基準 | 驗收所需交付 |
| --- | --- | --- |
| 11 | `codex/integration-parent-model-union`／`d268b7d` | Case GET、CaseDto、CaseAccess。此次新增案例只在測試 Harness。 |
| 07 | 群組已提供 `feature/medical-backend`／`fdeeb8c` | 確認最終 SHA、同源 HTTPS 啟動方式、醫療前端 API 模式、Cookie JWT／CSRF。 |
| 16 | 群組列 `3d5b01c` 為比對基準 | 固定 Task／Completion GET 與 Permission 接線版本、隔離 MySQL 的相容 Schema 與測試資料。 |

以團隊確認的三個 SHA 和共同 Host SHA 記錄實際驗收版本。單獨的健康檢查和離線契約測試無法證明共同 Host 的醫療查詢可用。

## Case 契約與 Task 授權

- `GET /api/cases?page=1&pageSize=20` 回傳 `CaseDto[]`，空結果為 `[]`。頁面大小上限 100。列表無 `totalCount`。
- `GET /api/cases/{caseId}` 使用 GUID。跨院所與不存在個案皆回 `404 CASE_NOT_FOUND`。缺少或過期 JWT 回 401。
- 07 的醫療登入以同一 Bearer scheme 從 Secure、HttpOnly Cookie 取出 JWT。CaseAccess 從已驗證的 `userId` 重新查帳號、角色與院所。目前醫療 Scope 以同院所為驗收基準，最終是否限負責／指派個案仍待確認。
- 16 的 `GET /api/cases/{caseId}/tasks` 與 `GET /api/cases/{caseId}/tasks/completion` 已在 G3 接上 `questionnaire.task.read` 與 Case Scope。Development 固定個案與角色 Gate 仍在 Scope 前執行。超出該 Gate 的請求可能先回 403，通過 Gate 及 Permission 後，Scope 拒絕才回 `404 CASE_NOT_FOUND`。POST Assign 沿用原規則。
- Completion 只按已固定 DTO 顯示基本統計。有效輪次與 Workflow 自動轉態另行驗收。

## 共同環境就緒條件

1. 07 提供共同 HTTPS Origin、啟動步驟、整合 SHA 及登入入口。瀏覽器登入後在相同 Origin 查詢，保留醫療 Cookie／CSRF 設定。
2. 16 提供隔離 MySQL、已驗證的 Schema／Migration 清單及虛構資料。記錄資料集名稱與版本即可，憑證走團隊既有安全管道。
3. 以虛構資料準備 A 院所有 Case 和 Task、A 院所無 Task 的 Case、B 院所有另一 Case，以及可驗證空列表的院所或資料狀態。準備 A 院所的 `CASE_MANAGER`、`MEDICAL_STAFF`，各至少可測正常查閱，另準備缺少 Task 讀取權限的身分或資料配置。至少放入一個待填與一個已提交的 Task 供核對。
4. 11 協助核對 Case API、同院／跨院範圍與拒絕結果。共同環境未就緒時，將實際 HTTP／MySQL 項目標成 BLOCKED，另記離線測試結果。

## 共同驗收順序

| 步驟 | 應看到的結果 |
| --- | --- |
| 未登入直接請求 Case、Task／Completion GET | API 回 401。頁面引導登入，不顯示前一位使用者資料。 |
| 兩個醫療角色分別登入，開啟 Case 列表及詳細 | 同院 Case 為 200，欄位與 CaseDto 一致。請在 Network 確認由 API 取得資料。 |
| 分頁和空資料 | 純陣列可顯示。空結果顯示空狀態，無須依賴展示資料的總筆數。 |
| 改用另一院所的 CaseId | 列表排除外院個案，Case 詳細為 404。Task／Completion 也必須拒絕，並以 16 固定的拒絕狀態與錯誤格式為準。 |
| 讀取同院有／無 Task 的 Case | 有權時回 200。核對 Task 狀態與完成數，空資料依固定契約呈現。 |
| 同院 Case 可讀但沒有 Task Permission | Case 仍可讀，Task／Completion GET 應拒絕，頁面能顯示權限提示。 |
| JWT 過期後再次查詢 | API 回 401，重新登入後才可繼續。 |

每項記錄 SHA、角色、虛構 Case 代號、HTTP 狀態、預期與實際結果。若失敗，記下失敗的路由和可公開的錯誤碼，避免收集登入 Cookie 或 JWT。

## 11/08 隔離驗證結果

| 驗證 | 結果 | 範圍 |
| --- | --- | --- |
| Case／Guardian／Email Harness | 218 項通過，含 71 項讀題及新增 9 項醫療 Case GET | 已簽章 JWT、SQLite 與 HTTP TestServer。新增驗證兩種醫療角色、空列表、跨院隔離及匿名／過期拒絕。 |
| Parent V5.3 Harness | 249 項通過 | SQLite Consent／Guardian、已簽章 JWT 與 Fake Gateway 契約。 |
| 家長 Email Harness | 28 項寄信元件及 32 項 OTP 核心通過 | 測試寄件元件與 OTP，未連 SMTP。 |
| 前端 Node 測試 | 72 項通過 | 家長／教師 Client 與展示流程自動測試。 |

共同 HTTPS Cookie 登入、Task／Completion GET 授權及隔離 MySQL 驗收仍待共同環境。

## 11 原分工逐項交接

| 10/20 工作項 | 可交付成果 | 仍需整合或決策 |
| --- | --- | --- |
| 11-01 Case／Guardian | Case 契約、DTO、Scope 與隔離測試 | 共同 Host 的 Cookie JWT、MySQL 與最終醫療 Scope |
| 11-02 Email OTP | 寄信測試、Email／JWT 隔離驗證 | 核准測試帳號、相容 Schema、正式登入驗收 |
| 11-03～05 同意先行、Consent、教師參與 | 後端 gate、同意紀錄及三態教師參與，隔離驗證不同意教師仍可家長自填 | 院方核定本文／範圍、撤回／再次同意、唯一性及歷史規則 |
| 11-06 可信身分與資格 | Guardian 範圍、作者遮蔽、EF metadata Reader、共用 Evidence 契約 | Stamp、持久世代、共同鎖序及真交易競態 |
| 11-07～08 填答與關係 | HTTP 入口、Client、關係選擇、隔離草稿／提交／回執 | 正式 Bridge、MySQL 儲存／重啟、共用資格重驗 |
| 11-09 行動版 | 既有 390×844／768×1024 隔離驗收紀錄，前端自動測試 | 共同版本接上真流程後重跑 |
| 11-10 教師模組 | Grant／Session 交接及期限／重開候選案例 | 正式期限、撤回／重開政策與正式授權 |

家長隔離測試使用合成身分與資料。模型已有聯集候選，正式家長 Gateway 仍待整合，Case 舊資料缺漏與 Consent 重新同意規則仍待決議。此次準備不建立 Migration 或調整 Snapshot。

## 11/10 行動版驗收與教師模組交接

驗收基準為 `9791089`。使用本機家長隔離環境、SQLite Consent／Guardian 與測試 Gateway，使用虛構資料。

| 項目 | 實際結果 |
| --- | --- |
| 手機 390×844 | 勾選測試同意書並選「不同意教師參與」，仍能開啟家長問卷。選「母親」及一個答案後儲存草稿，工作台顯示填寫中。返回手機尺寸時可從「我的問卷」查回已提交的同一份回執。 |
| 平板 768×1024 | 同意書畫面可載入。用平板尺寸續填手機所存草稿，讀回姓名、日期、填表關係及答案；提交後顯示已提交與回執編號。 |
| 版面 | 兩個尺寸的文件寬度皆未超過視窗。已量測兩種尺寸的填答對話框及手機回執對話框，均在視窗邊界內。測完已還原視窗設定。 |
| 教師模組 | 重跑 `TeacherDraftClient.test.cjs` 與 `SharedFrontendDemo.test.cjs`，合計 19 項通過，涵蓋草稿接續、版本衝突、撤銷後拒絕寫入、完成狀態及教師任務範圍。 |

**交接範圍**　11 維護教師 Grant／Session 的業務入口與介面，16 維護答題驗證及共用提交交易。現有 Grant 無期限；Session 八小時是會話期限。正式授權、Grant 期限與重開、舊 Session 失效及 Consent 撤回規則沿用 [教師最小契約及候選驗收](v53-11-integration-model-teacher.md#教師最小契約本期保護既有成果) 等待政策確認。

**後續驗收**　真 Gateway 及相容 Schema 就緒後，以核准測試身分及虛構個案在手機、平板各自從同意到提交重跑，確認草稿、填表關係與回執由伺服器查回，再核對失敗時的畫面提示。本次跨尺寸操作共用同一瀏覽器的隔離工作階段，教師測試屬前端與展示契約驗證。

## G5 前確認

- 共同醫療版 `codex/v53-medical-minimum-1109`／`b537c77` 已接入兩支唯讀 Case GET，與 `a0a5ed9` 的角色範圍一致。已重跑 G4-B **94 項通過**，使用實際 Program、TestServer 及合成 ADO。兩種核定角色為 `CASE_MANAGER`、`MEDICAL_STAFF`。有效 `ADMIN`、`PARENT`、`TEACHER` 對 Case GET 回 403。
- 共同 HTTPS Host 的網址、啟動方式與固定 SHA 請 07 提供。相容 Schema 及隔離 MySQL 的虛構帳號與個案請 16 提供。取得後依本文件的共同驗收順序實測；紀錄 Case 與 Task／Completion 各自的預期角色及狀態。
- 家長 `--gateway-closed-check` 用 TestServer 驗證已綁定且同意的測試家長可讀題，四個 Draft／Submit／Receipt 操作在預設 Gateway 都回 `503 PARENT_GATEWAY_UNAVAILABLE`，SQLite 中的任務狀態、草稿與答案資料保持原狀。正式持久化仍以真 Bridge 與相容 MySQL 的驗收為準。
