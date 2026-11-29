# 家長同意流程技術準備及驗證紀錄

日期為 2026 年 11 月 29 日。本文記錄順序 4 可獨立完成的技術接線、拒絕情境與隔離驗證，修改保留於本機工作目錄。

## 已完成內容

- 保留同意 context 與保存 API，由後端提供文件 ID、標題、版本、本文、Hash、Scope 與同意狀態。可信 actor 由登入身分及資料庫取得。
- Client 增加文件標題／版本、非空 Guid、同意紀錄識別碼及目標重複檢查。資料不完整時拒絕進入受保護流程。
- 同意保存 Client 要求回執中的決定、文件、Scope、有效 UTC 時間及 replayed 欄位符合契約。沒有有效回執時不宣告成功。
- 保存中拒絕重複送出。斷線後保留同一 RequestId 與選項，結果未明時阻擋改選後重送。
- 收到 `409 CONSENT_VERSION_CHANGED` 後停止沿用舊文件送出，提供「重新載入同意書」。新版文件需重新勾選及確認。
- 後端回執統一將 RecordedAtUtc 標為 UTC，使資料從新 DbContext 查回後仍輸出 UTC 回執。
- 使用三種教師參與選項驗證保存與重讀。教師不同意／尚未決定均不阻擋有效同意下的家長填答。

## 主要檔案

| 檔案 | 內容 |
| --- | --- |
| `EarlyInterventionCare.Api/ParentModule/ConsentService.cs` | 保存及有效同意查詢，回執時間 UTC 修正。 |
| `EarlyInterventionCare.Api/wwwroot/js/parent-consent-client.js` | 文件／回執驗證、重複請求與換版處理。 |
| `EarlyInterventionCare.Api/wwwroot/js/parent-entry-consent.js` | 同意視窗、三態教師選項、換版後重新閱讀入口。 |
| `tests/ParentV53/ConsentPreparationChecks.cs` | 同意資料跨 DbContext 重讀、重送、拒絕及文件失效檢查。 |
| `tests/ParentV53/Program.cs` | 測試套件入口及明確隔離的文件換版瀏覽器案例。 |
| `tests/ParentV53Clients.test.cjs` | Client 的 metadata、回執、重複請求與版本變更回歸。 |

## 測試環境及結果

家長 Harness 使用一次性 SQLite、合成帳號／孩子、已簽章 JWT 與 TestServer。Consent 使用真實 EF Service 與資料表；問卷答案仍使用測試 Fake Gateway。測試文件標示「非院方核准本文」，其 APPROVED 狀態只作隔離 fixture 的資格條件。

| 測試 | 結果與範圍 |
| --- | --- |
| 家長 V5.3 Harness | 271 PASS，較前版增加 17 項 Consent 檢查。涵蓋三種教師選項重讀、原回執重送、同意撤銷拒絕、拒絕改選、未生效／未核准／已退役文件拒絕。 |
| 家長 Client 測試 | 58 PASS，較前版增加 5 個測試案例，其中有多組錯誤輸入。涵蓋不完整文件、無效同意識別碼、重複目標、不完整回執、重複送出與換版後重新載入。 |
| 預設 Gateway 拒絕模式 | 194 PASS，含 6 項實際 HTTP Gate 檢查，保持預設拒絕。與完整 Harness 有重複檢查，獨立計數。 |
| 桌面 1440×900 | 同意視窗位於約 x=420–1020、y=181–719，文件寬 1440。未勾選前確認按鈕停用。 |
| 手機 390×844 | 換版錯誤視窗位於約 x=16–374、y=84–760，文件寬 390。「重新載入同意書」與「返回登入」皆在視窗內。 |
| 平板 768×1024 | 重新載入後顯示 test-2 文件，視窗位於約 x=84–684、y=231–793，文件寬 768。 |
| 保存與刷新 | 新版文件選擇資料使用同意及教師不同意後，可進入已綁定虛構孩子的工作台。重新整理後從伺服器 context 取得有效同意，未再次要求勾選。 |

瀏覽器驗證後已還原臨時 viewport 並停止隔離伺服器。未修改正式登入／Consent 開關、Migration 或 Snapshot，未使用 MySQL、SMTP 或真實病患資料。

## 重現指令

在家長工作樹根目錄執行。

```powershell
dotnet run --project tests/ParentV53/ParentV53Harness.csproj --configuration Release --no-launch-profile --no-restore
node --test tests/ParentV53Clients.test.cjs tests/ParentAccountClient.test.cjs tests/ParentOtpClient.test.cjs
```

若需重現瀏覽器的文件更新情境，執行以下隔離模式，再以瀏覽器開啟 `http://127.0.0.1:5185/fixture-login`。

```powershell
dotnet run --project tests/ParentV53/ParentV53Harness.csproj --configuration Release --no-launch-profile -- --serve --consent-version-change
```

此模式在第一次保存前更新 SQLite 測試文件，實際 Consent API 因舊 Hash 回 409。點選重新載入後顯示新的測試本文及版本。驗證結束以 Ctrl+C 停止程序。

## 正式整合尚需確認

1. 院方同意書本文、版本、正式適用範圍及教師參與文字。
2. ACCOUNT／CASE Scope 的採用，以及首次未綁定家長的同意與綁定順序。既有全域 Filter 會保護綁定端點，需對照正式 bootstrap 流程。
3. 同版本撤回後重新同意、歷史保留、文件發布／停用規則。本輪沿用現有拒絕與唯一鍵。
4. Consent／Guardian 持久資格世代、Stamp、共同鎖序及真 Gateway 的交易內重驗。
5. 相容的共同 MySQL Schema，以及正式 Host、登入、文件配置與重啟後查回驗收。

順序 4 的本機技術準備已可供核對，正式環境啟用仍依上述交付及決策辦理。
