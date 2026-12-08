(function (root, factory) {
    const view = factory();
    if (typeof module === "object" && module.exports) module.exports = view;
    else root.MedicalTaskView = view;
})(typeof window === "undefined" ? globalThis : window, function () {
    "use strict";
    function mount(container, summary, retry, document = container.ownerDocument) {
        const node = (tag, text, className) => {
            const element = document.createElement(tag);
            if (text !== undefined) element.textContent = String(text);
            if (className) element.className = className;
            return element;
        };
        function notice(parent, message, error) {
            const text = node("p", message); text.setAttribute("role", "status"); parent.append(text);
            if (error) {
                const button = node("button", "重新載入", "primary-button"); button.type = "button";
                button.addEventListener("click", retry); parent.append(button);
            }
        }
        let downloads=[];
        const dispose=()=>{downloads.forEach(c=>c.dispose());downloads=[];};
        const render=state=>{
            dispose();
            container.replaceChildren(); container.setAttribute("aria-busy", String(state.phase === "loading" || state.completionPhase === "loading"));
            summary.textContent = state.completionPhase === "ready" ?
                `必要已提交 ${state.completion.requiredSubmittedCount} / ${state.completion.requiredTaskCount}` :
                state.completionPhase === "error" ? "未提供" : "載入中…";
            const current=state.completion?.currentRound;
            if(current){const round=node('section',undefined,'panel');round.append(node('h2','當前評估輪次：'+(current.assignmentRound??'未確認')),node('p',current.assignmentsConfirmedAtUtc?'已確認指派完成':'尚未確認指派完成'),node('p',`當輪必要問卷：已提交 ${current.requiredSubmittedCount} / ${current.requiredTaskCount}`));container.append(round);
                summary.textContent=`當輪必要已提交 ${current.requiredSubmittedCount} / ${current.requiredTaskCount}`;
            }
            const progress = node("section", undefined, "panel"); progress.append(node("h2", "問卷任務統計（全部輪次）"));
            if (state.completionPhase === "ready") {
                const c = state.completion, dl = node("dl", undefined, "detail-data-grid");
                [["已指派任務數", c.totalTaskCount], ["必要任務數", c.requiredTaskCount], ["必要已提交", c.requiredSubmittedCount],
                    ["必要待填", c.requiredPendingCount], ["必要進行中", c.requiredInProgressCount],
                    ["必要任務皆已提交", c.allRequiredSubmitted ? "是" : "否"]].forEach(([label, value]) => {
                    const row = node("div"); row.append(node("dt", label), node("dd", value)); dl.append(row);
                });
                progress.append(dl, node("p", "以上為全部輪次的服務統計，不代表當輪完成度、評估完成或個案結案。"));
            } else notice(progress, state.completionError?.message || "正在載入問卷統計…", state.completionPhase === "error");
            const records = node("section", undefined, "panel"); records.append(node("h2", "已指派表單紀錄"));
            if (state.phase !== "ready") notice(records, state.error?.message ||
                (state.phase === "empty" ? "目前尚未指派任何表單。" : "正在載入表單紀錄…"), state.phase === "error");
            else {
                const wrap = node("div", undefined, "table-wrap detail-table-wrap"); wrap.tabIndex = 0;
                wrap.setAttribute("role", "region"); wrap.setAttribute("aria-label", "已指派表單紀錄，可橫向捲動");
                const table = node("table", undefined, "detail-forms-table medical-api-task-table"), head = node("thead"), tr = node("tr"), body = node("tbody");
                ["問卷／版本", "填答角色", "狀態", "輪次", "必要性", "提交時間", "填答結果", "下載"].forEach(label => {
                    const th = node("th", label); th.setAttribute("scope", "col"); tr.append(th);
                });
                head.append(tr);
                state.rows.forEach(row => {
                    const item = node("tr");
                    [row.title + "／" + row.version, row.role, row.statusLabel, row.round, row.required, row.submittedAt, row.result]
                        .forEach((text, index) => {
                            const cell = node("td", text);
                            if (index === 6 && row.status === "SUBMITTED" && document.defaultView?.StaffAuth?.hasPermission("questionnaire.result.read")===true) {
                                const link = node("a", "查看結果", "text-button");
                                link.href = "response-detail.html?source=api&caseId=" + encodeURIComponent(row.caseId) + "&taskId=" + encodeURIComponent(row.taskId);
                                cell.replaceChildren(link);
                            }
                            item.append(cell);
                        });
                    if(row.status==='CANCELLED'){
                        const metadata=node('td','取消者：'+(row.cancelledByUserId??'未提供')+'；時間：'+(row.cancelledAtUtc?new Date(row.cancelledAtUtc).toLocaleString('zh-TW',{timeZone:'Asia/Taipei'}):'未提供')+'；原因：'+(row.cancellationReason??'未提供'));item.children[6].append(node('p',metadata.textContent));
                    }
                    const cell=node('td');
                    if(row.status==='SUBMITTED'&&document.defaultView?.StaffAuth?.hasPermission('form.export')===true){
                        const button=node('button','下載 Excel','text-button'),note=node('p');button.type='button';note.setAttribute('role','status');cell.append(button,note);
                        const win=document.defaultView,user=win.StaffAuth.getCurrentUser();
                        downloads.push(win.MedicalExcelDownload.attach(document,{enabled:true,button,note,
                            client:win.MedicalExcelDownload.createClient({enabled:true,cookieFetch:(...args)=>win.StaffAuth.cookieFetch(...args)}),
                            getContext:()=>({caseId:row.caseId,taskId:row.taskId,taskStatus:row.status,
                                exportAllowed:win.StaffAuth.getCurrentUser()===user&&win.StaffAuth.hasPermission('form.export'),sessionKey:user.userId})}));
                    }else cell.textContent=row.status==='SUBMITTED'?'無下載權限':'尚未提交';
                    item.append(cell);body.append(item);
                });
                table.append(head, body); wrap.append(table); records.append(wrap);
            }
            container.append(progress, records);
        };
        render.dispose=dispose;return render;
    }
    return { mount };
});
