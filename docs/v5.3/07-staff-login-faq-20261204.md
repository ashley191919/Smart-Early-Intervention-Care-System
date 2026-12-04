# 醫療專用登入頁 FAQ 與 Dashboard 回歸

日期：2026-12-04。來源 feature/medical-backend，基準 bf26a5b。

## 變更

staff-login.html 的空 FAQ 連結改為 type=button，使用原生 modal dialog。沿用共用登入頁的 dialog-header、close-button、背景遮罩與圓角風格；樣式限定於醫療 FAQ，未載入會改變整頁的 login.css。原登入欄位、間距、配色與登入程式保持原樣。

六項內容：醫療登入、單位代碼、帳號取得、登入失敗、忘記密碼、家長／教師入口。忘記密碼指引聯絡院所管理人員，沒有聲稱自助重設或發送服務已提供。

支援 Enter 開啟、關閉按鈕、完成按鈕、原生 Escape、Tab／Shift+Tab 循環及關閉焦點返回。開關視窗不清除登入欄位。加入靜態打包 manifest 避免漏帶 JS。

Dashboard HTML／CSS／JS、後端六狀態及優先排序完全未改；不新增統計 API。

## 實際驗證

- node tests/StaffLoginFaqBrowserSmoke.cjs：PASS。獨立 Edge headless＋靜態 loopback Host，沒有正式登入或資料庫。
- 1440×900：文件 1440×900；dialog x=440..1000、y=47.89..852.11；完成按鈕 y=775.11..823.11。
- 390×844：文件 390×844；dialog x=19.5..370.5、y=16..828；內容在 dialog 內捲動，完成按鈕捲入後 y=754.97..806.97。
- 六題、鍵盤開啟、兩個關閉入口、Escape、焦點循環與返回、欄位保留、無 JS exception 均通過。已目視檢查桌面／手機截圖。
- 測試 finally 還原 viewport，關閉獨立瀏覽器與 Host。
- 最終瀏覽器輸出與截圖：本機 TEMP/staff-faq-browser-z1HCTH/results.json、faq-1440.png、faq-390.png、faq-bottom-390.png、login-1440.png、login-390.png。
- Dashboard 既有 MedicalDashboardReminders.test.cjs 的 10 項篩選／排序／API 隔離回歸通過；全部前端回歸見同階段家長綁定候選驗收文件。

沒有修改登入 API、Cookie、JWT、CSRF、角色、資料庫、Migration 或其他既有未提交成果。此為 FAQ／版面驗收，不宣稱正式醫療登入整合驗收。
