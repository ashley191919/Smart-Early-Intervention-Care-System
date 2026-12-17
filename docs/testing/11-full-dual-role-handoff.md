# 完整雙角色問卷及家長入口補修

新增角色的五份定義改為完整來源內容，兩種角色的 title、instructions、questions（含選項、順序、條件、必填設定）一致。SNAP-IV 26 題、克氏 14 題、基本資料 141 題、滿意度 38 題、學校問卷 63 題。

新增角色使用 dual-role-full-v1；既有來源角色版本不改。同步 catalog，沿用現有 SyntheticQuestionnaireImport，不修改資料庫結構或後端程式。仍須由整合者確認跨角色使用範圍，不代表院方核定。

家長入口 loadDefinition 原本在共用欄位驗證後，仍強制每題 options 為陣列；已補修並更新兩個 HTML 入口的快取版本。選擇題與舊格式驗證保留。

## 驗證

`node --test tests/ParentStructuredDefinitionFlow.test.cjs tests/StructuredFormFields.test.cjs tests/ParentMvpFrontend.test.cjs tests/TeacherDraftClient.test.cjs`：50 項通過。涵蓋十種角色定義、五組完整內容與渲染 HTML 一致、家長清單開啟處理、63 題學校問卷草稿讀回與提交回執的隔離傳輸測試，以及既有教師草稿測試。

本機空白表單頁已確認完整 63 題可顯示。未向共同資料庫保存或提交，未重新部署5191。

## 整合注意

1. 保留歷史 dual-role-tech-v1 與其任務／答案，不覆寫快照。
2. 依既有安全匯入流程匯入新版目錄，新增角色應建立 synth-dual-role-full-v1。
3. 確認 API 建議指派版本與發布時間；新任務指派完整版本。
4. 已指派舊版的任務不會因更新 JSON 自動換題。由有權限的人員依既有規則取消未提交舊任務並重新指派；已提交任務保持歷史版本。
5. 部署後用有效家長及教師授權實測開啟、草稿、提交及Excel。醫療端聯絡人與個案狀態不在本次修改內。
