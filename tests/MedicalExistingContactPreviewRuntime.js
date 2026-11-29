(() => {
    "use strict";
    const allowed = () => window.MedicalDemoAccess?.active === true && window.MedicalDemoAccess.can("case.create");
    if (!allowed() || new URLSearchParams(location.search).has("source")) return;
    const fixture = window.UC02ContactFixtures.createFixture({ scenario: new URLSearchParams(location.search).get("contactScenario") || "normal", canCreate: allowed });
    window.MedicalCaseCreatePreview = Object.freeze({
        guardians: (page, size) => fixture.client.guardians(page, size),
        async submit(input) {
            const result = await fixture.flow.submit(input);
            if (result.ok) {
                const detail = await fixture.client.detail(result.caseId), list = await fixture.client.list();
                const receipt = document.createElement("section"); receipt.className = "panel"; receipt.id = "uc02-isolated-receipt";
                const heading = document.createElement("h2"); heading.textContent = "隔離測試收據";
                const message = document.createElement("p"); message.textContent = `已收到合成 201，並重新 GET 詳細與列表（${list.length} 筆）。僅存於此頁記憶體，未寫入資料庫。`;
                const contact = document.createElement("p"); contact.textContent = `主要聯絡人：${detail.contactName}／${detail.phone}。家長綁定尚未完成。`;
                const link = document.createElement("a"); link.href = "/__uc02-existing-contact"; link.textContent = "返回隔離驗收入口";
                receipt.append(heading, message, contact, link); document.getElementById("main-content").append(receipt); receipt.scrollIntoView({ block: "center" });
            }
            return result;
        }
    });
})();
