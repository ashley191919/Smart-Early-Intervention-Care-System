'use strict';
// Loopback-only acceptance host; never runs Program, accesses MySQL or changes a staff Session.
const http = require('node:http');
const fs = require('node:fs');
const path = require('node:path');
const { createMedicalCasePreviewServer } = require('./MedicalCasePreviewServer.cjs');
const { createFixture } = require('./MedicalRoleFixtures.cjs');
const root = path.resolve(__dirname, '../EarlyInterventionCare.Api/wwwroot');
const rolePages = new Set(['cases.html','case-detail.html','case-detail-empty.html','case-create.html','case-edit.html','form-assign.html','staff-dashboard.html','response-detail.html']);
const serialize = value => JSON.stringify(value).replace(/</g, '\\u003c');
function isApi(url) {
  // This test-only host selects fixtures explicitly; product configuration remains API-only.
  if (url.searchParams.getAll('caseId').some(id => /^[\da-f-]{36}$/i.test(id))) return true;
  return url.searchParams.getAll('source').some(s => url.pathname !== '/response-detail.html' || !['medical-demo','local-demo'].includes(s));
}
function createRolePreviewServer() {
  const fallback = createMedicalCasePreviewServer().listeners('request')[0];
  return http.createServer((req,res) => {
    const url = new URL(req.url, 'http://isolated.invalid');
    const send = (type, body, status=200) => { res.writeHead(status, {'Content-Type':type,'Cache-Control':'no-store'});res.end(body); };
    if (url.pathname === '/js/medical-config.js') return send('text/javascript; charset=utf-8', 'window.MedicalApiConfig=Object.freeze({apiBaseUrl:"",timeoutMs:15000,caseSource:"demo"});');
    if (url.pathname === '/__medical-role-preview') {
      return send('text/html; charset=utf-8', '<!doctype html><html lang="zh-Hant"><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1"><title>醫療角色隔離驗收</title><style>body{font:18px/1.7 system-ui;margin:40px auto;max-width:800px;padding:20px;color:#24494a}a{display:block;border:1px solid #cbdede;border-radius:12px;padding:16px;margin:12px 0;color:#13766d}small{display:block}</style><h1>醫療角色隔離驗收</h1><p>僅使用虛構資料與記憶體，不代表正式登入或資料庫授權。切換角色請返回此頁。</p>'+[['manager','個案管理師'],['doctor-a','醫師 A：王醫師'],['doctor-b','醫師 B：李醫師'],['therapist-a','治療師 A：職能治療師'],['therapist-b','治療師 B：語言治療師']].map(([id,label])=>'<a href="/cases.html?previewActor='+id+'">'+label+'</a>').join('')+'<small>重新整理／跨頁恢復固定分配。結果頁維持原有下載停用狀態。</small></html>');
    }
    if (url.pathname === '/__medical-role-runtime.js') return send('text/javascript; charset=utf-8', fs.readFileSync(path.join(__dirname,'MedicalRolePreviewRuntime.js')));
    const page = url.pathname.slice(1);
    if (req.method === 'GET' && rolePages.has(page) && !isApi(url)) {
      const values = url.searchParams.getAll('previewActor');
      const key = values.length===0 ? 'manager' : values.length===1 ? values[0] : 'unknown';
      const fixture = createFixture(key);
      const explicit = url.searchParams.getAll('previewCase');
      const caseIds = url.searchParams.getAll(page==='case-edit.html'?'id':'caseId');
      const caseId = explicit.length ? explicit.length===1?explicit[0]:'INVALID' : caseIds.length ? caseIds.length===1?caseIds[0]:'INVALID' : page==='case-detail.html'?'DEMO-001':page==='case-detail-empty.html'?'DEMO-024':null;
      const result = JSON.parse(fs.readFileSync(path.join(root,'../Development/MedicalDemoFixture.json'),'utf8'));
      const documentPage = ['case-detail.html','case-detail-empty.html'].includes(page) ?
        caseId==='DEMO-001'?'case-detail.html':'case-detail-empty.html' : page;
      let html = fs.readFileSync(path.join(root,documentPage),'utf8');
      // Original shared-demo persists cross-role tasks: replace only in this isolated response.
      // No edits are made to shared-demo, teacher or parent production files.
      const injection = '<script type="application/json" id="medical-role-fixture">'+serialize({...fixture,key,caseId,isolation:'medical-role-preview-v1'})+'</script>'+
        '<script type="application/json" id="medical-role-results">'+serialize([result])+'</script>'+
        '<link rel="stylesheet" href="/css/medical-demo-roles.css"><script defer src="/js/medical-demo-capabilities.js"></script><script defer src="/js/medical-demo-role-ui.js"></script><script defer src="/__medical-role-runtime.js"></script>';
      html=html.replace(/<script\b[^>]*src=["'][^"']*shared-demo\.js[^"']*["'][^>]*><\/script>/,injection)
        .replace(/<script\b[^>]*src=["'][^"']*(?:system-demo-ui|medical-demo-client)\.js[^"']*["'][^>]*><\/script>/g,'');
      if (!html.includes('id="medical-role-fixture"')) html=html.replace('</head>',injection+'</head>');
      return send('text/html; charset=utf-8',html);
    }
    fallback(req,res);
  });
}
module.exports={createRolePreviewServer,isApi};
if(require.main===module){const server=createRolePreviewServer();server.listen(0,'127.0.0.1',()=>console.log('Isolated medical role preview: http://127.0.0.1:'+server.address().port+'/__medical-role-preview'));}
