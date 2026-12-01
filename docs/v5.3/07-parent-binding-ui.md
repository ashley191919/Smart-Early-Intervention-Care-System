# 07 醫療端家長帳號綁定卡片與驗收（2026-12-01）

整合版沿用 `5d6220b`。依產品文案規範，卡片說明改為「目前無法產生或複製邀請碼。」。整合版重跑前端測試 530 項及瀏覽器驗收 8 組，全部通過。以下保留 07 在來源分支的盤點與驗收紀錄。

分支：feature/medical-backend。本次僅前端、前端封裝／測試、醫療靜態資產清單及本說明；不修改共同後端、Migration、資料庫、家長端或教師端，不部署、不 Commit／Push。

## 契約查核

- 已閱讀 docs/shared-contract-v1.md、docs/database/shared-schema-v1.sql、個案詳細 HTML／CSS／JS、MedicalApi、StaffAuth、既有前端測試與打包清單。
- 本地 Data/Entities/GuardianContact.cs 有 GuardianContact.ParentUserId、CaseGuardian.BoundAtUtc 及 ParentBindingInvitation（caseId、guardianId、hash、目標手機／Email、期限、消耗／撤銷資訊）；資料模型存在不表示已提供醫療端邀請 API。
- 搜尋 Controllers、Services、DTOs 及相關文件後，沒有找到本地正式醫療端綁定狀態查詢、建立或重發邀請的 Controller／Request／Response 契約。DevelopmentTeacherWorkspaceController 是教師授權，不能代用。
- 共用文件確認每名孩子分別綁定、一次性且指定個案；文件的手機 OTP 流程與目前模型的 Email 欄位仍需 11／16 核對，不能自行選定。

## 本次成果與限制

- case-detail.html 及既有 case-detail-empty.html 的基本資料，在原本兩張卡片下方新增整列「家長帳號綁定」卡片。沿用 panel、品牌色、按鈕及 RWD，不改導覽、原資料卡或其他頁籤。
- API 模式僅在既有個案詳細 GET 成功後掛載。原本未登入／個案拒絕的流程不變；不將成功讀取個案當成邀請權限。
- 預設「暫時無法查詢」，不推定「尚未綁定」。畫面顯示「待後端功能整合」（依此次明確需求），產生／複製皆停用，沒有重發入口、假碼或邀請 HTTP 請求。
- medical-parent-binding.js 的 present、availableCode、copyCode 是**內部呈現與複製檢核封裝，不是正式 API DTO／契約**。已準備載入中、已／未綁定、空值、明碼僅取一次、過期、401／403／404／409／其他錯誤提示；正式頁面目前只呈現未支援狀態，其他狀態由單元測試中的隔離資料驗證。
- 複製封裝僅接受目前已授權、API 來源、相同個案、ACTIVE、非空且未過期的明碼；每次複製重新檢查，剪貼簿失敗有提示。正式頁面尚未接上此操作，沒有合法 API 碼可供複製。不保存到 localStorage／sessionStorage，也不從 Guardian／Demo 推導。
- 所有角色目前都無法產生或重發；不會僅因 CASE_MANAGER、permission 字串或前端切換角色就啟用。正式傳輸與伺服器能力契約實作前，canGenerate 固定 false。
- 新 JS 加入 tools/medical-frontend/assets.cjs，防止醫療前端封裝漏檔；沒有進行部署。

## 測試

- `node --test tests/*.test.cjs`：514 通過、0 失敗。包含個案管理、主要聯絡人、問卷指派、評估人員分配、導航／登入、Cookie／CSRF、權限、Demo 隔離與靜態打包回歸。
- 新增 MedicalParentBinding.test.cjs：未支援永不啟用操作、不推測綁定、狀態／錯誤提示、跨個案／未授權／Demo／過期／撤銷／已消耗／無效碼拒絕複製、剪貼簿失敗及既有卡片保留。
- 新增 MedicalParentBindingBrowserSmoke.cjs：獨立 Edge headless＋loopback 合成測試主機，**不啟動共同後端、不連 MySQL、不代表正式驗證或保存**。兩張詳細頁 × Demo／API 來源 × 1440×900／390×844 共 8 組通過；驗證卡片、兩張原資料卡、停用按鈕、頁籤切換、零邀請 API 請求、無 JS 例外、文件／卡片邊界。
- 桌面文件寬 1440、高 900；main 高 820，內容超出時由 main 垂直捲動。手機文件寬 390，文件垂直捲動；卡片 x=17..373。捲入後按鈕在可視範圍。新功能不開啟對話框；既有對話框程式與樣式未修改。
- 已目視檢查桌面及手機截圖。測試 finally 清除臨時 viewport 設定並關閉獨立瀏覽器。截圖及測試輸出在本機 TEMP，不加入產品或資料庫。
- 真正邀請 API 的成功、授權、401／403／404／409 與正式複製端到端驗收仍待後端；本次相關狀態測試是內部呈現封裝單元測試，不宣稱已完成串接。

## 請 11、16 號共同確認

| 契約 | 需確認事項 |
| --- | --- |
| Producer／版本 | 由誰提供、固定 commit SHA／契約文件；查詢、建立、重發／撤銷各自正式路由與 HTTP Method。本次不提議虛構路由。 |
| 身分與範圍 | CASE_MANAGER 的必要 permission code、院所及個案存取規則；MEDICAL_STAFF 能否查看狀態／明碼，是否完全禁止產生；每次請求後端授權與防 IDOR。 |
| Request | caseId 的路徑／欄位、指定 guardianId 與其 ACTIVE 關係、家長已驗證手機或 Email 的比對規則、是否需要 revision／冪等鍵。不能用相同 Guardian 自動授權其他孩子。 |
| Response | 明確 caseId、綁定狀態及多位家長時「已綁定」的定義、可執行能力、邀請識別與狀態；不混用 Guardian contact DTO、教師 grant 或 OTP。 |
| 明碼／期限 | 建立時是否只回一次、GET 是否禁止讀回明碼、期限欄位與 UTC 格式、未提供期限的語意；不得由前端假定有效天數、格式或碼長規則。 |
| 建立／重發 | 已綁定或已有有效邀請時的條件、重複點擊、409、舊碼何時原子失效、撤銷與權限再驗證；未支援就保留停用，不把建立當成重發。 |
| 錯誤／安全 | 401、403、不可見 404、409 的正式 code；429／5xx／網路錯誤及可否重試；沿用正式 Cookie／CSRF，不把碼放 URL、儲存、日誌、分析事件或匯出。 |
| 綁定交易 | 家長端驗證、一次性消耗與逐 case 綁定交易由後端控制；同家長多孩與跨院所／撤權／多監護人的測試證據。 |

## 提交範圍

適合建立獨立 Commit，但應只逐項加入此次檔案；不要使用 `git add .`。開始時即存在的 integration-manifest.md 修改、init-0-to-04.generated.sql、07-01-medical-minimum-api-contract.md 及根目錄 git 不屬於本次，均未修改。

建議訊息：`feat(medical): add case parent binding invitation card with disabled API actions`
