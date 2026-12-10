# 醫療端第七批：編輯個案恢復與狀態入口整合

## 範圍及基準

- 沿用 `fix/07-medical-ui-restoration` 及既有 worktree，起點 `7fcb13d61ce82dc2f915cc653d0fe121247a9987`。
- 依使用者兩張原始截圖、設計參考 `349500767d598c65cf7d0cef76bb2f2584b582c8` 恢復既有卡片、欄位順序、配色與操作位置。沒有重跑完整歷史調查。
- 未更動後端、資料庫、Migration、家長綁定或其他追蹤功能。第五批共用遮罩模型與前六批頁面保留；追蹤區僅將既有狀態控制器改為唯讀歷程。

## 實作及資料流

- `case-edit.html`、`css/case-edit.css`：三張原始資料卡、兩欄及窄螢幕單欄布局；管理資訊內使用原本狀態欄，增加狀態專用原因、送出及重新查詢。底部「取消／儲存變更」及上方返回連結保留。
- `js/medical-case-edit-api.js`：GET 接收正式個案資料；主要聯絡人立即經既有 `MedicalCases.primaryContactView` 投影，只保留第五批同規則的遮罩姓名、手機、Email 與正式關係。未知／缺少聯絡人不套 fixture。
- `js/medical-case-edit-controller.js`、`js/case-edit.js`：帶入聯絡人，保持唯讀及原因說明；身分證維持遮罩唯讀。姓名、日期、性別、地址仍沿用既有 case.update 授權編輯範圍，未新增敏感資料解遮罩接口。
- PUT 僅送出 `childName,birthDate,sex,address,revision`；不傳 `primaryContact`、聯絡人欄位、身分證、優先程度或狀態。空聯絡欄位不可能透過本頁 PUT 覆蓋既有聯絡人。空地址仍沿用原契約明確傳 null。
- 出生日期以 `YYYY-MM-DD` 原字串帶入與送出，未轉成本地時間。
- `js/medical-case-edit-status-controller.js`：沿用正式狀態 client 與操作 store，GET 個案及歷程確認後才允許操作。顯示分類單獨標示；select 使用六種正式狀態中的「目前狀態及當下允許的下一步」，不以三種分類值送出。
- 人工轉移僅 `NEW→TO_CONTACT→APPOINTED→WAITING_FORM` 與 `FORM_COMPLETED→COMPLETED`。WAITING_FORM 交由問卷完成流程；COMPLETED 沒有人工操作。僅 CASE_MANAGER 且具 case.update、case.status_history.read 及 case.status.update 權限可由本頁改狀態，後端仍負責院所與個案授權。
- PATCH `/api/cases/{caseId}/status` 僅送 `newStatus,reason`，原因採現行正式契約選填，原樣保存；未擅自加入 expectedRevision。後端沿用現有交易鎖及轉移驗證。狀態 PATCH 現行契約沒有 revision 輸入；不能宣稱已具跨 PUT/PATCH 的共同版本交易。
- PUT 與 PATCH 使用不同 form、按鈕、回饋與請求；任何一方失敗均不回滾或宣稱另一方失敗。送出期間互鎖，沒有自動雙寫。PATCH 確認成功時保留未存基本資料輸入，停用基本儲存並要求重新載入；PUT 保留 revision 與 409 衝突處理。
- 狀態衝突／不確定結果禁止直接重送，需明確重查。503、403 等仍觸發既有 StaffAuth 撤權及清空資料；頁面補上不含個資的獨立結果提示，重新登入查詢後才可操作。已確認基本資料／狀態保存但後續 GET 失敗，明確提示「已儲存，但重新查詢失敗」。
- `js/medical-case-status-controller.js`：追蹤紀錄僅保留目前狀態、時間、前後狀態、triggerSource、原因與歷程分頁。移除大型修改表單，不改其他追蹤區域。

## 定向驗證

```powershell
node --test tests/MedicalCaseEditRestoration.test.cjs tests/MedicalCaseEditCandidate.test.cjs tests/MedicalCaseStatusConsumer.test.cjs tests/MedicalPrimaryContact.test.cjs
$env:MEDICAL_PLAYWRIGHT_MODULE='C:/Users/Sy/.codex/tmp/medical-wiring-browser/node_modules/playwright'
$env:MEDICAL_EDIT_ARTIFACT_DIR='C:/Users/Sy/.codex/tmp/medical-case-edit-20261210'
node tests/MedicalCaseEditBrowser.cjs
git diff --check
```

- Node 35 項通過；既有編輯／狀態定向基線為 22 項通過，沒有修改既有 mock 測試。
- 瀏覽器 158 項檢查通過：正式路徑之合成 GET/PUT/PATCH，涵蓋資料映射、唯讀欄位排除、聯絡人不覆蓋、CSRF、六種狀態合法選項、無法人工完成問卷、不同角色／權限、各自成功／失敗、409 與重新查詢、503 撤權後重新驗證、儲存取消返回、唯讀歷程與分頁。
- viewport：1440×900、1024×768、390×844；文件與主內容皆無橫向溢出，長表單在主內容捲動且按鈕可達。未新增對話框。美西與 UTC+14 時區生日不偏移。每個測試結束先恢復 1280×720，再關閉隔離 browser context。
- 圖檔：`C:/Users/Sy/.codex/tmp/medical-case-edit-20261210/case-edit-1440-{top,bottom,full}.png`。top/bottom 為實際 1440×900；full 僅在截圖時展開捲動區以匯出全部內容，寬度仍 1440，截圖後立即移除暫時樣式。
- 本輪未連線 MySQL 或真實帳號，沒有正式病患資料驗收、正式保存或全系統驗收宣告。既有其他 case-edit mock 問題未擴大調查或修改；隔離 fixture 對齊現行 PUT 回應與重新 GET 行為。

## 本機操作入口

```powershell
node tests/MedicalCaseEditPreviewServer.cjs
```

開啟輸出的 `/case-edit.html?source=api&caseId=20000000-0000-4000-8000-000000000001`。這是隔離的合成 UI 驗收入口，透過正式前端路徑與 CSRF transport 測試互動，無代理正式後端、無正式登入／同意、無 DB 或持久化。PUT/PATCH 僅存在該程序記憶體，重啟即重設；取消返回可查看合成狀態歷程。未定義接口安全回 503。

## 尚待 16

- 主要聯絡人正式編輯契約、敏感資料查閱及授權／稽核範圍；目前僅顯示既有獲授權 GET 的遮罩投影，無解遮罩或修改。
- 正式個案優先程度欄位、可選值、權限及讀寫契約；目前顯示「未提供」、停用，不使用待辦優先程度。
- 任何需要將狀態與基本資料共同 revision 協調的契約須由後端確認，本輪保留現有各自的正式契約，沒有擴充 API。

## 工作區保留

- 既有未提交 `docs/medical-dashboard-ui-restoration-20261209.md` 保留且不加入本輪 commit；SHA256 `E11F2EA7D8B0FBE48AF1F4A47FBCACFDD887CCA82419345A5293302233D90E5C`。
- 原始工作區 `C:/Users/Sy/source/repos/Smart-Early-Intervention-Care-System` 的 `feature/medical-backend`（`832aa4aa8695632032de3ed3bc3a9c5585860bda`）與既有修改／未追蹤檔案保留；所有寫入限定既有修正 worktree。
- 僅建立本輪獨立 commit，不 push、不 merge、不部署；完成後等待人工驗收。
