# 家長草稿保存與接續：順序七準備成果

日期：2026-11-29。分支 `codex/integration-parent-model-union`，HEAD `29708e13b11f90f2b7e556086737f020c1593ff6`。本批及先前修改均未 Commit／Push。

## 完成內容

- 草稿讀取檢查 Task／版本、完整 nullable 欄位、Revision、答案結構、重複題號、填表關係及保存時間；異常資料不當作空白草稿。
- 保存回應比對原送出的答案、填表人、日期、關係、補充觀察與新 Revision，並要求有效保存時間。允許後端正常去除前後空白、調整答案排列。
- 保存中的重複點擊只發一筆 PUT；送出前保留獨立答案快照，避免呼叫方修改物件後影響結果判定。
- 斷線、5xx 或無法驗證保存回應時，不顯示保存成功；保留目前畫面輸入，鎖住保存／提交，要求明確重新載入。
- 409 衝突保留原輸入，不自動覆寫或重送。重新載入有未保存內容時，須再次確認；確認後又編輯，先前的放棄確認會失效。
- 編輯時顯示「尚有變更未儲存」，成功保存才更新時間及清除舊錯誤；沿用既有離開提醒及保存中禁止關閉行為。
- 過期的讀題回應不得替換新任務的 Definition；舊操作結束後也不能解除新操作的 busy 狀態。
- 更新前端腳本版本參數，避免沿用舊快取。沒有新增或使用 localStorage 草稿保存。

正式 Gateway、資格交易、院方同意本文、Schema 均未在本批啟用；本批沒有後端 API、Entity、Configuration 或 Migration 差異。

## 修改來源

產品：

- `EarlyInterventionCare.Api/wwwroot/js/parent-questionnaire-client.js`
- `EarlyInterventionCare.Api/wwwroot/js/parent-questionnaire-ui.js`
- `EarlyInterventionCare.Api/wwwroot/parent-workspace.html`（兩支腳本快取版本）

測試：

- `tests/ParentV53Clients.test.cjs`：補完整 Draft DTO fixture，新增保存與接續契約測試。
- `tests/ParentDraftUi.test.cjs`：實際 UI handler＋最小 DOM double；檢查狀態、保留輸入、明確重新載入與過期回應。
- `tests/ParentDraftBrowserCheck.cjs`：明確執行才啟動獨立 Chrome TEMP profile；透過本機 fixture HTTP 與實際 DOM 操作驗證，不使用使用者的瀏覽器設定檔。

## 本次驗證

| 項目 | 結果 | 說明 |
| --- | --- | --- |
| ParentAccountClient | 22 PASS | 任務清單／讀題／登入變更與錯誤處理 |
| ParentV53Clients | 38 PASS | Consent 與 Draft／Submit Client 契約；本批新增 7 項草稿案例 |
| ParentDraftUi | 7 PASS | DOM double，非真瀏覽器尺寸驗收 |
| ParentOtpClient | 10 PASS | 登入 Client 回歸 |
| 上述 Node 測試合計 | 77 PASS，0 FAIL | 無 localStorage fallback |
| ParentV53 Harness | 333 PASS | SQLite Consent／Guardian、簽章 JWT HTTP、Fake 答案 Gateway；後端回歸 |
| 實際 Chrome＋本機 HTTP | 30 PASS | 保存、整頁重新整理後接續、離開提示、409、503、明確重新載入，以及三種尺寸 |

Chrome 測試保存後重新整理頁面，再重新開啟問卷，確認姓名、MOTHER 關係與原答案由 API 讀回。之後用瀏覽器 request interception 合成 409 與 503，驗證畫面保留輸入及不重送。這些合成錯誤不代表 MySQL 故障或競態已測試。

尺寸：1440×900、390×844、768×1024 CSS px。測量 innerWidth／innerHeight、文件及對話框橫向溢出、對話框邊界，以及保存／重新載入／返回按鈕捲動後的可及性，均通過；三張截圖亦已人工檢視。

最近一輪截圖位於暫存目錄：

`C:/Users/ashle/AppData/Local/Temp/earlycare-step7-browser-Syg3S8/`

截圖／Chrome profile 不加入 Git。臨時 Chrome 及 fixture 程序已停止；使用者原本 5179 前端保留。

## 重跑方式

於專案根目錄：

```powershell
node --test tests/ParentAccountClient.test.cjs tests/ParentV53Clients.test.cjs tests/ParentDraftUi.test.cjs tests/ParentOtpClient.test.cjs
dotnet run --project tests/ParentV53/ParentV53Harness.csproj --no-launch-profile -p:BaseOutputPath=C:/Users/ashle/AppData/Local/Temp/earlycare-step7-v53/
```

需要實際瀏覽器驗證時，另開終端啟動 disposable fixture：

```powershell
dotnet run --project tests/ParentV53/ParentV53Harness.csproj --no-launch-profile -p:BaseOutputPath=C:/Users/ashle/AppData/Local/Temp/earlycare-step7-v53/ -- --serve
```

再執行：

```powershell
node tests/ParentDraftBrowserCheck.cjs
```

預設使用已安裝的 `C:/Program Files/Google/Chrome/Application/chrome.exe`，必要時以 `EARLYCARE_TEST_CHROME` 指定既有 Chrome 執行檔。只連線 `http://127.0.0.1:5185` 的合成 fixture。固定填表日期依 fixture 時鐘使用 2026-10-22，不是正式業務日期設定。

## 尚待完成

1. 16 提供真正可接線的 Gateway／Bridge、資格世代、Stamp 與鎖協定；保持順序六的拒絕保護，不能直接以 Fake 取代正式服務。
2. 共同 Schema／隔離 MySQL 就緒後，以相同 DTO／錯誤契約驗證保存；確保正式 Draft 回傳 UTC 時間及完整 nullable 欄位。
3. 停止並重啟 API／Gateway 程序後，再以同一核准帳號讀回答案、填表關係與 Revision。**本批 Fake 答案存在記憶體，不具此項持久化保證。**
4. 真資料庫的雙視窗 Revision 衝突、撤綁／Consent 失效競態仍需共同環境驗證。

目前狀態：「草稿 Client／UI、隔離契約與三尺寸瀏覽器驗證完成；正式持久化與交易安全待整合」。
