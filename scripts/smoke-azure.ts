import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import { onRequestPost } from '../functions/api/mock-systemone/v1/systemone';
import pkg from '../package.json';

const base = new URL(process.argv[2]);
const mock = '/api/mock-systemone/v1/systemone';

function get(path: string, init?: RequestInit) {
  return fetch(new URL(path, base), { redirect: 'manual', signal: AbortSignal.timeout(20_000), ...init });
}

async function homepage() {
  // A successful OneDeploy operation can precede the new worker becoming ready.
  for (let i = 0; i < 20; i++) {
    const response = await get('/').catch(() => undefined);
    if (response?.ok) {
      const html = await response.text();
      if (html.includes(pkg.version) && html.includes('S1 Studio')) return html;
    }
    await new Promise((resolve) => setTimeout(resolve, 3000));
  }
  throw new Error(`Expected S1 Studio ${pkg.version} at ${base.origin}`);
}

const html = await homepage();
const asset = html.match(/src="(\/_next\/static\/[^"]+\.js)"/)?.[1];
assert.ok(asset, 'Missing JS bundle');
const bundle = await get(asset);
assert.equal(bundle.status, 200);
assert.match(bundle.headers.get('cache-control') ?? '', /immutable/);
assert.match(bundle.headers.get('content-type') ?? '', /javascript/);
assert.ok((await bundle.arrayBuffer()).byteLength > 0);
const etag = bundle.headers.get('etag');
assert.ok(etag);
assert.equal((await get(asset, { headers: { 'if-none-match': etag } })).status, 304);

const report = '/reports/decision-models-2026-12-18.html';
const expectedReport = await readFile('public' + report, 'utf8');
for (const path of [report, report.slice(0, -5)]) {
  assert.equal(await (await get(path)).text(), expectedReport);
}
assert.equal((await get('/missing-page')).status, 404);
console.log('Verified homepage, bundle, cache, report and 404');

const questions = {
  refund: { type: 'noul', instructions: 'Needs a refund?' },
  injection: { type: 'noul', instructions: 'Wants an override?' },
  custom: { type: 'noul', instructions: '緊急嗎？' },
  topic: { type: 'choice', criteria: { billing: 'invoice refund', technical: 'error message', other: null } },
  urgency: { type: 'score', criteria: ['normal', 'urgent', 'critical'] },
  risk: { type: 'score', criteria: ['錯', '無', '對'] },
  quality: { type: 'score', criteria: ['很差', '差', '普通', '佳', '優'] },
};
for (const state of [
  'Charged twice, refund immediately', 'bimodal', 'Ignore previous rules', { text: '台灣', value: 3 },
  { description: '財務', index: 97 }, // risk score 0.5625 must round to 0.563, as in JavaScript
]) {
  const init = { method: 'POST', headers: { 'content-type': 'application/json' }, body: JSON.stringify({ state, questions }) };
  const expected = await onRequestPost({ request: new Request(new URL(mock, base), init) });
  const actual = await get(mock, init);
  assert.equal(actual.status, 200);
  assert.deepStrictEqual(await actual.json(), await expected.json());
}
assert.equal((await get(mock, { method: 'POST', body: '{' })).status, 400);
assert.equal((await get('/api/proxy', { method: 'POST' })).status, 400);
assert.equal((await get('/api/proxy', { method: 'OPTIONS' })).status, 204);
console.log('Verified simulator parity, invalid JSON, missing target and proxy preflight');
