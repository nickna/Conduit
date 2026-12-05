// A page can return 200 and stall before either Admin read. Keep just
// navigation milestones and script outcomes, even when waitForResponse fails.
// URLs, console messages and exception text can contain session material.
export function observeNavigation(page, origin) {
  const visits = [];
  const observed = new WeakMap();
  let current;
  page.on('domcontentloaded', () => {
    if (current) current.domContentLoaded = true;
  });
  page.on('load', () => {
    if (current) current.loaded = true;
  });
  page.on('crash', () => {
    if (current) current.crashed = true;
  });
  page.on('pageerror', () => {
    if (current) current.pageErrors++;
  });
  page.on('request', (request) => {
    if (!current) return;
    const url = new URL(request.url());
    const local = url.origin === origin;
    const result = { local, state: 'pending' };
    if (request.resourceType() === 'script') current.scripts.push(result);
    else if (local && url.pathname === '/api/auth/ephemeral-master-key' && request.method() === 'POST')
      current.issuance.push(result);
    else return;
    observed.set(request, result);
  });
  page.on('response', (response) => {
    const entry = observed.get(response.request());
    if (entry) entry.status = response.status();
  });
  for (const [event, state] of [['requestfinished', 'finished'], ['requestfailed', 'failed']]) {
    page.on(event, (request) => {
      const entry = observed.get(request);
      if (entry) entry.state = state;
    });
  }
  return {
    visits,
    begin() {
      current = {
        domContentLoaded: false,
        loaded: false,
        crashed: false,
        pageErrors: 0,
        scripts: [],
        issuance: [],
        intercepted: { started: 0, continued: 0, failed: 0 },
      };
      visits.push(current);
    },
    paused() {
      const counts = current?.intercepted;
      if (counts) counts.started++;
      return (success) => {
        if (counts) counts[success ? 'continued' : 'failed']++;
      };
    },
  };
}
