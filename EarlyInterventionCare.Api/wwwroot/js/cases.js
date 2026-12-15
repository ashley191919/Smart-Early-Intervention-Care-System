(() => {
    "use strict";
    const panel = document.querySelector(".cases-panel");
    if (!panel) return;
    const model = window.MedicalCases, route = window.MedicalCaseMode;
    const apiMode = route.mode === "api", pageSize = 10;
    const state = { search: "", status: "all", sort: "default", page: 1 };
    const search = panel.querySelector("#cases-search-input");
    const clearSearch = panel.querySelector("#cases-search-clear");
    const filters = panel.querySelector(".cases-filters");
    const sort = panel.querySelector("#cases-sort");
    sort.options[0].textContent="最近更新（新到舊）";
    const list = panel.querySelector("#cases-list");
    const range = panel.querySelector("#cases-range");
    const pagination = panel.querySelector("#cases-pagination");
    const feedback = panel.querySelector("#cases-feedback");
    let store,searchTimer=null;
    const cancelSearch=()=>{if(searchTimer!==null){window.clearTimeout(searchTimer);searchTimer=null;}};
    const queryApi=(page=1)=>{cancelSearch();return store.search({filter:state.status,search:state.search,sort:state.sort,page,pageSize});};
    const node = (tag, text, className) => {
        const element = document.createElement(tag);
        if (text !== undefined) element.textContent = text;
        if (className) element.className = className;
        return element;
    };
    const labels = model.filterLabels;
    filters.replaceChildren();
    for (const [value, label] of Object.entries(labels)) {
        const button = node("button", label, "cases-filter"); button.type = "button";
        button.dataset.filterStatus = value; button.setAttribute("aria-controls", "cases-list");
        button.addEventListener("click", () => { state.status = value; state.page = 1;if(apiMode)void queryApi(1);else render(); });
        filters.append(button);
    }
    if (apiMode) {
        search.placeholder = "搜尋遮罩姓名或個案編號";
        panel.querySelector('label[for="cases-search-input"]').textContent = search.placeholder;
        panel.querySelector("#cases-scope").hidden = false;
        panel.querySelector('label[for="cases-sort"]').textContent="排序";
        sort.options[0].textContent = "最近更新（新到舊）";

    }
    function cell(text) { return node("td", text); }
    function row(item) {
        const tr = node("tr"); tr.dataset.caseId = item.id;
        const person = node("div", undefined, "case-person");
        const avatar = node("span", item.name.slice(0, 1), "case-avatar"); avatar.setAttribute("aria-hidden", "true");
        person.append(avatar, node("strong", item.name));
        const first = cell(); first.append(person);
        const status = cell(); status.append(node("span", apiMode ? labels[model.category(item.status)] : item.statusLabel || labels[item.status], "status-badge status-" + (item.statusClass || item.status)));
        const priority = cell();priority.dataset.casePriorityUi="";priority.hidden=true;
        const showPriority = !apiMode && item.priority === "high" && state.status !== "completed";
        priority.append(node("span", apiMode ? model.missing : showPriority ? "優先" : "—",
            showPriority ? "priority-badge priority-high" : "priority-normal"));
        const updated = cell();
        const time = node("time", apiMode ? new Intl.DateTimeFormat("en-CA", { timeZone: "Asia/Taipei", year:"numeric", month:"2-digit", day:"2-digit" }).format(new Date(item.updatedAt)).replaceAll("-", "/") : item.updatedAt.replaceAll("-", "/"));
        time.dateTime = item.updatedAt; updated.append(time);
        const actions = cell();
        const href = apiMode ? item.detailHref : window.MedicalDemoAccess?.active ? window.MedicalDemoAccess.detailHref(item.id) :
            item.id === "DEMO-001" ? "case-detail.html" : item.id === "DEMO-024" ? "case-detail-empty.html" : null;
        const link = node(href ? "a" : "button", "查看個案 →", "text-button");
        if (href) link.href = href;
        else { link.type = "button"; link.disabled = true; actions.append(node("small", "尚未提供此個案詳細資料", "cases-detail-hint")); }
        link.setAttribute("aria-label", "查看個案：" + item.name + " " + (item.code || item.id)); actions.prepend(link);
        tr.append(first, cell(item.code || item.id), status, priority, cell(item.contactName), updated, actions);
        Array.from(tr.children).forEach((td, index) => { td.dataset.label = ["個案", "個案編號", "處理狀態", "優先程度", "聯絡人", "最近更新", "操作"][index]; });
        return tr;
    }
    function pageButton(label, page, disabled, current = false) {
        const button = node("button", label, "cases-page-button"); button.type = "button"; button.disabled = disabled;
        button.setAttribute("aria-label", label === "‹" ? "上一頁" : label === "›" ? "下一頁" : "第 " + page + " 頁");
        if (current) { button.setAttribute("aria-current", "page"); button.classList.add("is-current"); }
        button.addEventListener("click", () => {
            if (apiMode) void queryApi(page);
            else { state.page = page; render(); }
        });
        return button;
    }
    function render() {
        const data = store?.snapshot() || { phase: "loading", rows: [], page: 1 };
        list.replaceChildren(); pagination.replaceChildren(); range.textContent = ""; feedback.textContent = "";
        panel.setAttribute("aria-busy", String(data.phase === "loading"));
        Array.from(filters.children).forEach(button => {
            const selected = button.dataset.filterStatus === state.status;
            button.classList.toggle("is-selected", selected); button.setAttribute("aria-pressed", String(selected));
        });
        if (data.phase === "loading" || data.phase === "error") {
            const message = data.phase === "error" ? data.error.message : "正在載入個案…";
            const tr = node("tr"), td = cell(message); td.colSpan = 7; td.className = "cases-empty"; tr.append(td); list.append(tr);
            feedback.textContent = data.phase === "error" ? message : "";
            pagination.hidden = true; return;
        }
        const rows = apiMode ? data.rows : model.selectRows(data.rows, { ...state, mode: route.mode });
        const pageCount = Math.max(1, Math.ceil(apiMode?data.totalCount/data.pageSize:rows.length/pageSize));
        state.page = apiMode?data.page:Math.min(state.page, pageCount);
        const start = apiMode ? 0 : (state.page - 1) * pageSize;
        const visible = apiMode ? rows : rows.slice(start, start + pageSize);
        if (!visible.length) {
            const tr = node("tr"), td = cell(apiMode ? (data.totalCount?"此頁已超出結果範圍，請重新查詢。":"目前沒有符合條件的個案") : (data.rows.length ? "找不到符合條件的個案" : "目前沒有可顯示的個案"));
            td.colSpan = 7; td.className = "cases-empty"; tr.append(td); list.append(tr);
        } else visible.forEach(item => list.append(row(item)));
        range.textContent = "共 " + (apiMode ? data.totalCount : rows.length) + " 筆";
        pagination.hidden = false;
        const current = apiMode ? data.page : state.page;
        pagination.append(pageButton("‹", current - 1, current === 1));
        if (apiMode){
            const last=Math.min(pageCount,window.MedicalApi.casePageLimit),pages=[...new Set([1,...Array.from({length:5},(_,i)=>current+i-2).filter(p=>p>=1&&p<=last),last])].sort((a,b)=>a-b);
            pages.forEach((page,i)=>{if(i&&page-pages[i-1]>1)pagination.append(node('span','…'));pagination.append(pageButton(String(page),page,page===current,page===current));});
        }
        else for (let page = 1; page <= pageCount; page++) pagination.append(pageButton(String(page), page, false, page === current));
        pagination.append(pageButton("›", current + 1, apiMode ? current>=pageCount||current>=window.MedicalApi.casePageLimit : current === pageCount));
    }
    function searchChanged(){
        cancelSearch();state.search=search.value;state.page=1;clearSearch.hidden=!search.value;
        if(apiMode){store.invalidate();searchTimer=window.setTimeout(()=>{searchTimer=null;void queryApi(1);},250);}else render();
    }
    search.addEventListener('input',event=>{if(!event.isComposing)searchChanged();});
    search.addEventListener('compositionend',searchChanged);
    sort.addEventListener("change", () => { state.sort = sort.value; state.page = 1; if(apiMode)void queryApi(1);else render(); });
    clearSearch.addEventListener("click", () => { search.value="";searchChanged();if(apiMode)void queryApi(1);search.focus(); });
    function reload() {
        if (apiMode && !window.StaffAuth?.getCurrentUser()) void window.StaffAuth.requireStaffSession();
        else if (store) {if(apiMode)void queryApi(store.snapshot().page);else void store.list(1,pageSize);}
    }
    // Recover transient failures internally; normal searches/filters remain available for retry.
    const recover = () => { if(store?.snapshot().phase==="error")reload(); };
    window.addEventListener("online",recover);
    window.addEventListener("focus",recover);
    function start(adapter) {
        store = model.createStore(adapter, { onChange: render, canRead: () => !apiMode || Boolean(window.StaffAuth?.getCurrentUser()) });
        if (route.invalid) { store.fail({ status: 404 }); return; }
        if (!apiMode || window.StaffAuth?.getCurrentUser()) void store.list();
        else render();
    }
    if (apiMode){
        store=model.createSearchStore(window.MedicalApi.createClient(),{onChange:render,canRead:()=>window.StaffAuth?.hasPermission('case.read')===true});
        if(route.invalid)store.fail({status:404});else if(window.StaffAuth?.getCurrentUser())void queryApi(1);else render();
    }
    else {
        // Demo data is loaded only on this explicit path, never as an API error fallback.
        const script = document.createElement("script"); script.src = "js/case-demo-data.js?v=20261024-case-read1";
        script.onload = () => start(model.createDemoAdapter(window.MedicalDemoAccess?.active ? window.MedicalDemoAccess.list() : window.MedicalCaseDemo));
        script.onerror = () => { start(model.createDemoAdapter([])); store.fail({ status: 503 }); };
        document.head.append(script); render();
    }
    document.addEventListener("staff-authenticated", () => { if (apiMode && store && !route.invalid) void queryApi(store.snapshot().page); });
    document.addEventListener("staff-permissions-changed", () => {
        if(apiMode&&store&&!window.StaffAuth?.getCurrentUser()){
            cancelSearch();const phase=window.StaffAuth?.getPermissionState();
            if(phase==='pending')store.clearData();else store.fail({status:phase==='forbidden'?403:phase==='expired'?401:503});
        }
    });
    window.addEventListener("pagehide", () => {cancelSearch();store?.invalidate();});
    window.addEventListener("pageshow", event => { if (event.persisted && !apiMode && store) void store.list(); });
})();
