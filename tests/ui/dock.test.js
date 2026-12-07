// UI test for the OBS dock against the demo host. Requires: dotnet build, and the `playwright` npm package.
// Run: node tests/ui/dock.test.js
const { spawn } = require('child_process');
const path = require('path');
const assert = require('assert');
const { chromium } = require('playwright');

const ROOT = path.resolve(__dirname, '../..');
const PORT = 18800;
const BASE = `http://127.0.0.1:${PORT}`;

function startDemo(port = PORT, count = 8, ...more) {
  const p = spawn('dotnet', [path.join(ROOT, 'src/SlideBridge.Demo/bin/Debug/net8.0/SlideBridge.Demo.dll'), String(port), String(count), ...more.map(String)],
    { stdio: ['ignore', 'pipe', 'inherit'] });
  return new Promise((resolve, reject) => {
    p.stdout.on('data', d => { if (String(d).includes('SlideBridge demo')) resolve(p); });
    p.on('exit', c => reject(new Error('demo exited ' + c)));
    setTimeout(() => reject(new Error('demo did not start')), 30000);
  });
}
function stop(p) {
  return new Promise(r => {
    if (p.exitCode !== null) return r();
    p.on('exit', r); p.kill('SIGINT');
    setTimeout(() => { p.kill('SIGKILL'); }, 3000);
  });
}
const state = async () => (await fetch(BASE + '/state')).json();

(async () => {
  let demo = await startDemo();
  const browser = await chromium.launch();
  const page = await browser.newPage({ viewport: { width: 520, height: 900 } });
  const results = [];
  const step = async (name, fn) => { await fn(); results.push(name); console.log('ok -', name); };
  try {
    await page.goto(BASE + '/dock');

    await step('shows 8 thumbnails', async () => {
      await page.waitForSelector('#grid .thumb[data-slide="8"]');
      assert.strictEqual(await page.locator('#grid .thumb').count(), 8);
      await page.waitForFunction(() => document.querySelector('#status').textContent.includes('Bersambung'));
    });

    await step('clicking a thumbnail only previews', async () => {
      await page.click('#grid .thumb[data-slide="5"]');
      assert.match(await page.textContent('#previewLabel'), /5/);
      assert.ok(await page.locator('.thumb[data-slide="5"].preview').count() === 1);
      assert.strictEqual((await state()).liveSlide, 0);
    });

    await step('SHOW sends preview live', async () => {
      await page.click('#btnShow');
      await page.waitForSelector('.thumb[data-slide="5"].live');
      assert.strictEqual((await state()).liveSlide, 5);
    });

    await step('ArrowRight = next', async () => {
      await page.keyboard.press('ArrowRight');
      await page.waitForSelector('.thumb[data-slide="6"].live');
    });

    await step('clicker keys PageDown/PageUp = next/prev', async () => {
      await page.keyboard.press('PageDown');
      await page.waitForSelector('.thumb[data-slide="7"].live');
      await page.keyboard.press('PageUp');
      await page.waitForSelector('.thumb[data-slide="6"].live');
    });

    await step('ArrowDown moves preview a row, Enter shows it', async () => {
      await page.click('#grid .thumb[data-slide="1"]');
      await page.keyboard.press('ArrowDown');
      assert.match(await page.textContent('#previewLabel'), /\b5\b/);
      await page.keyboard.press('Enter');
      await page.waitForSelector('.thumb[data-slide="5"].live');
    });

    await step('B toggles black', async () => {
      await page.keyboard.press('b');
      await page.waitForFunction(async () => document.querySelector('#btnBlack').classList.contains('on'));
      assert.strictEqual((await state()).black, true);
      await page.keyboard.press('b');
      await page.waitForFunction(() => !document.querySelector('#btnBlack').classList.contains('on'));
    });

    await step('notes load for preview', async () => {
      await page.click('#grid .thumb[data-slide="3"]');
      await page.waitForFunction(() => document.querySelector('#notes').textContent.includes('Nota demo slide 3'));
    });

    await step('no horizontal scroll at 320px and 520px', async () => {
      for (const w of [320, 520, 700]) {
        await page.setViewportSize({ width: w, height: 900 });
        const ok = await page.evaluate(() => document.documentElement.scrollWidth <= document.documentElement.clientWidth);
        assert.ok(ok, 'horizontal scroll at ' + w);
      }
      await page.setViewportSize({ width: 520, height: 900 });
      await page.screenshot({ path: path.join(ROOT, 'docs/dock-demo.png') });
    });

    await step('reconnects after helper restart', async () => {
      await stop(demo);
      await page.waitForFunction(() => document.querySelector('#status').textContent.includes('Terputus'), null, { timeout: 5000 });
      demo = await startDemo();
      await page.waitForFunction(() => document.querySelector('#status').textContent.includes('Bersambung'), null, { timeout: 4000 });
    });
    await step('empty presentation message does not overlap help text, no scrollbar', async () => {
      const empty = await startDemo(PORT + 1, 0);
      try {
        const p2 = await browser.newPage({ viewport: { width: 700, height: 560 } });
        await p2.goto(`http://127.0.0.1:${PORT + 1}/dock`);
        await p2.waitForSelector('#overlay.on');
        const r = await p2.evaluate(() => {
          const o = document.querySelector('#overlay').getBoundingClientRect();
          const h = document.querySelector('.help').getBoundingClientRect();
          return { overlayBottom: o.bottom, helpTop: h.height ? h.top : Infinity, scroll: document.documentElement.scrollHeight > document.documentElement.clientHeight };
        });
        assert.ok(r.overlayBottom <= r.helpTop, `overlay overlaps help (${r.overlayBottom} > ${r.helpTop})`);
        assert.ok(!r.scroll, 'vertical scrollbar at 700x560 with no slides');
        await p2.screenshot({ path: path.join(ROOT, 'docs/dock-empty.png') });
        await p2.close();
      } finally { await stop(empty); }
    });

    await step('page never scrolls at any dock size; buttons stay visible', async () => {
      const many = await startDemo(PORT + 2, 40);
      try {
        for (const [w, h] of [[705, 540], [400, 380], [320, 300], [700, 900], [1000, 450]]) {
          const p3 = await browser.newPage({ viewport: { width: w, height: h } });
          await p3.goto(`http://127.0.0.1:${PORT + 2}/dock`);
          await p3.waitForSelector('#grid .thumb[data-slide="40"]');
          const r = await p3.evaluate(() => {
            const d = document.documentElement;
            const show = document.querySelector('#btnShow').getBoundingClientRect();
            const next = document.querySelector('#btnNext').getBoundingClientRect();
            return { vs: d.scrollHeight > d.clientHeight, hs: d.scrollWidth > d.clientWidth,
                     showVisible: show.bottom <= innerHeight && show.height > 20,
                     nextVisible: next.bottom <= innerHeight };
          });
          assert.ok(!r.vs && !r.hs, `page scrolls at ${w}x${h}`);
          assert.ok(r.showVisible && r.nextVisible, `buttons cut off at ${w}x${h}`);
          if (w === 705) await p3.screenshot({ path: path.join(ROOT, 'docs/dock-fit.png') });
          await p3.close();
        }
      } finally { await stop(many); }
    });

    await step('two open files: choose which file to preview and send live; refresh', async () => {
      const two = await startDemo(PORT + 3, 8, 5);
      const B = `http://127.0.0.1:${PORT + 3}`;
      const st = async () => (await fetch(B + '/state')).json();
      try {
        const p4 = await browser.newPage({ viewport: { width: 705, height: 540 } });
        await p4.goto(B + '/dock');
        await p4.waitForSelector('#grid .thumb[data-slide="8"]');
        assert.deepStrictEqual(await p4.$$eval('#pres option', o => o.map(x => x.textContent)), ['Demo.pptx', 'Kedua.pptx']);
        // first file live
        await p4.click('#grid .thumb[data-slide="3"]');
        await p4.click('#btnShow');
        await p4.waitForSelector('.thumb[data-slide="3"].live');
        // choose second file: grid shows its 5 slides, first file stays live and is named in LIVE box
        await p4.selectOption('#pres', '1');
        await p4.waitForFunction(() => document.querySelectorAll('#grid .thumb').length === 5);
        assert.strictEqual(await p4.locator('.thumb.live').count(), 0);
        assert.match(await p4.textContent('#liveLabel'), /Demo\.pptx/);
        assert.strictEqual((await st()).livePresentation, 'Demo.pptx');
        // send slide 2 of second file live
        await p4.click('#grid .thumb[data-slide="2"]');
        await p4.click('#btnShow');
        await p4.waitForSelector('.thumb[data-slide="2"].live');
        const s2 = await st();
        assert.strictEqual(s2.livePresentation, 'Kedua.pptx');
        assert.strictEqual(s2.liveSlide, 2);
        // refresh rebuilds thumbnails (new version)
        const v = s2.thumbVersion;
        await p4.click('#btnRefresh');
        await p4.waitForFunction(async (old) => (await (await fetch('/state')).json()).thumbVersion !== old, v);
        const src = await p4.getAttribute('#grid .thumb[data-slide="1"] img', 'src');
        assert.ok(!src.includes(encodeURIComponent(v)), 'thumbnail URLs not refreshed');
        // still fits without page scroll with the file bar
        assert.ok(await p4.evaluate(() => document.documentElement.scrollHeight <= document.documentElement.clientHeight), 'page scrolls with file bar');
        await p4.screenshot({ path: path.join(ROOT, 'docs/dock-files.png') });
        await p4.close();
      } finally { await stop(two); }
    });

    await step('phone remote: big buttons, tap a slide to show it, OBS volume and mute', async () => {
      const ph = await startDemo(PORT + 4, 8);
      const B = `http://127.0.0.1:${PORT + 4}`;
      const st = async () => (await fetch(B + '/state')).json();
      const au = async () => (await fetch(B + '/obs/status')).json();
      try {
        const ctx = await browser.newContext({ viewport: { width: 390, height: 844 }, hasTouch: true, isMobile: true, deviceScaleFactor: 1 });
        const m = await ctx.newPage();
        await m.goto(B + '/remote');
        await m.waitForSelector('#grid .thumb[data-slide="8"]');
        await m.waitForFunction(() => document.querySelector('#status').textContent.includes('Demo.pptx'));
        assert.match(await m.textContent('#ver'), /SlideBridge v\d+\.\d+\.\d+/);
        await m.tap('#btnNext');
        await m.waitForFunction(async () => (await (await fetch('/state')).json()).liveSlide === 1);
        await m.tap('#btnNext');
        await m.waitForFunction(() => /slide 2/.test(document.querySelector('#liveLabel').textContent));
        await m.tap('#grid .thumb[data-slide="5"]');
        assert.match(await m.textContent('#btnShow'), /5/);
        assert.strictEqual((await st()).liveSlide, 2, 'tapping a thumbnail must not change live');
        await m.tap('#btnShow');
        await m.waitForSelector('#grid .thumb[data-slide="5"].live');
        assert.ok(await m.evaluate(() => document.documentElement.scrollWidth <= document.documentElement.clientWidth), 'horizontal scroll on phone');
        const r = await m.evaluate(() => document.querySelector('#btnNext').getBoundingClientRect().height);
        assert.ok(r >= 64, 'NEXT button too small for a thumb: ' + r);
        // upcoming slides under the live picture: live is 5, so 6, 7, 8
        await m.waitForFunction(() => [...document.querySelectorAll('#upnext .up')].map(e => e.dataset.slide).join(',') === '6,7,8');
        // double-tap a thumbnail sends it live at once
        await m.tap('#grid .thumb[data-slide="7"]');
        await m.tap('#grid .thumb[data-slide="7"]');
        await m.waitForSelector('#grid .thumb[data-slide="7"].live');
        assert.strictEqual((await st()).liveSlide, 7);
        await m.waitForFunction(() => [...document.querySelectorAll('#upnext .up')].map(e => e.dataset.slide).join(',') === '8');
        // two single taps far apart only select
        await m.tap('#grid .thumb[data-slide="3"]');
        await m.waitForTimeout(700);
        await m.tap('#grid .thumb[data-slide="3"]');
        await m.waitForTimeout(300);
        assert.strictEqual((await st()).liveSlide, 7, 'slow taps must not go live');
        await m.tap('#grid .thumb[data-slide="5"]');
        await m.tap('#btnShow');
        await m.waitForSelector('#grid .thumb[data-slide="5"].live');
        await m.waitForSelector('#quickVol:not([hidden])');
        await m.screenshot({ path: path.join(ROOT, 'docs/remote-slides.png') });
        // one quick volume slider above the slide, for a source the user picks
        await m.waitForSelector('#quickVol:not([hidden]) #qvSource option[value="Desktop Audio"]', { state: 'attached' });
        assert.strictEqual(await m.$eval('#qvSource', e => e.value), 'Mic/Aux', 'defaults to first live source');
        await m.selectOption('#qvSource', 'PowerPoint');
        await m.$eval('#qvRange', el => { el.value = '-12'; el.dispatchEvent(new Event('input', { bubbles: true })); el.dispatchEvent(new Event('change', { bubbles: true })); });
        await m.waitForFunction(async () => (await (await fetch('/obs/status')).json()).inputs.find(i => i.name === 'PowerPoint').db === -12);
        await m.tap('#qvMute');
        await m.waitForFunction(async () => (await (await fetch('/obs/status')).json()).inputs.find(i => i.name === 'PowerPoint').muted === true);
        await m.waitForSelector('#quickVol.muted');
        await m.tap('#qvMute');
        await m.waitForFunction(async () => (await (await fetch('/obs/status')).json()).inputs.find(i => i.name === 'PowerPoint').muted === false);
        await m.reload();
        await m.waitForSelector('#quickVol:not([hidden]) #qvSource option[value="PowerPoint"]', { state: 'attached' });
        assert.strictEqual(await m.$eval('#qvSource', e => e.value), 'PowerPoint', 'choice kept after reload');
        assert.strictEqual(await m.$eval('#qvRange', e => e.value), '-12');
        // audio tab
        await m.tap('#tabAudio');
        await m.waitForSelector('#audio .row[data-input="Mic/Aux"]');
        assert.strictEqual(await m.locator('#audio .row').count(), 4);
        // sources heard in OBS's program right now are listed first, the rest below
        assert.deepStrictEqual(await m.$$eval('#audioLive .row', rs => rs.map(r => r.dataset.input)), ['Mic/Aux', 'Desktop Audio', 'PowerPoint']);
        assert.deepStrictEqual(await m.$$eval('#audioOther .row', rs => rs.map(r => r.dataset.input)), ['Video intro']);
        await m.$eval('#audio .row[data-input="Mic/Aux"] input[type=range]', el => {
          el.value = '-20'; el.dispatchEvent(new Event('input', { bubbles: true })); el.dispatchEvent(new Event('change', { bubbles: true }));
        });
        await m.waitForFunction(async () => (await (await fetch('/obs/status')).json()).inputs.find(i => i.name === 'Mic/Aux').db === -20);
        await m.tap('#audio .row[data-input="Desktop Audio"] .mute');
        await m.waitForFunction(async () => (await (await fetch('/obs/status')).json()).inputs.find(i => i.name === 'Desktop Audio').muted === true);
        await m.waitForSelector('#audio .row[data-input="Desktop Audio"].muted');
        await m.screenshot({ path: path.join(ROOT, 'docs/remote-audio.png') });
        // drag "PowerPoint" (3rd) to the top by its handle; order is kept after reload
        const order = () => m.$$eval('#audio .row', rs => rs.map(r => r.dataset.input));
        assert.deepStrictEqual(await order(), ['Mic/Aux', 'Desktop Audio', 'PowerPoint', 'Video intro']);
        const h = await m.$('#audio .row[data-input="PowerPoint"] .handle');
        const hb = await h.boundingBox();
        const top = await (await m.$('#audio .row[data-input="Mic/Aux"]')).boundingBox();
        await m.mouse.move(hb.x + hb.width / 2, hb.y + hb.height / 2);
        await m.mouse.down();
        for (let y = hb.y; y > top.y + 5; y -= 20) await m.mouse.move(hb.x + hb.width / 2, y);
        await m.mouse.move(hb.x + hb.width / 2, top.y + 5);
        await m.mouse.up();
        assert.deepStrictEqual(await order(), ['PowerPoint', 'Mic/Aux', 'Desktop Audio', 'Video intro']);
        await m.reload();
        await m.tap('#tabAudio');
        await m.waitForSelector('#audio .row[data-input="Mic/Aux"]');
        assert.deepStrictEqual(await order(), ['PowerPoint', 'Mic/Aux', 'Desktop Audio', 'Video intro']);
        // hide a source: it leaves the list and waits under "Tersembunyi"; unhide brings it back
        await m.tap('#audio .row[data-input="Video intro"] .hide');
        await m.waitForFunction(() => !document.querySelector('#audioLive .row[data-input="Video intro"], #audioOther .row[data-input="Video intro"]'));
        assert.match(await m.textContent('#ghHidden'), /1/);
        await m.reload();
        await m.tap('#tabAudio');
        await m.waitForSelector('#audio .row[data-input="Mic/Aux"]');
        assert.strictEqual(await m.locator('#audioLive .row[data-input="Video intro"], #audioOther .row[data-input="Video intro"]').count(), 0, 'hidden must survive reload');
        await m.tap('#ghHidden');
        await m.waitForSelector('#hiddenList .hid[data-input="Video intro"]');
        await m.tap('#hiddenList .hid[data-input="Video intro"] .unhide');
        await m.waitForSelector('#audioOther .row[data-input="Video intro"]');
        assert.ok(await m.$eval('#ghHidden', e => e.hidden), 'hidden header should go away when nothing is hidden');
        // dragging must not have changed any volume
        const vols = (await au()).inputs.map(i => i.name + ':' + i.db).join(',');
        assert.ok(vols.includes('PowerPoint:-12'), vols);
        await ctx.close();
      } finally { await stop(ph); }
    });

    console.log(`\nPASS ${results.length} checks`);
  } catch (e) {
    console.error('FAIL', e.message);
    process.exitCode = 1;
  } finally {
    await browser.close();
    await stop(demo).catch(() => {});
  }
})();
