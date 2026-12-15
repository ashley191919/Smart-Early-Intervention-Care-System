# 07 醫療端最終前端驗收

固定共同基準：09e5abf168a10c76c4956a4096033855a367b279（origin/codex/16-07-medical-final-integration）。交付分支：fix/07-medical-final-acceptance。

## 敏感資料

沿用 GET /api/cases/{caseId}/sensitive、StaffAuth.cookieFetch、後端稽核及原授權。只開放具 case.read、case.update、case.sensitive.read 的 CASE_MANAGER 主動揭露單欄；醫師、治療師不開放。一般 DTO 不變。null/省略的普通欄位不推論是否存在，顯示已隱匿（資料狀態未確認）；敏感回應明確 null/空值才顯示未提供。明碼只進被操作欄位的 textContent，不存瀏覽器儲存、日誌或報告。隱匿、離頁、背景分頁、權限變更及控制器重建會清除明碼並失效待完成請求。

隔離 Chrome：MedicalSensitiveAcceptanceBrowser.cjs，146 checks 通過；1440×900、390×844；個管師、醫師、治療師；預設無敏感查詢、逐欄揭露/隱匿、403/503/明確缺值、離頁晚回應、儲存及寬度檢查。每個 viewport 測試後恢復 1280×720。無 5191 連線或共享資料寫入。報告不含明碼。

5191 的實際授權、稽核落庫、資料內容及人工操作留待部署後使用者驗收；不以合成回應代替。

## 個案優先程度暫時隱藏

保留個案 priority 控制器、欄位及 view-model，使用 data-case-priority-ui 隱藏 Dashboard 中性標記、清單欄位、詳細上方資訊卡、編輯頁完整欄位（含星號）。清單排序文字改為最近更新，正式 API 本來就依最近更新排序。新增頁原本沒有 priority 欄位。上方資訊卡收為兩欄，編輯管理區收為單欄；窄版單欄。後續待辦 priority 控制、選項及讀寫完全保留。資產版本更新避免沿用快取。

MedicalPriorityAcceptanceBrowser.cjs：324 checks 通過，三角色、1440×900／390×844、五個頁面；Dashboard 正式提醒保留、通知鈴鐺仍隱藏、個案 priority 無可見入口、待辦 priority 選項保留，文件及主內容無橫向溢出。全為隔離合成 GET，無共享資料寫入。

## 追蹤摘要正式接線

聯絡摘要獨立 GET contact-records?page=1&pageSize=1，使用伺服器依聯絡日期、時間及識別碼的排序首筆；成功空陣列為待聯絡，三種 contactResult 映射為已聯絡／未接／需再次聯絡。列表翻頁不覆蓋摘要。預約摘要共用既有 appointments/current 查詢，不新增後端接口或重複摘要來源；有值為已預約、明確 null 為目前無有效預約。保存成功後重新查詢；無資料、載入中、無權限、查詢失敗分開顯示。離頁或個案/權限脈絡變更使舊回應失效。第三欄表單完成度維持現有 currentRound。

- MedicalTrackingSummaryAcceptanceBrowser.cjs：52 checks 通過；三角色、1440×900／390×844，首筆、跨頁、空資料、權限、失敗、載入、晚回應及新增聯絡／預約新增修改取消成功後重查。
- MedicalTrackingBrowser.cjs：173 checks 通過；1440×900／1024×768／390×844、原對話框邊界、預約異動 before/after、待辦 priority、來源限制、409／結果不明不重送及正式分頁。截圖為隔離合成資料，無揭露明碼；已目視檢查 1440×900 追蹤上方畫面。
- 相關 Node 單元/契約測試 8 檔共 123 tests 通過（API transport、nullable、預約、狀態 consumer、編輯保存、輪次、聯絡、Dashboard）。修正一個落後於共同基準的 case-edit 入口測試替身，驗證未登入不掛載及醫療人員不可取得編輯脈絡，未修改產品權限。
- RoundCompletionEvaluatorHarness：25 offline checks 通過，包含歷史 isRequired=false 的未取消任務仍須提交；CaseQuestionnaireWorkflowPolicyHarness：12 offline checks 通過，包含可信輪次條件與重複完成不重複轉態。皆非 DB／HTTP 驗收。

## 個案狀態與批次指派

MedicalWorkflowAcceptanceBrowser.cjs：44 checks 通過，1440×900／390×844。合成個案 NEW→TO_CONTACT→APPOINTED→WAITING_FORM，每步唯一合法下一狀態，狀態單獨保存透過 PATCH 與既有 CSRF，不產生基本資料 PUT；返回詳細頁同步狀態分類及三筆 MANUAL 歷程；WAITING_FORM 選單停用且沒有人工 FORM_COMPLETED 選項。批次同時選家長/教師、計數、1次 batch POST、同輪重複停用、確認輪次後鎖定、重新開放後仍保留重複限制均通過。未放寬前後端條件。

所有瀏覽器網路由 route 攔截至 .invalid origin 的合成回應；沒有存取 5191。未執行共同展示個案的 PATCH、batch、輪次 confirm/reopen、問卷提交或結果修改；帳號、既有結果、Excel 及分配關係均未操作。前端與流程測試不能代替正式部署端稽核落庫及跨連線持久化。

## 留待 5191 人工驗收

1. 狀態：CASE-39A55C31A6C148D29E3B7C318909C4D5 的有效權限、下一狀態、PATCH、詳細頁及歷程。
2. 指派：CASE-01A4840137FF4FDAA9AB52E533BA829C 的第1輪0任務情境；家長教師勾選、batch、重複、確認/重新開放規則。
3. 敏感欄位主動揭露與稽核、再次隱匿、離頁/登出清除；三角色正式帳號限制。
4. 聯絡及預約操作後摘要、表單完成度與自動 WAITING_FORM→FORM_COMPLETED、Dashboard 真實提醒。
5. SYNTH-ACCEPTANCE-07、synth-07-parent、parent-07@example.invalid 及 CASE-056D5412252A408CBEB6EFC36DFE7AAA 的既有結果與分配不作自動寫入測試。

本次未發現需要放寬權限或修改核心狀態／任務規則的問題。一般 API 不提供敏感欄位存在性，因此揭露前仍無法判斷真缺值；這是現有契約限制，不推論為未保存。
