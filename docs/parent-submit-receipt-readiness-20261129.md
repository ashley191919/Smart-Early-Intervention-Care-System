# 家長提交與回執：順序八隔離整合成果

日期：2026-11-29。分支 `codex/integration-parent-model-union`，HEAD `29708e13b11f90f2b7e556086737f020c1593ff6`。本批及先前變更均仍在本機，未 Commit／Push。

## 已完成

- 提交前驗證填表人姓名、合法日期、關係、答案結構、固定版本與非空 UUID Key；題目必填由既有表單及後端驗證，不新增第二套問卷交易引擎。
- 保存／提交中防止重複請求；回執查詢也與同一任務的操作序列化。
- 第一次提交將 Key 與完整序列化 body 保存在該 Client 的記憶體狀態。結果不明時不自動重送或換 Key；手動重試使用原 body（含原 ExpectedRevision）及原 Key。
- 本機重試內容比對排除 ExpectedRevision，讓中途重新讀草稿後仍能重送原請求；送出的 body 不會被新的草稿 Revision 偷換。這不是 16 canonical Hash 的替代實作。
- 結果不明時鎖住輸入、保存及重新載入草稿，按鈕明確標示「重試原提交」，另可查詢提交結果。
- 合法回執必須含正確 Task／版本、非空 ResponseId、SUBMITTED、UTC 時間與 boolean Replayed。未知、不完整、錯誤版本或錯誤日期不視為提交成功。
- 通過授權後的 `404 RESPONSE_NOT_FOUND` 只表示尚未查到回執，保留目前輸入與原提交意圖；401／403／TASK_NOT_FOUND 仍走資格失效清理，不放寬存取。
- 收到合法回執才顯示完成，完成數量重新查詢伺服器 Task。清單刷新失敗時仍保留已確認回執，提供獨立「重新載入完成狀態」，不再次 Submit。
- 已授權的歷史回執透過 GET 查詢；成功重送判定與歷史查詢保持分開。

提交驗證明確回 400 時可修正後建立新意圖；明確 `DRAFT_CONFLICT` 則需使用者重新讀取草稿後才能建立新意圖。其他未知／不支援 HashVersion、Idempotency 衝突不得自動更換 Key。所有實際保存、Hash、作者隔離、Response／Task 更新與交易仍由共用核心負責。

## 修改檔案

產品來源：

1. `EarlyInterventionCare.Api/wwwroot/js/parent-questionnaire-client.js`
2. `EarlyInterventionCare.Api/wwwroot/js/parent-questionnaire-ui.js`
3. `EarlyInterventionCare.Api/wwwroot/js/parent-account-workspace.js`：載入／render 回報刷新結果。
4. `EarlyInterventionCare.Api/wwwroot/parent-workspace.html`：更新腳本快取版本，含先前任務清單 Client。

測試來源：

- `tests/ParentV53Clients.test.cjs`：新增 8 項提交／回執契約測試。
- `tests/ParentDraftUi.test.cjs`：新增 4 項提交／回執 UI handler 測試（最小 DOM double）。
- `tests/ParentDraftBrowserCheck.cjs`：新增 `--submit` 真瀏覽器模式，共用同一個 disposable fixture。

本批未修改 Controller、Service、Entity、Configuration、DbContext、Program.cs、Migration 或 Snapshot。

## 本次測試結果

| 測試 | 結果 | 證據範圍 |
| --- | --- | --- |
| Node 家長與共用前端 | 99 PASS，0 FAIL | Account 22、V53 Clients 46、UI 11、OTP 10、共用展示回歸 10 |
| ParentV53 Harness | 333 PASS | SQLite Consent／Guardian、簽章 JWT HTTP、Fake 答案 Gateway 的後端回歸 |
| Chrome 提交模式 | 43 PASS | 真 HTTP／DOM、提交回應中斷、同 Key 原 body 重送、原回執取回、清單刷新失敗恢復、整頁刷新後歷史回執 |
| Chrome 草稿模式 | 30 PASS | 重新確認順序七的保存、接續、409／503 及三尺寸操作未受影響 |

瀏覽器提交模式在後端已完成提交、回應到達瀏覽器前，以 CDP response-stage interception 中斷回應；確認第二次 POST 的 Key 與 body 完全相同，再取得原回執。清單刷新另以一次 503 驗證，重按完成狀態刷新不產生第三次 POST。最後整頁刷新，從伺服器的 SUBMITTED Task 查詢同一 ResponseId 的歷史回執。

這驗證的是 Fake Gateway 的重送契約，不是 MySQL 交易／唯一鍵／斷線競態的證明。

尺寸涵蓋 1440×900、390×844、768×1024 CSS px，分別量測「結果不明」及「已確認回執但清單刷新失敗」畫面：無橫向溢出、對話框在視窗內、主要按鈕可透過捲動操作。截圖已檢視。

提交截圖暫存目錄：`C:/Users/ashle/AppData/Local/Temp/earlycare-step7-browser-w0pyIh/`。

草稿回歸截圖：`C:/Users/ashle/AppData/Local/Temp/earlycare-step7-browser-yD7X5o/`。

獨立 Chrome profile 與 fixture 程序已停止，使用者原本的 5179 前端保留。暫存 profile／截圖不加入 Git。

## 重跑

```powershell
node --test tests/ParentAccountClient.test.cjs tests/ParentV53Clients.test.cjs tests/ParentDraftUi.test.cjs tests/ParentOtpClient.test.cjs tests/SharedFrontendDemo.test.cjs
dotnet run --project tests/ParentV53/ParentV53Harness.csproj --no-launch-profile -p:BaseOutputPath=C:/Users/ashle/AppData/Local/Temp/earlycare-step7-v53/
```

每個瀏覽器模式須從新啟動的 disposable fixture 開始（提交會改變該記憶體 fixture 的 Task 狀態）：

```powershell
dotnet run --project tests/ParentV53/ParentV53Harness.csproj --no-launch-profile -p:BaseOutputPath=C:/Users/ashle/AppData/Local/Temp/earlycare-step7-v53/ -- --serve
```

另一終端執行：

```powershell
node tests/ParentDraftBrowserCheck.cjs --submit
```

草稿回歸請停止前一 fixture，重新啟動後執行 `node tests/ParentDraftBrowserCheck.cjs`。合成帳號及固定測試日期沿用 fixture，不讀真實病患、SMTP 或 MySQL。

## 正式完成仍需

1. 16 提供真 Gateway／Bridge、可信資格世代／Stamp、共同鎖協定及相容 Schema；正式入口繼續預設拒絕。
2. 同一組測試改接真核心，驗證答案、關係、HashVersion、Idempotency、Response／Task 更新為同一交易，服務重啟後仍可查回。
3. 隔離 MySQL 驗證相同 Key 重送、跨作者、並行撤綁／Consent 失效、Revision 衝突與交易回滾。
4. 07／共同醫療端用正式授權的 Task／Completion GET 查到提交後狀態；本輪僅驗證家長端伺服器狀態刷新，不宣稱醫療端已驗收。
5. 本機記憶體的原提交意圖不跨瀏覽器／程序重啟保存；本批未引入 localStorage。整頁重開後先使用已授權回執查詢，不能猜測先前提交結果或自動建新 Key 重送。

目前狀態：「提交與回執 Client／UI、隔離契約及三尺寸瀏覽器驗證完成；正式儲存、交易競態及跨端驗收待整合」。
