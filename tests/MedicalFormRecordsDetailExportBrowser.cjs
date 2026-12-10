'use strict';
// Verify existing detail-page export without changing its implementation or workbook content.
const {chromium}=require(process.env.MEDICAL_PLAYWRIGHT_MODULE||'playwright'),assert=require('node:assert/strict'),f=require('./MedicalFormRecordsFixture.cjs');
let passed=0;const check=(v,label)=>{assert.ok(v,label);passed++;};
async function setup(browser,viewport,permissions=f.all){
 const x=await f.setup(browser,viewport,permissions);
 await x.page.route(/\/api\/cases\/[^/]+\/tasks\/[^/]+\/(parent|teacher)-result(\/definition)?$/,r=>{
  const p=new URL(r.request().url()).pathname,task=x.tasks.find(t=>p.includes(t.taskId));if(!task)return r.abort();
  x.calls.push({p,method:r.request().method()});
  const value={caseId:x.id,taskId:task.taskId,responseId:'80000000-0000-4000-8000-000000000001',questionnaireVersionId:task.questionnaireVersionId,submittedAtUtc:task.submittedAtUtc,answers:[{questionId:'Q1',optionValue:'2'}]};
  if(p.endsWith('/definition'))value.definitionSnapshot={title:task.questionnaireTitle,versionNumber:task.versionNumber,questions:[{questionId:'Q1',text:'隔離合成題目',type:'singleChoice',options:[{value:'2',label:'隔離合成選項'}]}]};
  return r.fulfill({status:200,contentType:'application/json',body:JSON.stringify(value)});
 });return x;
}
(async()=>{const browser=await chromium.launch({headless:true,executablePath:'C:/Program Files/Google/Chrome/Application/chrome.exe'});try{
 for(const viewport of [{width:1440,height:900},{width:390,height:844}]){
  const x=await setup(browser,viewport),{page}=x;await x.goRecords();await page.locator('.records-row-actions a').first().waitFor();check(await page.getByRole('button',{name:/Excel/}).count()===0,'no list Excel');
  const links=await page.locator('.records-row-actions a').evaluateAll(nodes=>nodes.map(n=>n.getAttribute('href')));check(links.length===2,'parent/teacher submitted result links');
  for(const href of links){await x.go(href);await page.getByText('隔離合成選項',{exact:true}).waitFor();const button=page.locator('.response-actions .response-export button');await button.filter({hasText:'匯出 Excel'}).waitFor();check(await button.isEnabled(),'existing footer export enabled');check(await page.getByRole('button',{name:/Excel/}).count()===1,'exactly one footer export');await button.scrollIntoViewIfNeeded();const b=await button.boundingBox();check(b.x>=0&&b.y>=0&&b.x+b.width<=viewport.width&&b.y+b.height<=viewport.height,'footer export inside viewport');check(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth),'detail no horizontal overflow');const download=page.waitForEvent('download');await button.click();check((await download).suggestedFilename()==='synthetic.xlsx','unchanged downloader uses server filename');const id=new URL(href,f.origin).searchParams.get('taskId');check(x.calls.some(c=>c.p.endsWith('/tasks/'+id+'/export.xlsx')),'exact single task export API');}
  check(x.calls.some(c=>c.p.endsWith('/parent-result/definition'))&&x.calls.some(c=>c.p.endsWith('/teacher-result/definition')),'both official result sources');check(x.errors.length===0,'no page errors');await page.setViewportSize({width:1280,height:720});await x.context.close();
 }
 const noExport=await setup(browser,{width:1440,height:900},f.all.filter(p=>p!=='form.export'));await noExport.go('response-detail.html?source=api&caseId='+noExport.id+'&taskId='+noExport.tasks[1].taskId);await noExport.page.getByText('隔離合成選項',{exact:true}).waitFor();check(await noExport.page.locator('.response-export button').isDisabled(),'read alone cannot export');check(!noExport.calls.some(c=>c.p.endsWith('/export.xlsx')),'no unauthorized download');await noExport.context.close();
 const noRead=await setup(browser,{width:1440,height:900},f.all.filter(p=>p!=='questionnaire.result.read'));await noRead.go('response-detail.html?source=api&caseId='+noRead.id+'&taskId='+noRead.tasks[1].taskId);await noRead.page.getByText('您沒有查閱此填答結果的權限。',{exact:true}).waitFor();check(!noRead.calls.some(c=>/-(?:result)(?:\/definition)?$/.test(c.p)),'export permission never opens answers');await noRead.context.close();
 console.log(JSON.stringify({passed,database:'none',scope:'existing detail footer export'}));
 }finally{await browser.close();}})().catch(e=>{console.error(e);process.exitCode=1;});
