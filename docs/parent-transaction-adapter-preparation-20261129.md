# 家長交易 Adapter 準備與安全拒絕驗證（順序六）

日期：2026-11-29。分支 `codex/integration-parent-model-union`，HEAD `29708e13b11f90f2b7e556086737f020c1593ff6`。本批尚未 Commit／Push；先前順序二至五與九欄建案成果均保留。

## 完成範圍

這是「Adapter 準備與隔離驗證」，並非已接通真實 Gateway。正式 HTTP Gateway 仍為 `UnavailableParentQuestionnaireGateway`；沒有註冊新的交易 Adapter、啟用正式 Consent，或修改 Program.cs／DI。

1. 從本機已取得的 16 固定版本 `36c15eb3fc1fcc4879e7b472a9782311ee80ad7c` 逐檔引入三份必要共用契約，未 Merge 分支、未引入答案交易引擎。
2. 新增未註冊的 `GuardianConsentTransactionAccessAdapter`，符合 `IParentTransactionAccessAdapter` 的兩個精確方法簽章。
3. 僅在 `transaction.DbContext` 與 scoped DbContext 為同一物件、且已有有效交易時，呼叫現有 `RequireInTransactionAsync` 重查可信登入、Task／Case 範圍、Guardian、作者與 Consent。
4. 比對 Actor／Organization／Case／Guardian／Consent／Document 識別；變更使用 `ACCESS_PRECHECK_CHANGED`／409，不替換原預檢內容。
5. 缺少世代／Evidence／Stamp、安全協定尚未完成，回 `PARENT_ACCESS_NOT_INTEGRATED`／503。完整候選 Evidence 仍無法取得成功授權。
6. Revalidate 使用相同 caller 交易重查，不能將自行建立的 `ParentTransactionAccess` 當作已持鎖證據。例外及取消向外傳遞。

**重要：兩個方法目前最終一律拒絕，不會回傳成功資格。它們尚未取得共同鎖，不能因 SQLite 測試通過而移除最後的拒絕。** 名稱中的 LockAndAuthorize 是共用介面要求，不代表本版已有鎖實作。

## 固定來源及完整性

三份檔案與 16 固定 Commit 的原始 bytes 相同。SHA-256：

| 檔案 | SHA-256 |
| --- | --- |
| `ParentQuestionnaireContracts.cs` | `4293AC0E1D23344182B5241E819141FB26B1260387C95E450849092119C0E422` |
| `ParentGatewayIntegrationContracts.cs` | `00671AF7708C141B694A2C6925F97C8BA9020EA7C1C67D265B04DB1FA80554B4` |
| `DenyParentTransactionAccessAdapter.cs` | `B403838905AFA80E0753021ABA7DC32028A8171DDBC1EBE1933C882EFC54EEAC` |

共同契約檔仍含早期鎖序註解，僅為固定來源相容性；不能當作 v0.3 已核准的 SQL／隔離規範。

## 產品與測試檔案

新增產品檔案：

- `EarlyInterventionCare.Api/Services/Questionnaires/ParentQuestionnaireContracts.cs`
- `EarlyInterventionCare.Api/Services/Questionnaires/ParentGatewayIntegrationContracts.cs`
- `EarlyInterventionCare.Api/Services/Questionnaires/DenyParentTransactionAccessAdapter.cs`
- `EarlyInterventionCare.Api/ParentModule/GuardianConsentTransactionAccessAdapter.cs`

測試：新增 `tests/ParentV53/ParentTransactionAdapterChecks.cs`，由現有 `tests/ParentV53/Program.cs` 呼叫。未修改前端或現有保存引擎。

## 測試與重跑

- API Release Build：PASS，0 警告、0 錯誤。
- ParentV53 Harness：333 PASS；較順序五增加 48 項。SQLite 真實資格資料與 caller 交易測試，加上明確隔離的候選 Evidence／例外替身。
- 新增案例涵蓋：缺交易、NULL／不同 DbContext、原 ClaimsPrincipal 傳遞、身分無效、重複 userId、不可見 Task、撤綁、Consent 撤銷、六個預檢 ID 變更、缺世代、Stamp／Task 不同、未知 Evidence 版本、查詢失敗、取消、完整假 Evidence 仍拒絕、保留 caller 交易及不產生 Draft／Response。
- DI 檢查確認兩種交易 Adapter 介面均未註冊，HTTP Gateway 仍預設拒絕。
- 沒有 MySQL、SMTP、Migration、Kestrel 交易競態或正式答案持久化驗收。本批沒有畫面變更。

```powershell
dotnet run --project tests/ParentV53/ParentV53Harness.csproj --no-launch-profile -p:BaseOutputPath=C:/Users/ashle/AppData/Local/Temp/earlycare-step6-v53/
```

## 寫入端待整合矩陣

以下只整理差異；本批未依候選協定修改 Entity 或 writer。

| 寫入端 | 現況 | 共同規格固定後的修改責任 |
| --- | --- | --- |
| CreateAsync／AddGuardianAsync | 建立未綁定 CaseGuardian，SaveChanges | 11：新關係世代初始化方式需核准；不得替舊列補 0／1 |
| LinkGuardianAsync | 新關係或重用 REVOKED 列，重連清 BoundAt | 11：全域文件 S → 院所 X 前綴與列鎖；有效重連更新 BindingGeneration |
| RevokeLinkAsync | 自有交易更新綁定／撤銷邀請 | 11：同一鎖前綴，真正撤綁才增加世代，重送不重複增加 |
| BindAsync | 邀請碼定位、自有交易、條件式消耗及綁定 | 11：先定位，取鎖後重查身分／邀請／綁定，消耗與世代更新同交易 |
| InviteAsync／UpdateGuardianAsync | 產生邀請、可能撤銷舊邀請；修改聯絡或關係 | 11：審查哪些變更影響資格；不得用 GuardianContact.Revision 代替綁定世代 |
| RecordAsync | RequestId 去重、Scope 唯一性、SaveChanges | 11：首次同意先鎖穩定協調列；真正決策變更的 Scope 世代規則需固定 |
| Consent 撤回／重新同意 | 尚無核准政策與完整業務 API | 11／院方：不改既有唯一鍵，不取消撤銷時間冒充新同意，不自行啟用 |
| Submit／Draft／Receipt | 16 共用核心，當前家長 HTTP Gateway 未接入 | 16：Bridge、READ COMMITTED、共同鎖協調、Task 鎖、T1／T2 與單一 Commit |
| Task／Workflow writer | 其他模組 | 07／16：必須採同一前綴，避免先鎖 Task 再回取前段鎖 |

## 一次交給 16 確認的剩餘契約

1. 請固定可接線 Bridge SHA、方法來源，確認同一 DbContext／交易的所有權及 T1／T2 呼叫時點。
2. BindingGeneration、Consent Scope 世代、其餘必要 ABA／Epoch 的正式持久欄位、型別、舊資料初始化及 writer 更新規則。未知不能補固定值或由時間戳推定。
3. EligibilityStamp 的精確欄位／編碼版本、golden vectors、原 Stamp 的傳遞方式；必要證據變更不可自動換新。
4. v0.3 候選的全域文件 S／X 協調列、院所 X 列之鍵、SQL、跨院鎖排序、建立與缺列拒絕策略及 READ COMMITTED。
5. 同意文件發布／停用、撤回與再同意的政策邊界；未核准部分維持拒絕。
6. 共同 Schema／Migration、隔離 MySQL 與虛構資料，用於撤綁再重綁舊 Stamp、邀請兌換／撤綁並行、服務重啟後答案及回執查回。

16 負責共用契約／Bridge／交易／Migration；11 負責資格讀取 Adapter 與 Guardian／Consent writer。這批不接第二套答案保存 Service，也不把既有會自行保存的業務 Service 當成交易 Adapter。
