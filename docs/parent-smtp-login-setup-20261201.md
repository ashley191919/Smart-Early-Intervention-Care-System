# 家長 Email OTP 真實寄信接線

日期：2026-12-01。這批接線不需等待其他醫療／問卷模組完成，但登入仍需包含 User Email 與 OTP Challenge 表的相容家長 Schema。不得拿僅有醫療六筆 Migration 的資料庫直接當作已相容。

## 已實作

- 重用既有 MailKit ParentEmailSender 與 TLS SMTP transport，接入新版 IParentOtpDelivery；套件固定 MailKit 4.18.1。
- `ParentMvp:DeliveryMode` 預設 `Synthetic`，只接受 `.invalid` 的 SyntheticEmail。
- 明確設為 `Smtp` 時，使用 `ParentMvp:ApprovedEmail` 指定一個核准真實信箱。其他信箱拒絕，沒有自動註冊或放寬家長帳號／院所檢查。
- OTP 仍由可信後端產生，5 分鐘有效、單次使用、最多 5 次嘗試、60 秒寄送間隔；資料庫保存 HMAC，不保存或列印驗證碼。
- SMTP 僅允許 465 隱含 TLS 或 587 STARTTLS，使用平台憑證驗證；不降級明文、不自動重寄、不回傳原始 SMTP 例外。
- 驗證仍要唯一、ACTIVE 的 PARENT 帳號與 ACTIVE 院所，綁定仍需指定邀請；寄到信不等於擁有孩子資料存取權。
- 為配合真實信箱，邀請發放使用同一份核准登入信箱設定，並未修改資料表或 Migration。

## 共同 Host 設定

使用 User Secrets、環境變數或部署秘密儲存，勿填入 Git／群組：

```text
ParentMvp:Enabled = true
ParentMvp:DeliveryMode = Smtp
ParentMvp:ApprovedEmail = <核准收信信箱>
ParentMvp:OtpHmacKey = <持久保存的 32-byte Base64 隨機秘密>
Email:SmtpHost = <SMTP 主機>
Email:SmtpPort = 587 或 465
Email:Username = <SMTP 帳號>
Email:Password = <SMTP 專用憑證>
Email:FromAddress = <允許的寄件人>
Email:FromName = 早療智慧動態照顧系統
```

同一 Host 的多程序／重啟必須沿用安全保存的 HMAC Key，不能每次隨機換 key。傳輸模式不自動開放家長模組，請保留原 Enabled gate、HTTPS、同源 Origin、限流、資格及同意檢查。

Program 的修改只有替換寄送 DI 註冊為 AddParentOtpDelivery，並保留既有驗證服務。共同主機維護者需逐項整合，不能整檔覆蓋 Program。家長頁面讀取 `/api/parent/auth/email/request` 與 `/verify`，Request／Response DTO 不變。

## 本機獨立驗收

本機已有 UserSecretsId 對應的 Email 設定，可執行：

```powershell
python -u tests/RunParentMvpAcceptance.py --interactive --smtp-recipient "<核准信箱>"
```

- 只建立新 TEMP datadir、新合成資料庫、loopback MySQL 33376 及 HTTPS 5395，不使用組員的 Staging 或其憑證。占用時停止而非接管現有資料庫。
- 預先跑 42 項合成 API 與 3 項重啟驗證後，另外建立 manual 資料庫，將唯一測試家長／Guardian 設為指定收件信箱。
- SMTP 憑證直接讀取原專案本機 User Secrets，不複製進啟動腳本或證據。只有使用者按取得驗證碼才會寄信；這次另有一次明確指定收件人的 HTTP 寄送驗收。
- 開啟 `https://localhost:5395/?role=parent`。本機沿用現有 ASP.NET 開發憑證；是否受信任與真 SMTP TLS 驗證為不同事項。工具未新增全域憑證信任或停用產品憑證驗證。
- SMTP 模式沒有 `/_acceptance/mailbox` 路由。信箱中的碼必須對應本次頁面請求；若先收到 API 連線測試信，請等待寄送間隔後在頁面取得新碼。
- 需要繼續測試綁定時，合成測試專用的 `/_acceptance/invitation` 可建立一次性邀請；該輔助端點只存在測試 Harness，不加入 Program。
- Ctrl+C 只關閉此工具建立的 API／MySQL；下次執行建立全新環境，不代表共享部署。

## 本輪證據與限制

- API Release Build：0 warning、0 error。
- `dotnet run --project tests/ParentSmtpDelivery/ParentSmtpDelivery.csproj -c Release`：19 PASS、0 FAIL（錄製 transport，不寄外部信）。
- 獨立 MySQL：42 PASS、0 FAIL；重啟查回 3 PASS、0 FAIL。
- 指定真實收件人 SMTP request：HTTP 200，SMTP server accepted；不等於已確認收件匣送達。
- SMTP 模式測試查碼路由：404；其他信箱：503 EMAIL_LOGIN_UNAVAILABLE。
- 收件匣送達及使用者手動輸入驗證碼登入，待收件者確認，不假稱已通過。
- 這是單一核准信箱的接線驗收。尚未變成任意 Email 自助註冊，也不宣稱共同 Host、院方同意政策、正式完整資格交易協定已完成。
