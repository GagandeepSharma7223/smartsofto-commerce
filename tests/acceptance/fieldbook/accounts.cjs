const { randomUUID } = require('node:crypto')
const desktop = { width: 1440, height: 900 }
const email = 'fieldbook@example.test'
const phone = '9000000001'
async function hydrated(p, selector) {
  await p.waitForFunction(selector => {
    const input = document.querySelector(selector)
    return input && Object.keys(input).some(key => key.startsWith('__reactProps'))
  }, selector, { timeout: 12000 })
}
const button = (p, name) => p.getByRole('button', { name, exact: true })
const field = (p, name) => p.getByLabel(name, { exact: true })

// Each browser context owns a separate in-memory API. No request is forwarded.
async function fixture(p) {
  const password = randomUUID() + '!Aa1'
  const user = { id: 'fictional', displayName: 'Fieldbook Tester', email, username: 'fieldbook' }
  const token = 'fixture.' + Buffer.from(JSON.stringify({ exp: Math.floor(Date.now()/1000) + 3600 })).toString('base64url') + '.local'
  const state = {
    password, registrations: [], logins: 0, reads: 0, writes: 0,
    profile: { name: user.displayName, email, phoneNumber: '', hasClientProfile: true },
    addresses: [{ id: 1, label: 'Home', addressLine1: 'Fixture Street', addressLine2: 'Gate A', city: 'Gurugram', state: 'Haryana', postalCode: '122001', phone, country: 'India' }]
  }
  await p.route('**/api/**', async route => {
    const request = route.request()
    const url = new URL(request.url())
    if (url.origin !== 'http://127.0.0.1:47832') return route.abort()
    const path = url.pathname
    const read = request.method() === 'GET'
    const body = request.postData() ? request.postDataJSON() : {}
    const reply = (json, status = 200) => route.fulfill({ status, json })
    if (path === '/api/Products' || path === '/api/storefront/categories') return reply([])
    if (path === '/api/auth/customer/login') {
      state.logins++
      return body.email.toLowerCase() === email && body.password === password ? reply({ user, token }) : reply({},401)
    }
    if (path === '/api/auth/customer/register') {
      state.registrations.push(body.email)
      if (body.email.toLowerCase() === email) return reply({ message: 'An account could not be created with that email.' },409)
      return reply({ user: { ...user, email: body.email }, token, verificationEmailSent: false })
    }
    if (request.headers().authorization !== 'Bearer ' + token) return reply({},401)
    if (path === '/api/Orders') {
      state.reads++
      return reply([{ id: 51, orderNumber: 'FICT51', status: 0, totalAmount: 10, orderDate: '2026-01-01' }])
    }
    if (path === '/api/customer/contact-verification') return reply({ email: { verified: true }, mobile: { verified: false } })
    if (path === '/api/Clients/me') {
      if (!read) { state.writes++; Object.assign(state.profile, body) }
      return reply(state.profile)
    }
    if (path.startsWith('/api/Clients/addresses')) {
      if (read) return reply(state.addresses)
      state.writes++
      const id = path.endsWith('/1') ? 1 : 2
      const address = { ...state.addresses[id - 1], ...body, id }
      state.addresses[id - 1] = address
      return reply(address)
    }
    return reply({},404)
  })
  return state
}

async function login(p, state, address = email, password = state.password) {
  await p.locator('#login-email').fill(address)
  await p.locator('#login-password').fill(password)
  await button(p, 'Sign in').click()
}
async function orders(p,t,state) {
  await t.open('/orders')
  await t.visible(p.getByText('Order #FICT51'), 'Authenticated fictional order after reload')
  t.check(state.reads > 0 && await p.locator('main li h2').count() === 1, 'Only the signed-in account order is visible')
}
async function account(p,t,n) {
  const state = await fixture(p)
  const register = n >= 4 && n <= 13
  await t.open(register ? '/register' : n === 18 ? '/orders' : '/login')
  await hydrated(p, p.url().includes('/register') ? '#register-email' : '#login-email')
  if (register) {
    const address = ({6:'user@',7:email,8:email.toUpperCase(),11:'  '+email+'  '})[n] || 'new@example.test'
    const password = n === 9 ? 'Aa1!a' : state.password
    await p.locator('#register-first').fill(n === 5 ? '' : 'Tester')
    await p.locator('#register-email').fill(address)
    await p.locator('#register-password').fill(password)
    await p.locator('#register-confirm-password').fill(n === 10 ? password+'x' : password)
    if (n === 13) {
      await p.locator('main a[href="/login"]').click()
      await t.visible(p.locator('#login-email'), 'Sign-in form')
      return t.check(!state.registrations.length, 'No account created on navigation')
    }
    const submit = button(p,'Create account')
    if (n === 12) await submit.dblclick()
    else await submit.click()
    const invalid = ({5:'first',6:'email',9:'password',10:'confirm-password'})[n]
    if (invalid) {
      await t.visible(p.locator('#register-'+invalid+'[aria-invalid=true]'), 'Invalid registration field identified')
      return t.check(!state.registrations.length && !!(await p.locator('#register-'+invalid).getAttribute('aria-describedby')), 'Validation explains error before submission')
    }
    if ([7,8,11].includes(n)) {
      await t.visible(p.getByText(/could not be created/), 'Existing identity is rejected')
      return t.check(state.registrations.length === 1 && state.registrations[0].toLowerCase() === email && !await p.evaluate(()=>localStorage.getItem('auth_token')), 'Duplicate normalization and session isolation')
    }
    await p.waitForURL('**/verify-account?registered=retry',{timeout:15000})
    return t.check(state.registrations.length === 1 && await p.evaluate(()=>!!localStorage.getItem('auth_token')), 'Exactly one registration and a usable session')
  }
  if (n === 17) {
    const input = p.locator('#login-password')
    await input.fill('dummy')
    for (const type of ['text','password']) {
      await input.locator('..').locator('button').click()
      t.check(await input.getAttribute('type') === type && await input.inputValue() === 'dummy', 'Visibility toggle preserves text and masking')
    }
  } else if (n === 14) {
    await button(p,'Sign in').click()
    await t.visible(p.locator('#login-email[aria-invalid=true]'), 'Required email')
    t.check(await p.locator('#login-password[aria-invalid=true]').count() === 1 && !state.logins, 'Required password prevents submission')
  } else if (n === 2 || n === 16) {
    await login(p,state,n === 16 ? 'unknown@example.test' : email,n === 2 ? 'wrong' : state.password)
    await t.visible(p.getByText('Invalid email or password.'), 'Neutral sign-in rejection')
  }
  if ([14,16,17].includes(n)) {
    await t.open('/orders')
    await t.visible(p.locator('#login-email'), 'Guest gate after invalid or unsubmitted credentials')
    return t.check(!state.reads,'No private order data')
  }
  await login(p,state,n === 15 ? email.toUpperCase() : email)
  await p.waitForURL('**/products',{timeout:15000})
  if (n === 1) {
    await t.reload()
    await t.visible(button(p,'Account: Fieldbook Tester'),'Fictional account retained after reload')
  }
  await orders(p,t,state)
  if (n === 3) {
    await button(p,'Account: Fieldbook Tester').click()
    await p.getByRole('button',{name:/log out|logout|sign out/i}).click()
    await p.waitForFunction(()=>!localStorage.getItem('auth_token'))
    await p.waitForURL('**/',{timeout:12000})
    await p.goBack()
    await p.reload()
    await t.open('/orders')
    await t.visible(p.locator('#login-email'),'Protected history unavailable after logout and refresh')
    t.check(!await p.getByText('Order #FICT51').count(), 'No previous order remains')
  }
}

async function profile(p,t,n) {
  const state = await fixture(p)
  await t.open('/login')
  await hydrated(p, p.url().includes('/register') ? '#register-email' : '#login-email')
  await login(p,state)
  await p.waitForURL('**/products',{timeout:15000})
  const reopen = async () => {
    await t.open('/profile')
    await t.visible(p.locator('#profile-name'),'Profile loaded')
    await t.visible(p.locator('article').getByRole('heading',{name:'Home'}),'Stored address available')
  }
  await reopen()
  const name = p.locator('#profile-name')
  if ([4,5,6].includes(n)) {
    await name.fill(n === 6 ? '   ' : 'Updated Tester')
    if (n !== 5) await p.locator('form button').click()
    if (n === 6) await t.visible(p.getByText('Enter your name.'),'Blank name rejected')
    if (n === 4) await t.visible(p.locator('form [role=status]'),'Profile saved')
    await reopen()
    return t.check(await name.inputValue() === (n === 4 ? 'Updated Tester' : 'Fieldbook Tester') && state.profile.email === email && !state.profile.phoneNumber && state.writes === Number(n === 4),'Reloaded name, contact fields and save count')
  }
  const edit = [2,12,13].includes(n)
  await button(p,edit ? 'Edit' : 'Add new address').click()
  const fill = (label,value) => field(p,label).fill(value)
  if (edit) {
    if (n === 2) await fill('Delivery phone','12345')
    else await fill('Address line 2','Gate B')
  } else {
    await fill('Label','Office')
    await fill('Address line 1',n === 8 ? '' : 'Fixture Office')
    await fill('City',n === 9 ? '' : 'Gurugram')
    await fill('State','Haryana')
    await fill('PIN code',n === 10 ? '12200' : n === 11 ? 'ABCDEF' : '122002')
    await fill('Delivery phone',n === 17 ? '91234567890' : n === 16 ? '+91'+phone : phone)
  }
  const form = p.locator('[aria-labelledby="profile-addresses"]')
  await button(form,n === 13 ? 'Cancel' : edit ? 'Save changes' : 'Save address').click()
  const invalid = ({2:'Delivery phone',8:'Address line 1',9:'City',10:'PIN code',11:'PIN code',17:'Delivery phone'})[n]
  if (invalid) {
    await t.visible(p.locator('input[aria-invalid=true][aria-label="'+invalid+'"]'),'Specific address error visible')
    if (n === 9) t.check(await field(p,'Address line 1').inputValue() === 'Fixture Office','Other entered fields retained')
  } else if (n !== 13) await t.visible(p.getByText(edit ? 'Gate B' : 'Office',{exact:false}).first(),'Saved address shown')
  await reopen()
  t.check(state.writes === Number(!invalid && n !== 13), 'Expected write count')
  t.check(await p.locator('article').count() === (edit || invalid ? 1 : 2),'Saved address count after reload')
  if (edit) {
    await button(p,'Edit').click()
    t.check(await field(p,'Delivery phone').inputValue() === phone && await field(p,'Address line 2').inputValue() === (n === 12 ? 'Gate B' : 'Gate A'),'Landmark and original phone after reopen')
  } else if (!invalid) {
    const office = p.locator('article').filter({hasText:'Fixture Office'})
    await button(office,'Edit').click()
    t.check(await field(p,'Delivery phone').inputValue() === phone && await field(p,'PIN code').inputValue() === '122002','New address selectable with normalized phone and PIN after reload')
  }
}

const cases = {}
for (let n=1;n<=22;n++) cases['QA-02-'+String(n).padStart(3,'0')] = [[desktop],(p,t)=>account(p,t,n)]
for (const n of [2,4,5,6,7,8,9,10,11,12,13,16,17]) cases['QA-03-'+String(n).padStart(3,'0')] = [[desktop],(p,t)=>profile(p,t,n)]
// Only the designated QA panel account. No customer content is saved.
async function hostedAccount(p,t){
  const account=p.getByRole('button',{name:/^Account:/}).first()
  const guest=async(q,u)=>{
    await u.open('/orders')
    await u.visible(q.locator('#login-email').or(q.getByText('Sign in to view your orders.')).first(),'Guest history gate')
    u.check(!await q.locator('[aria-label="Order history"]').count()&&!await q.evaluate(()=>!!localStorage.getItem('auth_token')),'No session or history leaked')
  }
  const reads=new Set()
  p.on('response',r=>{
    const url=new URL(r.url())
    if(url.origin==='https://qa-api.smartsofto.com'&&r.request().method()==='GET'&&r.status()===200)reads.add(url.pathname.toLowerCase())
  })
  await t.open('/login')
  await hydrated(p,'#login-email')
  await login(p,{password:require('./qa-access.cjs').credential('QaCustomer')},'customer@example.invalid')
  await p.waitForURL('**/products',{timeout:15000})
  await t.reload()
  await t.visible(account,'Account persists after refresh')
  await account.click()
  await account.locator('..').getByRole('link',{name:'My Orders'}).click()
  await t.path('/orders')
  await t.visible(p.getByRole('heading',{name:/placed any orders yet/i}),'Panel account rendered empty order history')
  t.check(reads.has('/api/orders')&&!await p.getByText(/O0001/).count(),'Orders returned 200 and another account’s order is absent')
  if(!t.logout){
    await p.locator('main a[href="/profile"]').first().click()
    await t.path('/profile')
    await t.visible(p.getByRole('heading',{name:'My Account'}),'Profile heading')
    await t.visible(p.getByText(/No saved addresses yet/),'Empty address book')
    t.check(reads.has('/api/clients/me')&&reads.has('/api/clients/addresses'),'Profile and address reads returned 200')
    await t.fresh(guest)
    t.note('Refresh, empty history, profile, empty addresses and independent guest context verified')
  }else{
    const logout=account.locator('..').getByRole('button',{name:'Logout'})
    if(!await logout.isVisible())await account.click()
    await t.visible(logout,'Logout action available')
    await logout.click()
    await p.waitForURL('**/')
    await t.visible(p.locator('header').getByRole('button',{name:'Account',exact:true}).first(),'Guest account restored')
    await p.goBack()
    await t.reload()
    await guest(p,t)
    t.note('Sign-out, back, refresh and protected history gate verified')
  }
}
module.exports = { cases, fixture, login, hydrated, hostedAccount }
