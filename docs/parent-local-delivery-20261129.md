# 家長模組本機交付入口

日期：2026-11-29。用途：統一順序一至十目前可獨立完成的來源、彩排方式、測試與整合缺口。

2026-12-01 依共同整合要求完成家長前端重驗，見 [逐流程結果與截圖交接](parent-frontend-acceptance-20261201.md)。產品仍為 `4246ed1`；本次只補測試與文件，模擬可用不代表新版共同 MySQL 已驗收。

聯絡人目錄後續收緊為 CASE_MANAGER 專用，同院 Scope 保留；詳見 [清單權限及拒絕測試](guardian-directory-case-manager-access-20261129.md)。沒有啟用評估分配 Scope 或新增其他角色權限。

第六筆 Migration 的 Runtime 欄位對接已補上：舊個案證號可為 NULL、新案仍必填、Case Revision 明確為 unsigned／default 0，詳見 [欄位與測試交接](case-legacy-national-id-revision-handoff-20261129.md)。這不代表第六筆 Migration 已產生或套用。

後續 UC-02 補強另見 [選用既有主要聯絡人](case-create-existing-primary-contact-20261129.md)：原發布基準為 `ee64bf7`，新增模式以該交接文件首次加入 Git 的固定提交為準；不可將舊 SHA 視為已包含該功能。本輪沒有啟用正式家長 Gateway 或共同 MySQL。

**本批固定於本功能分支，供組員取得並比對；這是整合候選，不是三人共同正式服務。**

前期文件保留各輪當時的「未 Commit／Push」狀態；本批發布狀態以本入口、Manifest 對應的提交與 GitHub 分支為準。

## 版本與完整性

| 項目 | 內容 |
| --- | --- |
| 工作目錄 | `C:/Users/ashle/Desktop/輔仁大學/早療專題/vs 2022/Smart-Early-Intervention-Frontend-Integration` |
| 分支 | `codex/integration-parent-model-union` |
| 基底 HEAD | `29708e13b11f90f2b7e556086737f020c1593ff6` |
| 本批固定版本 | 執行 `git log -1 --format=%H -- docs/parent-local-delivery-manifest-20261129.json` 取得本批 Manifest 的提交 SHA |
| 遠端分支 | https://github.com/ashley191919/Smart-Early-Intervention-Care-System/tree/codex/integration-parent-model-union |
| 檔案清單 | [本機交付 Manifest](parent-local-delivery-manifest-20261129.json) |
| 檢查方式 | `python tests/verify_parent_delivery.py` |

基底 SHA 不含本批補強，請以本批 Manifest 的固定提交進行比對，不使用移動中的分支名稱代替固定 SHA。本次不 Merge 組員版本，也不表示已完成共同 Host／Schema 整合。

Manifest 記錄交付候選的相對路徑、模組群組與 SHA-256；文字採 UTF-8、去 BOM、LF 正規化，避免 CRLF 造成誤判。Manifest 自身不計入雜湊。相對原始基底的任何新增未列入檔案、內容變更、遺失檔案、基底不在目前歷史或分支不符都應重新審查；不能只為讓檢查通過而更新清單。

## 現在可以看什麼

| 入口 | 用途 | 資料／驗證範圍 |
| --- | --- | --- |
| `http://127.0.0.1:5179/parent-workspace.html` | 原專案最新版前端外觀 | 靜態前端；本身不提供家長業務 API，也不能證明正式保存 |
| `http://127.0.0.1:5185/fixture-login` | 可操作的同意→讀題→草稿→提交→回執彩排 | 相同前端來源；測試執行檔提供真 HTTP、SQLite Guardian／Consent／Task、Fake 答案 Gateway |
| 標準測試 Harness | 查看權限拒絕與 API 契約 | TestServer／SQLite；測試寄信元件，不寄實際 Email |

5179 的瀏覽器預存狀態不是正式資料庫進度。需要未填狀態時，以重新啟動的 disposable fixture 彩排，不清除或覆蓋既有專案資料。

## 首次準備

先在專案根目錄開終端。此機已查得 .NET SDK 9.0.318、Node 24.15.0、Python 3.11.15；API／Harness 的 TargetFramework 為 net8.0。其他電腦需有相容 .NET／ASP.NET Core 8 runtime、Node 與 Python；Chrome 瀏覽器檢查另需已安裝 Chrome。

```powershell
Set-Location -LiteralPath 'C:\Users\ashle\Desktop\輔仁大學\早療專題\vs 2022\Smart-Early-Intervention-Frontend-Integration'
python tests/verify_parent_delivery.py
```

此交付檢查只讀候選檔案，不讀 User Secrets、不連資料庫、不啟動網站，也不操作 Git 暫存區。

## 啟動可操作彩排

在第一個終端執行，保持程序運行：

```powershell
dotnet run --project tests/ParentV53/ParentV53Harness.csproj --no-launch-profile -p:BaseOutputPath=C:/Users/ashle/AppData/Local/Temp/earlycare-local-handoff/ -- --serve
```

開啟 `http://127.0.0.1:5185/fixture-login`。這會使用該執行檔建立的簽章 JWT 登入合成帳號，**跳過實際 Email 收碼與邀請綁定**；不要求輸入真實 Email 或病患資料。

若 5185 已有程序，先確認是否為自己先前的 fixture；僅在原終端按 Ctrl+C 停止該程序，再啟動。不要停止不明程序或更改正式 Host 安全設定。

彩排操作：

1. 閱讀合成同意文件，勾資料使用同意；教師參與可選「不同意」，仍可家長填答。
2. 手機／平板用右上選單進入「我的問卷」，開啟指定問卷。
3. 填表關係先不預選；選祖父母或其他適用選項。
4. 先只填姓名與關係，按「先存起來，下次再填」。
5. 關閉表單、重新整理頁面，再開啟，確認姓名與關係讀回。
6. 補上日期 `2026-10-22`、題目答案，再保存；改動內容後嘗試離開，確認提醒與「繼續編輯」。
7. 按「檢查並送出」，僅在收到伺服器合法回執後顯示完成。
8. 從清單「查看回執」取得同一回執；提交後不能修改原答案。

固定日期依 fixture 時鐘，不是正式產品日期規則。不要把彩排中的成功畫面當成 MySQL 已保存。

## 重置彩排

在原終端按 Ctrl+C，重新執行同一個 `--serve` 命令，再進入 `/fixture-login`。合成 Case／Task／Consent 與 Fake 答案均重建，不刪既有 MySQL、瀏覽器原專案或其他工作目錄。

fixture 的 UUID 每次啟動重新產生；固定的是資料內容、角色、問卷版本、時鐘與測試步驟，不能抄上次 TaskId 直接使用。重新整理頁面仍保留同一程序的 Fake 答案；**重啟程序後不保留 Fake 答案**。

## 固定合成資料規格

| 項目 | 內容 |
| --- | --- |
| 院所 | `V53_TEST`；另有外院合成資料供負向測試 |
| 彩排家長 | `fixture-parent-4`；登入由 fixture token 建立 |
| Email | `parent4@example.invalid`，保留網域，不會收實際信件 |
| 孩子 | `V53-FAKE-CHILD`／虛構孩子，事先綁定 |
| Guardian 關係 | 原始合成關係為 FATHER；問卷填表關係仍先不選 |
| 問卷 | `V53_FIXTURE`／版本 `fixture-1`，一題合成單選題 |
| 待填 Task | 第 2 輪，PARENT，PENDING；serve 模式其他測試 Task 取消 |
| 同意書 | `FIXTURE_ONLY`／`test-1`，ACCOUNT；本文明示非院方核准 |
| 時鐘 | FixtureClock，提交／填表使用既有測試日期 2026-10-22 |
| 答案及回執 | `FakeParentGatewayState` 記憶體；Task、Guardian、Consent 為 disposable SQLite |

未使用真實病患資料。合成文件在測試設定中通過技術條件，並不構成院方核准或正式 Consent 開通。

## 自動驗證

不啟動網站的檢查：

```powershell
python tests/verify_parent_delivery.py --self-test
python tests/verify_parent_delivery.py
node --test tests/ParentAccountClient.test.cjs tests/ParentV53Clients.test.cjs tests/ParentDraftUi.test.cjs tests/ParentOtpClient.test.cjs tests/SharedFrontendDemo.test.cjs
dotnet run --project tests/ParentV53/ParentV53Harness.csproj --no-launch-profile -p:BaseOutputPath=C:/Users/ashle/AppData/Local/Temp/earlycare-local-handoff/
dotnet run --project tests/ParentV53/ParentV53Harness.csproj --no-launch-profile -p:BaseOutputPath=C:/Users/ashle/AppData/Local/Temp/earlycare-local-handoff/ -- --gateway-closed-check
dotnet run --project tests/CaseGuardianHarness.csproj --no-launch-profile -p:BaseOutputPath=C:/Users/ashle/AppData/Local/Temp/earlycare-local-case/
```

瀏覽器測試：先依前節啟動 `--serve`，另一終端一次選一個命令；每次模式結束後先停止並重新啟動 fixture，才能得到乾淨待填 Task。

```powershell
node tests/ParentDraftBrowserCheck.cjs --journey --viewport=1440x900
node tests/ParentDraftBrowserCheck.cjs --journey --viewport=390x844
node tests/ParentDraftBrowserCheck.cjs --journey --viewport=768x1024
node tests/ParentDraftBrowserCheck.cjs --submit
```

瀏覽器工具使用獨立 TEMP Chrome profile，結束時關閉；不接管使用者的瀏覽器。截圖及 `result.json` 置於當次輸出的 TEMP 目錄。

## 已有實測結果

| 範圍 | 最近已完成結果 |
| --- | --- |
| API Release Build | 0 警告、0 錯誤 |
| ParentV53 | 406 PASS，含新增安全矩陣 73 項 |
| Case／Guardian／Email | 聯絡人清單權限補強後重跑為 359 PASS（339 加新增 20 項）；同次 Definition 76 項 |
| 預設 Gateway 關閉 | 256 PASS，含 6 項 HTTP 拒絕與無保存副作用檢查 |
| Node 前端 | 99 PASS、0 FAIL |
| 三尺寸完整 Chrome 流程 | 桌機 61、手機 67、平板 67 PASS |
| 提交中斷、原 Key 重送與回執 | Chrome 43 PASS |

這些是順序九當次測試結果，不代表本文件編寫時又全部重跑；順序十另外驗證檔案完整性、交付工具及啟動／彩排步驟。不同測試有重疊，不累加為唯一案例數。

UC-02 選用既有聯絡人補強後，已重新執行 API Release Build、ParentV53、Case／Guardian／Email 及 Node 前端；瀏覽器尺寸與 Gateway 關閉紀錄沿用先前結果，本次沒有重新執行。逐檔檢視本次 DTO、Service、測試與文件後更新 Manifest，與本次補強一起固定提交；這仍是整合候選，不代表共同環境已驗收。

## 文件索引

- [已發布基底的 API 交接](parent-fixed-contract-handoff-20261129.md)
- [九欄建案與 primaryContact](case-create-primary-contact-contract-20261129.md)
- [共同環境準備](parent-environment-preparation-20261129.md)
- [Consent 準備](parent-consent-preparation-20261129.md)
- [任務清單與讀題](parent-task-definition-readiness-20261129.md)
- [交易 Adapter 準備](parent-transaction-adapter-preparation-20261129.md)
- [草稿保存與接續](parent-draft-resume-readiness-20261129.md)
- [提交與回執](parent-submit-receipt-readiness-20261129.md)
- [安全與行動版驗收](parent-safety-mobile-acceptance-20261129.md)
- [逐項瀏覽器結果](parent-safety-mobile-results-20261129.json)
- [交付範圍、分批建議與待確認](parent-delivery-boundaries-20261129.md)

## 仍未正式完成

1. 院方正式同意本文／Scope，及核准測試帳號實際 Email OTP／綁定存取。
2. 16 的真 Gateway／Bridge、資格世代、Stamp、共同鎖序與 writer 實作。
3. 共用 Schema／Migration／隔離 MySQL；答案、關係、回執重啟後持久化及並行驗收。
4. 共同醫療端完成狀態與實體手機／平板操作。
5. 組員取得本批後，固定真正的共同整合版本並完成團隊交接確認。

正式 DI 仍為 `UnavailableParentQuestionnaireGateway`；單憑此候選不能開通正式家長寫入。
