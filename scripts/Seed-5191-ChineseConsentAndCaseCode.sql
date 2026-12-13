-- Run only against the 5191 synthetic acceptance schema. The operator supplies the
-- independently verified server UUID in @earlycare_preview_server_uuid in this session.
SET NAMES utf8mb4;
SET @earlycare_preview_target =
    DATABASE() = 'earlycare_parent_acceptance_d7965899'
    AND @@server_uuid = @earlycare_preview_server_uuid
    AND EXISTS (SELECT 1 FROM cases c JOIN organizations o ON o.organization_id = c.organization_id
        WHERE c.case_id = '16000000-0000-4000-8000-000000000111'
          AND o.code = 'SYNTH-RBAC-11'
          AND c.case_code IN ('SYNTH-ACCEPTANCE-11', 'CASE-2026-011'))
    AND NOT EXISTS (SELECT 1 FROM cases
        WHERE case_code = 'CASE-2026-011' AND case_id <> '16000000-0000-4000-8000-000000000111');

SET @earlycare_consent_title = '合成驗收用－早期療育評估問卷資料使用同意書';
SET @earlycare_consent_body = '本文件僅供專題合成展示及驗收，內容尚非院方正式核定文件，禁止用於真實病人資料蒐集。

一、蒐集單位
輔仁大學附設醫院兒童發展評估暨療育中心。資料使用或權利行使事宜，請洽中心，聯絡電話 02-8512-8888 分機 22337。
二、蒐集目的及資料類別
為辦理兒童早期療育評估、聯繫安排與後續照護，蒐集兒童基本資料、家長或法定代理人的聯絡方式及與兒童的關係、問卷答案、填答進度及同意紀錄。經家長另行選擇邀請教師時，增列教師就指定問卷提供的校園觀察。
三、使用期間、地區、對象及方式
在臺灣以電子方式處理資料，供依職務授權的醫療照護人員於評估及後續照護所需範圍內查閱。資料於上述目的所需期間及法令要求的保存期間內保留。受邀教師只可存取指定的填答任務與填答所需資訊。家長可查看教師問卷的完成狀態，教師逐題答案由獲授權的醫療團隊查閱。
四、個人資料權利
您可向蒐集單位請求查詢、閱覽、製給複製本、補充或更正資料，或依法請求停止蒐集、處理、利用或刪除。您可在家長工作台調整教師參與選項，或向承辦窗口提出申請。
五、選擇與不提供資料的影響
您可選擇是否提供資料。若未同意問卷資料使用，將無法透過本系統填寫或提交問卷，請聯絡承辦窗口了解其他作業方式。教師填答由您另行選擇，是否邀請教師不影響家長填答。';
SET @earlycare_consent_id = '375425f6-f604-48dd-96fe-6291050cc6dd';

START TRANSACTION;

INSERT INTO consent_document_versions
    (document_version_id, document_code, version, title, content, content_hash,
     scope_code, approval_status, approval_reference, approved_at_utc, effective_from_utc)
SELECT @earlycare_consent_id, 'PREVIEW_ZH_TW_DATA_USE', 'acceptance-zh-tw-1', @earlycare_consent_title,
       @earlycare_consent_body, UPPER(SHA2(@earlycare_consent_body, 256)),
       'CASE', 'APPROVED', 'SYNTHETIC ACCEPTANCE ONLY', UTC_TIMESTAMP(6), UTC_TIMESTAMP(6)
WHERE @earlycare_preview_target = 1
  AND NOT EXISTS (SELECT 1 FROM consent_document_versions WHERE document_version_id = @earlycare_consent_id);

UPDATE cases c
JOIN organizations o ON o.organization_id = c.organization_id
SET c.case_code = 'CASE-2026-011',
    c.updated_at_utc = UTC_TIMESTAMP(6),
    c.revision = c.revision + 1
WHERE @earlycare_preview_target = 1
  AND c.case_id = '16000000-0000-4000-8000-000000000111'
  AND o.code = 'SYNTH-RBAC-11'
  AND c.case_code = 'SYNTH-ACCEPTANCE-11';

COMMIT;

SELECT COALESCE(@earlycare_preview_target, 0) AS target_verified;
SELECT document_version_id, version, scope_code, approval_status
FROM consent_document_versions
WHERE @earlycare_preview_target = 1 AND document_version_id = @earlycare_consent_id
  AND content_hash = UPPER(SHA2(@earlycare_consent_body, 256));
