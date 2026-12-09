'use strict';

// Isolated HTTPS browser fixture: real product files, synthetic auth responses only.
// Never connects to 5191, starts the API, reads credentials, or accesses MySQL.
const { chromium } = require(process.env.MEDICAL_PLAYWRIGHT_MODULE || 'playwright');
const assert = require('node:assert/strict');
const fs = require('node:fs/promises');
const path = require('node:path');
const { execFileSync } = require('node:child_process');
const root = path.resolve(__dirname, '../EarlyInterventionCare.Api/wwwroot');
const origin = 'https://medical-login.invalid';
const baseline = '606b80c5b78694d758538e26b511edf13ebb3e3c';
const artifactDir = process.env.MEDICAL_LOGIN_ARTIFACT_DIR;
const inputs = ['organization-code', 'staff-account', 'staff-password'];
const complete = ['SYNTH-ORG', 'synthetic-staff', ' synthetic-password '];
const messages = ['請輸入單位代碼。', '請輸入醫療人員帳號。', '請輸入登入密碼。'];
const user = { userId: '30000000-0000-4000-8000-000000000001', username: complete[1], role: 'CASE_MANAGER', permissions: [] };
const scenarios = [];
let checks = 0;
function check(value, label) { assert.ok(value, label); checks++; }

async function setup(browser, { before = false, existingSession = false, rejectLogin = false } = {}) {
    const context = await browser.newContext({ viewport: { width: 1280, height: 720 } });
    const page = await context.newPage();
    const errors = [], consoleErrors = [], unexpected = [], requests = [];
    let session = existingSession;
    page.on('pageerror', error => errors.push(error.message));
    page.on('console', message => { if (message.type() === 'error') consoleErrors.push(message.text()); });
    await page.route('**/*', async route => {
        const request = route.request(), url = new URL(request.url());
        if (url.origin !== origin) { unexpected.push(request.url()); return route.abort(); }
        const json = (body, status = 200, headers = {}) => route.fulfill({ status, contentType: 'application/json', body: JSON.stringify(body), headers });
        if (url.pathname.startsWith('/api/')) {
            requests.push({ path: url.pathname, method: request.method(), headers: request.headers(), body: request.postDataJSON() });
            if (url.pathname === '/api/auth/csrf') return session ? json({ requestToken: 'synthetic-csrf' }) : json({}, 401);
            if (url.pathname === '/api/auth/staff-session') {
                if (rejectLogin) return json({ message: 'SYNTHETIC PRIVATE FAILURE DETAIL' }, 401);
                session = true;
                return json({ ...user, expiresAt: '2099-01-01T00:00:00Z' }, 200,
                    { 'Set-Cookie': '__Host-earlycare-staff=synthetic-session; Path=/; Secure; HttpOnly; SameSite=Strict' });
            }
            if (url.pathname === '/api/auth/me') return session ? json(user) : json({}, 401);
            if (url.pathname === '/api/auth/logout') {
                session = false;
                return route.fulfill({ status: 204, headers: { 'Set-Cookie': '__Host-earlycare-staff=; Path=/; Max-Age=0; Secure; HttpOnly; SameSite=Strict' } });
            }
            unexpected.push(url.pathname);
            return json({}, 404);
        }
        if (url.pathname === '/favicon.ico') return route.fulfill({ status: 204 });
        try {
            const file = path.resolve(root, '.' + url.pathname);
            if (!file.startsWith(root + path.sep)) throw Error('outside static root');
            const original = before && ['/staff-login.html', '/js/staff-login.js', '/css/staff-login.css'].includes(url.pathname);
            const body = original ? execFileSync('git', ['show', baseline + ':EarlyInterventionCare.Api/wwwroot' + url.pathname], { cwd: root }) : await fs.readFile(file);
            return route.fulfill({ body, contentType: { '.html': 'text/html; charset=utf-8', '.js': 'text/javascript; charset=utf-8', '.css': 'text/css; charset=utf-8', '.png': 'image/png', '.svg': 'image/svg+xml' }[path.extname(file)] || 'application/octet-stream' });
        } catch (error) { unexpected.push(url.pathname); return route.fulfill({ status: 404 }); }
    });
    return {
        context, page, requests,
        expire: () => { session = false; },
        open: async () => { await page.goto(origin + '/staff-login.html'); await page.locator('.login-form .login-button:enabled').waitFor(); },
        close: async () => {
            check(errors.length === 0, 'no JavaScript errors: ' + errors.join(', '));
            check(unexpected.length === 0, 'no unexpected requests: ' + unexpected.join(', '));
            // Chromium reports expected HTTP 401 responses as resource console errors.
            check(consoleErrors.every(message => /^Failed to load resource: the server responded with a status of 401/.test(message)), 'no unexpected console errors: ' + consoleErrors.join(', '));
            await page.setViewportSize({ width: 1280, height: 720 });
            await context.close();
        }
    };
}

async function fill(page, values) {
    for (let i = 0; i < inputs.length; i++) await page.locator('#' + inputs[i]).fill(values[i]);
}
async function submit(page) { await page.locator('.login-form .login-button').click(); }
async function screenshot(page, name) {
    if (!artifactDir) return;
    await page.screenshot({ path: path.join(artifactDir, name + '.png'), fullPage: true });
}
async function layout(page, desktop) {
    const value = await page.evaluate(() => ({ width: innerWidth, height: innerHeight, documentWidth: document.documentElement.scrollWidth, documentHeight: document.documentElement.scrollHeight }));
    check(value.documentWidth <= value.width, 'no horizontal overflow');
    if (desktop) check(value.documentHeight <= value.height, 'desktop login and errors fit viewport');
    const button = page.locator('.login-form .login-button');
    await button.scrollIntoViewIfNeeded();
    const bounds = await button.boundingBox();
    check(bounds.x >= 0 && bounds.y >= 0 && bounds.x + bounds.width <= value.width + 1 && bounds.y + bounds.height <= value.height + 1, 'submit remains accessible');
    const hints = await page.locator('.login-field-error:visible').evaluateAll(nodes => nodes.map(node => ({ box: node.getBoundingClientRect().toJSON(), input: node.previousElementSibling.getBoundingClientRect().toJSON() })));
    check(hints.every(({ box, input }) => box.top >= input.bottom && box.left >= 0 && box.right <= value.width), 'hints below associated fields and inside viewport');
}

(async () => {
    if (artifactDir) await fs.mkdir(artifactDir, { recursive: true });
    const browser = await chromium.launch({ headless: true, executablePath: process.env.MEDICAL_BROWSER_EXE || 'C:/Program Files/Google/Chrome/Application/chrome.exe' });
    try {
        let baselineImage;
        const before = await setup(browser, { before: true });
        try {
            await before.page.setViewportSize({ width: 1440, height: 900 });
            await before.open();
            baselineImage = await before.page.screenshot();
            await screenshot(before.page, 'before-login-1440');
            await submit(before.page);
            check(await before.page.locator('.login-error-state').isVisible(), 'baseline empty submission switches to failure screen');
            await screenshot(before.page, 'before-required-1440');
        } finally { await before.close(); }

        for (const viewport of [{ width: 1440, height: 900 }, { width: 390, height: 844 }]) {
            const x = await setup(browser), { page } = x;
            try {
                await page.setViewportSize(viewport);
                await x.open();
                check(await page.locator('.login-field-error:visible').count() === 0, 'no initial errors');
                if (viewport.width === 1440) check((await page.screenshot()).equals(baselineImage), 'pristine desktop visuals unchanged pixel for pixel');
                await screenshot(page, 'after-login-' + viewport.width);
                await page.locator('#open-staff-faq').click();
                const dialog = page.locator('#staff-faq-dialog');
                check(await dialog.isVisible(), 'existing FAQ still opens');
                const dialogBounds = await dialog.boundingBox();
                check(dialogBounds.x >= 0 && dialogBounds.y >= 0 && dialogBounds.x + dialogBounds.width <= viewport.width + 1 && dialogBounds.y + dialogBounds.height <= viewport.height + 1, 'FAQ fits viewport');
                await page.keyboard.press('Escape');
                check(await dialog.isHidden(), 'existing FAQ still closes');
                for (let missing = 0; missing < inputs.length; missing++) {
                    const values = [...complete]; values[missing] = '';
                    await fill(page, values); await submit(page);
                    check(await page.locator('.login-form').isVisible() && await page.locator('.login-error-state').isHidden(), 'missing field stays in form');
                    check(await page.locator('.login-field-error:visible').count() === 1, 'only missing field has error');
                    check(await page.locator('#' + inputs[missing] + '-error').innerText() === messages[missing], 'field-specific message');
                    check(await page.evaluate(() => document.activeElement.id) === inputs[missing], 'first missing field focused');
                    for (let i = 0; i < inputs.length; i++) check(await page.locator('#' + inputs[i]).inputValue() === values[i], 'other values preserved');
                    check(x.requests.length === 0, 'incomplete form makes no API request');
                    scenarios.push(viewport.width + ': missing ' + inputs[missing]);
                }
                await fill(page, ['', '', '']); await submit(page);
                check(await page.locator('.login-field-error:visible').count() === 3, 'all empty fields marked');
                check(await page.evaluate(() => document.activeElement.id) === inputs[0], 'first field focused when all empty');
                await layout(page, viewport.width === 1440);
                await screenshot(page, 'after-required-' + viewport.width);
                await fill(page, [' \u3000 ', ' \u3000 ', ' \u3000 ']); await submit(page);
                check(await page.locator('.login-field-error:visible').count() === 3 && x.requests.length === 0, 'whitespace including password blocked without requests');
                await fill(page, complete);
                check(await page.locator('.login-field-error:visible').count() === 0, 'corrections clear hints immediately');
                check(await page.locator('input[aria-invalid="true"]').count() === 0, 'corrections clear invalid state');
                await page.locator('#staff-account').fill('');
                check(await page.locator('#staff-account-error').isVisible(), 'clearing corrected field restores hint');
                await page.locator('#staff-account').fill(complete[1]);
                await page.locator('#staff-password').press('Enter');
                await page.waitForURL(url => url.pathname === '/staff-dashboard.html');
                await page.waitForFunction(() => window.StaffAuth?.getCurrentUser());
                const posts = x.requests.filter(r => r.path === '/api/auth/staff-session');
                check(posts.length === 1, 'corrected complete form submits once with Enter');
                assert.deepEqual(posts[0].body, { organizationCode: complete[0], username: complete[1], password: complete[2] }); checks++;
                check((await x.context.cookies()).some(c => c.name === '__Host-earlycare-staff' && c.httpOnly && c.secure && c.sameSite === 'Strict'), 'synthetic success retains secure HttpOnly cookie transport');
                check(await page.evaluate(() => !document.cookie.includes('__Host-earlycare-staff')), 'session cookie not exposed to JavaScript');
                await page.locator('#staff-user-toggle').click();
                await page.locator('#staff-header-logout').click();
                await page.waitForURL(url => url.pathname === '/staff-login.html');
                const logout = x.requests.find(r => r.path === '/api/auth/logout');
                check(logout?.method === 'POST' && logout.headers['x-earlycare-csrf'] === 'synthetic-csrf', 'logout retains CSRF header');
                check(!(await x.context.cookies()).some(c => c.name === '__Host-earlycare-staff'), 'logout clears synthetic cookie');
                scenarios.push(viewport.width + ': all empty, whitespace, correction, successful redirect and logout');
            } finally { await x.close(); }
        }

        for (const wrong of [0, 1, 2]) {
            const x = await setup(browser, { rejectLogin: true }), { page } = x;
            try {
                await x.open(); const values = [...complete]; values[wrong] = 'synthetic-wrong';
                await fill(page, values); await submit(page);
                await page.locator('.login-error-state').waitFor();
                check(await page.locator('.login-error-state p').innerText() === '登入資料有誤，請確認後重新輸入。', 'same safe failure message for each wrong credential');
                check(await page.locator('.login-form').isHidden(), 'server rejection retains original failure screen');
                check(!await page.locator('body').innerText().then(text => text.includes('SYNTHETIC PRIVATE')), 'backend detail never displayed');
                check(await page.locator('#staff-password').inputValue() === '', '401 clears password');
                await page.locator('.retry-login-button').click();
                check(await page.locator('.login-form').isVisible(), 'retry returns to original form');
                check(await page.locator('#organization-code').inputValue() === values[0] && await page.locator('#staff-account').inputValue() === values[1], 'retry preserves account and organization');
                await submit(page);
                check(await page.locator('#staff-password-error').isVisible() && x.requests.filter(r => r.path === '/api/auth/staff-session').length === 1, 'retry with cleared password stays local');
                scenarios.push('401: wrong ' + inputs[wrong]);
            } finally { await x.close(); }
        }

        const existing = await setup(browser, { existingSession: true });
        try {
            await existing.open(); await fill(existing.page, complete); await submit(existing.page);
            await existing.page.waitForURL(url => url.pathname === '/staff-dashboard.html');
            await existing.page.waitForFunction(() => window.StaffAuth?.getCurrentUser());
            check(existing.requests.find(r => r.path === '/api/auth/staff-session').headers['x-earlycare-csrf'] === 'synthetic-csrf', 'existing-session login retains CSRF');
            existing.expire();
            await existing.page.evaluate(() => window.StaffAuth.requireStaffSession());
            await existing.page.waitForURL(url => url.pathname === '/staff-login.html');
            check(await existing.page.locator('.login-form').isVisible(), 'expired session returns to login');
            scenarios.push('existing-session CSRF and session expiry');
        } finally { await existing.close(); }

        const result = { checks, scenarios, viewports: ['1440x900', '390x844'], authentication: 'synthetic HTTPS fixture, not real backend acceptance', database: 'none' };
        if (artifactDir) await fs.writeFile(path.join(artifactDir, 'browser-results.json'), JSON.stringify(result, null, 2));
        console.log(JSON.stringify(result, null, 2));
    } finally { await browser.close(); }
})().catch(error => { console.error(error); process.exitCode = 1; });
