# 五份表單整合交接

更新：2026-12-01。本輪補上三份使用者提供的空白表單，既有 SNAP／克氏題目與選項不改寫。

## 表單與來源

| Code | 填答角色 | 欄位 | 原始來源 |
|---|---|---:|---|
| SNAP_IV | 家長（本次合成任務）；既有教師入口保留 | 26 | 既有 teacher-workspace.js 原題與選項 |
| CLANCY | 家長（本次合成任務）；既有教師入口保留 | 14 | 既有 teacher-workspace.js 原題與選項 |
| FJUH_INTAKE | 家長 | 141 | 輔仁大學附設醫院 早療評估個案基本資料(給家長版夾).pdf，5 頁 |
| FJUH_SATISFACTION | 家長 | 38 | 輔大醫院早期療育兒童家長對早期療育服務滿意度調查表_20220831.pdf，2 頁 |
| FJUH_SCHOOL | 教師 | 63 | 自編學校行為問卷_FJUH_20260930.xlsx，題目工作表 |

141 是基本資料表拆開後的輸入控制數，不是醫學量表題數。基本資料保留九大部分、三段照顧史、兩段就學史、家族／生育／疾病史及生活自理。滿意度包含 7 題聯合評估、14 題療育評分，另含基本資料等 17 欄。學校問卷保留原表範疇一 21 題、範疇二 20 題、範疇三 19 題，以及三段選填補充觀察。

每份 JSON 包含 sourceReference、sourceSha256、固定 questionId、來源版本、角色與原題目／選項。Excel 小結要求的頻率值維持 1 總是、2 經常、3 有時、4 很少、5 從不；未新增總分、臨床切點或診斷。原資料型態轉錄有標點／換行正規化；正式發布仍應由表單負責者核對。原始檔未覆寫，也未上傳含個資的填寫資料。

## 操作入口

- `/questionnaire-library.html`：五份空白表單。可實際輸入與檢查內容；沒有登入任務時，不提供保存或提交成功提示。
- 家長登入後的指定任務：SNAP、克氏、基本資料、滿意度。結構化表單由任務清單轉至 `/structured-questionnaire.html?role=parent&taskId=<UUID>`。
- 教師仍先驗證授權；只有授權內的學校任務會轉至相同填答頁的 teacher 模式。直接改網址不能取得其他 Case／家長任務。
- 未於本院接受療育者，滿意度後 14 題隱藏並免填；未曾接受療育者，基本資料第七部分的後續療育欄位免填。
- 題目本身沒有明示必填的背景／病史欄位採選填，不補假值。基本表姓名與填寫日期、評分及頻率題採必填；平台填表人、日期及家長關係仍依既有提交要求。這是技術候選設定，正式必填規則需表單負責者確認。
- 背景資料作為該份填答答案保存，不自動覆寫正式 Case、Guardian 或醫療診斷。

## 儲存契約

Snapshot 明確標示 `schemaVersion: forms-v2`；舊快照繼續採原單選驗證，未放寬 SNAP／克氏原本的提交規則。

沿用 `{questionId, optionValue}`：單選保存原選項值；多選保存依選項順序正規化的 JSON 字串陣列；文字、日期 yyyy-MM-dd、數值以字串保存。各個新欄位有固定題號，不塞入全域 observation。伺服器核對型態、長度、未知題號、重複答案、合法選項與跳題；不接受送入隱藏條件題的答案。

共用 QuestionnaireAnswerValidator 加入明確 opt-in 的 StructuredFormValidator。Teacher Workspace DTO 只新增可選 definition，既有 UI 與授權碼／Session 仍保留。修正教師草稿 record 的 Required 註解位置，使 MVC constructor binding 可用；不改變 ExpectedRevision 必填要求。

家長 MVP 仍採明確 taskId 白名單，新增 `ParentMvp:AdditionalTaskIds`，且每次仍查 PARENT 角色、綁定、院所、Consent、作者與版本。沒有改成任意 taskId 可讀寫。

沒有修改 Entity、DbContext、Migration 或 Snapshot。答案仍存既有 JSON 欄位。

## 本輪驗證

- Node：525 PASS、0 FAIL、0 SKIP（包含新增欄位、型態、跳題與轉義測試）。一次併行執行有 worker 檔案測試失敗，單檔重跑通過；最終用 concurrency=1 完整通過，未放寬斷言。
- 結構化伺服器驗證：47 PASS、0 FAIL。
- 既有問卷 Phase 2-2：158 PASS，含草稿、scope、revision、idempotency、rollback。
- 空白表單 Edge：30 PASS，涵蓋三份原表的填寫控制、滿意度跳題、內容檢查及返回表單清單。1440×900／390×844／768×1024 均無橫向溢出，臨時 viewport 已還原。
- 獨立 MySQL 基線：42 PASS；基線重啟 3 PASS。
- 新表單 HTTP／MySQL：37 PASS；重啟查回 7 PASS（含 migration 計數）。家長基本資料與滿意度已保存、提交、同 key 重送查原回執；家長不可讀學校任務；教師 60 題及三段觀察可保存、提交。
- 真瀏覽器＋Kestrel HTTPS＋合成 MySQL：23 PASS，完成合成 OTP→綁定→同意→從「我的問卷」開啟兩份表單、保存草稿、重開、提交及重新查看回執，以及教師授權→學校問卷草稿／重開／提交／回執。其後新程序重啟查回再 7 PASS。
- 本輪瀏覽器信件為合成 delivery，未重寄使用者真實信箱；HTTPS 測試僅在獨立無頭瀏覽器對臨時 localhost 憑證例外，不修改產品 TLS 驗證。

證據：`docs/evidence/forms-20261201/`。各數字是不同驗證層，不代表同數量的獨立臨床情境。

## 啟動與共同部署

```powershell
# 僅建立自己的 TEMP 合成庫；不使用任何組員 Staging 憑證
python -u tests/RunParentMvpAcceptance.py --interactive --forms --mysql-port 33377 --https-port 5396 --smtp-recipient "<已核准信箱>"

# 可重跑的全自動合成瀏覽器驗收
python -u tests/RunParentMvpAcceptance.py --browser --forms --mysql-port 33378 --https-port 5397
```

互動站提供 `/questionnaire-library.html`、家長登入及四份合成家長任務。教師合成驗收可從 `/_acceptance/school-invitation` 取得測試授權；這個輔助路由僅在 tests，教師端仍需原驗證 API。教師驗收仍受既有 Development／固定合成 Case Gate 限制，不宣稱正式教師身分與家長發放授權流程已上線。OTP、教師 code、token、SMTP 秘密不放證據或 Git。

共同主機維護者需將 JSON 匯入共用問卷服務為新的不可變 Version，固定 PARENT／TEACHER、來源與必要審查，再依正式指派流程建立 Task；不得直接執行測試 Seed 或改既有已發布快照。本輪合成安裝器僅操作新 TEMP 庫，沒有提供正式 Migration，也沒有繞過既有授權。

醫療端 API 指派入口目前仍由共同契約維護者接線；本次只加空白表單檢視連結，未開放沒有後端驗證的正式指派。共同 Host、臨床核准、真家長教師授權與 Excel 新表單匯出需另行驗收。左側醫療導覽與 Dashboard 不修改。
