# 家長任務清單與固定版本讀題：順序五

日期：2026-11-29。工作分支 `codex/integration-parent-model-union`，HEAD `29708e13b11f90f2b7e556086737f020c1593ff6`；本批及順序二至四變更均仍在本機，未 Commit／Push。

## 本批成果

- 沿用 `GET /api/parent/cases/{caseId}/tasks` 與 `GET /api/parent/tasks/{taskId}/questionnaire`，不新增另一套讀題 Service。
- Task 清單從目前選擇的孩子載入，Client 驗證 caseId、taskId、問卷與版本 UUID、PARENT 角色、輪次、狀態、必填旗標及重複任務；異常回應顯示錯誤，不當成空清單。
- Definition 由 Task 決定固定版本，前端不傳作者／院所／問卷版本覆寫參數。加強非空 ID、標題、題文、選項、重複 questionId／option value 檢查。
- ReadableCases 需同時滿足有效綁定且 RevokedAtUtc 為 NULL，拒絕 ACTIVE 但已留撤銷時間的矛盾舊資料。
- ParentConsentFilter 在家長 Task 清單與 Definition 成功讀取後、結果序列化前，再查可信身分、可讀範圍及有效同意。Definition 同時比對當下 Task 的問卷／版本關聯。
- 保留原本 JWT、Email 驗證、Guardian 範圍、同意前置、RETIRED 原指派版本可讀、教師／取消任務遮蔽，以及答案／計分欄位最小揭露規則。

讀取後重查可攔截查詢期間已提交的撤綁／撤回；它不是原子快照或 MySQL 並行安全證明，也沒有取代共用 Draft／Submit 的交易資格重驗、資格世代、Stamp 或 writer 鎖協定。

## 修改來源

產品來源：

- `EarlyInterventionCare.Api/Services/Cases/CaseAccessService.cs`
- `EarlyInterventionCare.Api/ParentModule/ParentModuleRegistration.cs`
- `EarlyInterventionCare.Api/wwwroot/js/parent-account-client.js`
- `EarlyInterventionCare.Api/wwwroot/js/parent-account-workspace.js`

測試來源：

- `tests/ParentAccountClient.test.cjs`
- `tests/ParentDefinitionIntegrationChecks.cs`
- `tests/ParentV53/ParentReadAccessChecks.cs`
- `tests/ParentV53/ConsentPreparationChecks.cs`（呼叫新增讀取案例）

本批沒有 Entity／Configuration／Schema／Migration／Snapshot／Program.cs 差異。

## 本次驗證

| 項目 | 結果 | 範圍及限制 |
| --- | --- | --- |
| API Release Build | PASS，0 警告、0 錯誤 | 離線建置 |
| ParentV53 Harness | 285 PASS | SQLite Consent／Guardian、簽章 JWT HTTP、Fake 答案 Gateway；包含讀取中撤回同意、撤綁、取消 Task 的 filter 測試 |
| CaseGuardian Harness | 265 PASS | 包含 76 項 Definition 整合檢查；原指派版本、教師／外人／取消任務拒絕、未驗證／失效身分、敏感欄位不外洩、讀題中撤綁 |
| ParentAccountClient＋ParentV53Clients | 53 PASS，0 FAIL | 其中 Account Client 22 項，Consent／Draft／Submit Client 31 項；錯誤不自動重試或轉為本機成功 |
| 瀏覽器操作 | 合成帳號確認同意後，任務清單及題目／選項可載入 | 實際本機 SQLite HTTP；答案為 Fake Gateway，非正式保存 |
| 1440×900 裝置模擬 | 已設定尺寸並切換到「我的問卷」 | 本輪原生 UI 的縮放／座標映射限制，未完成 DOM 寬高及所有按鈕邊界的量測，不宣稱完整尺寸驗收；已還原臨時設定及視窗 |

各 Harness 計數涵蓋不同及部分重疊情境，不能相加當作唯一案例總數。

重跑命令（專案根目錄，輸出放暫存區）：

```powershell
node --test tests/ParentAccountClient.test.cjs tests/ParentV53Clients.test.cjs
dotnet run --project tests/ParentV53/ParentV53Harness.csproj --no-launch-profile -p:BaseOutputPath=C:/Users/ashle/AppData/Local/Temp/earlycare-step5-v53/
dotnet run --project tests/CaseGuardianHarness.csproj --no-launch-profile -p:BaseOutputPath=C:/Users/ashle/AppData/Local/Temp/earlycare-step5-case/
```

瀏覽器專用 fixture 程序已停止，原本 5179 靜態前端未停止或取代。

## 正式整合尚待提供

1. 共同 Host 的固定 SHA、註冊同一組家長讀取服務及全域 Consent filter 的方式；07 的醫療 Scope 不被家長 Scope 覆蓋。
2. 16 提供相容 Schema／Migration、兩名虛構家長、已綁定孩子、同意測試文件、固定版本及任務。
3. 在共同 HTTPS／隔離 MySQL 驗證合法清單／讀題，以及改網址、跨孩子、教師 Task、取消、撤綁、同意失效的實際 HTTP 回應。
4. 以 1440×900、390×844、768×1024 在共同流程重跑操作與邊界量測。

院方正式同意本文尚未收到；本輪合成文件不構成正式核准。正式 Gateway 仍預設拒絕，未接真實答案交易；順序六至八需沿用 16 固定 Bridge／資格契約繼續整合。
