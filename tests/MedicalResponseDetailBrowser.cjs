'use strict';
const {chromium}=require(process.env.MEDICAL_PLAYWRIGHT_MODULE||'playwright'),assert=require('node:assert/strict'),fs=require('node:fs/promises'),f=require('./MedicalResponseDetailFixture.cjs');
let passed=0;const check=(v,label)=>{assert.ok(v,label);passed++;};
(async()=>{const browser=await chromium.launch({headless:true,executablePath:'C:/Program Files/Google/Chrome/Application/chrome.exe'});try{
 const out=process.env.MEDICAL_SCREENSHOT_DIR; if(out)await fs.mkdir(out,{recursive:true});
 for(let form=0;form<5;form++)for(const role of ['PARENT','TEACHER']){
  const x=await f.setup(browser,{width:1440,height:900},f.all,{form,missingAnswer:true}),p=x.page;
  await x.go(x.detail(role));await p.locator('#response-record:not([hidden])').waitFor();
  const snapshot=require('../EarlyInterventionCare.Api/wwwroot/forms/'+f.files[form]+'.json');
  check(await p.locator('.response-question').count()===snapshot.questions.length,'all historical questions');
  check(await p.locator('#response-name').textContent()===snapshot.title,'dynamic title');
  check(await p.locator('#response-version').textContent()==='historical-synthetic-v1','historical version');
  check(await p.locator('#response-case-name').textContent()!=='未提供','case mapping');
  check(await p.locator('#response-respondent').textContent()==='未提供','never substitute contact');
  check((await p.locator('#response-question-count').textContent()).includes('已回答'),'separate counts');
  check(await p.locator('.response-answer dd').first().textContent()==='未填答','unanswered stays unanswered');
  check(await p.locator('.response-question-text').first().textContent()===snapshot.questions[0].text,'complete original text');
  check(await p.locator('.response-question-number').last().textContent()===String(snapshot.questions.length),'numbering');
  check(await p.locator('#response-observation').textContent()=== (role==='TEACHER'?'團體活動需要口語提示。\n持續觀察語言溝通及同儕互動。':'未提供補充觀察資料'),'observation missing versus supplied');
  check(await p.locator('#response-score-status').textContent()==='未提供','unknown scoring stays unknown');
  check(await p.locator('#response-record input,#response-record textarea,#response-record select').count()===0,'read only');
  check(await p.locator('.response-export button').count()===1,'one footer export');
  check(await p.evaluate(()=>document.documentElement.scrollWidth<=innerWidth&&document.querySelector('main').scrollWidth<=document.querySelector('main').clientWidth),'no overflow');
  check(x.calls.filter(c=>c.p.includes('-result')).every(c=>c.method==='GET'),'no writes');
  if(form===3&&role==='TEACHER'&&out){
   await p.screenshot({path:out+'/response-detail-1440.png'});
   await p.addStyleTag({content:'.dashboard-shell:has(.response-content){height:auto!important;overflow:visible!important}.response-content{overflow:visible!important;flex:none!important}'});
   await p.screenshot({path:out+'/response-detail-full.png',fullPage:true});
   await p.reload();await p.locator('#response-record:not([hidden])').waitFor();
   await p.locator('.response-actions').scrollIntoViewIfNeeded();await p.screenshot({path:out+'/response-detail-footer.png'});
  }
  await p.locator('#response-back-bottom').click();await p.waitForURL(/case-detail/);
  check(new URL(p.url()).hash==='#shared-tasks','correct forms return');check(new URL(p.url()).searchParams.get('caseId')===x.id,'correct case return');
  await p.setViewportSize({width:1280,height:720});await x.context.close();
 }
 for(const width of [1024,390]){
  const x=await f.setup(browser,{width,height:900},f.all,{form:2,long:true});await x.go(x.detail());await x.page.locator('#response-record:not([hidden])').waitFor();
  check(await x.page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth&&document.querySelector('main').scrollWidth<=document.querySelector('main').clientWidth),'long content fits '+width);
  await x.page.locator('.response-export button').scrollIntoViewIfNeeded();const b=await x.page.locator('.response-export button').boundingBox();check(b.x>=0&&b.x+b.width<=width&&b.y>=0&&b.y+b.height<=900,'button fits '+width);
  if(out)await x.page.screenshot({path:out+'/response-detail-'+width+'.png'});await x.page.setViewportSize({width:1280,height:720});await x.context.close();
 }
 for(const status of [401,403,404,409,503]){const x=await f.setup(browser,{width:1440,height:900},f.all,{status});await x.go(x.detail());await x.page.waitForFunction(()=>location.pathname.includes('login')||document.querySelector('#response-state')?.textContent!=='正在載入填答結果…');check(await x.page.locator('#response-record').count()===0||await x.page.locator('#response-record').isHidden(),'safe result '+status);await x.context.close();}
 const missing=await f.setup(browser,{width:1440,height:900},f.all,{noDefinition:true});await missing.go(missing.detail());await missing.page.waitForFunction(()=>document.querySelector('#response-state').textContent.includes('無法'));check(await missing.page.locator('#response-record').isHidden(),'missing snapshot safe');await missing.context.close();
 for(const status of [401,403,404,409,422,503]){const x=await f.setup(browser,{width:1440,height:900});await x.page.route('**/export.xlsx',r=>r.fulfill({status,contentType:'application/json',body:'{}'}));await x.go(x.detail());await x.page.locator('#response-record:not([hidden])').waitFor();await x.page.locator('.response-export button').click();await x.page.waitForFunction(()=>location.pathname.includes('login')||!document.querySelector('.response-export button')?.disabled||document.querySelector('#response-record')?.hidden);check(!await x.page.getByText('已交由瀏覽器下載，請確認下載檔案。',{exact:true}).count(),'no false success '+status);await x.context.close();}
 console.log(JSON.stringify({passed,scope:'five historical definitions x two synthetic roles; no DB or official scoring/workbook'}));
 }finally{await browser.close();}})().catch(e=>{console.error(e);process.exitCode=1;});
