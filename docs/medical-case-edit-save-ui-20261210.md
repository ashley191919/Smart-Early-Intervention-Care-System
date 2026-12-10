# 第七批人工驗收補充：編輯個案單一儲存入口

起點：`55d0514ac589a8063d8272899c8c10a387c55cc2`，沿用 `fix/07-medical-ui-restoration` 與既有 worktree。本文件取代前次交付中「常駐異動原因、重新載入按鈕、獨立狀態更新」的操作說明，其餘資料契約、聯絡人映射、遮罩與唯讀歷程保持。

## UI 與變更檔案

- `EarlyInterventionCare.Api/wwwroot/case-edit.html`、`css/case-edit.css`：恢復左側個案狀態、右側優先程度；移除原因輸入、獨立狀態送出／重查及額外 form。底部僅有「取消／儲存變更」。窄螢幕仍單欄。
- `js/medical-case-edit-controller.js`：單一 submit，保留原有基本資料、聯絡人唯讀映射及敏感資料遮罩；不再產生可見重新載入按鈕。舊狀態編輯控制器不再載入；追蹤紀錄的唯讀控制器完全未改。
- 新增 `js/medical-case-edit-save.js`：實際變更比對、獨立 PUT/PATCH 結果、部分成功保護、revision／衝突及重查協調。既有正式 API client、Cookie／CSRF transport 與業務轉移規則沒有修改。
- `tests/MedicalCaseEditSave.test.cjs`：新增單一入口協調測試；`tests/MedicalCaseEditBrowser.cjs`：更新本輪 UI 驗收。既有其他 mock 測試未修改。

## 正式狀態原因核對

`DTOs/Cases/CaseStatusContracts.cs` 的 `ChangeCaseStatusRequest` 只有 `NewStatus` 標記 `[Required]`；`Reason` 是 `string?`，無必填標記。`Controllers/CaseStatusController.cs` 與 `Services/Cases/CaseStatusService.cs` 原樣傳遞並保存 nullable reason，服務沒有非空驗證。

因此沒有新增原因視窗，PATCH 固定傳合法目標狀態與 `reason: null`，不自行產生原因。歷史紀錄仍可顯示先前的原因與自動流程 triggerSource。

## 儲存與恢復規則

- 初始正式 GET 載入基本資料及有權限讀取的狀態歷程；保留六種正式狀態。狀態選單只有目前狀態及允許的人工下一步；三種顯示分類另以說明文字呈現，不作 PATCH 值。
- 按「儲存變更」先驗證及比對實際差異。未修改不寫入；只改基本資料只 PUT；只改狀態只 PATCH；兩者都改時先 PUT，再於會話／權限仍有效且操作結果可判定時處理 PATCH。兩個呼叫不是原子交易，不做假回滾。
- PUT allowlist 沿用 `childName,birthDate,sex,address,revision`；不傳聯絡人、身分證、狀態或優先程度。主要聯絡人缺值不會覆蓋既有資料；優先程度仍顯示未提供並停用。
- 成功項目立即更新比較基準；400 等明確失敗保留該部分輸入，再次儲存只送失敗部分。例如 PUT 成功／PATCH 失敗不會再次 PUT，PUT 失敗／PATCH 成功不會重複 PATCH 或歷程。
- 409、結果不明或成功後重查失敗時，保留目前輸入與個別結果，下一次儲存先提示「重新查詢將取代未儲存欄位」。取消不查詢、不寫入且保留草稿；同意只 GET 最新資料，重新建立 revision 與比較基準，不自動重送任何寫入。使用者確認最新資料後才能再次修改儲存。
- 保存期間互鎖，防止重複送出；回應若屬舊身分／會話則丟棄。狀態在 PUT 重查期間已自動推進時，不再送出過時的人工 PATCH。
- 已成功但回應遺失的操作，重查後以正式目前資料重建基準，不盲目重送。Cookie／CSRF 或權限失效時沿用 StaffAuth 的清空／重新登入流程，並保留不含個資的獨立結果提示。
- 日期仍以純日期字串帶入與送出。沒有新增個案優先程度或聯絡人編輯契約，待 16。

## 必要定向驗證

```powershell
node --test tests/MedicalCaseEditSave.test.cjs tests/MedicalCaseEditRestoration.test.cjs tests/MedicalCaseEditCandidate.test.cjs tests/MedicalCaseStatusConsumer.test.cjs
$env:MEDICAL_PLAYWRIGHT_MODULE='C:/Users/Sy/.codex/tmp/medical-wiring-browser/node_modules/playwright'
$env:MEDICAL_EDIT_ARTIFACT_DIR='C:/Users/Sy/.codex/tmp/medical-case-edit-save-20261210'
node tests/MedicalCaseEditBrowser.cjs
git diff --check
```

- Node：41 項通過，包含未變更／僅 PUT／僅 PATCH／雙修改、兩種部分成功重試、409 重查、新 revision、成功後 GET 失敗、回應遺失但後端已套用、重複送出、舊身分回應、自動轉態競爭、六狀態／角色與權限、唯讀欄位排除與聯絡人遮罩。
- 瀏覽器：185 項檢查通過。1440×900、1024×768、390×844 無文件／主內容橫向溢出；桌機兩欄同列；長表單由主內容捲動，底部操作可達。沒有新增常駐原因、狀態按鈕或重載按鈕。涵蓋兩種部分成功、確認／取消重查、revision 更新、503 撤權與分別成功提示、取消返回、唯讀狀態歷程、缺值及時區。
- 臨時 viewport 設定於每個視覺案例結束時恢復 1280×720，然後關閉隔離 context。重查確認使用原生 confirm，瀏覽器測試分別接受／取消；沒有額外自訂對話框。
- 圖片位於 `C:/Users/Sy/.codex/tmp/medical-case-edit-save-20261210/case-edit-1440-{top,bottom,full}.png`；top/bottom 為實際 1440×900，full 僅為匯出全部內容暫時展開捲動區，截圖後立即還原。
- 均為隔離合成 API 驗證，未連線 MySQL、真實登入／病患資料或正式保存；不代表已完成實際院所整合驗收。

## 本機預覽與保留事項

`node tests/MedicalCaseEditPreviewServer.cjs` 會輸出可操作的編輯頁入口。沿用既有測試伺服器，僅以程序記憶體模擬正式 API 形狀，不代理後端、不建立真實登入／同意或持久化。重新啟動後合成資料重設。

- 沒有修改後端、資料庫、Migration、家長綁定、追蹤紀錄或前六批頁面。
- 原工作區不改動，修正限定既有 worktree。
- Dashboard 未提交的 `docs/medical-dashboard-ui-restoration-20261209.md` 保留且不加入本輪 commit；SHA256 仍為 `E11F2EA7D8B0FBE48AF1F4A47FBCACFDD887CCA82419345A5293302233D90E5C`。
- 建立獨立補充 commit；不 push、merge 或部署，交付後停止等待人工驗收。
