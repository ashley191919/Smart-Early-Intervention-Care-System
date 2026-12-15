# 07 醫療端最終前端驗收

固定共同基準：09e5abf168a10c76c4956a4096033855a367b279（origin/codex/16-07-medical-final-integration）。交付分支：fix/07-medical-final-acceptance。

## 敏感資料

沿用 GET /api/cases/{caseId}/sensitive、StaffAuth.cookieFetch、後端稽核及原授權。只開放具 case.read、case.update、case.sensitive.read 的 CASE_MANAGER 主動揭露單欄；醫師、治療師不開放。一般 DTO 不變。null/省略的普通欄位不推論是否存在，顯示已隱匿（資料狀態未確認）；敏感回應明確 null/空值才顯示未提供。明碼只進被操作欄位的 textContent，不存瀏覽器儲存、日誌或報告。隱匿、離頁、背景分頁、權限變更及控制器重建會清除明碼並失效待完成請求。

隔離 Chrome：MedicalSensitiveAcceptanceBrowser.cjs，146 checks 通過；1440×900、390×844；個管師、醫師、治療師；預設無敏感查詢、逐欄揭露/隱匿、403/503/明確缺值、離頁晚回應、儲存及寬度檢查。每個 viewport 測試後恢復 1280×720。無 5191 連線或共享資料寫入。報告不含明碼。

5191 的實際授權、稽核落庫、資料內容及人工操作留待部署後使用者驗收；不以合成回應代替。
