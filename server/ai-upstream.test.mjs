import test from 'node:test';
import assert from 'node:assert/strict';
import worker from './src/index.js';

async function invoke(route, upstream) {
  const original = globalThis.fetch;
  globalThis.fetch = upstream;
  try {
    return await worker.fetch(new Request(`https://example.test/api/${route}`, {
      method: 'POST', headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ input: '안녕하세요', userMessage: '안녕하세요' }),
    }), { OPENAI_API_KEY: 'fake', UPSTAGE_API_KEY: 'fake' });
  } finally { globalThis.fetch = original; }
}

test('TTS retries a transient provider error and returns complete audio', async () => {
  let calls = 0;
  const result = await invoke('tts', async () => ++calls === 1
    ? new Response('busy', { status: 503 }) : new Response(new Uint8Array([1, 2, 3])));
  assert.equal(calls, 2);
  assert.equal(result.status, 200);
  assert.equal(result.headers.get('Content-Length'), '3');
  assert.deepEqual([...new Uint8Array(await result.arrayBuffer())], [1, 2, 3]);
});

test('timeout while reading TTS body returns 504 instead of internal 500', async () => {
  let calls = 0;
  const result = await invoke('tts', async () => {
    calls++;
    return new Response(new ReadableStream({
      start(controller) { controller.error(new DOMException('late body', 'AbortError')); },
    }));
  });
  assert.equal(calls, 2);
  assert.equal(result.status, 504);
  assert.match((await result.json()).error, /음성 합성/);
});

test('chat recovers from a transient network failure', async () => {
  let calls = 0;
  const result = await invoke('co-scientist', async () => {
    if (++calls === 1) throw new TypeError('connection reset');
    return Response.json({ choices: [{ message: { content: '답변입니다.' } }] });
  });
  assert.equal(calls, 2);
  assert.equal((await result.json()).reply, '답변입니다.');
});

test('persistent network errors are bounded and classified as upstream failures', async () => {
  let calls = 0;
  const result = await invoke('tts', async () => { calls++; throw new TypeError('connection reset'); });
  assert.equal(calls, 2);
  assert.equal(result.status, 502);
});

test('provider authentication errors are not retried', async () => {
  let calls = 0;
  const result = await invoke('tts', async () => { calls++; return new Response('', { status: 401 }); });
  assert.equal(calls, 1);
  assert.equal(result.status, 502);
});
