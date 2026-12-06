# 家長綁定隔離頁面控制器

日期 2026-12-06；來源 feature/medical-backend / 7490c60。沿用既有卡片與 951f592 候選 consumer，未修改後端或產品卡片。

## 實作

medical-parent-binding-controller.js 以顯式 enabled=true 掛載既有 MedicalParentBinding.mount 產生的卡片；預設 inert。產品兩張詳細頁沒有載入候選 API 或控制器，也未變更正式核發／複製按鈕的停用狀態。

隔離流程：核發成功呈現 invitationCode 轉換後的 code、臺灣時間有效期限；每秒重查呈現及複製可用性，過期後移除畫面明碼並禁止複製。核發成功不推定家長已綁定。Pending 防重、成功不重送、409/結果未知鎖住再次核發；401/403/404 禁止再次按核發，需有效身分／個案 context 改變後重新處理。所有錯誤使用候選 consumer 的安全訊息，不顯示後端原文。

監聽 document 與 window 的 staff-authenticated、staff-permissions-changed、medical-case-context-changed，重新檢查 caseId/guardianId/sessionKey/角色，context 改變清除狀態；pagehide、登出及 dispose 清明碼，停止/移除 lifecycle。sessionKey 必須是可信身分世代識別，不能用 JWT/Cookie。沒有 localStorage/sessionStorage，重新整理不回復明碼、也不自動核發。既有有效邀請的查詢／重發尚待契約，不能據此自動重試。

## 測試

- MedicalParentBindingController.test.cjs：1 項預設停用及產品頁面不載入候選接線檢查。
- 既有 MedicalParentBindingCandidate.test.cjs 15 項及 MedicalParentBinding.test.cjs 5 項均保留。
- node tests/MedicalParentBindingControllerBrowser.cjs：PASS；Edge headless、真實 case-detail.html 經獨立測試 Host 移除原 Demo/登入處理器後，顯式載入候選模組。Mock HTTP 不是 ASP.NET/MySQL，沒有正式憑證。1440×900 與 390×844 核發/複製/期限/雙擊/錯誤/清除/重整通過，文件無橫向溢出；已目視檢查截圖。
- 最近控制器截圖：TEMP/medical-candidate-browser-p18IwI/binding-success-1440.png、binding-success-390.png。
- node tests/MedicalParentBindingBrowserSmoke.cjs：原兩詳細頁×Demo/API×桌面/手機共 8 組 PASS；正式卡片停用，零邀請 API；TEMP/medical-binding-browser-CbmNWc。
- 所有 Browser finally 還原 viewport、關閉獨立瀏覽器與 Host。測試工具 MedicalCandidateBrowser.cjs 供後續隔離頁面重用，不編入產品資產。

## 待確認

共同 v2 完整固定 SHA、951f592 候選 ACK、SyntheticEmail/Email allowlist 差異、可信 Case Scope、綁定狀態查詢、重發/撤銷、明碼只回一次與重新整理處理方式、共同 HTTPS/隔離 MySQL 核發→家長兌換驗收。未確認前不正式啟用。

本階段不改 API/Session/Cookie/JWT/CSRF/Permission/Schema/Migration，不 push，不納入原有 26 個未提交檔案。
