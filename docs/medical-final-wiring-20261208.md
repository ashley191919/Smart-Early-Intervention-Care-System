# 醫療端最後兩組前端接線

- 分支：feature/07-medical-final-wiring；固定共同基準 bd525fba37dd4cfd5d01ffb16fdbeb778417fdc1。
- 上輪 aed21c4 已為固定基準祖先，未重複 cherry-pick。Fetch 的遠端已到 d0043b2，本輪未納入該後續版本。
- 評估分配沿用既有 Adapter／Controller／HTML／CSS：正式候選人搜尋分頁、跨頁多人／零人選取、分配、調整、撤銷、歷程、Directory 實際姓名／專業／專長、read/manage 分離、409 重查且不重送。DTO 未提供的失效人員詳細資料保留正式識別碼，不使用 Demo 補足。
- 輪次由 completion.currentRound 讀取；revision 來源是 CurrentAssessmentRoundDto（Case revision），不是人員分配 revision。初始欄位預設 1；null 時不自行建立或推定輪次。
- next／confirm／reopen 僅 POST expectedRevision；取消僅 POST reason，保留 Task 並顯示正式取消者／時間／原因。form.assign 控制寫入；確認後須先 reopen 才能追加或取消。FORM_COMPLETED／COMPLETED 不開放輪次操作；前端也不取消已提交、歷史輪次或已確認輪次的任務。
- 指派頁分列當輪任務、歷史任務、當輪完成度及原跨輪次統計。每次成功／409 後查詢正式資料；完成度重查亦讀取個案狀態／可授權的狀態歷程。狀態僅採正式 API，不在前端計算或 PATCH 完成狀態。
- 50 項受影響 Adapter／HTTP 契約定向測試通過；評估分配 35 項、評估輪次 54 項 Chrome 隔離瀏覽器檢查通過（1440×900、390×844，結束前還原 viewport）。瀏覽器僅攔截 .invalid HTTPS synthetic fixtures；HTTP 契約測試只使用 loopback 合成回應。
- Build 0 警告／0 錯誤；Publish、靜態資產一致性與 diff --check 通過。未重跑前輪完整測試；未連線共同 MySQL／展示個案，未執行 Migration、修改後端、授予正式 Permission 或 push。

## 仍需 16 處理的固定版本缺口

- 固定版 QuestionnairesController 的正式 POST tasks 仍僅檢查個管師／院所，未透過 form.assign Permission 授權。前端已加 form.assign Gate，但不能替代後端授權；需 16 補強正式寫入入口。
- 固定版 AssessmentRoundService.CancelAsync 未檢查任務是否為當前輪次、當輪是否已確認及個案終止狀態。前端依本輪需求限制入口，仍需 16 在交易內強制相同限制，避免直接 API 或競爭時繞過。
- 正式測試權限、合成人員、展示個案與跨模組／MySQL 持久化驗收由 16 另行提供；本輪測試不代表已驗證該正式環境。
