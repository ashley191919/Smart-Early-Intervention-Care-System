# 11 表單定義相容性修正及唯讀調查

開發基準：7e38eac7b1521fc056e05d05712fed4abe866020。

## 本次修正

非選擇題允許省略 options；若有提供 options，仍須是格式正確且值不重複的陣列。選擇題仍要求非空選項，保留文字長度、數值範圍、答案及未知題型驗證。更新兩個入口的欄位腳本快取版本。

未修改問卷內容、版本快照、後端、權限或資料庫。五份新增角色定義仍屬合成技術驗收用途。

## 驗證

- `node --test tests/StructuredFormFields.test.cjs tests/TeacherDraftClient.test.cjs`：24 項通過。
- 涵蓋十種角色定義、五份新增版本文字題渲染、已存文字讀回、答案擷取、超長文字及不合法選項拒絕。
- `tests/StructuredFormsLiveBrowser.cjs`：4 項通過、1 項既有失敗；失敗測試固定要求 CSS 快取名稱為 20261206，但基準已是 20261214-mobile-drawer。本次未更動 CSS 或該測試。
- 以上為本機自動化驗證，未在共同環境實際儲存或提交；部署後須以有效任務驗收家長／教師開啟、草稿保存與讀回、正式提交。

## 第 1 項：個案狀態（唯讀）

`medical-case-model.js` 將 NEW、TO_CONTACT 分類為待聯繫，APPOINTED、WAITING_FORM、FORM_COMPLETED 分類為進行中，COMPLETED 分類為已完成。分類不等於實際狀態。

前後端一致允許 NEW → TO_CONTACT → APPOINTED → WAITING_FORM；問卷完成後自動 WAITING_FORM → FORM_COMPLETED，再人工 FORM_COMPLETED → COMPLETED。

編輯頁只加入目前狀態及合法下一狀態；需同時具備 case.status_history.read、case.status.update，且成功載入狀態資料，才會加入下一狀態。截圖中的收合選單只顯示「新建」，不足以證明沒有「待聯繫」選項。若展開確實只有一項，請 07／16 核對當次登入權限、GET 個案及 status-history 請求，不能直接改成任意跳轉三種分類。

## 第 4 項：既有聯絡人（唯讀）

GET /api/guardians 限個管師、同院所，前端逐筆驗證後才顯示清單。已重現格式落差：CaseGuardianService 對非十碼電話回傳全星號 ******，但 medical-case-create-adapter.js 的 guardianDto 要求 /^09[\d*＊○●]{8}$/，因此全星號回應會拋 INVALID_RESPONSE，任一筆失敗即整頁不顯示。

以相同 DTO 重現：0912****** 可通過、****** 被拒絕。這是確定存在的格式不相容，尚未取得使用者當次 API 回應，不能認定為現場唯一原因。建議 07／16 核對 HTTP 狀態、每筆電話遮罩格式及 revision 等欄位；勿回報或記錄完整個資。

本次沒有修改以上兩項醫療端檔案或資料。
