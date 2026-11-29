# 家長端共同環境準備與驗收清單

準備日期為 2026 年 11 月 29 日。目標是以一位核准測試家長、一位虛構孩子及一份問卷，驗證登入、綁定、同意、讀題、草稿、提交與回執保存。本清單供共同環境交接與實測使用。

## 1. 固定來源與本機準備結果

家長程式基準為 `codex/integration-parent-model-union`／`29708e13b11f90f2b7e556086737f020c1593ff6`。介面、DTO 與來源差異見 [家長端固定契約交接](parent-fixed-contract-handoff-20261129.md)。醫療最小身分查詢另取 `codex/g2-case-read`／`2156c621eeb193b516272f0a05c0120cad9fb869`。

| 檢查 | 本次結果 | 接下來的用途 |
| --- | --- | --- |
| .NET SDK | 9.0.318 | 可建置現有 net8.0 專案。 |
| .NET／ASP.NET Core Runtime | 8.0.31 已安裝 | 可執行 net8.0 API 與測試。 |
| Node | v24.15.0 | 可執行前端 Client 測試。 |
| Python | 3.11.15 | 可提供本機靜態前端。 |
| API Release Build | PASS，0 警告、0 錯誤 | 本次使用 `--no-restore` 建置，套件已存在。 |
| 家長 Client 測試 | 53 PASS、0 FAIL | 包含登入、同意、讀題、Revision、提交重送與錯誤處理。 |
| localhost 憑證 | `dotnet dev-certs https --check` 找到有效憑證 | 瀏覽器信任與共同 Host 的 TLS 仍需實測。 |
| 5179 | 本次檢查有本機 Python HTTP listener | 提供靜態登入／工作台資產，API 操作需同源後端或核定代理。 |
| 5177、5185、7127、33326 | 本次本機 listener 清單未列出 | 尚無已啟動的本機共同家長 API／MySQL 證據。 |

本次未啟動產品 API、登入資料庫、寄送 Email、建立測試資料或執行 Migration。先前家長 Harness 的 254 PASS 與預設 Gateway 檢查 177 PASS 見固定契約交接；本次新增的 53 項 Client 測試獨立計數。

## 2. 啟動方式與實際相依

### 已可重現的本機檢查

在家長工作樹根目錄執行。

```powershell
dotnet build EarlyInterventionCare.Api/EarlyInterventionCare.Api.csproj --configuration Release --no-restore
node --test tests/ParentV53Clients.test.cjs tests/ParentAccountClient.test.cjs tests/ParentOtpClient.test.cjs
dotnet dev-certs https --check
```

### 現有入口

| 用途 | 目前設定 | 驗收時需固定的內容 |
| --- | --- | --- |
| 靜態前端 | `http://127.0.0.1:5179/` | 只能據此確認畫面載入。家長 Client 使用同源 `/api/parent/...`。 |
| API http launch profile | `http://localhost:5177`，Development | 若採共同 Host，須另確認資料庫目標與環境限制。 |
| API https launch profile | `https://localhost:7127` 加 `http://localhost:5177`，Development | 固定實際 HTTPS Origin、憑證與啟動指令。 |
| 既有隔離 Harness | `tests/ParentV53/ParentV53Harness.csproj -- --serve` | 使用 SQLite 與 Fake Gateway，可供操作彩排，正式共同資料保存另驗。 |
| 共同家長 Host | 待交付 | 完整 SHA、環境名稱、啟動指令、同源入口與健康檢查方式。 |

**已確認的啟動相依**　家長固定版 `Program.cs` 在 Development 且有連線設定時，只接受 loopback 的 `earlycare_dev`。直接改成 `earlycare_v53_synthetic` 會遭啟動檢查拒絕。共同隔離環境應提供經核對的 Host／環境設定及資料庫限制，再執行啟動指令。

**主機位置**　`127.0.0.1:33326` 指的是執行程式當下那台電腦。若 MySQL 位於另一台電腦，需確認由該電腦運行共同 Host 再提供可測入口，或另外固定受限的測試連線方式。

### 設定交接清單

只交接設定名稱、是否已備妥與安全取得方式，憑證另行提供。

| 設定或服務 | 必要資訊 |
| --- | --- |
| Host／前端 | 來源 SHA、環境名稱、同源 HTTPS Origin、API 代理方式、連接埠及停止方式。 |
| MySQL | 主機所在電腦、位址／port、資料庫名、伺服器版本、實例識別、核准 Schema／Migration 清單及合成資料版本。 |
| JWT | Issuer、Audience、SigningKey 的配置來源。家長 Bearer 與醫療 Cookie reader 在共同 Host 的接線。 |
| Email | `Email:SmtpHost`、`SmtpPort`、`Username`、`Password`、`FromAddress`、`FromName` 的配置來源。核准接收測試信的信箱。 |
| 家長登入 | `ParentEmailLogin:Enabled` 的核定設定。家長 User Email／NormalizedEmail／驗證欄位及 Mapping 相容性。 |
| Consent | `ParentModule:ConsentEnabled`、`DocumentVersionId`、`ScopeCode`。實際院方本文／版本或明確標示用途的隔離測試文件。 |
| Gateway | 真實 IParentQuestionnaireGateway 註冊、Context／Evidence、資格版本與交易契約。固定版目前仍是預設拒絕。 |

## 3. 最小合成資料需求

以下使用資料代號描述，由環境交付時提供實際 Guid。實際收信測試另指定可收信的核准信箱。範例地址 `example.test` 僅用於隔離替身，不能用來驗收真實收碼。

| 資料代號 | 需要準備的狀態 | 用途 |
| --- | --- | --- |
| ORG-A | 有效院所 | 主要家長與孩子的共同院所。 |
| PARENT-A | 有效且唯一的 PARENT 帳號、核准測試 Email、正確 NormalizedEmail、屬 ORG-A | 實際 OTP 登入。驗證時間由成功驗證流程寫入。 |
| PARENT-B | 不同的有效 PARENT 帳號，同院但未綁定 CASE-A | 驗證僅同院不能讀別人的孩子與問卷。 |
| CASE-A | 全部為虛構個資，屬 ORG-A，具可辨識代號及 Revision | 主要填答個案。 |
| GUARDIAN-A／LINK-A | 聯絡人、指定 Email、Case 關係；邀請兌換前 Link 尚未完成綁定 | 測首次綁定，不以預綁定取代兌換驗收。 |
| INVITE-A | 關聯 CASE-A／GUARDIAN-A，指定 PARENT-A Email，未消耗、未撤銷 | 測正確兌換、錯誤 Email、重複兌換。明碼僅測試時提供。 |
| VERSION-A | 固定問卷版本、完整 Definition、有效題號與選項 | 前後端以同一份 Definition 填答。 |
| TASK-A | 指向 CASE-A／VERSION-A，RespondentRole=PARENT，初始 PENDING，無 Draft／Response | 正常保存與提交。 |
| DOCUMENT-A | 明確本文、版本、Hash、Scope 與核定的測試狀態 | 測 Consent Gate 與紀錄查回。臨床核准狀態另依實際核定。 |
| CONSENT-A | 透過 Consent API 建立 | 避免預先 Seed 同意而略過同意流程。 |
| TASK-REVOKE | 同一合法範圍的獨立待填測試任務 | 撤綁／同意失效負向測試，保留正常流程的已提交資料。 |

環境需能建立一份乾淨合成資料集，並交接安全的重置方式。若 Guardian／Consent 的 Schema 尚未完成，上述資料需求標示待建立，不以未知欄位補假世代。

**首次使用順序待固定**　目前全域 ParentConsentFilter 會套用到綁定端點。ACCOUNT 與 CASE Scope 對首次未綁定使用者的影響不同。整合時須先確認採用的 Scope 與 bootstrap 順序，避免變成需要先綁定才能同意、又需要先同意才能綁定的循環。

## 4. 驗收順序與預期結果

資料庫內容以伺服器、獨立請求及新 DbContext 重新查回。測試時只記代號、HTTP 狀態與可公開錯誤碼。

| 編號 | 操作 | 預期結果 | 現況 |
| --- | --- | --- | --- |
| E01 | 核對 Host／MySQL／Schema／資料集版本 | 版本及目標實例與交付一致 | 待共同環境。 |
| E02 | 未登入讀取孩子、Task 或 Draft | 401，清除過期畫面資料 | 待共同實測。 |
| E03 | PARENT-A 取碼、實際收信並驗碼 | 取得可信家長 JWT；錯碼／過期／重播被拒絕 | 待核准信箱及環境。 |
| E04 | 未有有效資料使用同意時查閱受保護資料 | 依固定路由回拒絕；同意 context 仍可取得必要資料 | 待文件／Scope。 |
| E05 | 以 PARENT-A 兌換指定邀請，再查孩子列表 | 依核定 bootstrap 順序完成；CASE-A 可見，邀請被一次性消耗 | 待邀請／共同環境。 |
| E06 | PARENT-B 兌換 INVITE-A 或指定 CASE-A／TASK-A | 拒絕，不能取得他人資料；指定資源依固定契約遮蔽為 404 | 待共同實測。 |
| E07 | 同意資料使用，教師參與選 DECLINED | 保存版本／選項；家長可繼續自己的問卷 | 待 Consent 保存環境。 |
| E08 | 讀取 TASK-A 與完整題目 | 版本固定為 VERSION-A，題號及選項一致 | 待共同實測。 |
| E09 | 選填表關係、填部分答案並存 Draft | 回新 Revision，答案與關係可從新請求讀回 | 待真 Gateway。 |
| E10 | 以同帳號重新登入／另開瀏覽器接續，再重啟服務查回 | 草稿內容與關係保留；無其他作者資料洩漏 | 待真 Gateway／MySQL。 |
| E11 | 使用舊 Revision 保存 | 409，原草稿保留，前端保留輸入並提示 | 待真 Gateway。 |
| E12 | 正式提交並刷新工作台 | 正式 Response、SUBMITTED 狀態、回執一致，重新查詢仍存在 | 待真 Gateway／MySQL。 |
| E13 | 原 Key 與原內容重送，再用相同 Key 改內容 | 有效授權下原內容取得原回執，改內容為 409 | 待真核心。 |
| E14 | 停止並重新啟動服務，以新 DbContext 查回已提交任務與回執 | 保存內容及結果仍可查回；醫療端看見 SUBMITTED | 待共同持久化驗收。 |
| E15 | 對 TASK-REVOKE 撤綁後，用舊請求保存／提交 | 拒絕，原草稿保留；重綁後舊 Stamp 仍失效 | 待 writer／資格世代契約。 |
| E16 | 同意失效或文件版本變更後保存／提交 | 依固定契約拒絕，前端重新確認，不自動提交 | 待 Consent 政策與 Adapter。 |
| E17 | 斷線、503、資格變更、未知 Hash 版本 | 不顯示假成功，不自動更換 Key；保留可供使用者確認的狀態 | Client 已驗證，共同 HTTP 待重跑。 |
| E18 | 手機 390×844、平板 768×1024 跑同意至回執 | 無水平溢出，主要按鈕、對話框與錯誤可操作 | 既有隔離紀錄可參考，真流程待重跑。 |

撤綁與 Submit 的並行結果、重綁的資格版本，以及 Consent 撤回後重新同意，依共同核定規格驗收。測試檢查上述規則，不預先代訂院方政策。

## 5. 實測結果填寫格式

| 日期 | Host Commit | Schema／資料集版本 | 案例編號 | 帳號／個案代號 | 預期 HTTP | 實際 HTTP | 資料重讀結果 | PASS／FAIL／BLOCKED |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| 待填 | 待填 | 待填 | E01 | ORG-A | 依核定契約 | 待測 | 待測 | BLOCKED |

## 6. 一次向共同環境交付者索取的資料

1. 共同 Host 與 Gateway 的固定分支／完整 Commit、啟動指令及同源 HTTPS 入口。
2. 實際資料庫所在電腦、隔離實例、已驗證 Migration／Schema 清單、環境辨識及還原方式。
3. PARENT-A／B、CASE-A、GUARDIAN-A、INVITE-A、VERSION-A、TASK-A／REVOKE 對應 Guid 與資料集版本。
4. 核准測試收信方式、JWT／SMTP 的安全配置來源，無須在群組提供憑證。
5. Consent 測試文件、Scope 與首次未綁定使用者的操作順序，尚未核定的臨床政策註明待決。
6. 真 Gateway 四方法與資格 Adapter 的註冊、交易重驗／Stamp／世代／writer 鎖定目前可使用的部分。

取得已就緒的部分即可先驗對應案例，其餘案例保留 BLOCKED 並標明所缺交付。
