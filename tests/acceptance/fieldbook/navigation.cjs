const desktop = { width: 1440, height: 900 }
const tablet = { width: 768, height: 900 }
const phone = { width: 390, height: 844 }

async function navigation(page, label) {
  const drawer = page.getByRole('button', { name: 'Open navigation menu' })
  if (await drawer.isVisible()) {
    await page.waitForFunction(() => {
      const toggle = document.querySelector('header button[aria-label="Open navigation menu"]')
      return toggle && Object.keys(toggle).some(key => key.startsWith('__reactProps'))
    }, undefined, { timeout: 12000 })
    await drawer.click()
    return page.getByRole('dialog', { name: 'FreshMooz navigation' }).getByRole('link', { name: label==='Shop'?'Shop all products':label, exact: true })
  }
  return page.locator('.top-announcement, .shopping-categories').getByRole('link', { name: label==='Shop'?'Shop all':label, exact: true })
}

async function featured(page, t) {
  const card = page.locator('main a[href^="/product/"]:visible').first()
  try { await card.waitFor({ state: 'visible', timeout: 9000 }) }
  catch { t.block('The homepage did not render a featured product fixture within nine seconds.') }
  return card
}

async function catalogue(page, t) {
  await t.visible(page.getByRole('heading', { name: 'Shop products', exact: true }), 'Catalogue heading')
  await t.visible(page.locator('main a[href^="/product/"]').first(), 'At least one available catalogue card')
}

async function stableHeading(page, selector) {
  return page.evaluate(async selector => {
    await Promise.race([document.fonts.ready, new Promise(r => setTimeout(r, 1200))])
    const sample = () => {
      const box = document.querySelector(selector)?.getBoundingClientRect()
      if (!box) return null
      const header = document.querySelector('header')?.getBoundingClientRect()
      const top = Math.max(0, header?.bottom || 0)
      const x = Math.max(0, Math.min(innerWidth - 1, (box.left + box.right) / 2))
      const points = [box.top + 2, (box.top + box.bottom) / 2, box.bottom - 2]
      return {
        scroll: Math.round(scrollY), top: Math.round(box.top), bottom: Math.round(box.bottom),
        header: Math.round(top), height: innerHeight,
        clear: box.top >= top - 1 && box.bottom <= innerHeight + 1 && points.every(y =>
          document.elementFromPoint(x, y)?.closest(selector))
      }
    }
    const samples = []
    for (let i = 0; i < 9; i++) {
      await new Promise(r => setTimeout(r, 180))
      samples.push(sample())
    }
    const last = samples.slice(-4)
    return { samples, stable: last.every(x => x?.clear) && last.every(x =>
      Math.abs(x.scroll - last[0].scroll) <= 2 && Math.abs(x.top - last[0].top) <= 2) }
  }, selector)
}

const cases = {
  'QA-01-001': [[desktop, phone], async (p, t) => {
    await t.open('/')
    await t.visible(p.locator('header').getByAltText('FreshMooz logo').first().or(p.locator('header a[href="/"] img')).first(), 'Brand in header')
    await t.visible(p.locator('footer').getByRole('link', { name: 'FreshMooz home' }), 'Brand in footer')
    const shopping = await p.locator('a[href]').evaluateAll(links => links.filter(a =>
      /\b(shop|catalogue|categories|product|cart)\b/i.test(a.textContent.trim()) || /^\/product(?:s|\/)/.test(a.getAttribute('href')))
      .map(a => new URL(a.href).origin))
    t.check(shopping.length > 0 && shopping.every(origin => origin === t.origin), 'Shopping links remain in QA', shopping)
    await (await navigation(p, 'Shop')).click(); await catalogue(p, t)
  }],
  'QA-01-002': [[desktop], async (p, t) => {
    await t.open('/'); const card = await featured(p, t); const destination = await card.getAttribute('href'); await card.click()
    await t.path(destination); await t.visible(p.locator('main h1'), 'Product heading')
    await p.goBack({ waitUntil: 'domcontentloaded' }); await t.path('/'); await t.visible(p.locator('main h1'), 'Homepage after Back')
    await p.goForward({ waitUntil: 'domcontentloaded' }); await t.path(destination)
    await p.locator('header a[href="/"]').click(); await t.path('/'); await t.visible(p.locator('main h1'), 'Homepage after logo')
  }],
  'QA-01-003': [[desktop], async (p, t) => {
    await t.open('/'); await (await navigation(p, 'About Us')).click(); await t.path('/about')
    await t.visible(p.locator('article').getByText('FreshMooz is an online shopping platform operated by Standard Paneer Gurugram, offering dairy products, traditional foods and everyday essentials.', { exact: true }), 'Approved About operator copy')
    t.check(!/Bhupinder Singh Bali|proprietor/i.test(await p.locator('main').innerText()), 'About omits proprietor details')
    await p.locator('article').getByRole('link', { name: 'Contact us' }).click(); await t.path('/contact')
    const info = p.getByRole('region', { name: 'Business information' })
    for (const value of ['Operated by', 'Standard Paneer Gurugram', 'Proprietor', 'Bhupinder Singh Bali', '06DBRPS5510N1ZZ', 'House No. 3', 'Mohyal Colony', 'Sector 40', '122001, India']) await t.visible(info.getByText(value, { exact: !/122001|Mohyal|Sector|House/.test(value) }), `Contact business information contains ${value}`)
  }],
  'QA-01-004': [[desktop, phone], async (p, t) => {
    await t.open('/'); await (await navigation(p, 'Shop')).click(); await t.path('/products'); await catalogue(p, t)
    if (p.viewportSize().width < 1024) {
      await (await navigation(p, 'Shop')).waitFor();
      const links = p.getByRole('dialog', { name: 'FreshMooz navigation' }).locator('nav a')
      const current = await links.evaluateAll(xs => xs.filter(x => ['page','true'].includes(x.getAttribute('aria-current'))).map(x => x.textContent.trim()))
      t.check(!current.includes('Categories') && current.length <= 1, 'Mobile drawer has no conflicting active state', current)
      return
    }
    const nav = p.locator('.shopping-categories')
    await t.visible(nav.locator('a[href*="category="]').first(), 'Live categories in primary navigation')
    const states = await nav.locator('a').evaluateAll(xs => xs.map(x => {
      const style = getComputedStyle(x)
      return { label: x.textContent.trim(), background: style.backgroundColor, color: style.color, current: x.getAttribute('aria-current') }
    }))
    const active = states.filter(x => ['page', 'true'].includes(x.current) || !['transparent', 'rgba(0, 0, 0, 0)'].includes(x.background)).map(x => x.label)
    t.check(active.length === 1 && active[0] === 'Shop all', 'Only Shop is visually or semantically selected', { active, states })
  }],
  'QA-01-005': [[desktop, tablet, phone], async (p, t) => {
    const failures = []
    const incomplete = []
    for (const from of ['home', 'shop', 'product', 'repeat']) {
      try {
        if (from !== 'repeat') await t.open(from === 'shop' ? '/products' : '/')
        if (from === 'product') {
          const product = await featured(p, t)
          const href = await product.getAttribute('href')
          await product.click()
          await t.path(href)
          await t.visible(p.getByText(/^Pack size:/).first(), 'Product finished rendering before anchor navigation')
        }
        await (await navigation(p, 'Our Quality')).click()
        await t.path('/#quality')
        await t.visible(p.locator('#quality h2'), 'Quality heading rendered before geometry check')
        const geometry = await stableHeading(p, '#quality h2')
        t.note(`${from}: ${JSON.stringify(geometry)}`)
        if (!geometry.stable) { failures.push(from); await t.capture(p, `quality-${from}`) }
      } catch (error) {
        incomplete.push(`${from}: ${error.constructor.name} on ${p.url().split('?')[0].split('#')[0].split('/')[3] || 'home'}`)
        await t.capture(p, `quality-${from}`)
      }
    }
    t.check(failures.length === 0, 'Quality heading is fully visible below the sticky header with stable scrolling', { failedOrigins: failures, incomplete })
    if (p.viewportSize().width === desktop.width) {
      await t.open('/products')
      await t.open('/#quality')
      for (const action of ['direct','refresh','forward','back']) {
        if (action === 'refresh') await t.reload()
        if (action === 'forward') {
          await p.goBack()
          await t.path('/products')
          await p.goForward()
        }
        if (action === 'back') {
          await t.open('/products')
          await p.goBack()
        }
        await t.path('/#quality')
        await t.visible(p.locator('#quality h2'), 'Quality heading on '+action)
        const position = await stableHeading(p, '#quality h2')
        t.check(position.stable, 'Heading clear after '+action, position.samples.at(-1))
      }
    }
    if (incomplete.length) t.block('Some quality navigation origins could not reach the geometry check: ' + incomplete.join(', '))
  }],
  'QA-01-006': [[tablet], async (p, t) => {
    await t.open('/'); await p.locator('footer').getByRole('link', { name: 'How delivery works' }).click(); await t.path('/#shopping-steps')
    await t.visible(p.locator('#shopping-steps h2:visible'), 'Shopping steps heading')
    const list = p.locator('#shopping-steps ol > li:visible')
    await t.visible(list.first(), 'First rendered shopping step'); const steps = await list.locator('.shopping-step-label').allTextContents()
    t.check(steps.length >= 2 && steps.every((value, i) => value.trim() === `Step ${i + 1}`), 'Shopping steps are visible in sequence', steps)
    for (const step of await list.all()) await t.visible(step, 'Rendered shopping step')
  }],
  'QA-01-007': [[phone], async (p, t) => {
    await t.open('/'); await p.locator('footer').getByRole('link', { name: 'Categories', exact: true }).click(); await t.path('/#categories')
    const choice=p.locator('#categories a').first()
    await t.visible(choice, 'Homepage category choice')
    const href=await choice.getAttribute('href')
    const title=await choice.locator('.category-card-name').innerText()
    await choice.click(); await t.path(href)
    await t.visible(p.getByRole('heading',{name:title,level:1,exact:true}),'Catalogue headed by chosen category')
    await t.visible(p.locator('main a[href^="/product/"]').first(),'Available card in chosen category')
  }],
  'QA-01-008': [[desktop], async (p, t) => {
    await t.open('/'); await p.locator('footer').getByRole('link', { name: 'My Orders' }).click()
    await p.waitForURL(url => url.origin === t.origin && ['/orders','/login'].includes(url.pathname))
    const login = p.getByLabel(/email address/i), gate = p.locator('main').getByRole('link', { name: /sign in|log in/i })
    await t.visible(login.or(gate).first(), 'Sign-in gate or login form before history')
    t.check(await p.locator('main').getByText(/Order\s+#?O\d+/i).count() === 0, 'Guest view contains no order history')
    if (await gate.isVisible()) await gate.click()
    await p.waitForURL(url => url.origin === t.origin && url.pathname === '/login'); await t.visible(login, 'Login form after guest gate')
  }],
  'QA-01-009': [[desktop], async (p, t) => {
    await t.open('/')
    await p.waitForLoadState('load', { timeout: 10000 })
    const account = p.locator('header').getByRole('button', { name: 'Account', exact: true })
    await account.focus(); await account.press('Enter'); const login = p.locator('header').getByRole('link', { name: 'Sign in', exact: true }); await t.visible(login, 'Account menu opened by keyboard')
    await account.press('Enter'); await login.waitFor({ state: 'hidden' });
    t.check(await account.evaluate(el => el === document.activeElement), 'Account toggle retains keyboard focus')
    await account.click(); await t.visible(login, 'Account menu reopened'); await p.locator('main h1').click(); await login.waitFor({ state: 'hidden' }); await t.path('/')
  }],
  'QA-01-010': [[phone], async (p, t) => {
    await t.open('/'); await (await navigation(p, 'Contact Us')).click(); await t.path('/contact'); await p.getByRole('link', { name: /^General enquiries/ }).click(); await t.path('/contact#enquiry')
    await t.visible(p.getByRole('heading', { name: 'Send an enquiry without signing in' }), 'Anonymous enquiry form');
    await t.visible(p.getByRole('button', { name: 'Send enquiry' }), 'Guest submission control visible without submitting')
  }],
  'QA-01-011': [[desktop], async (p, t) => {
    await t.open('/'); const card = await featured(p, t); const cardText = (await card.innerText()).replace(/\s+/g, ' '); const href = await card.getAttribute('href'); await card.click(); await t.path(href)
    const pack = p.getByText(/^Pack size:/).first(); await t.visible(pack, 'Product detail pack size');
    await t.visible(p.locator('main h1:visible'), 'Product detail title'); const title = await p.locator('main h1:visible').innerText();
    const size = (await pack.innerText()).replace(/^Pack size:\s*/, '').trim();
    t.check(cardText.includes(title) && size !== 'Not specified' && !!size && cardText.includes(size), 'Featured product title and pack match the detail', { title, size, cardText })
  }],
  'QA-01-012': [[desktop], async (p, t) => {
    await t.open('/'); const card = await featured(p, t); const href = await card.getAttribute('href'); await card.click(); await t.path(href)
    await t.visible(p.locator('main h1'), 'Original product heading'); const title = await p.locator('main h1').innerText();
    await t.fresh(async (guest, fresh) => { await fresh.open(href); await fresh.visible(guest.getByRole('heading', { name: title, exact: true }), 'Same public product in a new private context'); await fresh.path(href) })
  }],
  'QA-01-013': [[desktop, phone], async (p, t) => {
    await t.open('/'); await p.locator('header').getByRole('link', { name: 'Cart', exact: true }).click(); await t.path('/cart')
    await t.visible(p.getByRole('heading', { name: 'Your cart is empty' }), 'Empty cart message'); await p.getByRole('link', { name: 'Explore products' }).click(); await t.path('/products'); await catalogue(p, t)
  }],
  'QA-01-014': [[desktop], async (p, t) => {
    await t.open('/product/fieldbook-intentionally-missing-fixture', [200, 404]); await t.reload([200, 404]);
    await t.visible(p.getByRole('heading', { name: 'Product not found' }), 'Friendly product missing view');
    t.check(!/stack trace|exception|internal server error/i.test(await p.locator('main').innerText()), 'Missing view does not leak technical details');
    await p.getByRole('link', { name: 'Back to products' }).click(); await catalogue(p, t)
  }],
  'QA-01-015': [[desktop, phone], async (p, t) => {
    await t.open('/'); await t.visible(p.locator('#categories'), 'Mock category is visible'); await t.visible(p.locator('#quality h2'), 'Quality section exists');
    t.check(await p.locator('main a[href^="/product/"], main #popular-products, main [aria-roledescription="carousel"], main [aria-busy="true"]').count() === 0,
      'Empty featured catalogue has no empty carousel, product links or loading region');
    t.check(await p.locator('main').getByText(/no featured products|loading products/i).count() === 0, 'No empty-featured placeholder or permanent loading copy');
    const layout = await p.evaluate(() => {
      const main = document.querySelector('main'), categories = document.querySelector('#categories'), quality = document.querySelector('#quality')
      const between = [...main.children].slice([...main.children].indexOf(categories) + 1, [...main.children].indexOf(quality));
      return between.map(e => ({ height: Math.round(e.getBoundingClientRect().height), empty: !e.textContent.trim() && !e.querySelector('img,svg,video') }))
    });
    t.check(layout.every(x => !x.empty || x.height < 60), 'No empty block between categories and quality', layout)
    await p.locator('#categories').scrollIntoViewIfNeeded()
    t.check(await t.capture(p, 'fixture-empty'), 'Captured the loaded empty-featured layout')
  }]
}

module.exports = { cases }
