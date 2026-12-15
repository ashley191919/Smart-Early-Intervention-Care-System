(() => {
    "use strict";
    if (window.MedicalCaseMode.mode !== "api") return;
    const main = document.querySelector(".case-detail-content");
    if (!main) return;
    const model = window.MedicalCases, route = window.MedicalCaseMode;
    let taskView = null, bindingController = null, trackingControllers = [], selectedTab = new URLSearchParams(location.search).get('tab')==='forms'?2:0;
    let sessionGeneration = 0,statusController=null,sensitiveView=null;
    let clearingPermissions = false;
    const client = window.MedicalApi.createClient();
    const taskStore = window.MedicalTasks.createStore(window.MedicalTasks.createApiAdapter(client), {
        onChange: state => {
            if (taskView) taskView(state);
            // StaffAuth may clear permissions before returning a failed HTTP response.
            // Keep the safe error visible after clearing the entire Case, never preserve clinical rows.
            if (state.phase === "error" && state.error?.status !== 401 && !window.StaffAuth?.getCurrentUser()) store.fail(state.error);
        },
        canRead: () => Boolean(window.StaffAuth?.getCurrentUser())
    });
    function loadTasks() {
        if (!window.StaffAuth?.getCurrentUser()) void window.StaffAuth?.requireStaffSession();
        else return taskStore.load(route.caseId).then(refreshCaseState);
    }
    const node = (tag, text, className) => {
        const element = document.createElement(tag);
        if (text !== undefined) element.textContent = text;
        if (className) element.className = className;
        return element;
    };
    function panel(title, fields) {
        const section = node("section", undefined, "panel");
        const heading = node("div", undefined, "panel-heading"); heading.append(node("h2", title)); section.append(heading);
        const dl = node("dl", undefined, "detail-data-grid");
        fields.forEach(([label, value]) => { const group = node("div"); group.append(node("dt", label), node("dd", value)); dl.append(group); });
        section.append(dl); return section;
    }
    function render(data) {
        bindingController?.dispose(); bindingController = null;
        sensitiveView?.dispose(); sensitiveView=null;
        trackingControllers.forEach(c=>c.dispose());trackingControllers=[];statusController=null;
        taskView?.dispose();taskView = null;
        if (clearingPermissions) taskStore.clearData();
        else taskStore.invalidate();
        main.replaceChildren(); main.setAttribute("aria-busy", String(data.phase === "loading"));
        const back = node("nav", undefined, "detail-back-nav"), link = node("a", "← 返回個案管理");
        link.href = "cases.html?source=api"; back.append(link); main.append(back);
        const heading = node("section", undefined, "page-heading detail-heading");
        const copy = node("div"); copy.append(node("p", "MEDICAL WORKSPACE", "eyebrow"), node("h1", "個案詳細資料")); heading.append(copy); main.append(heading);
        if (data.phase !== "ready" || !data.detail) {
            const status = node("section", undefined, "panel");
            const message = node("p", data.error?.message || "正在載入個案…"); message.setAttribute("role", "status"); status.append(message);
            if (data.phase === "error") {
                const retry = node("button", "重新載入", "primary-button"); retry.type = "button";
                retry.addEventListener("click", () => {
                    if (!window.StaffAuth?.getCurrentUser()) void window.StaffAuth.requireStaffSession();
                    else load();
                }); status.append(retry);
            }
            main.append(status); return;
        }
        const value = data.detail;
        const isCaseManager = window.StaffAuth?.getCurrentUser()?.role === "CASE_MANAGER";
        const identity = node("div", undefined, "detail-identity");
        const person = node("div", undefined, "case-person"), text = node("span");
        text.append(node("strong", value.name), node("small", "個案編號：" + value.code));
        person.append(node("span", value.name.slice(0, 1), "case-avatar"), text);
        identity.append(person, node("span", model.filterLabels[model.category(value.status)], "status-badge status-" + value.statusClass)); copy.append(identity);
        const summary = node("section", undefined, "summary-grid detail-summary-grid");
        const icon = (name, color) => {
            const box=node('div',undefined,'summary-icon '+color),svg=document.createElementNS('http://www.w3.org/2000/svg','svg'),use=document.createElementNS('http://www.w3.org/2000/svg','use');
            svg.setAttribute('aria-hidden','true');use.setAttribute('href','#icon-'+name);svg.append(use);box.append(svg);return box;
        };
        [
            ['個案狀態',model.filterLabels[model.category(value.status)],'個案處理進度','person','icon-amber'],
            ['優先程度',model.missing,'個案追蹤優先程度','bell','icon-blue'],
            ['表單完成進度',model.missing,'當輪必要問卷完成情形','clipboard','icon-teal']
        ].forEach(([label,content,hint,symbol,color]) => {
            const card=node('article',undefined,'summary-card detail-summary-card'),body=node('div');
            if(label==='優先程度'){card.dataset.casePriorityUi='';card.hidden=true;}
            body.append(node('p',label),node('strong',content),node('small',hint));card.append(icon(symbol,color),body);summary.append(card);
        });
        main.append(summary);
        const tabs = node("div", undefined, "detail-tabs"); tabs.setAttribute("role", "tablist"); tabs.setAttribute("aria-label", "個案詳細資料頁籤");
        const panels = [], buttons = [];
        function activate(index, focus = false) {
            index = Number.isInteger(index) && index >= 0 && index < panels.length ? index : 0;
            if (index !== 0) sensitiveView?.clear();
            selectedTab=index;
            panels.forEach((p, i) => { p.hidden = i !== index; });
            buttons.forEach((b, i) => { b.setAttribute("aria-selected", String(i === index)); b.tabIndex = i === index ? 0 : -1; b.classList.toggle("is-active", i === index); });
            if (focus) buttons[index].focus();
        }
        const tabTitles = ["基本資料", "追蹤紀錄", "表單紀錄", ...(isCaseManager ? ["評估人員分配"] : [])];
        tabTitles.forEach((title, index) => {
            const button = node("button", title, "detail-tab"); button.type = "button"; button.id = "case-api-tab-" + index;
            button.setAttribute("role", "tab"); button.setAttribute("aria-controls", "case-api-panel-" + index);
            const content = node("section", undefined, "detail-tab-panel"); content.id = "case-api-panel-" + index; content.tabIndex = 0;
            content.setAttribute("role", "tabpanel"); content.setAttribute("aria-labelledby", button.id);
            button.addEventListener("click", () => activate(index));
            button.addEventListener("keydown", event => {
                const next = { ArrowRight: (index + 1) % tabTitles.length, ArrowLeft: (index + tabTitles.length - 1) % tabTitles.length, Home: 0, End: tabTitles.length - 1 }[event.key];
                if (next !== undefined) { event.preventDefault(); activate(next, true); }
            });
            buttons.push(button); panels.push(content); tabs.append(button);
        });
        const basic = node("div", undefined, "detail-basic-grid");
        function basicCard(title, fields) {
            const card=panel(title,fields.map(([label,content])=>[label,content]));
            card.classList.add('detail-basic-card');
            fields.forEach(([label,content,id,wide],index)=>{
                const group=card.querySelector('dl').children[index];
                if(wide)group.classList.add('detail-data-wide');
                if(!id)return;
                const field=group.querySelector('dd'),masked=node('span',content,'detail-sensitive-value');masked.id=id;
                field.classList.add('detail-sensitive-field');field.replaceChildren(masked);
                // Disclosure is attached below with the existing audited endpoint.
                const toggle=node('button',undefined,'detail-sensitive-toggle');toggle.type='button';toggle.disabled=true;
                toggle.setAttribute('aria-label','查看'+label+'（目前不可用）');toggle.setAttribute('aria-pressed','false');
                toggle.setAttribute('aria-controls',id);toggle.setAttribute('aria-describedby','detail-basic-sensitive-note');
                toggle.title='目前未提供完整資料查閱授權';
                const svg=document.createElementNS('http://www.w3.org/2000/svg','svg'),use=document.createElementNS('http://www.w3.org/2000/svg','use');svg.setAttribute('aria-hidden','true');use.setAttribute('href','#icon-eye');svg.append(use);toggle.append(svg);field.append(toggle);
            });
            return card;
        }
        basic.append(basicCard("兒童基本資料", [["姓名", value.name], ["性別", value.sex], ["出生日期", value.birthDate], ["身分證字號", value.nationalId,'detail-national-id'], ["聯絡地址", value.address,'detail-address',true]]),
            basicCard("家長／主要聯絡人", [["聯絡人姓名", value.contactName], ["與兒童關係", value.relationship], ["手機號碼", value.phone,'detail-phone'], ["電子郵件", value.email,'detail-email']]));
        panels[0].append(basic);
        const sensitiveNote=node('p','敏感資料預設隱匿；具權限者可按眼睛查閱，再次點擊恢復隱匿。','detail-basic-sensitive-note');sensitiveNote.id='detail-basic-sensitive-note';panels[0].append(sensitiveNote);
        sensitiveView=window.MedicalSensitiveView.attach(panels[0],{caseId:value.id,guardianId:value.guardianId,
            getContext:()=>{const u=window.StaffAuth?.getCurrentUser();return u?{caseId:value.id,userId:u.userId,role:u.role,permissions:u.permissions,generation:sessionGeneration}:null;},
            cookieFetch:(...args)=>window.StaffAuth.cookieFetch(...args)});
        if(window.StaffAuth?.getCurrentUser()?.role==='CASE_MANAGER'&&window.StaffAuth.hasPermission('case.update')){
            const actions=node('div',undefined,'detail-basic-actions');
            const edit=node('a','編輯個案','primary-button');edit.href='case-edit.html?source=api&caseId='+encodeURIComponent(value.id);actions.append(edit);panels[0].prepend(actions);
        }
        if (isCaseManager && window.MedicalParentBinding) {
            const bindingCard = window.MedicalParentBinding.mount(panels[0]);
            if (window.MedicalParentBindingController && window.MedicalParentBindingCandidate) {
                const invitationTransport = window.MedicalParentBindingCandidate.createCandidateClient({
                    allowCandidateRequests: true, cookieFetch: (...args) => window.StaffAuth.cookieFetch(...args)
                });
                bindingController = window.MedicalParentBindingController.attach(bindingCard, {
                    enabled: true, client: { eligibility: (id,guardianId)=>invitationTransport.eligibility(id,guardianId), status: id=>invitationTransport.status(id), async issue(...args) {
                        try { return await invitationTransport.issue(...args); }
                        catch (error) {
                            // StaffAuth clears stale identity/Case on failed HTTP; keep a safe action error visible.
                            if (!window.StaffAuth?.getCurrentUser()) {
                                store.fail(error);
                                const feedback = main.querySelector(".panel p");
                                if (feedback && error instanceof window.MedicalParentBindingCandidate.CandidateError) feedback.textContent = error.message;
                            }
                            throw error;
                        }
                    } }, getContext: () => {
                        const user = window.StaffAuth?.getCurrentUser();
                        if (!user || user.role !== "CASE_MANAGER" || !window.StaffAuth.hasPermission("case.read")) return null;
                        return { caseId: value.id, guardianId: value.guardianId, role: user.role,
                            sessionKey: user.userId + ":" + sessionGeneration };
                    }
                });
            }
        }
        const template=window.MedicalTrackingTemplate?.cloneNode(true);
        if(template){
            panels[1].dataset.trackingRestored='';
            const trackingSummary=template.querySelector('.detail-tracking-summary');
            trackingSummary.querySelector('.panel-heading p').textContent='聯絡、預約與表單進度分開呈現。';
            trackingSummary.querySelectorAll('dd').forEach(field=>field.textContent=model.missing);
            trackingSummary.querySelectorAll('[data-contact-status],[data-appointment-status]').forEach(field=>{field.removeAttribute('data-contact-status');field.removeAttribute('data-appointment-status');});
            trackingSummary.querySelectorAll('dd')[0].textContent=window.StaffAuth.hasPermission('case.contact_record.read')?'載入中…':'無查閱權限';
            trackingSummary.querySelectorAll('dd')[1].dataset.trackingAppointmentProgress='';
            trackingSummary.querySelectorAll('dd')[1].textContent=window.StaffAuth.hasPermission('case.appointment.read')?'載入中…':'無查閱權限';
            trackingSummary.querySelectorAll('dd')[2].dataset.trackingFormProgress='';
            template.querySelector('#detail-contact-timeline').replaceChildren();
            template.querySelector('#detail-contact-timeline').hidden=false;
            template.querySelector('#detail-contact-empty')?.setAttribute('hidden','');
            template.querySelectorAll('[data-case-id]').forEach(field=>field.dataset.caseId=value.id);
            template.querySelector('#detail-appointment-panel').removeAttribute('data-appointment-status');
            template.querySelector('#appointment-info').hidden=true;
            template.querySelector('#appointment-history-list').replaceChildren();
            panels[1].append(...template.childNodes);
        }
        const assignmentTemplate=isCaseManager ? window.MedicalAssignmentTemplate?.cloneNode(true) : null;
        if(assignmentTemplate){panels[3].id='detail-panel-assignments';buttons[3].setAttribute('aria-controls',panels[3].id);panels[3].append(...assignmentTemplate.childNodes);}

        main.append(tabs, ...panels); activate(selectedTab);
        const getContext=()=>{
            const user=window.StaffAuth?.getCurrentUser();if(!user)return null;
            return {caseId:value.id,role:user.role,sessionKey:user.userId+':'+sessionGeneration,
                permissions:user.permissions.filter(p=>user.role==='CASE_MANAGER'||!['case.appointment.write','case.follow_up_task.write','case.contact_record.create','case.status.update'].includes(p))};
        };
        const options={enabled:true,cookieFetch:(...args)=>window.StaffAuth.cookieFetch(...args)};
        if(template){
            const definitions=[
                ['case.contact_record.read','#detail-contact-records-title','MedicalContactRecordsController','MedicalContactRecordsCandidate'],
                ['case.appointment.read','#detail-appointment-panel','MedicalAppointmentsController','MedicalAppointments'],
                ['case.follow_up_task.read','#case-todo-panel','MedicalFollowUpTasksController','MedicalFollowUpTasks']
            ];
            for(const [permission,selector,controller,adapter] of definitions){
                if(window.StaffAuth.hasPermission(permission))trackingControllers.push(window[controller].attach(document,{enabled:true,getContext,
                    client:window[adapter].createClient({...options,allowCandidateRequests:true})}));
                else {const section=panels[1].querySelector(selector)?.closest('section');if(section)section.replaceChildren(node('p','您沒有查閱此資料的權限。'));}
            }
        }
        if(window.StaffAuth.hasPermission('case.status_history.read')){statusController=window.MedicalCaseStatusController.attach(panels[1],{enabled:true,getContext,client:window.MedicalCaseStatus.createClient(options)});trackingControllers.push(statusController);}
        if(assignmentTemplate){
            if(window.StaffAuth?.getCurrentUser()?.role==='CASE_MANAGER'&&window.StaffAuth.hasPermission('case.assignment.read')){
                trackingControllers.push(window.MedicalAssessmentAssignmentsController.attach(document,{enabled:true,getContext,
                    client:window.MedicalAssessmentAssignments.createClient(options)}));
            }else {panels[3].replaceChildren(panel('評估人員分配',[['狀態','您沒有查閱評估分配的權限。']]));}
        }
        const records = node("div");let assignLink=null;
        if (window.StaffAuth?.getCurrentUser()?.role === "CASE_MANAGER" && window.StaffAuth.hasPermission("form.assign") && window.MedicalApi.uuid(value.id)) {
            const assign = node("a", "指派表單", "primary-button");
            assign.href = "form-assign.html?source=api&caseId=" + encodeURIComponent(value.id);
            assignLink=assign;
            const shortcut=node('a',undefined,'primary-button detail-assign-shortcut');shortcut.href=assign.getAttribute("href");
            const plus=icon('plus','');shortcut.append(plus.firstChild,node('span','指派表單'));heading.append(shortcut);
        }
        panels[2].append(records);
        const progress=summary.children[2].querySelector('strong'),progressHint=summary.children[2].querySelector('small');
        const renderTasks=window.MedicalTaskView.mount(records, progress, loadTasks, document, {getContext,assignLink});
        taskView=state=>{
            renderTasks(state);
            // Upper card is strictly current-round data; never fall back to historical totals.
            const current=state.completionPhase==='ready'?state.completion?.currentRound:null;
            const trackingProgress=panels[1].querySelector('[data-tracking-form-progress]');
            if(trackingProgress)trackingProgress.textContent=current?`${current.requiredSubmittedCount} / ${current.requiredTaskCount} 已完成`:model.missing;
            progress.textContent=current?`${current.requiredSubmittedCount} / ${current.requiredTaskCount}`:state.completionPhase==='loading'?'載入中…':model.missing;
            progressHint.textContent=current?`第 ${current.assignmentRound??'未確認'} 輪必要問卷：已提交 ${current.requiredSubmittedCount} 份，共 ${current.requiredTaskCount} 份`:'當輪必要問卷完成情形';
        };
        taskView.dispose=renderTasks.dispose;
        loadTasks();
    }
    const store = model.createStore(model.createApiAdapter(client), {
        onChange: render, canRead: () => Boolean(window.StaffAuth?.getCurrentUser())
    });
    function load() {
        if (route.invalid || !window.MedicalApi.uuid(route.caseId)) store.fail({ status: 404 });
        else void store.detail(route.caseId);
    }
    render(store.snapshot());
    if (window.StaffAuth?.getCurrentUser()) load();
    document.addEventListener("staff-authenticated", load);
    function refreshCaseState(){
        if(!window.StaffAuth?.getCurrentUser()||taskStore.snapshot().completionPhase!=='ready')return;
        const expected=sessionGeneration;
        void client.caseDetail(route.caseId).then(dto=>{
            if(expected!==sessionGeneration||!window.StaffAuth?.getCurrentUser())return;
            const category=model.category(dto.caseStatus),label=model.filterLabels[category],badge=main.querySelector('.detail-identity .status-badge'),summary=main.querySelector('.detail-summary-card strong');
            if(badge){badge.textContent=label;badge.className='status-badge status-'+category;}if(summary)summary.textContent=label;
        }).catch(()=>{});
        void statusController?.reload();
    }
    document.addEventListener('medical-case-data-changed',loadTasks);
    document.addEventListener("staff-permissions-changed", () => {
        sessionGeneration++;
        sensitiveView?.dispose();sensitiveView=null;
        trackingControllers.forEach(c=>c.dispose());trackingControllers=[];statusController=null;
        bindingController?.refresh();
        if (!window.StaffAuth?.getCurrentUser()) {
            clearingPermissions = true;
            try { const phase=window.StaffAuth?.getPermissionState();if(phase==='pending')store.clearData();else store.fail({status:phase==='forbidden'?403:phase==='expired'?401:503}); } finally { clearingPermissions = false; }
        }
    });
    window.addEventListener("pagehide", () => {sensitiveView?.dispose();sensitiveView=null;store.invalidate();});
})();
