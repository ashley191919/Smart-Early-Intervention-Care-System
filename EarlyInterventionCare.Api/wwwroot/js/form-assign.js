(() => {
    "use strict";
    const form = document.querySelector("#form-assign-form");
    if (!form) return;
    const route = window.MedicalCases?.route(location.search, window.MedicalApiConfig) || { invalid: true };
    setupFormal(form, route);
    function setupFormal(form,route){
        const back=document.querySelector('.assign-back-nav a');
        if(route.invalid||!window.MedicalApi.uuid(route.caseId)||location.protocol!=='https:'){
            const status=document.getElementById('assignment-status');status.hidden=false;status.textContent='請從正式個案詳情與 HTTPS 網址開啟指派頁。';back.href='cases.html?source=api';return;
        }
        let generation=0;
        const getContext=()=>{const user=window.StaffAuth?.getCurrentUser();return user?{caseId:route.caseId,sessionKey:user.userId+':'+generation,role:user.role,permissions:user.permissions}:null;};
        document.addEventListener('staff-permissions-changed',()=>generation++);
        back.href=form.querySelector('.assign-secondary-button').href='case-detail.html?source=api&caseId='+encodeURIComponent(route.caseId)+'&tab=forms';
        window.MedicalAssessmentRoundsController.attach(form,{getContext,client:window.MedicalAssessmentRounds.createClient({
            apiClient:window.MedicalApi.createClient(),cookieFetch:(...args)=>window.StaffAuth.cookieFetch(...args)})});
    }
})();
