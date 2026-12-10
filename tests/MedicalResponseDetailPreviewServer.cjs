'use strict';
// Isolated synthetic HTTPS preview; no real identity, DB, saving or workbook content.
const https=require('node:https'),fs=require('node:fs'),f=require('./MedicalResponseDetailFixture.cjs');
const [key,cert]=process.argv.slice(2);
const routes=[];const page={on(){},route:async(pattern,handle)=>routes.push({pattern,handle})};
f.setup({newContext:async()=>({newPage:async()=>page})},{width:1440,height:900}).then(x=>{
 https.createServer({key:fs.readFileSync(key),cert:fs.readFileSync(cert)},async(req,res)=>{
  const u=new URL(req.url,f.origin);
  if(u.pathname.endsWith('/export.xlsx')){res.writeHead(503,{'Content-Type':'application/json'});res.end('{}');return;}
  const match=routes.slice().reverse().find(r=>r.pattern instanceof RegExp?r.pattern.test(u.href):r.pattern==='**/*'||r.pattern==='**/api/auth/me'&&u.pathname==='/api/auth/me');
  try{await match.handle({request:()=>({url:()=>u.href,method:()=>req.method,postDataJSON:()=>null,headers:()=>req.headers}),abort:()=>{res.writeHead(404);res.end();},fulfill:async r=>{res.writeHead(r.status||200,{'Cache-Control':'no-store',...(r.contentType?{'Content-Type':r.contentType}:{}),...r.headers});res.end(r.body);}});}catch{if(!res.headersSent)res.writeHead(500);res.end();}
 }).listen(54892,'127.0.0.1',()=>{console.log('SYNTHETIC ONLY: no real identity, persistence or Excel workbook');for(const role of ['PARENT','TEACHER'])console.log(role+' https://127.0.0.1:54892/'+x.detail(role));});
});
