"use strict";
// Loopback-only acceptance station. Every HTTP /api route remains disabled.
const http = require("node:http"), fs = require("node:fs"), path = require("node:path");
const { createRolePreviewServer, isApi } = require("./MedicalRolePreviewServer.cjs");
const root = path.resolve(__dirname, "../EarlyInterventionCare.Api/wwwroot");
function createExistingContactPreviewServer() {
    const fallback = createRolePreviewServer().listeners("request")[0];
    return http.createServer((req, res) => {
        const url = new URL(req.url, "http://isolated.invalid");
        const send = (type, body, status = 200) => { res.writeHead(status, { "Content-Type": type, "Cache-Control": "no-store" }); res.end(body); };
        if (url.pathname.startsWith("/api/")) return send("application/json", JSON.stringify({ code: "API_NOT_CONNECTED" }), 503);
        if (url.pathname === "/__uc02-existing-contact") {
            const roles = [["manager", "個管師"], ["doctor-a", "醫師（拒絕）"], ["therapist-a", "治療師（拒絕）"], ["unknown", "未知角色（拒絕）"]];
            const scenarios = [["normal", "正常清單／兩種模式"], ["empty", "空清單"], ["query-failure", "查詢失敗"], ["invalid-response", "不合法清單"], ["duplicate", "重複手機"], ["stale", "舊 Revision（重新選取可恢復）"], ["missing", "404 聯絡人已不可用"], ["expired", "401 Session 失效"], ["csrf", "403 CSRF 拒絕"], ["unavailable", "503 結果不明"], ["network", "斷線結果不明"], ["validation", "400 欄位錯誤"], ["data-conflict", "409 資料衝突"]];
            return send("text/html; charset=utf-8", '<!doctype html><html lang="zh-Hant"><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1"><title>UC-02 隔離驗收</title><style>body{font:17px/1.8 system-ui;max-width:850px;margin:32px auto;padding:20px;color:#285551}a{display:inline-block;padding:10px 16px;border:1px solid #cbdeda;border-radius:10px;margin:8px;color:#176c62}</style><h1>UC-02 既有主要聯絡人隔離驗收</h1><p>合成 Guardian／Case 僅存於單頁記憶體，重新整理即重置。沒有正式登入、MySQL、家長綁定或 Consent。所有 /api 路由皆停用。</p><h2>操作角色</h2>' + roles.map(([key, label]) => '<a href="/case-create.html?previewActor=' + key + '">' + label + '</a>').join('') + '<h2>情境</h2>' + scenarios.map(([key, label]) => '<a href="/case-create.html?previewActor=manager&contactScenario=' + key + '">' + label + '</a>').join('') + '<p>合成資料：孩子「合成孩子」、性別「男」、生日 2022-01-01、身分證 A123456789；新增聯絡人「合成家長」、關係「母親」、手機 0912000000。地址／Email 可留空。既有模式須手動選人，再重新選與兒童關係。</p></html>');
        }
        if (url.pathname === "/__uc02-fixtures.js") return send("text/javascript; charset=utf-8", fs.readFileSync(path.join(__dirname, "MedicalExistingContactFixtures.js")));
        if (url.pathname === "/__uc02-runtime.js") return send("text/javascript; charset=utf-8", fs.readFileSync(path.join(__dirname, "MedicalExistingContactPreviewRuntime.js")));
        if (url.pathname === "/case-create.html" && !isApi(url)) {
            // Reuse committed role injection without changing its capability rules.
            const proxy = { writeHead: (...args) => res.writeHead(...args), end(body) {
                const injection = '<script src="/js/medical-api.js" defer></script><script src="/js/medical-case-model.js" defer></script><script src="/js/medical-case-create-adapter.js" defer></script><script src="/__uc02-fixtures.js" defer></script><script src="/__uc02-runtime.js" defer></script>';
                res.end(String(body).replace('<script src="js/medical-contact-selection.js"', injection + '<script src="js/medical-contact-selection.js"'));
            } };
            return fallback(req, proxy);
        }
        if (url.pathname.startsWith("/js/") && ["medical-contact-selection.js", "case-create-contacts.js", "medical-case-create-adapter.js"].includes(path.basename(url.pathname)))
            return send("text/javascript; charset=utf-8", fs.readFileSync(path.join(root, "js", path.basename(url.pathname))));
        fallback(req, res);
    });
}
module.exports = { createExistingContactPreviewServer };
if (require.main === module) {
    const server = createExistingContactPreviewServer();
    const index = process.argv.indexOf("--port"), port = index < 0 ? 54828 : Number(process.argv[index + 1]);
    if (!Number.isInteger(port) || port < 0 || port > 65535) throw new Error("Invalid port");
    server.on("error", error => { console.error(error.code === "EADDRINUSE" ? "Port occupied; restart with --port 0 for an available port." : error.message); process.exitCode = 1; });
    server.listen(port, "127.0.0.1", () => console.log("UC-02 isolated acceptance: http://127.0.0.1:" + server.address().port + "/__uc02-existing-contact"));
}
