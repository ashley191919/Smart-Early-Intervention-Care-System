# 本機交付範圍與整合邊界

日期：2026-11-29。搭配 [交付入口](parent-local-delivery-20261129.md) 與 [Manifest](parent-local-delivery-manifest-20261129.json)。本文件不是 Merge／Migration 或啟用正式服務的核准。

## 候選分組

下表供逐模組整合審查參考；本批共同保存成一個功能分支的整合候選提交，未合併到 main。各組有相依，不能假定單獨取一個檔案就可編譯。

| 群組 | 主要來源 | 注意事項 |
| --- | --- | --- |
| Case／Guardian 契約 | CasesController、CaseContracts、CaseRecord、GuardianContact、GuardianModelConfiguration、CaseGuardianService | 九欄一次建案與 primaryContact；地址／Email 可 NULL 是 Runtime 候選差異，需要對應 Schema。不能直接連舊 DB |
| 可信身分與共用 Scope | CaseAccessService | 保留最小醫療身分投影與家長 Email 驗證；撤銷時間亦排除可讀範圍。與醫療端 Scoped Adapter 逐項核對 |
| Consent／受保護讀取 | ConsentService、ParentModuleRegistration、parent-consent-client、parent-entry-consent | 文件版本、選項及前置檢查；讀取後重查不等於跨程序交易安全 |
| 共用交易契約與 Adapter 準備 | 三份 16 固定契約、GuardianConsentTransactionAccessAdapter | 契約來源 36c15eb3fc1fcc4879e7b472a9782311ee80ad7c；準備 Adapter 未註冊、最終一律拒絕，不移除 Deny |
| 家長 Client／行動版 | parent-account-client、parent-account-workspace、parent-questionnaire-client、parent-questionnaire-ui、parent-workspace.html、parent-questionnaire-account.css | Task／版本、Revision、Key、回執、錯誤及 44px 關閉按鈕；不得帶入第二套答案保存引擎 |
| 隔離測試 | CaseCreateIntegrationChecks、ParentV53、ParentDraftUi、ParentDraftBrowserCheck 等 | Fake／fixture 僅在 tests；不得註冊到正式 Host |
| 交付文件與完整性 | docs 本期契約／驗收／入口、verify_parent_delivery.py | 保存結果及差異；Manifest 與本批固定提交共同確認來源，不代表共同環境已驗收 |

目前修改沿用完整基底 `29708e1`。CasesController 與醫療端已拆出的 MedicalCaseReadController 可能有 GET 路由重複，需在共同 Host 明確保留一套醫療 GET，不能兩者全數註冊後宣稱可用。

## 共用檔案交接

| 共同範圍 | 交接原則 |
| --- | --- |
| Program.cs／DI | 本批未改 Program.cs；由共同 Host 逐項接線，保留醫療 Cookie JWT／CSRF、RBAC 及環境 Gate |
| DbContext／Entity／Configuration | 共同模型以聯集審查，不用任何一方整檔覆蓋；本批 Case／Guardian nullable 差異交共同 Schema 維護者確認 |
| Migration／Snapshot | 本批未新增或改寫；保留歷史 Migration，不使用 EnsureCreated 升級任何既有 MySQL |
| Questionnaire Gateway／交易 | HTTP 四方法保持；正式答案、Task／Response、HashVersion、去重及交易歸共用核心 |
| Guardian／Consent writer | 只有現行業務程式與拒絕骨架；持久世代、Stamp、共同鎖 SQL 與所有 writer 尚待定稿 |
| 前端部署／Host | 原 5179 為靜態外觀入口；5185 為獨立測試執行檔；兩者均不替代共同 HTTPS／MySQL |

## 一次提供組員核對的內容

本批 SHA 可由 `git log -1 --format=%H -- docs/parent-local-delivery-manifest-20261129.json` 取得；請提供該固定 SHA 及對應遠端分支。不要只傳原始基底 29708e1，避免漏掉新增成果。

| 對象 | 我方可交接 | 請對方提供／確認 |
| --- | --- | --- |
| 醫療模組 | 九欄 Case POST／primaryContact DTO、最小醫療身分查詢、Case Scope 與隔離證據 | 醫療 Consumer 欄位契約、共同 Host／唯一 GET 路由與正式 Case Scope；後續完成狀態查詢版本 |
| 共用問卷／資料庫模組 | HTTP 四方法、固定契約來源、未註冊 Adapter、Guardian／Consent 差異及安全測試 | 真 Bridge SHA、同 DbContext／交易介面、世代／Stamp／鎖鍵與 SQL、Schema／Migration、隔離資料與啟動方式 |
| 老師／院方 | 同意技術欄位與已確認的教師三態、介面及關係選項 | 核定本文／Scope、撤回與重新同意／歷史保存、未定資料導入政策 |

## 交付檔案檢查

`python tests/verify_parent_delivery.py` 核對：

- Manifest 檔案及 hash、候選新增檔、基底與分支。
- 不納入 bin／obj／.vs／Chrome profile、憑證／二進位副檔名或正式 Migration／Snapshot。
- 候選內容中已識別的私鑰、固定 JWT、含密碼 URI、明文密碼及非保留網域 Email；僅回報檔名／行號／類型，不輸出可能敏感的值。

它不讀 User Secrets、不匯出設定、不執行 Git stage／Commit。此次合成 Email 皆使用保留範例網域；測試簽章材料只在隔離測試程式中生成，不是正式金鑰。此工具是範圍及可辨識模式檢查，不能證明所有文字皆無敏感資訊，交付前仍需人工檢視差異。

若明確新增／修改了交付候選並完成審查，可更新本機 Manifest：

```powershell
python tests/verify_parent_delivery.py --write-manifest
python tests/verify_parent_delivery.py
```

這只改 Manifest，不會建立 Git 固定版本。新的來源變更仍需審查、Commit 並取得新 SHA；不要讓組員使用未固定的工作目錄作正式串接基準。檢查工具以原始基底為差異範圍，Commit 前後均可驗證同一份候選內容。

## 展示邊界

可呈現相同前端、真 JWT HTTP、Guardian／Consent SQLite、固定題目讀取、Fake 草稿／提交／回執、錯誤及三尺寸操作。

不可宣稱共同 MySQL 已整合、答案可跨程序重啟保存、院方 Consent 已核准、正式 Bridge 已放行、實際 Email 登入已跑通，或醫療完成度已正式驗收。缺少的部分持續依共同契約與環境交付處理。

沒有製作報告講稿或對組員傳送訊息；本批僅推送自己的功能分支，不部署或開通正式入口。
