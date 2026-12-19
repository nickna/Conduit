import assert from 'node:assert/strict';

// Exercise the packaged video UI without dispatching work to a real provider.
// A private mock path also keeps browser calls separate from the real Admin API.
export async function verifyVideoCancellation(page, origin) {
  const gateway = '/_qualification/video-gateway';
  const videos = gateway + '/v1/conduit/videos/generations';
  const task = 'task_ci_video';
  const model = 'ci-video';
  const prompt = 'Video cancellation qualification';
  const calls = [];
  const unexpected = [];
  let cancelled = false;
  const match = (url) =>
    url.origin === origin &&
    (url.pathname === '/api/auth/ephemeral-key' || url.pathname.startsWith(gateway + '/'));
  async function respond(route) {
    const request = route.request();
    const url = new URL(request.url());
    const endpoint = request.method() + ' ' + url.pathname;
    if (endpoint === 'POST /api/auth/ephemeral-key') {
      return route.fulfill({
        json: {
          ephemeralKey: 'ek_ci_video',
          coreApiUrl: origin + gateway,
          expiresAt: new Date(Date.now() + 900000).toISOString(),
          expiresInSeconds: 900,
        },
      });
    }
    if (url.pathname === gateway + '/hubs/public/video-generation/negotiate') {
      // Deliberately exercise the HTTP fallback.
      return route.fulfill({ status: 503 });
    }
    if (
      endpoint === 'GET ' + gateway + '/v1/conduit/discovery/models' &&
      url.searchParams.get('capability') === 'video_generation'
    ) {
      return route.fulfill({
        json: {
          count: 1,
          data: [
            { id: model, display_name: model, provider: 'mock', capabilities: { video_generation: true }, parameters: '{}' },
          ],
        },
      });
    }
    if (endpoint === 'POST ' + videos + '/async') {
      const body = request.postDataJSON();
      calls.push({ method: 'POST', model: body.model, prompt: body.prompt });
      return route.fulfill({ status: 202, json: { task_id: task, status: 'pending' } });
    }
    if (endpoint === 'DELETE ' + videos + '/' + task) {
      calls.push({ method: 'DELETE', task });
      cancelled = true;
      return route.fulfill({ status: 204 });
    }
    if (endpoint === 'GET ' + videos + '/tasks/' + task) {
      const status = cancelled ? 'indeterminate' : 'processing';
      calls.push({ method: 'GET', task, status });
      return route.fulfill({ json: { task_id: task, status, progress: 30 } });
    }
    unexpected.push(endpoint);
    return route.fulfill({ status: 404 });
  }

  await page.route(match, respond);
  try {
    await page.goto(origin + '/videos', { waitUntil: 'domcontentloaded' });
    await page.getByPlaceholder('Describe the video you want to generate...').fill(prompt);
    await page.getByRole('button', { name: 'Generate Video', exact: true }).click();
    await page.getByText('Generating', { exact: true }).waitFor();
    await page.getByRole('button', { name: 'Cancel', exact: true }).click();
    const outcome = page.getByText('Task ' + task, { exact: true });
    await outcome.waitFor();
    await page.getByText('Video outcome unknown', { exact: true }).waitFor();
    assert.equal(await page.getByRole('button', { name: /^(Cancel|Retry)/ }).count(), 0);
    // The user still needs the task ID to reconcile a possible provider charge after a refresh.
    await page.reload({ waitUntil: 'domcontentloaded' });
    await outcome.waitFor();
    assert.deepEqual(calls.filter((call) => call.method !== 'GET'), [
      { method: 'POST', model, prompt },
      { method: 'DELETE', task },
    ]);
    assert.ok(calls.some((call) => call.status === 'processing'));
    assert.deepEqual(calls.at(-1), { method: 'GET', task, status: 'indeterminate' });
    assert.deepEqual(unexpected, []);
  } finally {
    await page.unroute(match, respond);
  }
}
