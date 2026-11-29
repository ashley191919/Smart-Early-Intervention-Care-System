# 家長安全與行動版隔離驗收：順序九

日期：2026-11-29。分支 `codex/integration-parent-model-union`，HEAD `29708e13b11f90f2b7e556086737f020c1593ff6`。

**結果：可獨立進行的安全與行動版隔離驗收完成；正式整合驗收仍待共同環境。** 本批與順序二至八均未 Commit／Push；測的是目前未提交的工作目錄，不能將 HEAD 視為已包含本批成果。

## 本批修改

| 檔案 | 內容 |
| --- | --- |
| `tests/ParentV53/ParentSecurityAcceptanceChecks.cs` | 新增 73 項 HTTP／副作用檢查，補足資格失效與跨個案的讀寫拒絕矩陣 |
| `tests/ParentV53/Program.cs` | 標準隔離測試呼叫新增矩陣；不在 serve 或預設 Gateway 關閉檢查模式執行 |
| `tests/ParentDraftBrowserCheck.cjs` | 增加 `--journey --viewport=...`，三種尺寸分別從同意跑到歷史回執，保存逐項 JSON 證據與截圖 |
| `EarlyInterventionCare.Api/wwwroot/css/parent-questionnaire-account.css` | 測出關閉 × 觸控區不足，增加家長端最小 44×44 點擊範圍 |
| `EarlyInterventionCare.Api/wwwroot/parent-workspace.html` | 更新該 CSS 快取版本 |
| 本文件及 `docs/parent-safety-mobile-results-20261129.json` | 驗收矩陣、可重跑步驟、逐項結果及待完成邊界 |

未修改產品 Controller／Service／Entity／Configuration／DbContext／Program.cs／Migration／Snapshot，也未註冊或啟用正式 Gateway。

## 當次測試摘要

| 項目 | 本次結果 | 實作／儲存範圍 |
| --- | --- | --- |
| API Release Build | PASS，0 警告、0 錯誤 | 目前產品來源可編譯 |
| ParentV53 Harness | 406 PASS | SQLite Guardian／Consent、JWT HTTP、Fake 答案 Gateway；含新增 73 項 |
| Case／Guardian／Email | 265 PASS | 含 76 項 Definition 整合；測試 Email sender，不是實際寄信 |
| 預設 Gateway 關閉檢查 | 256 PASS | 內含 6 項 HTTP 檢查：合法讀題可用，但正式寫入仍拒絕且無答案副作用 |
| Node 前端 | 99 PASS，0 FAIL | Account 22、V53 Clients 46、UI handler 11、OTP Client 10、共用展示回歸 10 |
| 桌機完整流程 1440×900 | 61 PASS | 單獨全新 fixture、實際 Chrome／HTTP |
| 手機完整流程 390×844 | 67 PASS | 同上，另驗證窄螢幕選單開啟與自動關閉 |
| 平板完整流程 768×1024 | 67 PASS | 同上，另驗證窄螢幕選單開啟與自動關閉 |
| 提交回應中斷／原請求重送 | 43 PASS | 重新執行順序八瀏覽器情境，含三尺寸邊界量測 |

各 Harness 的斷言有重疊，不將這些數字相加宣稱唯一案例總數。結構化完整證據在同目錄 `parent-safety-mobile-results-20261129.json`，內含每個瀏覽器檢查的 PASS 標籤。

## 安全覆蓋矩陣

| 情境 | 當次驗證及結果 | 真實核心待驗 |
| --- | --- | --- |
| 未登入／錯誤 JWT | 既有簽章 JWT／Definition HTTP 及登入 Client 回歸通過 | 共同 HTTPS／核准 Email OTP |
| 未同意先讀資料 | HTTP 403；Chrome 確認同意前未發受保護資料請求 | 核定同意本文與共同 Host |
| 不同意教師參與 | 選 DECLINED 後仍完整家長填答；server context 可查回該選項 | 正式 Consent Scope／Schema |
| 同院未綁定孩子、跨院孩子 | 新增矩陣對清單、讀題、草稿 GET／PUT、Submit、Receipt 全部 404 | 共同 MySQL Scope |
| 撤綁／已有撤銷時間 | 上述六類 API 全部 404；不建立答案／回執、不消耗提交 Key | 撤綁與 Submit 並行、ABA |
| Consent 已撤銷 | 六類 API 全部 403；保存及提交均不得到達 Fake 寫入 | 交易內 T1／T2 與真 writer |
| 帳號停用 | 六類 API 全部 401 | 全域撤銷及共同 Host |
| 任務取消 | 五類 Task API 404；合法清單排除此任務 | 正式 Task writer 的共同鎖序 |
| 作者不同／未知／教師 Grant | 原有 EF Reader、預檢遮蔽及四方法負向測試通過 | 真 Gateway 交易再驗 |
| 錯誤回應隱私 | 新增矩陣檢查不含答案、填表人或兒童身分資料 | 共同完整 HTTP pipeline |
| Revision 衝突 | HTTP／Client 拒絕；三尺寸保留輸入，明確重新載入後才可保存 | MySQL 雙視窗競態 |
| 503／保存結果不明 | 三尺寸保留畫面內容、鎖住重寫、無本機成功 fallback | 真實儲存服務故障 |
| 提交中斷及重複點擊 | 正式回應到達前中斷；手動重送原 Key／原 body，回原收據 | 共用 canonical Hash／唯一鍵／交易 |
| 已提交及歷史回執 | server Task 顯示 SUBMITTED；查原 ResponseId，不再 POST | 重啟後持久化及醫療端可見 |
| 預設拒絕 | 正式 Gateway 維持 503，沒有新增 Draft／Response 或完成狀態 | 尚未解除、不得提前啟用 |

所有資料變更、撤銷與復原僅發生在 disposable SQLite。測試中的復原列不是產品重新同意／重綁政策。

## 三尺寸完整流程

每種尺寸均從全新 fixture 執行：

1. 以 fixture 發出的可信簽章 JWT 進入。這一步跳過實際收 Email OTP 與綁定邀請操作，孩子已事先合成綁定。
2. 未勾資料使用同意前不能確認進入；不先要求受保護的孩子／問卷資料。
3. 選擇不同意教師參與，保存後核對伺服器 Consent 選項。
4. 手機／平板透過右上選單進入我的問卷，選單選取後關閉。
5. 題目數與 API 固定版本一致；關係預設不選，五個選項保留，實際選「祖父母」。
6. 姓名／關係先保存成未完成草稿；重新整理整頁，再開啟可讀回。
7. 補日期及答案，測離開提醒；保留編輯後輸入仍在。
8. 注入 409，再明確重新載入；重新填答後取得下一版 Revision。
9. 注入一次 503，保留輸入、不誤判保存成功；明確重新載入後恢復。
10. 提交中鎖住輸入及按鈕，重複點擊不產生第二筆 POST。
11. 合法回執及 server SUBMITTED 顯示後，再由歷史入口查同一回執。

量測內容：精確 CSS viewport、文件／對話框無橫向溢出、對話框邊界、關鍵按鈕捲動後可操作、至少 44×44 點擊區、表單欄位有標籤、主要輸入文字不低於 14px、離開提醒預設焦點在「繼續編輯」。

首輪手機測出關閉 × 小於 44×44，修正後三尺寸全部通過。沒有縮小字體、刪除題目或更動主要版面。

實際測試問卷為一題合成固定版本；已核對所有 API 題目均呈現，但未代表院方每份長量表內容及所有題型都已驗收。

## 證據位置

| 範圍 | 暫存目錄 |
| --- | --- |
| 桌機完整流程 | `C:/Users/ashle/AppData/Local/Temp/earlycare-step7-browser-gnvbz7/` |
| 手機完整流程 | `C:/Users/ashle/AppData/Local/Temp/earlycare-step7-browser-66DT9e/` |
| 平板完整流程 | `C:/Users/ashle/AppData/Local/Temp/earlycare-step7-browser-oFvnLo/` |
| 提交中斷回歸 | `C:/Users/ashle/AppData/Local/Temp/earlycare-step7-browser-N6fbWH/` |

各目錄有 `result.json` 及階段 PNG；JSON 已彙整保存於 Repository 的驗收結果檔，截圖／Chrome profile 不加入 Git。已檢視同意、離開提醒、草稿及回執截圖。

## 重跑

於家長 worktree 的專案根目錄：

```powershell
node --test tests/ParentAccountClient.test.cjs tests/ParentV53Clients.test.cjs tests/ParentDraftUi.test.cjs tests/ParentOtpClient.test.cjs tests/SharedFrontendDemo.test.cjs
dotnet run --project tests/ParentV53/ParentV53Harness.csproj --no-launch-profile -p:BaseOutputPath=C:/Users/ashle/AppData/Local/Temp/earlycare-step9-v53/
dotnet run --project tests/ParentV53/ParentV53Harness.csproj --no-launch-profile -p:BaseOutputPath=C:/Users/ashle/AppData/Local/Temp/earlycare-step9-v53/ -- --gateway-closed-check
dotnet run --project tests/CaseGuardianHarness.csproj --no-launch-profile -p:BaseOutputPath=C:/Users/ashle/AppData/Local/Temp/earlycare-step9-case/
```

每一種瀏覽器模式需新啟動一次 fixture（前一模式結束後先停止）：

```powershell
dotnet run --project tests/ParentV53/ParentV53Harness.csproj --no-launch-profile -p:BaseOutputPath=C:/Users/ashle/AppData/Local/Temp/earlycare-step9-v53/ -- --serve
```

另一終端一次選一個執行：

```powershell
node tests/ParentDraftBrowserCheck.cjs --journey --viewport=1440x900
node tests/ParentDraftBrowserCheck.cjs --journey --viewport=390x844
node tests/ParentDraftBrowserCheck.cjs --journey --viewport=768x1024
node tests/ParentDraftBrowserCheck.cjs --submit
```

Chrome 使用獨立 TEMP profile；`--viewport` 僅接受上列三種尺寸。測試完成後 Chrome／fixture 已停止，使用者原本 5179 前端仍運行；沒有改動既有瀏覽器 viewport 或設定檔。

## 尚待正式整合，不標記完成

- 真 Gateway／Bridge、持久資格世代、Stamp、writer 鎖協定與同交易重驗。
- 共用 Schema／隔離 MySQL；答案、關係及回執在 API／Gateway 重啟後仍可查回。
- 真 MySQL 的撤綁／重新綁定 ABA、Consent 失效並行提交及交易回滾。
- 院方核定同意本文／Scope，以及核准測試帳號實際 Email 收碼與邀請綁定。
- 醫療端以正式 Permission／Scope 查到完成狀態。
- 實體手機／平板、Safari、虛擬鍵盤與實際長量表的操作驗收；本輪是 Chrome 尺寸模擬。

本輪沒有連線 MySQL、SMTP、正式醫院系統、執行 Migration、部署、Fetch／Merge 或 Commit／Push。
