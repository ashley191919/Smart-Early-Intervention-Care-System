const { test } = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');

const root = path.join(__dirname, '..', 'EarlyInterventionCare.Api', 'wwwroot');
const read = (...parts) => fs.readFileSync(path.join(root, ...parts), 'utf8');

function loadPageScripts(page, entry, globals) {
    const scripts = Array.from(read(page).matchAll(/<script\b[^>]*\bsrc="js\/([^"?]+)(?:\?[^"]*)?"/g),
        match => match[1]);
    const entryIndex = scripts.indexOf(entry);
    assert.ok(entryIndex >= 0, entry + ' is referenced by ' + page);
    const context = vm.createContext({ URL, Headers, AbortController, setTimeout, clearTimeout, ...globals });
    for (const filename of scripts.slice(0, entryIndex + 1)) {
        vm.runInContext(read('js', filename), context, { filename });
    }
}

function assertCookieRequests(calls, paths) {
    assert.deepEqual(calls.map(call => call.url), paths);
    for (const { options } of calls) {
        assert.equal(options.credentials, 'same-origin');
        assert.equal(options.redirect, 'error');
        assert.equal(options.cache, 'no-store');
        assert.equal(new Headers(options.headers).has('Authorization'), false);
    }
}

async function loadStaffAuth(responses) {
    const protectedArea = { hidden: false, cleared: false, replaceChildren() { this.cleared = true; } };
    const errorArea = { hidden: true, textContent: '' };
    const redirects = [];
    const calls = [];
    const document = {
        querySelectorAll(selector) { return selector === '[data-staff-protected]' ? [protectedArea] : []; },
        querySelector(selector) { return selector === '[data-staff-auth-error]' ? errorArea : null; },
        dispatchEvent() {}
    };
    const window = {
        location: { origin: 'https://localhost:7127', replace: (url) => redirects.push(url) },
        addEventListener() {}
    };
    const context = {
        window,
        document,
        Headers,
        URL,
        CustomEvent: class CustomEvent { constructor(type, init) { this.type = type; this.detail = init?.detail; } },
        fetch: async (url, options = {}) => {
            calls.push({ url, options });
            const next = responses.shift();
            if (next instanceof Error) throw next;
            return new Response(next?.body === undefined ? null : JSON.stringify(next.body), { status: next.status });
        }
    };
    loadPageScripts('staff-dashboard.html', 'staff-auth.js', context);
    await new Promise((resolve) => setImmediate(resolve));
    return { protectedArea, errorArea, redirects, calls, auth: window.StaffAuth };
}

async function submitStaffLogin(responses) {
    const handlers = {};
    const makeElement = () => ({
        hidden: false,
        disabled: false,
        value: '',
        textContent: '',
        focus() {},
        setAttribute(name, value) { this.attributes.set(name, String(value)); },
        attributes: new Map(),
        addEventListener(type, handler) { handlers[this.name + ':' + type] = handler; }
    });
    const loginCard = { classList: { add() {}, remove() {} } };
    const loginButton = makeElement(); loginButton.name = 'loginButton'; loginButton.disabled = true;
    const loginForm = makeElement(); loginForm.name = 'loginForm';
    const verificationState = makeElement();
    const loginErrorState = makeElement();
    const errorMessage = makeElement();
    loginErrorState.querySelector = () => errorMessage;
    const retryLoginButton = makeElement(); retryLoginButton.name = 'retryLoginButton';
    const staffAccountInput = makeElement(); staffAccountInput.name = 'staffAccountInput'; staffAccountInput.value = 'staff';
    const staffPasswordInput = makeElement(); staffPasswordInput.name = 'staffPasswordInput'; staffPasswordInput.value = 'correct-password';
    const organizationCodeInput = makeElement(); organizationCodeInput.value = ' SYNTH-ORG ';
    const selectors = new Map([
        ['#organization-code', organizationCodeInput],
        ['.login-card', loginCard], ['.login-button', loginButton], ['.login-form', loginForm],
        ['.verification-state', verificationState], ['.login-error-state', loginErrorState],
        ['.retry-login-button', retryLoginButton], ['#staff-account', staffAccountInput], ['#staff-password', staffPasswordInput]
    ]);
    const calls = [];
    const redirects = [];
    const context = {
        window: { location: { origin: 'https://localhost:7127', assign: (url) => redirects.push(url) } },
        document: { querySelector: (selector) => selectors.get(selector) || null, getElementById:()=>null },
        Headers,
        fetch: async (url, options = {}) => {
            calls.push({ url, options });
            const next = responses.shift();
            return new Response(next?.body === undefined ? null : JSON.stringify(next.body), { status: next.status });
        }
    };
    loadPageScripts('staff-login.html', 'staff-login.js', context);
    assert.equal(loginButton.disabled, false);
    handlers['loginForm:submit']({ preventDefault() {} });
    await new Promise((resolve) => setImmediate(resolve));
    return { calls, redirects };
}

const activeUser = { userId: '10000000-0000-4000-8000-000000000001', username: 'staff', role: 'MEDICAL_STAFF', permissions: [], expiresAt: '2026-10-15T00:30:00Z' };

test('staff login uses the cookie session endpoint without exposing a JWT', async () => {
    const source = read('js', 'staff-login.js');
    const state = await submitStaffLogin([
        { status: 401 },
        { status: 200, body: activeUser }
    ]);
    assertCookieRequests(state.calls, ['/api/auth/csrf', '/api/auth/staff-session']);
    assert.equal(state.calls[1].options.method, 'POST');
    assert.equal(JSON.parse(state.calls[1].options.body).organizationCode, 'SYNTH-ORG');
    assert.deepEqual(state.redirects, ['/staff-dashboard.html?source=api']);
    assert.doesNotMatch(source, /accessTokenInMemory|body\.accessToken|localStorage|sessionStorage|console\s*\./);
});

test('dashboard loads the common cookie authentication guard before exposing its workspace', () => {
    const page = read('staff-dashboard.html');
    assert.match(page, /data-staff-protected hidden/);
    assert.match(page, /data-staff-auth-error/);
    assert.match(page, /js\/staff-auth\.js/);
});

test('common staff authentication uses me, csrf and logout without script-readable token storage', async () => {
    const state = await loadStaffAuth([
        { status: 200, body: activeUser },
        { status: 200, body: { requestToken: 'csrf-token' } },
        { status: 204 }
    ]);
    await state.auth.logout();
    assertCookieRequests(state.calls, ['/api/auth/me', '/api/auth/csrf', '/api/auth/logout']);
    assert.equal(state.calls[2].options.method, 'POST');
    assert.doesNotMatch(read('js', 'staff-auth.js'), /localStorage|sessionStorage|document\.cookie|Authorization\s*:/);
});

test('未登入時 Dashboard 隱藏受保護內容並導回登入頁', async () => {
    const state = await loadStaffAuth([{ status: 401 }]);
    assert.equal(state.protectedArea.hidden, true);
    assert.equal(state.protectedArea.cleared, true);
    assert.deepEqual(state.redirects, ['/staff-login.html?source=api']);
});

test('Dashboard API 回傳 401 時會要求重新登入', async () => {
    const state = await loadStaffAuth([{ status: 401 }]);
    assert.equal(state.calls[0].url, '/api/auth/me');
    assert.equal(state.redirects.length, 1);
});

test('Dashboard API 回傳 403 時顯示權限不足而不導向登入頁', async () => {
    const state = await loadStaffAuth([{ status: 403 }]);
    assert.equal(state.protectedArea.hidden, true);
    assert.equal(state.errorArea.hidden, false);
    assert.match(state.errorArea.textContent, /沒有使用醫療端工作區的權限/);
    assert.deepEqual(state.redirects, []);
});

test('正常登出取得 CSRF token 後清除畫面並返回登入頁', async () => {
    const state = await loadStaffAuth([
        { status: 200, body: activeUser },
        { status: 200, body: { requestToken: 'csrf-token' } },
        { status: 204 }
    ]);
    await state.auth.logout();
    assert.equal(state.calls[1].url, '/api/auth/csrf');
    assert.equal(state.calls[2].url, '/api/auth/logout');
    assert.equal(new Headers(state.calls[2].options.headers).get('X-EarlyCare-CSRF'), 'csrf-token');
    assert.equal(state.protectedArea.cleared, true);
    assert.deepEqual(state.redirects, ['/staff-login.html?source=api']);
});

test('CSRF 驗證失敗時登出不可假裝成功', async () => {
    const state = await loadStaffAuth([
        { status: 200, body: activeUser },
        { status: 200, body: { requestToken: 'csrf-token' } },
        { status: 403 }
    ]);
    await assert.rejects(state.auth.logout(), /未通過安全驗證/);
    assert.deepEqual(state.redirects, []);
    assert.equal(state.protectedArea.hidden, false);
});

test('登出 API 失敗時保留畫面並回報錯誤', async () => {
    const state = await loadStaffAuth([
        { status: 200, body: activeUser },
        { status: 200, body: { requestToken: 'csrf-token' } },
        { status: 503 }
    ]);
    await assert.rejects(state.auth.logout(), /登出服務暫時無法使用/);
    assert.deepEqual(state.redirects, []);
    assert.equal(state.protectedArea.hidden, false);
});

test('已有 Cookie 時重新登入會先取得並送出 CSRF token，且不讀取 Cookie 或 JWT', async () => {
    const source = read('js', 'staff-login.js');
    const state = await submitStaffLogin([
        { status: 200, body: { requestToken: 'csrf-token' } },
        { status: 200, body: activeUser }
    ]);
    assert.match(source, /async function addCsrfForExistingSession/);
    assertCookieRequests(state.calls, ['/api/auth/csrf', '/api/auth/staff-session']);
    assert.equal(new Headers(state.calls[1].options.headers).get('X-EarlyCare-CSRF'), 'csrf-token');
    assert.deepEqual(state.redirects, ['/staff-dashboard.html?source=api']);
    assert.doesNotMatch(source, /document\.cookie|localStorage|sessionStorage|accessToken/);
});

test('header delegates logout to the common session owner', () => {
    const source = read('js', 'staff-header.js');
    assert.match(source, /window\.StaffAuth\.logout\(\)/);
    assert.doesNotMatch(source, /window\.location\.assign\("staff-login\.html"\)/);
});

test('登出錯誤提示不再使用會被產品 CSS 隱藏的 demo class', () => {
    const page = read('staff-dashboard.html');
    const css = read('css', 'staff-header.css');
    assert.match(page, /id="staff-header-logout-feedback" class="header-logout-feedback"/);
    assert.match(css, /\.header-logout-feedback\s*\{\s*display: block;/);
    assert.match(css, /\.header-logout-feedback\[hidden\]\s*\{\s*display: none !important;/);
});
