import assert from 'node:assert/strict';
import { spawn } from 'node:child_process';
import { once } from 'node:events';
import { mkdtemp, readdir, rm, rmdir } from 'node:fs/promises';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { createInterface } from 'node:readline';
import { fileURLToPath } from 'node:url';
import { chromium } from 'playwright-core';
import { createProofAgent, forwardProofPost } from './proof-forward.mjs';

const authority = new URL(process.env.SAPI_PROBE_AUTHORITY);
const webOrigin = 'http://127.0.0.1:4173';
const sharedWarehouse = '00000000-0000-4000-8000-000000000001';
const writer = [process.env.SAPI_PROBE_WRITER_USER, process.env.SAPI_PROBE_WRITER_PASSWORD];
const reader = [process.env.SAPI_PROBE_READER_USER, process.env.SAPI_PROBE_READER_PASSWORD];
const denied = [process.env.SAPI_PROBE_DENIED_USER, process.env.SAPI_PROBE_DENIED_PASSWORD];
const timeout = 10_000;
const dotenv = Object.fromEntries(Object.entries(process.env)
  .filter(([key]) => !/^(SAPI_PROBE_(READER|DENIED|WRITER)_|SAPI_SQL_TEST_CONNECTION|ConnectionStrings__)/i.test(key)));

function processLines(command, args, env = dotenv) {
  const child = spawn(command, args, { env, stdio: ['pipe', 'pipe', 'ignore'], windowsHide: true });
  const exited = once(child, 'exit');
  const output = createInterface(child.stdout)[Symbol.asyncIterator]();
  async function readUntil(matches, ms = timeout) {
    const lines = [];
    const timer = AbortSignal.timeout(ms);
    const timedOut = new Promise(resolve => timer.addEventListener('abort',
      () => resolve({ done: true }), { once: true }));
    while (!timer.aborted) {
      const next = await Promise.race([output.next(), timedOut]);
      if (next.done) break;
      lines.push(next.value);
      if (matches(next.value)) return lines;
    }
    throw new Error('Expected a process readiness signal.');
  }
  return {
    readUntil, exited,
    write: line => child.stdin.write(line + '\n'),
    async stop() {
      if (child.exitCode === null && child.signalCode === null) child.kill();
      await exited;
    },
  };
}

async function authorize(page, account) {
  await page.getByRole('heading', { name: 'Sign in' }).waitFor({ timeout });
  await page.getByLabel('Username').fill(account[0]);
  await page.getByLabel('Password').fill(account[1]);
  await page.getByRole('button', { name: 'Sign in' }).click({ timeout });
  await page.getByRole('heading', { name: 'Authorize access' }).waitFor({ timeout });
  await page.getByRole('button', { name: 'Allow' }).click({ timeout });
}

async function webSignIn(page, account, { initial = true, useCookie = false, retryProfile = false } = {}) {
  if (initial) await page.goto(webOrigin, { timeout });
  await page.locator(initial ? '#warehouse-sign-in' : '#reauthenticate').click({ timeout });
  if (useCookie) await page.getByRole('button', { name: 'Allow' }).click({ timeout });
  else await authorize(page, account);
  if (retryProfile) {
    const retry = page.locator('#profile-retry');
    await retry.waitFor({ timeout });
    assert.equal(await page.locator('#workspace').isVisible(), false);
    await retry.click({ timeout });
  }
  await page.locator('#workspace').waitFor({ timeout });
  assert.equal(await page.evaluate(() => location.pathname + location.search + location.hash), '/');
  assert.deepEqual(await page.evaluate(() => [sessionStorage.length, localStorage.length]), [0, 0]);
}

async function status(page, target, code) {
  await page.locator(`#${target}-status[data-code="${code}"]`).waitFor({ timeout });
}

function warehouse(page, code) {
  return page.locator('#warehouse-list button').filter({ hasText: code });
}

async function startDraft(page, code, name) {
  await page.locator('#warehouse-new').click({ timeout });
  await page.locator('#warehouse-code').fill(code);
  await page.locator('#warehouse-name').fill(name);
}

function observeTraffic(context) {
  const traffic = { exchanges: 0, refresh: 0, creates: 0, updates: [] };
  context.on('request', request => {
    const url = new URL(request.url());
    if (url.origin !== authority.origin || request.method() !== 'POST') return;
    if (url.pathname === '/connect/token') {
      const grant = new URLSearchParams(request.postData() ?? '').get('grant_type');
      if (grant === 'refresh_token') traffic.refresh++;
      if (grant === 'authorization_code') traffic.exchanges++;
    }
    if (url.pathname === '/api/v1/Warehouse/Create') traffic.creates++;
    if (url.pathname === '/api/v1/Warehouse/Update') traffic.updates.push(request.postDataJSON().Entity);
  });
  return traffic;
}

function response(page, path, statusCode) {
  return page.waitForResponse(result =>
    new URL(result.url()).pathname === path && result.status() === statusCode, { timeout });
}

async function checkWebCrud(page, traffic) {
  await warehouse(page, 'SAPI-DEMO').waitFor({ timeout });
  await startDraft(page, 'SAPI-DEMO', 'Duplicate draft');
  await page.locator('#warehouse-save').click({ timeout });
  await status(page, 'warehouse', 'DuplicateWarehouseCode');
  assert.equal(await page.locator('#warehouse-name').inputValue(), 'Duplicate draft');

  await page.locator('#warehouse-code').fill('SAPI-WEB-CHECK');
  await page.locator('#warehouse-note').fill('Preserved note');
  await page.locator('#warehouse-save').click({ timeout });
  await status(page, 'warehouse', 'WarehouseCreated');
  await page.locator('#warehouse-reload').click({ timeout });
  await warehouse(page, 'SAPI-WEB-CHECK').waitFor({ timeout });

  await page.locator('#warehouse-take').selectOption('1');
  await page.locator('#warehouse-next').click({ timeout });
  await warehouse(page, 'SAPI-WEB-CHECK').waitFor({ timeout });
  await page.locator('#warehouse-previous').click({ timeout });
  await warehouse(page, 'SAPI-DEMO').waitFor({ timeout });
  await page.locator('#warehouse-take').selectOption('20');
  await warehouse(page, 'SAPI-WEB-CHECK').click({ timeout });
  await page.locator('#warehouse-name').fill('Updated web warehouse');
  await page.locator('#warehouse-save').click({ timeout });
  await status(page, 'warehouse', 'WarehouseUpdated');
  assert.deepEqual(traffic.updates.at(-1), { Name: 'Updated web warehouse' });
  await warehouse(page, 'SAPI-WEB-CHECK').click({ timeout });
  await page.locator('#warehouse-form').waitFor({ timeout });
  assert.equal(await page.locator('#warehouse-note').inputValue(), 'Preserved note');

  await page.locator('#warehouse-clear-note').check();
  await page.locator('#warehouse-save').click({ timeout });
  await status(page, 'warehouse', 'WarehouseUpdated');
  assert.deepEqual(traffic.updates.at(-1), { Note: null });
  await warehouse(page, 'SAPI-WEB-CHECK').click({ timeout });
  await page.locator('#warehouse-form').waitFor({ timeout });
  assert.equal(await page.locator('#warehouse-note').inputValue(), '');
  page.once('dialog', dialog => dialog.accept());
  await page.locator('#warehouse-delete').click({ timeout });
  await status(page, 'warehouse', 'WarehouseDeleted');
  await page.locator('#warehouse-reload').click({ timeout });
  await warehouse(page, 'SAPI-WEB-CHECK').waitFor({ state: 'hidden', timeout });
}

async function checkLostWriteAndUnavailable(context, page, traffic) {
  const routeUrl = new URL('/api/v1/Warehouse/Create', authority).href;
  await context.route(routeUrl, route => route.fulfill({
    status: 503,
    json: { Error: { Code: 'SecurityAuthorityUnavailable' } },
    headers: { 'access-control-allow-origin': webOrigin },
  }), { times: 1 });
  const refresh = traffic.refresh;
  await startDraft(page, 'SAPI-WEB-LOST', 'Reconcile this write');
  const before = traffic.creates;
  await page.locator('#warehouse-save').click({ timeout });
  await status(page, 'warehouse', 'SecurityAuthorityUnavailable');
  assert.equal(traffic.refresh, refresh);
  assert.equal(traffic.creates, before + 1);
  assert.equal(await page.locator('#warehouse-name').inputValue(), 'Reconcile this write');

  let accepted = false;
  await context.route(routeUrl, async route => {
    try {
      const upstream = await forwardProofPost(proxy, authority, route.request());
      accepted = upstream.status === 200;
    } catch {
      // Keep request diagnostics and response contents in the isolated process.
    } finally {
      await route.abort('connectionreset').catch(() => {});
    }
  }, { times: 1 });
  await page.locator('#warehouse-save').click({ timeout });
  await status(page, 'warehouse', 'WarehouseOutcomeUnknown');
  assert.equal(accepted, true);
  assert.equal(traffic.creates, before + 2);
  assert.equal(await page.locator('#warehouse-name').inputValue(), 'Reconcile this write');
  await page.locator('#warehouse-code').fill('SAPI-WEB-LOST-EDIT');
  await checkCreateComparison(page, traffic, before + 2, 'SAPI-WEB-LOST');
}

async function checkLostRefresh(context, page, traffic, writerProfile) {
  await page.locator('#warehouse-name').fill('Edited before reauthentication');
  let rotated = false;
  await context.route(new URL('/connect/token', authority).href, async route => {
    try {
      const upstream = await forwardProofPost(proxy, authority, route.request());
      rotated = upstream.status === 200;
    } catch {
      // The failed acceptance flag records the outcome without echoing credentials.
    } finally {
      await route.abort('connectionreset').catch(() => {});
    }
  }, { times: 1 });
  const { exchanges, refresh, creates } = traffic;
  await page.locator('#workspace-refresh').click({ timeout });
  await page.locator('#reauthenticate').waitFor({ timeout });
  assert.equal(rotated, true);
  assert.equal(traffic.refresh, refresh + 1);
  const profileUrl = new URL('/api/v1/me', authority).href;
  await page.route(profileUrl, route => route.fulfill({
    json: { ...writerProfile, Permissions: [] },
    headers: { 'access-control-allow-origin': webOrigin },
  }), { times: 1 });
  await page.route(profileUrl, route => route.fulfill({
    status: 503,
    json: { Error: { Code: 'SecurityAuthorityUnavailable' } },
    headers: { 'access-control-allow-origin': webOrigin },
  }), { times: 1 });
  await webSignIn(page, writer, { initial: false, retryProfile: true });
  assert.equal(await page.locator('#warehouse-access').isVisible(), false);
  assert.equal(await page.locator('#warehouse-code').inputValue(), '');
  assert.equal(traffic.creates, creates);
  assert.equal(traffic.refresh, refresh + 1);
  assert.equal(traffic.exchanges, exchanges + 1);
}

async function checkCreateComparison(page, traffic, expectedCreates, submittedCode) {
  const code = page.locator('#warehouse-code');
  const save = page.locator('#warehouse-save');
  const editedCode = submittedCode + '-EDIT';
  await page.waitForFunction(() => !document.querySelector('#workspace-controls').disabled, undefined, { timeout });
  assert.equal(await code.inputValue(), editedCode);
  assert.equal(await save.isDisabled(), true);
  const comparison = page.waitForRequest(request =>
    new URL(request.url()).pathname === '/api/v1/Warehouse/List' && request.method() === 'POST', { timeout });
  await page.locator('#warehouse-reload-detail').click({ timeout });
  assert.deepEqual((await comparison).postDataJSON().EqualityFilter, { Code: submittedCode });
  await status(page, 'warehouse', 'WarehouseFound');
  await page.waitForFunction(() => !document.querySelector('#workspace-controls').disabled, undefined, { timeout });
  assert.equal(await code.inputValue(), editedCode);
  assert.equal(await save.isDisabled(), true);
  await page.locator('#warehouse-form').evaluate(form => form.requestSubmit());
  assert.equal(traffic.creates, expectedCreates);
}

async function checkWriteTimeoutResponse(context, page, traffic) {
  page.once('dialog', dialog => dialog.accept());
  await page.locator('#warehouse-cancel').click({ timeout });
  await startDraft(page, 'SAPI-WEB-408', 'Reconcile the timeout');
  const before = traffic.creates;
  const routeUrl = new URL('/api/v1/Warehouse/Create', authority).href;
  let committed = false;
  await context.route(routeUrl, async route => {
    try {
      const upstream = await forwardProofPost(proxy, authority, route.request());
      committed = upstream.status === 200;
      await route.fulfill({ status: 408, body: 'Request Timeout',
        headers: { 'access-control-allow-origin': webOrigin } });
    } catch {
      // Keep request diagnostics and response contents in the isolated process.
      await route.abort('connectionreset').catch(() => {});
    }
  }, { times: 1 });
  const timedOut = response(page, '/api/v1/Warehouse/Create', 408);
  const save = page.locator('#warehouse-save');
  await save.click({ timeout });
  await timedOut;
  assert.equal(committed, true);
  await status(page, 'warehouse', 'WarehouseOutcomeUnknown');
  await page.waitForFunction(() => !document.querySelector('#workspace-controls').disabled, undefined, { timeout });
  assert.equal(await save.isDisabled(), true);
  assert.equal(await page.locator('#warehouse-name').inputValue(), 'Reconcile the timeout');
  await page.locator('#warehouse-form').evaluate(form => form.requestSubmit());
  assert.equal(traffic.creates, before + 1);
  await page.locator('#warehouse-code').fill('SAPI-WEB-408-EDIT');
  await checkCreateComparison(page, traffic, before + 1, 'SAPI-WEB-408');

  await context.route(new URL('/api/v1/Warehouse/List', authority).href, route => route.fulfill({
    json: { Entities: [] }, headers: { 'access-control-allow-origin': webOrigin },
  }), { times: 1 });
  await page.locator('#warehouse-reload-detail').click({ timeout });
  await status(page, 'warehouse', 'WarehouseMissing');
  await page.waitForFunction(() => !document.querySelector('#workspace-controls').disabled, undefined, { timeout });
  assert.equal(await save.isDisabled(), true);
  assert.equal(await page.locator('#warehouse-code').inputValue(), 'SAPI-WEB-408-EDIT');
  for (const button of ['#warehouse-cancel', '#restart']) {
    const discardPrompt = page.waitForEvent('dialog', { timeout });
    await Promise.all([
      page.locator(button).click({ timeout }),
      discardPrompt.then(dialog => dialog.dismiss()),
    ]);
  }
  assert.equal(await save.isDisabled(), true);
  assert.equal(traffic.creates, before + 1);
}

async function stopAuthority() {
  const reply = once(process, 'message', { signal: AbortSignal.timeout(timeout) });
  process.send('stop authority');
  assert.equal((await reply)[0], 'authority stopped');
}

function startNative(extra = {}) {
  const dll = fileURLToPath(new URL(
    '../dotnet-probe/bin/Debug/net10.0/SerenityApi.DotnetProbe.dll', import.meta.url));
  return processLines('dotnet', [dll, 'warehouse'], {
    ...dotenv, SAPI_PROBE_BROWSER_STDIO: '1', SAPI_PROBE_MEMORY_ONLY: '1', ...extra,
  });
}

async function nativeSignIn(native, page, account, options = {}) {
  const launch = (await native.readUntil(line => line.startsWith('AUTHORIZE '))).at(-1);
  const url = new URL(launch.slice('AUTHORIZE '.length));
  assert.equal(url.origin, authority.origin);
  assert.equal(url.pathname, '/connect/authorize');
  assert.equal(url.searchParams.get('code_challenge_method'), 'S256');
  assert.equal(url.searchParams.has('client_secret'), false);
  if (options.rejectCallback) {
    const result = await page.request.get('http://127.0.0.1:4174/callback?state=mismatch&code=unused');
    assert.equal(result.status(), 400);
  }
  await page.goto(url.href, { timeout });
  if (options.useCookie) await page.getByRole('button', { name: 'Allow' }).click({ timeout });
  else await authorize(page, account);
  const lines = await native.readUntil(line => line === 'Ready.');
  assert(lines.some(line => line.startsWith('Signed in ')));
}

async function command(native, input, expected) {
  native.write(input);
  const lines = await native.readUntil(line => line === 'Ready.');
  if (expected !== undefined && !lines.some(line => expected.test(line))) {
    const outcomes = lines.flatMap(line => {
      const result = /^(Error \d{3} \w+|List Skip \d+ Take \d+ Total \d+|Ready\.|Warehouse |Created |Updated |Deleted )/.exec(line);
      return result ? [result[0].trim()] : [];
    });
    throw Object.assign(new Error('Native command did not return the expected result.'), {
      command: input.split(' ')[0], outcomes,
    });
  }
  return lines;
}

async function checkNativeCrud(native) {
  await command(native, 'list 0 1', /^List Skip 0 Take 1 Total 1$/);
  await command(native, `show ${sharedWarehouse}`, /Synthetic Warehouse/);
  await command(native, 'list 0 201', /^List Skip 0 Take 200 Total 1$/);
  await command(native, 'list 0 -1', /^Error 400 InvalidRequest$/);
  await command(native, 'new');
  await command(native, 'set code SAPI-NET-DRAFT');
  await command(native, 'set name Keep this draft');
  await command(native, 'new', /Use discard/);
  await command(native, `edit ${sharedWarehouse}`, /Use discard/);
  await command(native, 'draft', /^Draft new .*"Code":"SAPI-NET-DRAFT","Name":"Keep this draft"/);
  await command(native, 'discard');
  await command(native, 'new');
  await command(native, `edit ${sharedWarehouse}`, /Synthetic Warehouse/);
  await command(native, 'clear-note');
  await command(native, 'new', /Use discard/);
  await command(native, 'draft', /^Draft .*"Note":null/);
  await command(native, 'discard');
  await command(native, 'new');
  await command(native, 'set code SAPI-DEMO');
  await command(native, 'set name Native warehouse');
  await command(native, 'save', /^Error 409 DuplicateWarehouseCode$/);
  await command(native, 'set code SAPI-NET-CHECK');
  await command(native, 'set note Preserved native note');
  const created = await command(native, 'save', /^Created [a-f0-9-]+ Version [a-f0-9-]+$/i);
  const [, id, before] = created.find(line => line.startsWith('Created ')).match(/^Created (\S+) Version (\S+)/);
  await command(native, 'list 1 1', new RegExp(id));
  await command(native, `edit ${id}`);
  await command(native, 'set name Updated native warehouse');
  await command(native, 'save', /^Updated /);
  await command(native, `show ${id}`, /Preserved native note/);
  await command(native, `edit ${id}`);
  await command(native, 'clear-note');
  await command(native, 'save', /^Updated /);
  const detail = await command(native, `show ${id}`, /"Note":null/);
  const [, current] = detail.find(line => line.startsWith('Warehouse ')).match(/ Version (\S+) /);
  await command(native, `delete ${id} ${before}`, /^Error 409 WarehouseVersionConflict$/);
  await command(native, `delete ${id} ${current}`, /^Deleted /);
  await command(native, `show ${id}`, /^Error 404 EntityNotFound$/);
  await command(native, 'refresh', /^Refresh succeeded\.$/);
}

let web;
let browser;
let native;
let proxy;
let stage = 'start web client and browser';
let tokenDirectory;
try {
  assert([...writer, ...reader, ...denied].every(Boolean));
  web = processLines(process.execPath, [fileURLToPath(new URL('./server.mjs', import.meta.url))]);
  await web.readUntil(line => line === `Web probe ready at ${webOrigin}`);
  browser = await chromium.launch({ channel: 'chrome' });
  proxy = createProofAgent(authority);
  console.log(`Chrome ${browser.version()}`);

  stage = 'web sign-in, pagination, CRUD and sparse updates';
  const context = await browser.newContext();
  const traffic = observeTraffic(context);
  const page = await context.newPage();
  const profileResponse = response(page, '/api/v1/me', 200);
  await webSignIn(page, writer);
  const writerProfile = await (await profileResponse).json();
  await checkWebCrud(page, traffic);
  console.log('Web: pagination, Create, Retrieve, sparse Update, explicit null, Delete and duplicate validation');

  stage = '.NET system browser, pagination, CRUD and refresh';
  const nativeContext = await browser.newContext();
  const nativePage = await nativeContext.newPage();
  if (process.platform === 'win32') tokenDirectory = await mkdtemp(join(tmpdir(), 'sapi-03b-'));
  const nativeEnv = tokenDirectory ?
    { SAPI_PROBE_MEMORY_ONLY: '', SAPI_PROBE_TOKEN_DIRECTORY: tokenDirectory } : {};
  native = startNative(nativeEnv);
  await nativeSignIn(native, nativePage, writer, { rejectCallback: true });
  await checkNativeCrud(native);
  console.log('.NET: system-browser PKCE, malformed callback rejected, list limits, pagination, CRUD, sparse Update and version conflict');
  console.log('.NET: new and edit preserved a modified draft until explicit discard');
  if (tokenDirectory) {
    stage = '.NET DPAPI vault, cross-process lease and resume';
    assert.equal((await readdir(tokenDirectory)).filter(name => name.endsWith('.dpapi')).length, 1);
    const contender = startNative(nativeEnv);
    try {
      assert.equal((await contender.exited)[0], 1);
    } finally {
      await contender.stop();
    }
    native.write('exit');
    assert.equal((await native.exited)[0], 0);
    native = startNative(nativeEnv);
    const resumed = await native.readUntil(line => line === 'Ready.' || line.startsWith('AUTHORIZE '));
    assert(resumed.includes('Stored session resumed.'));
    assert(!resumed.some(line => line.startsWith('AUTHORIZE ')));
    await command(native, 'sessions', /Current sapi-dotnet-probe$/);
    console.log('.NET: the DPAPI vault resumed the family across processes and rejected a concurrent vault owner');
  }

  stage = 'web handles ambiguous mutations and a delivered 503';
  await checkLostWriteAndUnavailable(context, page, traffic);
  console.log('Web: delivered 503 caused no refresh; after a dropped Create response and a Code edit, Compare used the submitted Code without replay');

  stage = 'HTTP 408 after a committed Create';
  await checkWriteTimeoutResponse(context, page, traffic);
  console.log('Web: after HTTP 408 and a Code edit, Compare queried the submitted Code and kept Save locked');
  console.log('Web: a simulated empty List and a declined discard both kept Save locked');

  stage = 'lost refresh response, same-subject draft restoration';
  await checkLostRefresh(context, page, traffic, writerProfile);
  console.log('Web: same-subject sign-in kept the draft hidden while the simulated profile lacked Warehouse:Read');

  stage = 'independent web tab families and refresh coordination';
  const second = await context.newPage();
  await webSignIn(second, writer, { useCookie: true });
  const baselineRefresh = traffic.refresh;
  const createsBeforeRefresh = traffic.creates;
  await Promise.all([page, second].map(tab => tab.locator('#workspace-refresh').click({ timeout })));
  await Promise.all([page, second].map(tab => status(tab, 'session', 'SessionRefreshed')));
  assert.equal(traffic.refresh, baselineRefresh + 2);
  await status(page, 'warehouse', 'WarehouseDraftRestored');
  assert.equal(await page.locator('#warehouse-name').inputValue(), 'Edited before reauthentication');
  await checkCreateComparison(page, traffic, createsBeforeRefresh, 'SAPI-WEB-408');
  console.log('Web: the real profile restored the edits and the original Create comparison without replay');
  console.log('Web: two tabs using one browser cookie each refreshed their own family once');

  stage = 'reader authorization and cross-user isolation';
  const readerContext = await browser.newContext();
  const readerTraffic = observeTraffic(readerContext);
  const readerPage = await readerContext.newPage();
  await readerPage.clock.install();
  await webSignIn(readerPage, reader);
  await warehouse(readerPage, 'SAPI-DEMO').waitFor({ timeout });
  assert.equal(await warehouse(readerPage, 'SAPI-WEB-LOST').count(), 0);
  await startDraft(readerPage, 'SAPI-READER-DENIED', 'Forbidden draft');
  await readerPage.locator('#warehouse-save').click({ timeout });
  await status(readerPage, 'warehouse', 'AccessDenied');
  assert.equal(readerTraffic.refresh, 0);
  console.log('Web: reader received 403 without refresh and could not see the writer-owned row');
  stage = 'client expiry threshold and preflight refresh';
  await readerPage.clock.fastForward(275_000);
  await readerPage.locator('#warehouse-reload').click({ timeout });
  await warehouse(readerPage, 'SAPI-DEMO').waitFor({ timeout });
  await readerPage.waitForFunction(() => !document.querySelector('#workspace-controls').disabled, undefined, { timeout });
  assert.equal(readerTraffic.refresh, 1);
  console.log('Web: crossing the client expiry threshold triggered one refresh before the next request');

  stage = 'current logout preserves another tab and native family';
  const third = await context.newPage();
  await webSignIn(third, writer, { useCookie: true });
  await startDraft(third, 'SAPI-PRIVATE-DRAFT', 'Writer-only draft');
  await second.locator('#session-logout').click({ timeout });
  await status(second, 'session', 'CurrentSessionRevoked');
  await command(native, 'sessions', /Current sapi-dotnet-probe$/);
  await command(native, 'new');
  await command(native, 'set code SAPI-PRIVATE-DRAFT');
  await page.locator('#session-reload').click({ timeout });
  const nativeSession = page.locator('#session-list li').filter({ hasText: 'sapi-dotnet-probe' })
    .locator('button[data-session-id]');
  await nativeSession.waitFor({ timeout });
  await nativeSession.click({ timeout });
  await status(page, 'session', 'SessionRevoked');
  await command(native, 'list', /^Error 401/);
  await command(native, 'list', /Sign in again/i);
  if (tokenDirectory) assert(!(await readdir(tokenDirectory)).some(name => name.endsWith('.dpapi')));
  console.log('Sessions: web current logout preserved native family, targeted revocation then returned 401 to native');

  stage = '.NET account switching, authorization and scope isolation';
  native.write('signin');
  await nativeSignIn(native, nativePage, reader);
  await command(native, 'draft', /^Use new or edit/);
  const nativeReaderRows = await command(native, 'list', /SAPI-DEMO/);
  assert(!nativeReaderRows.some(line => line.includes('SAPI-WEB-LOST')));
  await command(native, 'new');
  await command(native, 'set code SAPI-READER-DENIED');
  await command(native, 'set name Native forbidden draft');
  await command(native, 'save', /^Error 403 AccessDenied$/);
  console.log('.NET: account switching discarded the draft; reader received 403 and could not see the writer-owned row');

  stage = 'revoke all, switch subject and discard prior drafts';
  third.once('dialog', dialog => dialog.accept());
  await third.locator('#session-revoke-all').click({ timeout });
  await status(third, 'session', 'AllSessionsRevoked');
  const stale = response(page, '/api/v1/sessions', 401);
  await page.locator('#session-reload').click({ timeout });
  await stale;
  await page.locator('#reauthenticate').waitFor({ timeout });
  const beforeSwitch = traffic.creates;
  await webSignIn(page, reader, { initial: false });
  await warehouse(page, 'SAPI-DEMO').waitFor({ timeout });
  assert.equal(await warehouse(page, 'SAPI-WEB-408').count(), 0);
  assert.equal(await page.locator('#warehouse-form').isVisible(), false);
  await page.locator('#warehouse-new').click({ timeout });
  assert.equal(await page.locator('#warehouse-code').inputValue(), '');
  assert.equal(await page.locator('#warehouse-reload-detail').isVisible(), false);
  assert.equal(await page.locator('#warehouse-save').isEnabled(), true);
  assert.equal(traffic.creates, beforeSwitch);
  console.log('Sessions: sign-in as a different subject restored neither the prior draft nor its Create comparison');

  stage = 'web offline logout clears local state';
  await readerContext.setOffline(true);
  await readerPage.locator('#session-logout').click({ timeout });
  await status(readerPage, 'session', 'RevocationUnconfirmed');
  assert.equal(await readerPage.locator('#workspace').isVisible(), false);
  console.log('Sessions: offline web logout cleared client state and reported revocation unconfirmed');

  if (process.connected) {
    stage = '.NET offline logout clears local state';
    await stopAuthority();
    await command(native, 'logout', /^Signed out\. Server revocation unconfirmed\.$/);
    await command(native, 'list', /^Sign in again\.$/);
    if (tokenDirectory) assert(!(await readdir(tokenDirectory)).some(name => name.endsWith('.dpapi')));
    console.log('Sessions: native logout cleared local state while Kestrel was offline and reported revocation unconfirmed');
  }

  stage = 'exit native client';
  native.write('exit');
  assert.equal((await native.exited)[0], 0);
} catch (error) {
  const location = /prove-warehouse\.mjs:(\d+):\d+/.exec(error.stack ?? '')?.[1];
  console.error(`Warehouse client proof failed at ${stage}${location ? ` (driver line ${location})` : ''}.`);
  if (error.command) console.error(`Native command ${error.command} returned ${error.outcomes.join(', ')}.`);
  process.exitCode = 1;
} finally {
  await browser?.close();
  proxy?.destroy();
  await native?.stop();
  await web?.stop();
  // Only the flat temporary directory owned by this run is used for DPAPI proof files.
  if (tokenDirectory) {
    for (const name of await readdir(tokenDirectory)) await rm(join(tokenDirectory, name), { force: true });
    await rmdir(tokenDirectory);
  }
}
