"use strict";
(() => {
 const session = window.EarlyCareParentSession;
 if (location.protocol !== "https:" || !session?.token()) { location.replace("/?role=parent"); return; }
 const api = EarlyCareParentClient.createClient(session, window.fetch.bind(window));
 const renderGate = EarlyCareParentClient.latestRequest(), loadGate = EarlyCareParentClient.latestRequest();
 const definitionGate = EarlyCareParentClient.latestRequest();
 let questionnaireUi=null;
 const root = document.querySelector("#page-content"), select = document.querySelector("#child-select"), modal = document.querySelector("#modal");
 const count = document.querySelector(".nav-count"), bind = document.querySelector('[data-action="bind"]');
 const pages = ["home", "tasks", "children", "help"];
 const requestedPage = new URLSearchParams(location.search).get("page");
 let children = [], profiles = [], currentId = "", page = pages.includes(requestedPage) ? requestedPage : "home", loaded = false;
 function accountFormDirty() {
  if(!modal.open)return false;
  if(modal.querySelector(".parent-answer-form"))return questionnaireUi.isDirty();
  const form = modal.querySelector("form");
  return !!form && (form.dataset.submitting === "true" || Array.from(form.querySelectorAll("input")).some(input => input.value !== input.defaultValue));
 }
 let discardPrompt = null;
 async function closeAccountDialog() {
  if(!modal.open)return true;
  if(questionnaireUi?.isBusy()||modal.querySelector('form[data-submitting="true"]'))return false;
  if(accountFormDirty()){
   if(discardPrompt)return discardPrompt;
   const prompt=document.createElement("dialog");prompt.setAttribute("aria-labelledby","account-discard-title");
   prompt.innerHTML='<h2 id="account-discard-title">放棄尚未儲存的變更？</h2><p>離開後需要重新輸入，已保存的資料不受影響。</p><div class="actions"><button class="btn secondary" type="button" data-keep>繼續編輯</button><button class="btn" type="button" data-discard>放棄變更並離開</button></div>';
   document.body.append(prompt);
   discardPrompt=new Promise(resolve=>{
    const finish=discard=>{prompt.close();prompt.remove();discardPrompt=null;if(discard){questionnaireUi?.invalidate();modal.close();}resolve(discard);};
    prompt.querySelector('[data-keep]').addEventListener('click',()=>finish(false));
    prompt.querySelector('[data-discard]').addEventListener('click',()=>finish(true));
    prompt.addEventListener('cancel',event=>{event.preventDefault();finish(false);});
    prompt.showModal();prompt.querySelector('[data-keep]').focus();
   });return discardPrompt;
  }
  questionnaireUi?.invalidate();definitionGate.begin();modal.close();document.querySelector("#modal-body").replaceChildren();return true;
 }
 window.addEventListener("beforeunload",event=>{if(accountFormDirty()){event.preventDefault();event.returnValue="";}});
 modal.addEventListener("cancel",event=>{event.preventDefault();closeAccountDialog();});
 window.EarlyCareParentWorkspace=Object.freeze({beforeLogout:closeAccountDialog});
 // A history restore can reuse the old DOM without rerunning scripts or making requests.
 window.addEventListener("pagehide",()=>{
  questionnaireUi?.invalidate();loadGate.begin();renderGate.begin();definitionGate.begin();clearData();root.replaceChildren();
  if(modal.open)modal.close();document.querySelector("#modal-body").replaceChildren();
 });
 window.addEventListener("pageshow",event=>{if(event.persisted)load();});
 const esc = value => String(value ?? "").replace(/[&<>"']/g, c => ({"&":"&amp;","<":"&lt;",">":"&gt;",'"':"&quot;","'":"&#39;"}[c]));
 const statusNames = {NEW:"新個案",TO_CONTACT:"待聯絡",APPOINTED:"已預約",WAITING_FORM:"待填表",FORM_COMPLETED:"表單完成",COMPLETED:"已完成"};
 const relations = {FATHER:"父親",MOTHER:"母親",GRANDPARENT:"祖父母",RELATIVE:"其他親屬",GUARDIAN:"監護人",CAREGIVER:"照顧者",OTHER:"其他"};
 const taskNames = {PENDING:"待填寫",IN_PROGRESS:"有草稿",SUBMITTED:"已提交"};
 const taskStyles = {PENDING:"pending",IN_PROGRESS:"draft",SUBMITTED:"done"};
 const labels = {home:["家長照顧工作台","陪伴孩子完成評估前的問卷準備。"],children:["我的孩子","新增孩子時使用醫護提供的邀請碼。"],tasks:["我的問卷","查看醫護指定的家長問卷。"],help:["使用協助","從綁定孩子到填寫問卷，一步一步完成。"]};
 function errorPanel(error) {
  return `<section class="panel account-card" role="alert"><p>${esc(error.message)}</p><div class="actions"><a class="btn secondary" href="/?role=parent">返回家長登入</a><button class="btn secondary" type="button" data-action="reload-account">重新載入</button></div></section>`;
 }
 function clearData() {
  loaded = false; children = []; profiles = []; select.replaceChildren(); select.disabled = true; count.textContent = "—"; bind.disabled = true;
 }
 function dialog(title, html) {
  modal.classList.remove("definition-dialog");
  document.querySelector("#modal-title").textContent = title;
  document.querySelector("#modal-body").innerHTML = html;
  modal.showModal();
  const input = modal.querySelector("input"); if(input)input.focus();
 }
 function childCard(child) {
  return `<section class="panel account-card"><div class="account-card-heading"><h2>${esc(child.childName)}</h2><span class="tag">${esc(statusNames[child.caseStatus] || child.caseStatus)}</span></div><p>個案代碼 ${esc(child.caseCode)}</p><p>身分證字號 ${esc(child.nationalId)}</p><p>地址 ${esc(child.address)}</p><p>出生日期 ${esc(child.birthDate)} · ${esc({MALE:"男",FEMALE:"女",UNKNOWN:"未提供"}[child.sex])}</p><p>與孩子的關係：${child.relationships.map(r => esc(relations[r.relationship] || r.relationship) + (r.isPrimaryContact ? "（主要聯絡人）" : "")).join("、") || "未提供"}</p></section>`;
 }
 function profileCards(child) {
  const ids = child?.relationships.map(r => r.guardianId);
  const rows = ids ? profiles.filter(p => ids.includes(p.guardianId)) : profiles;
  return `<section class="panel account-card"><div class="account-card-heading"><h2>我的聯絡資料</h2><button class="text-button" data-action="reload-account">重新載入資料</button></div>${rows.length ? rows.map(p => `<p>${esc(p.displayName)} · ${esc(p.phone)} · ${esc(p.email)} </p>`).join("") : "<p>完成孩子綁定後可查看聯絡資料。</p>"}</section>`;
 }
 function tasksPanel(tasks, home = false) {
  const rows = home ? tasks.filter(t => ["PENDING", "IN_PROGRESS"].includes(t.taskStatus)) : tasks;
  const actions = home ? '<button class="text-button" type="button" data-page="tasks">查看全部 →</button>' : "";
  const contents = rows.map(task => {
   const submitted = task.taskStatus === "SUBMITTED";
   const action = submitted ? "查看回執" : task.taskStatus === "IN_PROGRESS" ? "繼續填寫" : "開始填寫";
   return `<div class="account-task-row"><div><strong class="task-name">${esc(task.questionnaireTitle)}</strong>
    <p>家長版 · 第 ${esc(task.assignmentRound)} 輪 · 版本 ${esc(task.versionNumber)} · ${task.isRequired ? "必填" : "選填"}</p></div>
    <div class="account-task-actions"><span class="pill ${taskStyles[task.taskStatus] || ""}">${esc(taskNames[task.taskStatus] || task.taskStatus)}</span>
    <button class="btn${submitted ? " secondary" : ""}" type="button" data-parent-task="${esc(task.taskId)}" data-submitted="${submitted}" aria-label="${action}：${esc(task.questionnaireTitle)}">${action}</button></div></div>`;
  }).join("");
  return `<section class="panel account-card"><div class="account-card-heading"><h2>${home ? "本次待辦問卷" : "家長問卷"}</h2>${actions}</div>
   ${contents || `<p>${home ? "目前沒有待辦問卷。" : "目前沒有已指派的問卷。"}</p>`}
   ${home ? '<p class="privacy-note">問卷種類、版本與輪次由醫護指定。</p>' : ""}</section>`;
 }
 function homePage(child, tasks) {
  if (!child) return '<section class="panel account-card"><h2>尚未綁定孩子</h2><p>請使用醫護提供的邀請碼新增孩子。</p></section>';
  const summary = EarlyCareParentClient.summarize(tasks);
  const metadata = [child.caseCode, {MALE:"男", FEMALE:"女"}[child.sex]];
  const rounds = new Set(tasks.map(task => task.assignmentRound));
  if (rounds.size === 1) metadata.push(`第 ${tasks[0].assignmentRound} 輪`);
  const stats = [
   [summary.pending, "份待填寫", "依醫護指定問卷填寫", "form"],
   [summary.drafts, "份草稿", "可接續先前填答", "form"],
   [summary.submitted, "份已提交", "提交後保留原始答案", "shield"]
  ].map(([value, label, description, icon]) => `<div class="stat"><span class="stat-icon"><svg aria-hidden="true"><use href="#${icon}"/></svg></span><div><strong>${value}</strong><small>${label}</small><p>${description}</p></div></div>`).join("");
  return `<div class="welcome"><div><h2>家長您好，今天一起完成 ${esc(child.childName)} 的評估準備。</h2>
   <p>${metadata.filter(Boolean).map(esc).join(" · ")}</p><p>請依照孩子在家中的實際情況填寫指定問卷。</p></div></div>
   <div class="stats" aria-label="目前孩子的問卷統計">${stats}</div>
   <div class="home-grid parent-account-home">${tasksPanel(tasks, true)}
   <section class="panel account-card teacher-share-card"><h2>邀請老師填寫</h2><button class="text-button" type="button" data-action="review-consent">查看資料使用與教師填答同意</button><p>教師問卷可由老師提供孩子在校園的觀察。</p>
   <button class="btn" type="button" data-action="teacher-invite">邀請老師填寫</button>
   <p class="privacy-note">請將指定問卷的邀請碼或 QR Code 交給主責教師。</p></section></div>`;
 }
 function helpPanel() {
  return `<section class="panel account-card article"><h2>家長工作台操作說明</h2><ol>
   <li>在「綁定孩子」輸入醫護提供的邀請碼。每位孩子有各自的邀請碼。</li>
   <li>切換目前查看的孩子，在「我的問卷」開啟醫護指定的表單。</li>
   <li>填寫途中可儲存草稿，稍後按「繼續填寫」接續。</li>
   <li>提交後可在「我的問卷」查看回執。需要更正孩子資料時，請聯絡醫護人員。</li>
   </ol><button class="btn secondary" type="button" data-page="tasks">前往我的問卷</button></section>`;
 }
 async function showDefinition(taskId) {
  if (!await closeAccountDialog()) return;
  const request = definitionGate.begin();
  dialog("問卷內容", '<p role="status">正在載入問卷內容…</p>');
  modal.classList.add("definition-dialog");
  const body = document.querySelector("#modal-body");
  try {
   const definition = await EarlyCareParentClient.loadDefinition(api, taskId);
   if (!definitionGate.current(request) || !modal.open) return;
   document.querySelector("#modal-title").textContent = definition.title;
   body.innerHTML = `<p class="definition-version">版本 ${esc(definition.versionNumber)} · 共 ${definition.questions.length} 題</p>${definition.instructions ? `<p class="definition-instructions">${esc(definition.instructions)}</p>` : ""}<ol class="definition-questions">${definition.questions.map(q => `<li class="definition-question"><h3><span>${esc(q.order)}. ${esc(q.text)}</span><small>${q.requiredOnSubmit ? "必答" : "選答"}</small></h3><ul class="definition-options" aria-label="題目選項">${q.options.map(o => `<li>${esc(o.label)}</li>`).join("")}</ul></li>`).join("")}</ol><div class="actions"><button class="btn secondary" type="button" data-close-definition>返回任務清單</button></div>`;
   document.querySelector("#modal-title").tabIndex = -1;document.querySelector("#modal-title").focus();
   modal.scrollTop = 0;
  } catch (error) {
   if (!definitionGate.current(request) || !modal.open) return;
   if ([401,403,404].includes(error.status)) {
    await closeAccountDialog();loadGate.begin();renderGate.begin();clearData();root.innerHTML = errorPanel(error);
   } else {
    body.innerHTML = `<p role="alert" tabindex="-1">${esc(error.message)}</p><div class="actions"><button class="btn secondary" type="button" data-definition-task="${esc(taskId)}">重新載入問卷</button><button class="btn secondary" type="button" data-close-definition>返回任務清單</button></div>`;
    body.querySelector('[role="alert"]').focus();
   }
  }
 }
 async function render() {
  const request = renderGate.begin(), selectedId = currentId, selectedPage = page;
  document.querySelector("#page-title").textContent = labels[page][0];
  document.querySelector("#page-subtitle").textContent = labels[page][1];
  root.innerHTML = '<p role="status">正在載入…</p>'; count.textContent = "—";
  try {
   if (!loaded || !session.token()) throw new Error("請先登入家長帳號。");
   // Rendering all children must refresh ALL scopes, not just recheck the selected child.
   if(selectedPage==="children"){
    const freshChildren=await EarlyCareParentClient.loadChildren(api),freshProfiles=await api("/api/parent/profile");
    if(!renderGate.current(request))return;
    children=freshChildren;profiles=freshProfiles;
    if(!children.some(c=>c.caseId===currentId))currentId=children[0]?.caseId||"";
    select.innerHTML=children.map(c=>`<option value="${esc(c.caseId)}">${esc(c.childName)} · ${esc(c.caseCode)}</option>`).join("");
    select.value=currentId;select.disabled=!children.length;
   }
   const child = children.find(c => c.caseId === (selectedPage==="children"?currentId:selectedId));
   // Recheck Case scope on every page switch. Do not render previously cached clinical data after revocation.
   const tasks = child ? await EarlyCareParentClient.loadTasks(api, child.caseId) : [];
   let html;
   if (selectedPage === "home") {
    html = homePage(child, tasks);
   } else if (selectedPage === "children") {
    html = (children.length ? children.map(childCard).join("") : '<section class="panel account-card"><p>尚未綁定孩子，請使用醫護邀請碼新增。</p></section>') + profileCards(child);
   } else if (selectedPage === "tasks") html = child ? tasksPanel(tasks) : '<p>請先綁定孩子。</p>';
   else html = helpPanel();
   if (renderGate.current(request)) { root.innerHTML = html; count.textContent = String(EarlyCareParentClient.summarize(tasks).outstanding); return true; }
   return false;
  } catch (error) {
   if (renderGate.current(request)) {
    if ([401,403,404].includes(error.status)) clearData();
    root.innerHTML = errorPanel(error); count.textContent = "—";
   }
   return false;
  }
 }
 async function load() {
  const request = loadGate.begin(); renderGate.begin(); clearData(); root.innerHTML = '<p role="status">正在載入…</p>';
  try {
   const initial = await EarlyCareParentClient.bootstrap(api, window.EarlyCareParentEntryConsent.ensure);
   if (!loadGate.current(request)) return false;
   children = initial.children; profiles = initial.profiles; loaded = true;
   if (!children.some(c => c.caseId === currentId)) currentId = children[0]?.caseId || "";
   select.innerHTML = children.map(c => `<option value="${esc(c.caseId)}">${esc(c.childName)} · ${esc(c.caseCode)}</option>`).join("");
   select.value = currentId; select.disabled = !children.length; bind.disabled = false;
   return await render();

  } catch (error) { if (loadGate.current(request)) { clearData(); root.innerHTML = errorPanel(error); } return false; }
 }
 select.addEventListener("change", () => { currentId = select.value; render(); });
 document.querySelector("#close-modal").addEventListener("click", closeAccountDialog);
 document.addEventListener("click", async event => {
  if (event.target.closest("[data-parent-signout]")) {
   if (!await closeAccountDialog()) return;
   session.signOut(); clearData(); location.replace("/?role=parent"); return;
  }
  if(event.target.closest('[data-action="review-consent"]')&&loaded){
   if(!await closeAccountDialog())return;
   try{await window.EarlyCareParentEntryConsent.ensure(api,{review:true,caseId:currentId});}
   catch(error){if(error.code!=='CONSENT_CANCELLED')dialog('同意資料',`<p role="alert">${esc(error.message)}</p>`);}
   return;
  }
  if(event.target.closest('[data-action="teacher-invite"]')&&loaded){
   if(!await closeAccountDialog())return;
   const selectedCase=currentId;
   dialog('邀請老師填寫','<p role="status">正在讀取教師問卷…</p>');
   try{
    const context=await api(`/api/parent/cases/${selectedCase}/teacher-invitation`);
    if(currentId!==selectedCase||!modal.open)return;
    const body=document.querySelector('#modal-body');
    if(context.teacherParticipation!=='AGREED'){
     body.innerHTML='<p>請先確認教師填答同意選項，再邀請老師。</p><button class="btn" data-action="review-consent" type="button">開啟資料使用與教師填答同意</button>';return;
    }
    const available=context.tasks.filter(t=>!t.completed);
    body.innerHTML=`<p>選擇本次交給同一位主責教師的問卷。重新產生邀請會讓先前的邀請失效。</p><form id="teacher-invite-form"><fieldset data-invite-selection><legend>開放給教師的問卷</legend>${context.tasks.map(t=>`<label class="entry-check"><input type="checkbox" name="taskId" value="${esc(t.taskId)}" ${t.completed?'disabled':''}><span>${esc(t.title)}${t.completed?'（已完成）':''}</span></label>`).join('')}</fieldset><section data-invite-confirmation aria-labelledby="teacher-invite-confirm-title" hidden><h3 id="teacher-invite-confirm-title" tabindex="-1">確認授權範圍</h3><ul></ul><button class="btn secondary" type="button" data-invite-edit>返回選擇</button></section><p class="account-error" role="alert" hidden></p><button class="btn" type="submit" ${available.length?'':'disabled'}>檢查授權範圍</button>${available.length?'':'<p>目前沒有可邀請的教師問卷。</p>'}</form>`;
    const form=body.querySelector("form"), selection=form.querySelector("[data-invite-selection]");
    const confirmation=form.querySelector("[data-invite-confirmation]");
    const button=form.querySelector("[type=submit]"), error=form.querySelector("[role=alert]");
    let confirmedTasks=null;
    const edit=form.querySelector("[data-invite-edit]");
    function returnToSelection(){
     confirmedTasks=null; confirmation.hidden=true; selection.hidden=false; selection.disabled=false;
     button.textContent="檢查授權範圍"; button.focus();
    }
    edit.addEventListener("click",()=>{error.hidden=true;returnToSelection();});
    form.addEventListener("submit",async event=>{
     event.preventDefault();
     if(form.dataset.submitting==="true"||!modal.open||currentId!==selectedCase)return;
     error.hidden=true;
     if(!confirmedTasks){
      const selectedIds=new Set([...selection.querySelectorAll('[name=taskId]:checked:not(:disabled)')].map(input=>input.value));
      const selected=available.filter(task=>selectedIds.has(task.taskId));
      if(!selected.length){error.textContent="請至少選擇一份問卷。";error.hidden=false;return;}
      confirmedTasks=selected.map(task=>task.taskId);
      confirmation.querySelector("ul").replaceChildren(...selected.map(task=>{
       const item=document.createElement("li");item.textContent=task.title;return item;
      }));
      selection.hidden=true;selection.disabled=true;confirmation.hidden=false;
      button.textContent="確認並產生邀請碼與 QR Code";confirmation.querySelector("h3").focus();
      return;
     }
     const taskIds=confirmedTasks;
     form.dataset.submitting="true";button.disabled=true;edit.disabled=true;
     try{
      const invitation=await api(`/api/parent/cases/${selectedCase}/teacher-invitation`,{method:'POST',body:JSON.stringify({taskIds})});
      if(!modal.open||currentId!==selectedCase)return;
      const url=new URL(invitation.invitationUrl);
      if(url.origin!==location.origin||!invitation.qrCodeDataUrl.startsWith('data:image/png;base64,'))throw new Error('無法確認邀請資訊。');
      body.innerHTML=`<p>請將邀請碼或 QR Code 交給主責教師。指定問卷全部提交或授權撤銷後失效。</p><label>教師授權碼<input class="account-input" id="parent-teacher-code" readonly value="${esc(invitation.authorizationCode)}"></label><img alt="教師填答邀請 QR Code" style="display:block;width:200px;max-width:100%;margin:16px auto" src="${esc(invitation.qrCodeDataUrl)}"><div class="actions"><button class="btn secondary" id="copy-teacher-link" type="button">複製邀請連結</button><a class="btn" href="${esc(url.href)}" target="_blank" rel="noopener noreferrer">開啟教師登入</a></div><p id="teacher-copy-status" role="status"></p>`;
      body.querySelector('#copy-teacher-link').addEventListener('click',async()=>{try{await navigator.clipboard.writeText(url.href);body.querySelector('#teacher-copy-status').textContent='邀請連結已複製。';}catch{body.querySelector('#teacher-copy-status').textContent='請複製教師授權碼。';}});
     }catch(e){error.textContent=e.message;error.hidden=false;returnToSelection();}
     finally{delete form.dataset.submitting;button.disabled=false;edit.disabled=false;}
    });
   }catch(e){if(modal.open)document.querySelector('#modal-body').innerHTML=`<p role="alert">${esc(e.message)}</p>`;}
   return;
  }
  const fillButton=event.target.closest("[data-parent-task]");
  if(fillButton&&loaded){questionnaireUi.open(fillButton.dataset.parentTask,fillButton.dataset.submitted==='true');return;}
  const definitionButton = event.target.closest("[data-definition-task]");
  if (definitionButton && loaded) { showDefinition(definitionButton.dataset.definitionTask); return; }
  if (event.target.closest("[data-close-definition]")) { await closeAccountDialog(); return; }
  const nav = event.target.closest("[data-page]");
  if (nav) {
   if(!await closeAccountDialog())return;
   if (!pages.includes(nav.dataset.page)) return;
   page = nav.dataset.page;
   document.querySelectorAll(".nav [data-page]").forEach(button => { button.classList.toggle("active",button.dataset.page === page); button.removeAttribute("aria-current"); if (button.dataset.page === page) button.setAttribute("aria-current","page"); });
   const crumb = document.querySelector("#crumb"); if (crumb) crumb.textContent = labels[page][0];
   document.querySelector("#content").scrollTop = 0; render();
  }
  if (event.target.closest('[data-action="reload-account"]')) { if(!await closeAccountDialog())return; load(); }
  if (event.target.closest('[data-action="bind"]') && loaded) dialog("綁定孩子",'<form id="account-bind" method="post"><label for="binding-code">醫護提供的邀請碼</label><input class="account-input" id="binding-code" name="invitationCode" maxlength="80" required autocomplete="off"><p class="account-error" role="alert" hidden></p><button class="btn" type="submit">確認綁定</button></form>');
 });
 document.addEventListener("submit", async event => {
  if (event.target.id !== "account-bind") return;
  event.preventDefault();
  const form = event.target, button = form.querySelector('button[type="submit"]'), error = form.querySelector(".account-error");
  if (form.dataset.submitting === "true" || button.disabled) return;
  const field=form.elements.invitationCode;
  if(!field.value.trim()){error.textContent="請輸入邀請碼。";error.hidden=false;field.setAttribute("aria-invalid","true");field.focus();return;}
  field.removeAttribute("aria-invalid");
  form.dataset.submitting = "true";
  button.disabled = true; error.hidden = true;
  try {
   await api("/api/parent/bindings",{method:"POST",body:JSON.stringify({invitationCode:form.elements.invitationCode.value.trim()})});
   modal.close(); await load();
  } catch (reason) {
   error.textContent = reason.message; error.hidden = false;
   error.tabIndex=-1;error.focus();
   if ([401,403,404].includes(reason.status)) { modal.close(); loadGate.begin(); renderGate.begin(); clearData(); root.innerHTML = errorPanel(reason); }
  } finally { delete form.dataset.submitting; button.disabled = false; }
 });
 document.querySelectorAll(".nav [data-page]").forEach(button=>{const active=button.dataset.page===page;button.classList.toggle("active",active);if(active)button.setAttribute("aria-current","page");else button.removeAttribute("aria-current");});
 questionnaireUi=window.EarlyCareParentFormUI.create({api,modal,closeDialog:closeAccountDialog,reload:load,onAccessError:error=>{questionnaireUi.invalidate();window.EarlyCareParentEntryConsent.invalidate();if(modal.open)modal.close();document.querySelector('#modal-body').replaceChildren();loadGate.begin();renderGate.begin();definitionGate.begin();clearData();root.innerHTML=errorPanel(error);}});
 load();
})();
