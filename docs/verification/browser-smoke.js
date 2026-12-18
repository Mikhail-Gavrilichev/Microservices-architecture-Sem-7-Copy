// Uses environment-provided Playwright, no project dependency added.
const { chromium } = require('/opt/playwright/node_modules/playwright');
const fs = require('fs');
const path = require('path');
(async () => {
  const browser = await chromium.launch({ executablePath: '/opt/playwright/browsers/chromium-1247/chrome-linux64/chrome', headless: true, args: ['--no-sandbox'] });
  const results = [];
  for (const [service, port] of [['gameforms-service', 8080], ['checking-service', 8090]]) {
    const page = await browser.newPage();
    const errors = [], scripts = [];
    page.on('pageerror', e => errors.push(e.message));
    page.on('dialog', d => d.accept('bench-secret'));
    await page.route('http://app.test/**', async route => {
      const url = new URL(route.request().url());
      if (url.pathname.startsWith('/api/')) {
        const response = await route.fetch({url: `http://127.0.0.1:${port}${url.pathname}${url.search}`});
        return route.fulfill({response});
      }
      const name = url.pathname === '/' ? 'index.html' : url.pathname.slice(1);
      if (name.endsWith('.js')) scripts.push(name);
      const file = path.resolve(__dirname, '..', '..', service, 'frontend', name);
      if (!fs.existsSync(file)) return route.fulfill({status:404, body:'not found'});
      return route.fulfill({path:file, contentType: name.endsWith('.js') ? 'text/javascript' : name.endsWith('.css') ? 'text/css' : 'text/html'});
    });
    await page.goto('http://app.test/');
    await page.waitForLoadState('networkidle');
    if (service === 'checking-service') {
      await page.locator('#loginForm input[name=name]').fill('Smoke participant');
      await page.locator('#loginForm input[value=participant]').check();
      const loaded = page.waitForResponse(response => response.url().includes('/api/submissions?'));
      const catalog = page.waitForResponse(response => response.url().includes('/api/catalog/forms'));
      await page.locator('#loginForm').evaluate(form => form.requestSubmit());
      await Promise.all([loaded, catalog]);
      await page.waitForLoadState('networkidle');
      await page.waitForFunction(() => document.querySelector('#participantView').hidden === false);
    } else {
      await page.waitForFunction(() => document.querySelectorAll('.game-card, .card').length > 0);
    }
    if (errors.length) throw Error(JSON.stringify(errors));
    const expected = service === 'checking-service' ? ['app.js','checking.js','participants.js','events.js'] : ['app.js','views.js','events.js'];
    if (JSON.stringify(scripts) !== JSON.stringify(expected)) throw Error('Wrong script order: '+scripts);
    results.push({service, scripts, pageErrors:errors, status:'passed'});
    await page.unrouteAll({behavior:'wait'});
    await page.close();
  }
  await browser.close();
  fs.writeFileSync(path.join(__dirname,'browser-results.json'), JSON.stringify(results,null,2)+'\n');
  console.log(results);
})().catch(e => { console.error(e); process.exitCode=1; });
