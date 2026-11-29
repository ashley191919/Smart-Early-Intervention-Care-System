# 第六筆 Migration 對接：舊個案證號與 Revision

日期：2026-11-29。以 `codex/integration-parent-model-union`／`5034b3dd648beac2e7f36bffbfc29c90fb98a567` 為基底。

依 16 提供的第六筆 Migration 欄位提案，11 已完成 Runtime Entity／Mapping／回傳 DTO 的相容處理。固定版本可用 `git log --diff-filter=A -1 --format=%H -- docs/case-legacy-national-id-revision-handoff-20261129.md` 取得。本文件不是 Migration 核准／套用紀錄；16 尚未提供該草案的固定來源供逐項比對。

## 已固定的契約

| 範圍 | 規則 |
| --- | --- |
| CaseRecord.NationalId | `string?`，允許舊個案為 NULL，不補假值或空字串 |
| EF national_id | `varchar(10)`、nullable、最大 10 字元 |
| CaseDto／ParentCaseDto | 回傳 `nationalId: null`；合法新案仍回傳有效字串 |
| CaseCreateInput／CaseUpdateInput | 繼續 Required、格式與檢查碼驗證；沒有將新增或修改 Request 改為選填 |
| CaseRecord.Revision | C# `uint`；EF 明確為 `int unsigned NOT NULL DEFAULT 0`、ConcurrencyToken |
| 新案 | 初始 Revision=0 |
| 既有版本 | 保留非零值；正常修改遞增；舊版本寫入仍回 409 REVISION_CONFLICT |

`revision` 的 0 是建案版本，不是家長資格世代、Guardian Revision 或問卷 Draft Revision。新建版本欄位時可讓缺少版本的歷史列起始為 0；不能對原本已有有效版本的列批次歸零。

未實作舊資料批次匯入、修補或院所歸屬推定。`OrganizationId` 為 NULL 的舊個案仍不會因此變成任意醫療帳號可見；原本的同院 Scope 與權限限制保留。

## 給 07：前端需要配合

醫療列表、明細的 DTO／validator 必須接受 `nationalId` 為 string 或 null，NULL 可以呈現「未提供」，不要補造證號或改成後端的空字串值。不得因一筆舊個案缺值而拒絕整個列表。

新增表單仍必填身分證；既有編輯 API 的必填規則也未放寬。若未來希望舊案在不補證號時可單獨修改其他基本欄位，需另訂 PATCH／編輯契約，本次不自行增加例外。

沒有修改 07 的前端來源或共同 Host，也沒有重複建立 Case Controller。原 `5034b3d` 選用既有 Guardian 的建案模式、GuardianId／Revision 及每名孩子分別綁定的規則不變。

## 給 16：Migration 與環境交接

請依固定 Runtime 來源比對第六筆 Migration 的欄位型別、nullable、default、FK、索引；只有編譯成功不代表 Schema 已相容。先前 40／26 項差異是舊版盤點，需用新固定來源重算，不沿用舊計數視為通過。

11 未修改五筆歷史 Migration、共同 Snapshot 或自行建立第六筆 Migration；未登入 MySQL、執行 Migration／Seed、重啟隔離實例或變更現有資料。

16 交付第六筆 Migration／Snapshot 固定 SHA、隔離 Schema 版本及虛構資料後，再驗收：

1. 舊個案 national_id=NULL 能保留並重新查詢；不洩漏跨院個案。
2. 新案缺少 national_id 仍 400；合法新案可建案並重讀。
3. 新版本起始 0；原有非零版本不歸零，修改後遞增。
4. 新增 Guardian 及共用既有 Guardian 兩種建案路徑。
5. 共同醫療登入、Cookie／CSRF 與 User Schema 的相容性。

## 醫療身分與家長入口的界線

目前 CaseAccess 的 MedicalActorAsync 只投影現有 User／Role／Organization 必要欄位；不為醫療 Case Scope 載入家長 Email／驗證欄位。這不代表所有登入 Service 均已驗收；07 仍需核對共同登入是否另有完整 User 查詢。

家長 Email OTP／Guardian 邀請仍需要 Email、NormalizedEmail、驗證時間及邀請欄位等相容 Schema。家長真 Bridge、Stamp／資格世代與共同鎖序仍未完成，沒有因本次證號相容處理而解除預設拒絕。

## 本次測試

使用一次性 SQLite／TestServer，以及不建立連線的 Pomelo EF metadata；沒有真 MySQL 或實際寄信。

```powershell
dotnet run --project tests/CaseGuardianHarness.csproj --no-launch-profile -c Release -p:BaseOutputPath=C:/Users/ashle/AppData/Local/Temp/earlycare-legacy-case-20261129/
dotnet run --project tests/ParentV53/ParentV53Harness.csproj --no-launch-profile -c Release -p:BaseOutputPath=C:/Users/ashle/AppData/Local/Temp/earlycare-legacy-case-20261129/
```

- Case／Guardian／Email：339 PASS（前版 308，加本次 31 項）；同次 Definition 76 PASS。
- ParentV53：406 PASS。隱私測試要求其合成證號非空後才檢查拒絕回應，沒有因 nullable 跳過洩漏檢查。
- Node 家長前端：99 PASS、0 FAIL，未修改 UI；不等於 07 醫療 consumer 已支援 nullable。

新增涵蓋 NULL 真正存入及 fresh DbContext 讀回、醫療列表／明細、合法家長綁定／孩子列表、撤綁拒絕、跨院／未登入拒絕、新案證號省略／null／空白／錯誤檢查碼拒絕、既有版本 7→8 及 stale revision 拒絕、MySQL 欄位 metadata。
