# 家長前端第一階段驗收紀錄

日期：2026-12-01。驗收產品來源：`codex/integration-parent-model-union`／`4246ed17eb81c170f7072db7a3d4016fd2bfb353`。

目的：依共同整合需求，驗證既有家長前端的登入、綁定、同意、單份問卷、草稿、提交、回執與登出；不加功能或美化。此次僅修改測試程式與交接文件，產品前端、API Controller、Program.cs、Entity／DbContext、Migration／Snapshot 均未修改。

## 結論與適用範圍

**固定前端在隔離環境模擬可用；新版共同後端及真 MySQL 流程尚未驗收。**

兩個獨立 fixture 分段驗證，不宣稱已由真實 Email 收信一路完成 MySQL 問卷提交：

- Email／邀請 fixture：實際 Chrome、Email API、簽章 JWT、SQLite 帳號與綁定；寄信使用測試 sender，Consent 事先寫入合成紀錄。沒有真的寄信。
- 填答 fixture：由 fixture 簽發 JWT，孩子預先綁定；實際 Chrome、HTTP 與 SQLite Consent／Task；答案與回執由記憶體 Fake Gateway 保存。一題合成問卷，非院方正式量表驗收。
- 重新整理、登出及重新進入後讀回，是同一 fixture 程序內的結果；不能當成服務重啟後 MySQL 持久化通過。

結構化結果：[本次驗收結果 JSON](parent-frontend-acceptance-results-20261201.json)。產品來源與後續測試文件提交是不同版本；本紀錄首次加入 Git 的提交可用 `git log --diff-filter=A -1 --format=%H -- docs/parent-frontend-acceptance-20261201.md` 取得。

## 逐流程 PASS／FAIL 與畫面

| 流程 | 本次結果 | 實際觀察／畫面證據 | 仍待共同環境 |
| --- | --- | --- | --- |
| Email 格式與取得 OTP | PASS，模擬可用 | 無效 Email 不發 API；合法信箱進 OTP 畫面；重寄先鎖定。Email 附件 01、02 | 核准帳號真實收信、共同來源設定 |
| OTP 驗證登入 | PASS，模擬可用 | 錯誤驗證碼不產生登入；正確測試碼取得後端 JWT，進入未綁定工作台。Email 附件 02、03 | 新版候選登入／OTP DTO、共用 Schema |
| 邀請碼綁定 | PASS，模擬可用 | 無效碼顯示「邀請碼無法使用，請與醫護確認。」並保留輸入；正確碼後重查孩子清單，CaseId 與伺服器一致。Email 附件 04、05 | 真 MySQL 邀請建立、兌換、撤銷及權限 |
| 同意顯示與前置限制 | PASS，模擬可用 | 勾選資料使用前不能進入；同意前不發受保護資料請求；選不同意教師參與仍可家長填答。各尺寸 consent 圖 | 院方本文／Scope、共同 Consent API 與保存 |
| 單份問卷讀取／填表關係 | PASS，模擬可用 | 題目與 API 相符；關係不預選，五選項保留；選祖父母。partial-draft 圖 | 真正指定問卷／版本及授權重驗 |
| 草稿保存／接續 | PASS，模擬可用 | 姓名／關係可先存；真正重新整理新文件後讀回；答案及 Revision 隨保存更新 | 真 Gateway、MySQL 及服務重啟後重讀 |
| 提交／歷史回執 | PASS，模擬可用 | 等合法回執才顯示提交；關閉後歷史查回相同 ResponseId，不重新 POST。receipt、reentered-receipt 圖 | 真 Response／關係保存及醫療端狀態 |
| 提交結果不明／手動重送 | PASS，模擬可用 | 中斷第一次回應後不顯示成功；手動重送原 body／Key，取得原回執；清單刷新失敗不抹掉已確認回執。submit-pending／submit-receipt 圖 | 共用 HashVersion、唯一鍵與真交易 |
| 登出／重新登入 | PASS，模擬可用 | 清除本分頁 token；登出後工作台無孩子／任務；再次取得測試 OTP 後恢復已綁定孩子。Email 附件 06～09 | 共同 HTTPS、真寄信；不宣稱 JWT 全域撤銷 |
| 401／403 錯誤畫面 | PASS，模擬可用 | 注入拒絕回應後關閉表單、清空孩子與任務、顯示恢復入口；401 清 token。access-401／403 圖 | 新版 HTTP pipeline 及真授權來源 |
| 409／503 草稿錯誤 | PASS，模擬可用 | 409 保留輸入並要求明確重讀；503 不假成功、不自動重送。revision-conflict／unavailable 圖 | MySQL 併發與故障 |
| 真實 SMTP／共同 HTTPS／MySQL 一路閉環 | BLOCKED，未驗收 | 16 的新版候選尚未提供本輪可部署固定 SHA／端點及合成資料 | 後端部署與接線後補測，不標 PASS |

最終重跑中未確認到需要修改產品前端的功能缺陷。這不是「所有正式流程已完成」，也不是涵蓋所有長問卷／所有裝置的保證。

## 本次測試結果

| 測試 | 結果 |
| --- | --- |
| Email／綁定／登出重新收碼 Chrome | 12 PASS，1440×900；含實際等待測試 sender 的 60 秒重寄限制 |
| 同意→問卷→草稿→提交→回執→登出重入，1440×900 | 73 PASS |
| 同上，390×844 | 81 PASS |
| 同上，768×1024 | 81 PASS |
| 提交回應中斷／原 Key 重送／狀態刷新錯誤 | 43 PASS |
| 401／403 注入後前端清除與提示 | 7 PASS |
| ParentV53 隔離測試 | 406 PASS |
| 預設 Gateway 關閉 | 256 PASS，含 6 項 HTTP 檢查；正式寫入仍拒絕 |
| Case／Guardian／Email | 359 PASS；同次 Definition 76 PASS |
| Email sender／OTP 核心 | 28／32 PASS；無 SMTP 連線 |
| Node 家長前端回歸 | 99 PASS、0 FAIL |
| 兩個瀏覽器 fixture Release Build | 0 警告、0 錯誤 |

各測試有重疊，不累加為唯一案例數。尺寸檢查包含 document／dialog 無橫向溢出、對話框邊界及關鍵按鈕可達。使用獨立 headless Chrome TEMP profile，沒有更動使用者現有瀏覽器的 viewport／登入狀態。

## 初次失敗與修正紀錄

| 初次測試問題 | 原因與處理 | 最終狀態 |
| --- | --- | --- |
| Email 格式提示等待逾時／綁定欄位尚未存在 | 瀏覽器腳本在 deferred 初始化完成前操作；等待完整載入與工作台初始化，並等對話框建立 | 重跑 PASS，未改產品前端 |
| 登出返回登入頁逾時 | ParentV53 測試 Host 只提供靜態檔，未提供根目錄 default document；正式 Host 原已有 UseDefaultFiles | 僅在測試 serve 模式補根目錄，重跑三尺寸 PASS |
| 提交後重整、點任務時偶發逾時 | 原等待條件可能讀到重新整理前的舊 DOM | 加入新文件識別與完成載入條件，重跑 PASS |

初次失敗截圖／JSON 保留於附件的 initial-* 資料夾，不當成產品功能 FAIL，也沒有以忽略斷言的方式改成 PASS。

## 修改範圍

- `tests/CaseGuardianHarness.cs`：僅 `--serve-email-browser-fixture --parent-login-acceptance` 時加入一名未綁定合成孩子與 test-only 邀請查詢。
- `tests/ParentV53/Program.cs`：僅 fixture `--serve` 時提供根目錄登入頁。
- `tests/ParentLoginBrowserCheck.cjs`：Email／邀請／登出／再登入 Chrome 測試與截圖。
- `tests/ParentDraftBrowserCheck.cjs`：新增三尺寸登出重入、401／403、可靠重整等待與逾時診斷。
- 本紀錄、結果 JSON 及交付 Manifest／入口。

沒有新增或修改任何產品 API、共用 DI、資料模型、Migration；沒有使用真實病患、SMTP 憑證或共同資料庫。

## 重跑方式

在專案根目錄操作。兩個測試 Host 可分開執行；不停止任何不明的現有程序。`BaseOutputPath` 指向本機 TEMP。

Email fixture：

```powershell
dotnet run --project tests/CaseGuardianHarness.csproj --no-launch-profile -c Release -p:BaseOutputPath=C:/Users/ashle/AppData/Local/Temp/earlycare-parent-acceptance-20261201/ -- --serve-email-browser-fixture --parent-login-acceptance
# 另一終端；會等候測試寄信元件的重寄冷卻時間
node tests/ParentLoginBrowserCheck.cjs
```

填答 fixture：

```powershell
dotnet run --project tests/ParentV53/ParentV53Harness.csproj --no-launch-profile -c Release -p:BaseOutputPath=C:/Users/ashle/AppData/Local/Temp/earlycare-parent-acceptance-20261201/ -- --serve
# 每種模式前，先在原終端停止並重新啟動這個 fixture，避免沿用已提交資料
node tests/ParentDraftBrowserCheck.cjs --journey --viewport=1440x900
node tests/ParentDraftBrowserCheck.cjs --journey --viewport=390x844
node tests/ParentDraftBrowserCheck.cjs --journey --viewport=768x1024
node tests/ParentDraftBrowserCheck.cjs --submit
node tests/ParentDraftBrowserCheck.cjs --access-errors
```

fixture 只用 loopback 與測試帳號；`/fixture-email-code`、`/fixture-binding-invitation` 等端點只存在測試執行檔，不能加入正式網站。驗收後已停止本次啟動的 fixture；不修改原本 5179 前端或其他組員服務。

## 截圖附件與下一步

本機附件：`C:/Users/ashle/Desktop/輔仁大學/早療專題/驗收證據/20261201-parent-frontend-4246ed1.zip`。內含六個最終 PASS 模式的逐項 result.json、截圖，以及兩次初期等待問題的失敗證據；不含 Chrome profile、JWT、寄信密碼或資料庫檔。

ZIP 大小及 SHA-256 見結果 JSON。附件在 repository 外，需另外提供給組員；GitHub 文件不代表組員已取得圖片。

請 16 提供：新版家長候選完整 SHA、OTP／綁定／Consent／Definition／Draft／Submit／Receipt 的固定 Request／Response／錯誤碼、啟動方式及可用合成資料。取得後先比對契約，再在共同 HTTPS／MySQL 重跑相同流程，確認服務重啟後答案、關係與回執仍可重讀。院方正式同意本文／Scope 尚未提供的部分繼續待確認。
