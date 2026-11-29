# 聯絡人選取清單：僅個管師可用

日期：2026-11-29。以 `codex/integration-parent-model-union`／`5cbad1a969a8bb4b0fc50da1a400345a66b443b8` 為基底，依 07 提醒收緊組織範圍的聯絡人清單。

固定 SHA 為本文件首次加入 Git 的提交，可用 `git log --diff-filter=A -1 --format=%H -- docs/guardian-directory-case-manager-access-20261129.md` 取得。此版本仍包含選用既有 Guardian 建案、nationalId nullable 查詢與 Revision 對齊。

## API 契約

`GET /api/guardians?page=1&pageSize=20`：

| 身分／情境 | 回應 |
| --- | --- |
| 有效 CASE_MANAGER | 200，僅本人所屬院所的 ParentProfileDto 裸陣列 |
| ADMIN／MEDICAL_STAFF／PARENT／TEACHER | 403 `{code:"FORBIDDEN",message:...}` |
| 未登入 | 401，沿用認證 challenge |
| 已驗證 Token 但帳號不存在、停用或院所失效 | 401 `UNAUTHENTICATED` |
| 合法使用者的錯誤分頁 | 400 `INVALID_PAGE` |

空清單仍回 `[]`；分頁維持 page=1..100000、pageSize=1..100。DTO 仍為 GuardianId、DisplayName、Phone、nullable Email、Guardian Revision，沒有增加任何回傳欄位。

Controller 使用 MedicalActorAsync 重新查詢資料庫中的有效帳號、院所及角色，然後 Service 明確限制 CASE_MANAGER，不信任前端角色或僅靠 JWT role Claim。非個管師拒絕不需要先讀取家長 Email／驗證欄位；這不是繞過家長驗證，因為本 API 不授予家長存取。

## 整合範圍

產品修改只有 `Controllers/CasesController.cs` 的 Contacts action 與 `Services/Cases/CaseGuardianService.cs` 的 ContactListAsync。其餘 action 不整檔覆蓋；未更動 Program／DI、Cookie JWT／CSRF、Permission 配置、Entity、Migration 或 Snapshot。

07 的「選用既有聯絡人」UI 與 GET 請求應僅提供 CASE_MANAGER。收到 403 必須清除／不顯示清單，不改用其他聯絡人 API 或 Demo 資料回退。

本次只收緊院所聯絡人目錄，不代表 MEDICAL_STAFF 的所有 API 已接上評估分配 Scope。醫師／治療師透過自己被分配個案查看聯絡資料的需求，仍由共同 Case Scope／分配功能整合處理；不可用此目錄繞過。

## 測試證據

```powershell
dotnet run --project tests/CaseGuardianHarness.csproj --no-launch-profile -c Release -p:BaseOutputPath=C:/Users/ashle/AppData/Local/Temp/earlycare-guardian-directory-20261129/
```

新增 GuardianDirectoryAccessChecks：20 項檢查，涵蓋 Service 非個管師拒絕、HTTP 四種非個管師角色 403／無聯絡資訊洩漏、資料庫可信角色、兩院互斥查詢、未登入／帳號不存在／停用 401、合法分頁驗證。HTTP 使用測試認證 Handler；不是 Kestrel HTTPS／醫療 Cookie 的共同驗收。

整套 Case／Guardian／Email 為 **359 PASS**（前版 339 + 本次 20）；同次 Definition **76 PASS**。測試使用一次性 SQLite／TestServer，不連 MySQL、不寄信、不執行 Migration／Seed。共用既有 Guardian 建案與每名孩子分別綁定的原測試保留。

另重跑 ParentV53 **406 PASS**；API Release Build **0 警告、0 錯誤**。本次無前端修改，未重跑瀏覽器尺寸或 07 的醫療前端測試。
