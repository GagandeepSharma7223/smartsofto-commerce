const {published,products,quotes}=require('./basket-data.cjs')
const cases={},extras=[],hosted=[],flows=[]
const screens=[1440,768,390,360]
function register(id,fn,widths=[1440],live=false){
  if(cases[id])throw Error('Duplicate '+id)
  cases[id]=[widths.map(width=>({width,height:900})),fn]
  if(live)hosted.push(id)
}
function gap(n,pages,title,fn,widths,live){
  const id='FM-JY-'+String(n).padStart(3,'0')
  extras.push({id,title,pages,expected:title})
  register(id,fn,widths,live)
  if(n>=34)flows.push(id)
}
const button=(p,name)=>p.getByRole('button',{name,exact:true})
const purchase=(p,name)=>p.locator('#purchase').getByRole('button',{name,exact:true})
const input=p=>p.locator('.live-search input')
const cards=p=>p.locator('.catalog-product-card__title-link')
const ids=p=>cards(p).evaluateAll(a=>a.map(x=>Number(x.pathname.split('/').pop())))
const pack=(t,id)=>t.g?.packs[id-101]||products[id-101]
const actualId=(t,id)=>t.g?pack(t,id).id:id
const cartLines=(t,lines)=>lines.map(([id,q])=>[actualId(t,id),q])
const dairy=t=>[5,7,6,8].map(n=>t.g.id(n))
const all=[105,101,104,107,106]
async function expectList(p,t,want){
  await p.waitForFunction(n=>document.querySelectorAll('.catalog-product-card__title-link').length===n,want.length,{timeout:4000}).catch(()=>{})
  const actual=await ids(p)
  t.check(String(actual)===String(want),'Ordered card IDs '+want,actual)
  t.check((await p.locator('.catalog-toolbar__count').innerText()).trim().startsWith(want.length+' product'),'Displayed count agrees')
}
async function shop(p,t,slug=''){
  await t.open('/products'+(slug?'?category='+slug:''))
  await t.visible(cards(p).first(),'Loaded shop')
}
async function visual(p,t){
  const target=p.locator('main').first()
  await t.visible(target,'Main content visible')
  await p.waitForFunction(()=>document.querySelector('main')?.innerText.trim().length>=20)
  await p.evaluate(async()=>{await document.fonts.ready;let stable=0,last=-1
    for(let i=0;i<100&&stable<6;i++){
      await new Promise(requestAnimationFrame)
      stable=last===scrollY?stable+1:0;last=scrollY
    }
  })
  const failures=await target.evaluate(async el=>{
    const bad=[]
    if(el.innerText.trim().length<20)bad.push('Blank main')
    const actions=[...el.querySelectorAll('a,button:not(:disabled),select')].filter(x=>x.offsetWidth&&x.offsetHeight)
    for(const a of actions){
      if(a.closest('details:not([open])')&&!a.checkVisibility()){
        if(!a.textContent.trim()&&!a.ariaLabel)bad.push('Unnamed collapsed action')
        continue
      }
      const b=a.getBoundingClientRect()
      if(!a.innerText.trim()&&!a.ariaLabel&&!a.querySelector('img[alt]')&&!a.title&&!a.getAttribute('aria-labelledby'))bad.push('Unnamed '+a.tagName)
      if(b.top>0&&b.bottom<innerHeight){
        const hit=document.elementFromPoint(b.left+b.width/2,b.top+b.height/2)
        if(hit&&!a.contains(hit)&&hit.closest('header,button,a'))bad.push('Obstructed '+a.tagName+' '+a.innerText.slice(0,20))
      }
      if(a.clientWidth&&a.scrollWidth>a.clientWidth+2&&getComputedStyle(a).overflowX==='hidden')bad.push('Clipped action')
    }
    for(const img of el.querySelectorAll('img')){
      if(img.offsetWidth&&img.getBoundingClientRect().top<innerHeight&&img.complete&&!img.naturalWidth)bad.push('Broken image')
    }
    return bad
  })
  t.check(!failures.length,'Visible named controls, clear hit targets and loaded media',failures)
  t.check(await t.capture(p,'review'),'Representative page evidence saved')
}
gap(1,[1],'Hero shopping action opens populated Shop',async(p,t)=>{
  await t.open('/');await visual(p,t)
  await p.locator('.hero-cta[href="/products"]').click()
  await t.path('/products');await t.visible(cards(p).first(),'Products available')
},screens,true)
gap(2,[1],'Announcement scrolls away while header stays usable',async(p,t)=>{
  await t.open('/')
  const banner=p.locator('.top-announcement')
  t.check(!!(await banner.innerText()).trim(),'Announcement has copy')
  await p.evaluate(()=>scrollTo({top:800,behavior:'instant'}))
  t.check((await banner.boundingBox()).y<0&&Math.abs((await p.locator('header').first().boundingBox()).y)<2,'Sticky header remains')
  await p.locator('header a[href="/cart"]:visible').first().click();await t.path('/cart')
},[390],true)
gap(3,[1],'Featured rank selects one entry per product family',async(p,t)=>{
  await t.open('/')
  const links=await p.locator('#popular-products a').evaluateAll(a=>[...new Set(a.filter(x=>x.pathname.startsWith('/product/')).map(x=>x.pathname))])
  t.check(links.join()===(t.g?[5,9,13,21].map(n=>'/product/'+t.g.id(n)).join():'/product/105,/product/101,/product/104'),'Featured order',links)
  if(t.g)await checkPhotos(p,t,'#popular-products img',4)
})
gap(4,[1,3],'Footer category action lands on visible category choices',async(p,t)=>{
  await t.open('/');await p.locator('footer a[href="/#categories"]').click()
  await t.path('/#categories')
  await p.waitForFunction(()=>document.querySelector('#categories a').getBoundingClientRect().top<innerHeight)
  await visual(p,t)
},screens)
gap(5,[2],'Footer logo restores home from a policy',async(p,t)=>{
  await t.open('/privacy-policy');await p.locator('footer a[href="/"]').click();await t.path('/')
  await t.visible(p.locator('h1').first(),'Home heading')
},[390],true)
gap(6,[2],'Footer shop action leads to an unfiltered shop',async(p,t)=>{
  await t.open('/about');await p.locator('footer .site-footer-primary-link').click();await t.path('/products')
  await t.visible(cards(p).first(),'Catalogue cards');t.check(!await input(p).inputValue(),'No residual search')
},[1440],true)
gap(7,[3],'Home categories follow published order and homepage visibility',async(p,t)=>{
  await t.open('/')
  const hrefs=await p.locator('#categories a').evaluateAll(a=>a.map(x=>x.search))
  t.check(hrefs.join()===(t.g?require('./grocery.cjs').categories.filter(c=>c.showOnHomepage).map(c=>'?category='+c.slug).join():'?category=meadow,?category=orchard'),'Only featured categories in configured order',hrefs)
})
gap(8,[3],'Long category label wraps and remains actionable',async(p,t)=>{
  await shop(p,t)
  const control=p.getByRole('button',{name:/^Seasonal collection/})
  t.check(await control.evaluate(e=>e.scrollWidth<=e.clientWidth+1),'Long label fits')
  await control.click();await t.path('/products?category=seasonal');await t.visible(button(p,'Clear filters'),'Empty category recovery')
},[360])
gap(9,[3,4],'Reload retains selected category and products',async(p,t)=>{
  await shop(p,t,'orchard');await t.reload()
  await t.visible(p.locator('button[aria-pressed=true]').filter({hasText:'Orchard'}),'Selection restored')
  await expectList(p,t,[105,107,106])
})
gap(10,[4],'Default merchandising order promotes stocked featured groups before unavailable packs',async(p,t)=>{
  await shop(p,t);await expectList(p,t,all);await visual(p,t)
},screens)
const card=(p,id)=>p.locator('.catalog-product-card').filter({has:p.locator('a[href="/product/'+id+'"]')})
async function checkPhotos(p,t,selector,count){
  const images=p.locator(selector)
  t.check(await images.count()===count,'Expected image count',await images.count())
  for(const image of await images.all()){
    await image.scrollIntoViewIfNeeded()
    t.check(await image.evaluate(el=>el.decode().then(()=>true,()=>false)),'Product image decodes')
    t.check(await image.evaluate(el=>el.naturalWidth>0&&!decodeURIComponent(el.currentSrc).includes('placeholder')&&el.width>0),'Visible photo loaded')
  }
}
// Next can briefly stream hidden route content alongside the page. Require
// one settled, visible heading before using strict title and content locators.
async function primaryHeading(p){
  await p.waitForFunction(()=>{
    const headings=document.querySelectorAll('main h1')
    return headings.length===1 && headings[0].getBoundingClientRect().width>0
  })
}
async function detail(p,t,id){
  await t.path('/product/'+actualId(t,id))
  await primaryHeading(p)
  await t.visible(p.locator('main h1').filter({hasText:pack(t,id).name}),'Selected pack identity')
}
async function choose(p,t,id){
  await card(p,actualId(t,id)).locator('.catalog-product-card__title-link').click()
  await detail(p,t,id)
}
async function category(p,t,name){
  const all = name==='All products'
  const link = p.getByRole('navigation',{name:'Product categories'}).getByRole('link',{name:all?'Shop all':name,exact:true})
  await link.click()
  await p.waitForURL(url=>url.pathname==='/products' && url.searchParams.get('category')===(all?null:name.toLowerCase()))
}
async function search(p,t,q,want){
  await require('./accounts.cjs').hydrated(p,'.live-search input')
  await input(p).fill(q)
  if(!want.length)await t.visible(button(p,'Clear filters'),'Empty results with reset')
  await expectList(p,t,want)
}
for(let n=1;n<=19;n++)register('QA-04-'+String(n).padStart(3,'0'),async(p,t)=>{
  if(t.g){
    const slug=require('./grocery.cjs').categories[1].slug
    if(n===16){
      await t.open('/');await p.locator('#categories a[href$="='+slug+'"]').click()
      await t.path('/products?category='+slug)
      await expectList(p,t,dairy(t))
      return checkPhotos(p,t,'.catalog-product-card img',4)
    }
    await shop(p,t)
    if(n===1){await search(p,t,'fReSh PaN',[t.g.id(5)]);await choose(p,t,101);return t.check((await p.locator('main').innerText()).includes('200 g'),'Pack identity')}
    if(n===4)return search(p,t,'Malai Paneer',[t.g.id(6)])
    if(n===5){await search(p,t,'lassi',[t.g.id(4)]);return search(p,t,'  lassi   ',[t.g.id(4)])}
    if(n===7)return search(p,t,'Paneer',dairy(t))
    if(n===14){
      const sold=card(p,t.g.id(8))
      await t.visible(sold.locator('[data-status=sold_out]'),'Sold out listing')
      await sold.locator('.catalog-product-card__title-link').click()
      await t.path('/product/'+t.g.id(8))
      return t.check(await button(p,'Sold out').isDisabled(),'Unavailable detail')
    }
    if(n===15)return t.check(/200 g.*500 g.*1 kg/.test(await card(p,t.g.id(5)).locator('.catalog-product-card__size option').allTextContents().then(values=>values.join(' '))),'Packs in weight order')
  }
  if(n===16){
    await t.open('/');await p.locator('#categories a[href$="=meadow"]').click()
    await t.path('/products?category=meadow')
    return expectList(p,t,[101,104])
  }
  await shop(p,t,n===18?'meadow':'')
  switch(n){
    case 1: await search(p,t,'rEsEr',[104]);await choose(p,t,104);return t.check((await p.locator('main').innerText()).includes('50 g'),'Pack identity')
    case 2: await search(p,t,'zz-no-product-882',[]);return search(p,t,'',all)
    case 3: await category(p,t,'Meadow');await expectList(p,t,[101,104]);await choose(p,t,101);await p.goBack();await category(p,t,'All products');return expectList(p,t,all)
    case 4: return search(p,t,'Beta sample',[105])
    case 5: await search(p,t,'Alpha',[101,104]);return search(p,t,'  Alpha   ',[101,104])
    case 6: await search(p,t,'unmatched',[]);await button(p,'Clear filters').click();return expectList(p,t,all)
    case 7: return search(p,t,'sample',[105,107,106])
    case 8: return search(p,t,products[7].name,[])
    case 9: await search(p,t,'!@#$%',[]);return t.check(!/\bexception\b|stack trace/i.test(await p.locator('main').innerText()),'No raw errors')
    case 10: await search(p,t,products[6].name,[107]);return search(p,t,'a'.repeat(2048),[])
    case 11: await category(p,t,'Meadow');await expectList(p,t,[101,104]);await category(p,t,'Orchard');return expectList(p,t,[105,107,106])
    case 12: await p.getByRole('navigation',{name:'Product categories'}).getByRole('link',{name:/^Seasonal/}).click();await t.visible(button(p,'Clear filters'),'Reset available');await button(p,'Clear filters').click();return expectList(p,t,all)
    case 13: await choose(p,t,101);await p.goBack();return choose(p,t,104)
    case 14: await t.visible(card(p,106).locator('[data-status=sold_out]'),'Sold out listing');await choose(p,t,106);return t.check(await button(p,'Sold out').isDisabled(),'Unavailable detail')
    case 15: return t.check(/100 g.*200 g.*300 g/.test(await card(p,101).locator('.catalog-product-card__size option').allTextContents().then(values=>values.join(' '))),'Packs in weight order')
    case 17: await search(p,t,'Alpha',[101,104]);await choose(p,t,101);await p.goBack();await t.path('/products?q=Alpha');await expectList(p,t,[101,104]);return search(p,t,'Beta',[105])
    case 18: await expectList(p,t,[101,104]);return t.fresh(async(q,u)=>{await u.open(new URL(p.url()).pathname+new URL(p.url()).search);await expectList(q,u,[101,104])})
    case 19:
      t.check((await card(p,104).innerText()).includes('55'),'Original price')
      await p.route(t.origin+'/api/Products',r=>r.fulfill({json:published.map(x=>x.id===104?{...x,price:57}:x)}))
      await t.reload();return t.check((await card(p,104).innerText()).includes('57'),'Updated price')
  }
})
for(const [n,sort,want] of [[11,'price-low',[105,106,101,104,107]],[12,'price-high',[107,104,101,106,105]],[13,'name',[101,104,105,107,106]]]){
  gap(n,[5],'Sort groups by '+sort+' using displayed values',async(p,t)=>{
    if(t.g){
      await shop(p,t,require('./grocery.cjs').categories[1].slug)
      await p.selectOption('.catalog-toolbar__select',sort)
      const ordered=[7,5,6,8].map(n=>t.g.id(n))
      return expectList(p,t,n===11?ordered:ordered.reverse())
    }
    await shop(p,t);await p.selectOption('.catalog-toolbar__select',sort);await expectList(p,t,want)
  })
}
gap(14,[5],'Category change respects current search and descending price',async(p,t)=>{
  await shop(p,t);await search(p,t,'sample',[105,107,106]);await p.selectOption('.catalog-toolbar__select','price-high')
  await category(p,t,'Orchard');await expectList(p,t,[107,106,105]);await category(p,t,'Meadow');await expectList(p,t,[])
})
gap(15,[5],'Search includes alternate pack label',async(p,t)=>{await shop(p,t);await search(p,t,'200 g',[101])})
gap(16,[5],'Rapid typing settles on the final query and visible result',async(p,t)=>{
  await shop(p,t);await input(p).pressSequentially('reserve');await expectList(p,t,[104]);await visual(p,t)
},screens)
gap(17,[5],'Whitespace alone restores all groups',async(p,t)=>{await shop(p,t);await search(p,t,'Beta',[105]);await search(p,t,'   ',all)})
gap(18,[5],'Matching description finds the correct card',async(p,t)=>{await shop(p,t);await search(p,t,'selection 104',[104])})
gap(19,[4],'Slow catalogue shows a pending indicator before resolving',async(p,t)=>{
  let resume
  const gate=new Promise(resolve=>{resume=resolve})
  await p.route(t.origin+'/api/Products',async r=>{await gate;await r.fulfill({json:published})})
  try{await t.open('/products');await t.visible(p.getByText(/Loading products/),'Loading indicator')}finally{resume()}
  await expectList(p,t,all)
})
register('QA-24-014',async(p,t)=>{
  await p.route(t.origin+'/api/Products',r=>r.abort())
  await t.open('/products');await t.visible(p.getByText(/Products are temporarily unavailable/),'Recoverable error')
  await p.unroute(t.origin+'/api/Products');await button(p,'Try again').click();await expectList(p,t,all);await t.reload();await expectList(p,t,all)
})
register('QA-23-004',async(p,t)=>{await shop(p,t);await p.locator('header a[href="/cart"]:visible').first().click();await t.path('/cart')},[320],true)
register('QA-23-006',async(p,t)=>{
  await t.open('/');await require('./accounts.cjs').hydrated(p,'button[aria-label="Open navigation menu"]');await button(p,'Open navigation menu').click()
  const menu=p.getByRole('dialog')
  await t.visible(menu,'Open menu');t.check((await menu.boundingBox()).width<=390,'Fits phone')
  await p.keyboard.press('Escape');await menu.waitFor({state:'hidden'});await p.locator('.hero-cta').first().click();await t.path('/products')
},[390],true)
register('QA-23-007',async(p,t)=>{await shop(p,t);await visual(p,t)
  const boxes=await p.locator('.catalog-product-card').evaluateAll(a=>a.map(x=>x.getBoundingClientRect().top))
  t.check(boxes[0]===boxes[1]&&boxes.length===5,'Aligned grid')
},[1024])
register('QA-23-012',async(p,t)=>{await shop(p,t);await search(p,t,'Beta',[105]);await choose(p,t,105);await p.goBack();await t.path('/products?q=Beta');await t.visible(input(p),'Search reachable after Back')},[390])
async function product(p,t,id=101){
  await t.open('/product/'+actualId(t,id));await detail(p,t,id)
  await require('./accounts.cjs').hydrated(p,'main button')
}
async function variant(p,t,id){
  await p.locator('fieldset a[href="/product/'+actualId(t,id)+'"]').click()
  await detail(p,t,id)
  await t.visible(p.locator('fieldset a[href="/product/'+actualId(t,id)+'"][aria-current=page]'),'Selected variant')
}
async function add(p,t){
  await purchase(p,'Add to cart').click()
  await t.visible(p.locator('main a[href="/cart"]').first(),'Cart action after addition')
}
async function photo(p,t,source){
  const img=p.locator('#product-gallery img').first()
  await p.waitForFunction(src=>{
    const i=document.querySelector('#product-gallery img')
    return i&&decodeURIComponent(i.currentSrc).includes(src)&&i.naturalWidth>0
  },source,{timeout:6000})
  t.check(await img.evaluate(i=>getComputedStyle(i).objectFit==='contain'),'Image aspect ratio preserved')
}
for(const n of [3,4,5,6,7,8,9,11])register('QA-05-'+String(n).padStart(3,'0'),async(p,t)=>{
  if(n===7){
    await t.open('/product/108',[200,404])
    await t.visible(p.getByText(/not found|couldn.t find|doesn.t exist|404/i).first(),'Missing page')
    return t.check(!(await p.locator('body').innerText()).includes('Hidden sample')&&!await button(p,'Add to cart').count(),'No hidden details')
  }
  if(n===3&&t.g){
    await t.open('/product/'+t.g.id(11));await photo(p,t,'placeholder')
    await product(p,t);await checkPhotos(p,t,'#product-gallery img:first-child',1)
    return photo(p,t,'product-media')
  }
  if(n===3){await product(p,t,105);await photo(p,t,'placeholder');await product(p,t);return photo(p,t,'logo')}
  await product(p,t)
  if(n===11){
    await p.locator('summary').filter({hasText:'Storage instructions'}).click()
    return t.check((await p.locator('main').innerText()).includes(products[0].storageInstructions),'Entire storage text visible')
  }
  if(n>=8){
    await button(p,'Show photo 2').click();await photo(p,t,'placeholder')
    if(n===9){await button(p,'Show photo 1').click();await photo(p,t,'logo')}
    return
  }
  await variant(p,t,n===6?103:102)
  if(n===6)return t.check(await button(p,'Sold out').isDisabled(),'Unavailable variant disabled')
  await t.visible(p.getByText(t.g?'Pack size: 500 g':'Pack size: 200 g'),'Larger size')
  t.check((await p.locator('main p.text-3xl').innerText()).includes(t.g?'220':'75'),'Updated price')
  if(n===5){if(!t.g)await quotes(p);await add(p,t);await basket(p,t,[[102,1]])}
},n===11?[360]:undefined)
register('QA-23-005',async(p,t)=>{await product(p,t);await visual(p,t)
  t.check((await p.locator('main p.text-3xl').innerText()).includes('40')&&await p.getByText('Pack size: 100 g').isVisible(),'Pack and price visible')
},[360])
register('QA-24-017',async(p,t)=>{
  await p.route(/\/_next\/image.*logo/i,r=>r.abort());await p.route('**/media/logo.png',r=>r.abort())
  await product(p,t,104);await photo(p,t,'placeholder');await t.visible(purchase(p,'Add to cart'),'Purchase still available')
})
gap(20,[6],'Direct pack URL identifies the right pack and structured price',async(p,t)=>{
  await product(p,t,102)
  const data=await p.locator('script[type="application/ld+json"]').evaluateAll(a=>a.map(x=>JSON.parse(x.textContent)).find(x=>x['@type']==='Product'))
  t.check(data.name==='Alpha pack'&&Number(data.offers.price)===75&&data.offers.priceCurrency==='INR','Product metadata matches')
  await visual(p,t)
},screens)
gap(21,[6],'Enlarged gallery closes with Escape and restores keyboard focus',async(p,t)=>{
  await product(p,t);const trigger=p.getByRole('button',{name:/^Enlarge/})
  await trigger.focus();await p.keyboard.press('Enter');await t.visible(p.getByRole('dialog'),'Photo dialog')
  await p.keyboard.press('Escape');await p.getByRole('dialog').waitFor({state:'hidden'})
  await p.waitForFunction(()=>document.activeElement?.ariaLabel?.startsWith('Enlarge'))
})
gap(22,[6],'Missing allergen information routes shoppers to enquiries',async(p,t)=>{
  await product(p,t);await p.locator('main a[href="/contact#enquiry"]').first().click();await t.path('/contact#enquiry');await t.visible(p.locator('#enquiry'),'Enquiry destination')
})
gap(23,[6],'Related picks exclude unavailable packs and the current family',async(p,t)=>{
  await product(p,t);const links=await p.locator('[aria-labelledby=related-products-title] .catalog-product-card__title-link').evaluateAll(a=>a.map(x=>x.pathname))
  t.check(links.length>0&&links.length===new Set(links).size&&links.every(x=>['/product/104','/product/107'].includes(x)),'Related stock and family',links)
})
gap(24,[6,3],'Product category breadcrumb returns to the right range',async(p,t)=>{
  await product(p,t);await p.locator('main a[href$="=meadow"]').first().click();await t.path('/products?category=meadow');await expectList(p,t,[101,104])
})
gap(25,[6],'Single remaining pack cannot be incremented before adding',async(p,t)=>{
  await product(p,t,107);t.check(await button(p,'Increase quantity').isDisabled()&&await button(p,'Decrease quantity').isDisabled()&&await purchase(p,'Add to cart').isEnabled(),'Single unit only')
},[360])
const info=['about','contact','privacy-policy','terms-and-conditions','shipping-and-delivery-policy','cancellation-and-refund-policy']
for(const [i,path] of info.entries())gap(26+i,[7],'Public '+path+' preserves its heading, operator and '+['approved introduction','business details','privacy disclosures','terms','delivery information','refund information'][i],async(p,t)=>{
  await t.open('/'+path)
  await primaryHeading(p)
  await t.visible(p.locator('main h1'),'Public title')
  const text=await p.locator('main').innerText()
  t.check((await p.locator('footer').innerText()).includes('FreshMooz is operated by Standard Paneer Gurugram.'),'Footer identity')
  t.check((await p.locator('main h1').innerText()).toLowerCase().includes(path.split('-')[0])&&text.length>150,'Named page with content')
  if(!i)t.check(text.includes('FreshMooz is an online shopping platform operated by Standard Paneer Gurugram, offering dairy products, traditional foods and everyday essentials.')&&text.includes('manages retail operations')&&!/proprietor|Bhupinder/i.test(text),'Approved About copy')
  if(i===1)t.check(['Operated by','Standard Paneer Gurugram','Proprietor','Bhupinder Singh Bali','GSTIN','122001, India'].every(x=>text.includes(x)),'Public identity retained')
  if(i>1)t.check([/personal|information/i,/orders/i,/delivery/i,/refund/i][i-2].test(text)&&await p.locator('footer a[href="/'+path+'"]').count()>0,'Policy linked and readable')
  await visual(p,t)
},screens,true)
const rows=p=>p.locator('ul[aria-label="Cart items"] li')
async function verifyCart(p,t,lines,total=lines.reduce((s,[id,q])=>s+pack(t,id).price*q,0)){
  if(!lines.length){
    await t.visible(p.locator('#empty-cart-heading'),'Empty cart')
    return t.check(!await p.locator('main a[href="/checkout"]').count(),'No empty checkout')
  }
  await t.visible(rows(p).first(),'Cart populated')
  await p.waitForFunction(sum=>{
    const amount=document.querySelector('section[aria-labelledby=cart-summary] dd')
    return amount&&Number(amount.textContent.replace(/[^0-9.]/g,''))===sum
  },total,{timeout:6000})
  const actual=await p.evaluate(()=>JSON.parse(localStorage.cart).map(x=>[Number(x.id),x.qty]))
  t.check(JSON.stringify(actual)===JSON.stringify(cartLines(t,lines))&&await rows(p).count()===lines.length,'Exact pack IDs and quantities '+JSON.stringify(cartLines(t,lines)),actual)
  for(const [i,[id,q]] of lines.entries()){
    const row=rows(p).nth(i)
    t.check((await row.innerText()).includes(pack(t,id).name)&&Number(await row.locator('output').innerText())===q,'Rendered line '+id)
  }
  t.check(Number(await p.locator('header .cart-badge:visible').first().innerText())===lines.reduce((s,x)=>s+x[1],0),'Header counts units')
}
async function basket(p,t,lines){
  await p.locator('header a[href="/cart"]:visible').first().click();await t.path('/cart');await verifyCart(p,t,lines)
}
const a=[[101,1]],two=[[101,2]],both=[[101,1],[104,1]]
async function seed(p,t,lines=a){
  await p.addInitScript(data=>{
    if(localStorage.getItem('cart')===null&&!sessionStorage.seeded){
      sessionStorage.seeded='true'
      localStorage.cart=JSON.stringify(data.map(([id,qty])=>({id:String(id),qty})))
    }
  },cartLines(t,lines))
  await t.open('/cart')
}
const plus=p=>p.locator('button[aria-label^="Increase quantity for"]').first()
const minus=p=>p.locator('button[aria-label^="Decrease quantity for"]').first()
const remove=p=>p.locator('button[aria-label^="Remove "]').first()
async function tab(p,t){
  const other=await p.context().newPage()
  await other.goto(t.origin+'/cart');return other
}
for(let n=1;n<=25;n++)register('QA-06-'+String(n).padStart(3,'0'),async(p,t)=>{
  if(!t.g)await quotes(p)
  if(n===1){
    await product(p,t);t.check((await p.locator('main p.text-3xl').innerText()).includes('40'),'Displayed unit price')
    await add(p,t);return basket(p,t,a)
  }
  if(n===25){
    await seed(p,t,[[101,'invalid']]);await verifyCart(p,t,[])
    await shop(p,t);await card(p,104).locator('button').click();return basket(p,t,[[104,1]])
  }
  const initial=n===7?two:n===8||n===20?both:[11,12].includes(n)?[[104,1]]:a
  await seed(p,t,initial);await verifyCart(p,t,initial)
  const increase=plus(p),decrease=minus(p)
  switch(n){
    case 2: await increase.click();await verifyCart(p,t,two);await t.reload();await verifyCart(p,t,two);return verifyCart(await tab(p,t),t,two)
    case 3: await remove(p).click();await verifyCart(p,t,[]);await t.reload();await verifyCart(p,t,[]);await shop(p,t);return t.check(!await p.locator('.cart-badge').count(),'Badge cleared')
    case 4: await product(p,t);await button(p,'Increase quantity').click();return basket(p,t,two)
    case 5: case 6: {
      const id=n===5?104:102;await product(p,t,id);await add(p,t);return basket(p,t,[[101,1],[id,1]])
    }
    case 7: await decrease.click();return verifyCart(p,t,a)
    case 8: await remove(p).click();return verifyCart(p,t,[[104,1]])
    case 9: await p.locator('header a[href="/"]:visible').first().click();await t.path('/');return basket(p,t,a)
    case 10: await p.getByText('Continue shopping',{exact:true}).first().click();await t.path('/products');return basket(p,t,a)
    case 11: case 12:
      await increase.click();await verifyCart(p,t,[[104,2]])
      if(n===12){t.check(await increase.isDisabled(),'Stock boundary');await increase.evaluate(b=>b.click());await t.reload();await verifyCart(p,t,[[104,2]])}
      return
    case 13: case 14: case 15: case 16:
      t.check(!await rows(p).locator('input,[contenteditable]').count()&&await decrease.isDisabled(),'Stepper prevents invalid input')
      if(n===13)await decrease.evaluate(b=>b.click())
      if(n===14){await increase.focus();await p.keyboard.type('1.5')}
      if(n===15){await increase.focus();await p.keyboard.press('Delete');await p.keyboard.press('Tab')}
      if(n===16){await increase.focus();await p.keyboard.type('0')}
      await t.reload();return verifyCart(p,t,a)
    case 17:
      await increase.evaluate(el=>{
        window.hitLog=[]
        document.addEventListener('click',event=>{
          const rect=el.getBoundingClientRect()
          window.hitLog.push({onPlus:el.contains(event.target),y:event.clientY,top:rect.top,bottom:rect.bottom})
        },true)
      })
      await increase.dblclick()
      t.note('Rapid click targets '+JSON.stringify(await p.evaluate(()=>window.hitLog)))
      t.check(Number(await rows(p).locator('output').innerText())===3,'Two rapid clicks increase one to three')
      await verifyCart(p,t,[[101,3]])
      await decrease.dblclick()
      await verifyCart(p,t,a)
      if(t.g)return // Failure injection stays in the isolated case.
      await p.route(t.origin+'/api/Orders/price',r=>r.abort(),{times:1})
      await increase.click()
      await t.visible(button(p,'Try again'),'Retry after failed repricing')
      t.check(!await p.locator('main a[href="/checkout"]').count(),'Unconfirmed quote cannot proceed')
      await button(p,'Try again').click()
      return verifyCart(p,t,two)
    case 18: case 19:{
      const q=await tab(p,t);await verifyCart(q,t,a)
      await (n===18?plus(q):remove(q)).click();return verifyCart(p,t,n===18?two:[])
    }
    case 20:
      await increase.click()
      return verifyCart(p,t,[[101,2],[104,1]])
    case 21: {
      const {fixture,hydrated,login}=require('./accounts.cjs'),state=await fixture(p)
      await p.route(/\/api\/(Products|Orders\/price|storefront\/categories)$/,r=>r.fallback())
      await t.open('/login');await hydrated(p,'#login-email');await login(p,state);await t.path('/products')
      await t.visible(button(p,'Account: Hi, Fieldbook'),'Signed in');await p.unroute('**/api/**')
      return basket(p,t,a)
    }
    case 22:
      await p.route(t.origin+'/api/Orders/price',r=>r.fulfill({json:{items:[{productId:101,quantity:1,unitPrice:47,lineTotal:47}],subtotal:47,total:47}}))
      await t.reload();await verifyCart(p,t,a,47);return t.visible(p.getByText(/Price changed from/),'Price change called out')
    case 23:
      await p.route(t.origin+'/api/Products',r=>r.fulfill({json:published.slice(1)}));await t.reload()
      await t.visible(p.getByText('Unavailable',{exact:true}),'Unavailable line identified')
      return t.check(!await p.locator('main a[href="/checkout"]').count(),'Checkout blocked')
    case 24: await increase.click();await verifyCart(p,t,two);await p.getByText('Continue shopping',{exact:true}).first().click();await t.path('/products');await p.goBack();return verifyCart(p,t,two)
  }
},n===17?[1440,390,360]:undefined)
register('QA-23-008',async(p,t)=>{
  if(!t.g)await quotes(p)
  await seed(p,t);await verifyCart(p,t,a)
  for(const el of [plus(p),p.locator('[aria-labelledby=cart-summary] dd').first()]){
    const b=await el.boundingBox();t.check(b.y>=0&&b.y+b.height<=900,'Totals and controls in view')
  }
})
register('QA-23-019',async(p,t)=>{
  if(!t.g)await quotes(p)
  await seed(p,t);await verifyCart(p,t,a)
  await plus(p).focus();await p.keyboard.press('Enter');await verifyCart(p,t,two)
  await p.keyboard.press('Shift+Tab')
  t.check(await minus(p).evaluate(e=>e===document.activeElement&&e.matches(':focus-visible')&&(getComputedStyle(e).outlineStyle!=='none'||getComputedStyle(e).boxShadow!=='none')),'Distinct, visible keyboard focus')
  await p.keyboard.press('Space');await verifyCart(p,t,a)
})
gap(32,[8],'Selected quantity is added in a single action',async(p,t)=>{
  await quotes(p);await product(p,t);await button(p,'Increase quantity').click();await add(p,t);await visual(p,t);await basket(p,t,two)
},screens)
gap(33,[9],'Basket line returns to its precise pack without resetting other quantities',async(p,t)=>{
  await quotes(p);await seed(p,t,both);await verifyCart(p,t,both);await visual(p,t)
  await rows(p).nth(1).locator('a').first().click();await detail(p,t,104);await p.goBack();await verifyCart(p,t,both)
},screens)
for(const [i,title,pages] of [
  ['Home category to product to basket',[1,3,6,8,9]],
  ['Home to Shop search to product to basket',[1,5,6,8,9]],
  ['Shared product to basket to continue shopping',[6,8,9,4]],
  ['Filter, inspect pack, Back and Forward preserve category and destination',[4,5,6]],
  ['Reload product after adding retains its cart quantity',[6,8,9]],
  ['Guest adds in Shop then signs in without losing basket',[4,8,9,10]]
].map(([title,pages],i)=>[i,title,pages]))gap(34+i,pages,title,async(p,t)=>{
  if(!t.g)await quotes(p)
  if(i<2){
    await t.open('/')
    await p.locator(i?'a.hero-cta[href="/products"]':'#categories a[href$="=meadow"]').click()
    await t.visible(cards(p).first(),'Catalogue interactive after home navigation')
    if(i)await search(p,t,'reserve',[104])
    await choose(p,t,104)
  }else if(i===3){
    await shop(p,t);await category(p,t,'Meadow');await choose(p,t,104);await p.goBack()
    await t.path('/products?category=meadow');await expectList(p,t,[101,104]);await p.goForward();return detail(p,t,104)
  }else if(i===5){
    await shop(p,t);await card(p,104).locator('button').click()
    await t.visible(p.locator('.cart-badge:visible').first(),'Guest cart')
    const {fixture,hydrated,login}=require('./accounts.cjs'),state=await fixture(p)
    await t.open('/login');await hydrated(p,'#login-email');await login(p,state);await t.path('/products')
    await t.visible(button(p,'Account: Hi, Fieldbook'),'Authenticated shopper')
    await p.unroute('**/api/**')
    return basket(p,t,[[104,1]])
  }else await product(p,t,104)
  await add(p,t)
  if(i===4){await t.reload();await t.visible(p.getByText('Quantity in cart'),'Saved selection')}
  await basket(p,t,[[104,1]])
  if(i===2){await p.getByText('Continue shopping',{exact:true}).first().click();await t.path('/products');await expectList(p,t,all)}
},[390])
const openPin=async(p,t)=>{
  await require('./accounts.cjs').hydrated(p,'.hero-cta')
  await p.locator('button.hero-cta').click()
  await t.visible(p.getByRole('dialog'),'Delivery checker opens on request')
}
async function checkPin(p,pin){
  await p.locator('#delivery-pin').fill(pin)
  await button(p,'Check availability').click()
}

gap(40,[1,7],'Delivery states, retry, expiry and revalidation without account',async(p,t)=>{
  let attempts=0
  await p.route('**/api/delivery/serviceability?*',r=>{
    attempts++
    if(attempts===1)return r.abort()
    const serviceable=new URL(r.request().url()).searchParams.get('pin')==='122001'
    return r.fulfill({json:serviceable?{serviceable,minimumOrder:50,deliveryCharge:20,freeDeliveryThreshold:120}:{serviceable}})
  })
  await t.open('/')
  await openPin(p,t)
  await checkPin(p,'12345')
  await t.visible(p.locator('#pin-error'),'Invalid input')
  t.check(attempts===0,'No request for incomplete PIN')
  await checkPin(p,'122001')
  await t.visible(button(p,'Retry'),'Failure offers retry')
  await button(p,'Retry').click()
  const modal=p.getByRole('dialog')
  await t.visible(modal.getByText('Delivery available',{exact:true}),'Successful retry')
  t.check(/50[\s\S]*20[\s\S]*120[\s\S]*after your order is accepted/.test(await modal.innerText()),'Confirmed terms and timing')
  await p.keyboard.press('Escape')
  await t.visible(p.locator('.announcement-action').filter({hasText:/Free delivery.*120/}),'Threshold announcement')
  const days=await p.evaluate(()=>(JSON.parse(localStorage['freshmooz:delivery-pin']).expires-Date.now())/86400000)
  t.check(days>29.99&&days<=30,'30-day explicit selection only')
  await t.reload()
  await t.visible(p.locator('.announcement-action').filter({hasText:/Free delivery.*120/}),'Restored terms')
  t.check(attempts>=3,'Revalidated')
  await openPin(p,t);await button(p,'Change PIN code').click();await checkPin(p,'999999')
  await t.visible(modal.getByText(/don't deliver here/),'Unsupported distinct from failure')
  await button(p,'Continue browsing').click()
  await t.visible(p.locator('.announcement-action').filter({hasText:'Check another'}),'Unsupported notice')
  await p.evaluate(()=>localStorage['freshmooz:delivery-pin']=JSON.stringify({pin:'999999',expires:Date.now()-1}))
  await t.reload();await require('./accounts.cjs').hydrated(p,'.live-search input')
  await openPin(p,t)
  t.check(await p.locator('#delivery-pin').inputValue()==='','Expired PIN discarded')
},[390])

gap(41,[4,8,9],'Pack selection, exact SKU, rapid changes, stock ceiling and storage failure',async(p,t)=>{
  await shop(p,t)
  await quotes(p)
  const group=card(p,101)
  await p.getByLabel('In stock only').click()
  await p.waitForURL(url=>url.searchParams.get('stock')==='1')
  await expectList(p,t,[105,101,104,107])
  await p.selectOption('.catalog-toolbar__select','price-low')
  await p.waitForURL(url=>url.searchParams.get('sort')==='price-low')
  await t.reload()
  await expectList(p,t,[105,101,104,107])
  t.check(await p.getByLabel('In stock only').isChecked() && await p.locator('.catalog-toolbar__select').inputValue()==='price-low','Filters survive refresh')
  t.check(await group.locator('option:disabled').count()===1&&!await card(p,104).locator('select').count(),'Only purchasable choices')
  await group.locator('select').selectOption('102')
  const selected=card(p,102)
  t.check((await selected.locator('.catalog-product-card__price').innerText()).includes('75'),'Selected price and destination')
  await p.evaluate(()=>{window.write=Storage.prototype.setItem;Storage.prototype.setItem=()=>{throw Error('fixture')}})
  await selected.getByRole('button',{name:'Add to cart'}).click()
  await t.visible(selected.getByRole('alert'),'Failed save shown')
  await p.evaluate(()=>{Storage.prototype.setItem=window.write})
  await selected.getByRole('button',{name:'Add to cart'}).click()
  const add=selected.getByRole('button',{name:'Increase quantity'})
  await add.dblclick()
  t.check(await add.isDisabled()&&await p.evaluate(()=>localStorage.cart===JSON.stringify([{id:'102',qty:2}])),'Bounded selected pack')
  await t.visible(p.locator('.mobile-shop-action').filter({hasText:/2 items.*Subtotal.*150/}),'Matching mobile quote and quantity')
  t.check((await selected.innerText()).includes('37.5') && (await selected.innerText()).includes('/ 100 g'),'Metric comparison')
  await selected.locator('select').selectOption('101')
  await t.visible(group.getByRole('button',{name:'Add to cart'}),'No leaked quantity')
},[360])

gap(42,[7,9],'Authoritative discounted delivery progress, pending quote and unsupported PIN',async(p,t)=>{
  let resume
  const hold=new Promise(resolve=>{resume=resolve})
  await p.route('**/api/delivery/serviceability?*',r=>r.fulfill({json:{serviceable:r.request().url().includes('122001')}}))
  await p.route('**/api/Orders/price',async r=>{
    const {couponCode,deliveryPin}=r.request().postDataJSON(),ok=deliveryPin==='122001'
    if(couponCode)await hold
    return r.fulfill({json:{items:[{productId:101,quantity:2,unitPrice:40,lineTotal:80}],subtotal:80,total:couponCode?90:80,
      promotion:couponCode?{code:couponCode,applied:true,discount:10}:undefined,
      delivery:{serviceable:ok,canCheckout:ok,minimumOrderShortfall:0,deliveryCharge:couponCode?20:0,freeDeliveryRemaining:couponCode?10:0,freeDeliveryThreshold:80}}})
  })
  await p.addInitScript(()=>localStorage['freshmooz:delivery-pin']=JSON.stringify({pin:'122001',expires:Date.now()+60000}))
  await seed(p,t,[[101,2]])
  const unlocked=p.getByText(/unlocked free delivery/).first()
  await t.visible(unlocked,'Inclusive threshold')
  await p.getByLabel('Coupon code').fill('SAVE10')
  await button(p,'Apply').click()
  await unlocked.waitFor({state:'hidden'})
  t.check(!await p.locator('progress').count(),'No stale progress during slow quote')
  resume()
  await t.visible(p.getByText(/10.*away from free delivery/).first(),'Net after coupon')
  await button(p,'Remove').click();await t.visible(unlocked,'Restored after removal')
  await p.locator('main .delivery-selector').click()
  await button(p,'Change PIN code').click();await checkPin(p,'999999')
  await button(p,'Continue browsing').click()
  await t.visible(p.getByText(/Delivery is unavailable for this PIN/).first(),'Unsupported quote')
  t.check(!await p.locator('progress,main a[href="/checkout"]').count(),'No progress or checkout')
},[390])

gap(43,[1,5],'Live search by keyboard, empty, outside dismissal and complete results',async(p,t)=>{
  await t.open('/')
  const search=p.locator('.live-search input')
  await require('./accounts.cjs').hydrated(p,'.live-search input')
  await search.fill('zznonexistent')
  await t.visible(p.getByText('No matching products.'),'Honest empty state')
  await p.locator('main h1').click()
  t.check(!await p.getByRole('listbox').count(),'Outside dismiss')
  const term=t.g?'paneer':'Alpha'
  await search.fill('xy');await search.fill(term)
  const options=p.locator('.search-panel a:has(img)')
  await t.visible(options.first(),'Relevant products')
  t.check(await options.count()<=5 && (await options.first().innerText()).toLowerCase().includes(term.toLowerCase()),'Latest query wins')
  await search.press('ArrowDown')
  const href=await options.first().getAttribute('href')
  await search.press('Enter');await t.path(href)
  await search.fill(term);await search.press('Enter');await t.path('/products?q='+term)
  await t.visible(cards(p).first(),'Full results')
  t.check(await input(p).inputValue()===term,'Query preserved')
},[1440,390])

gap(44,[1,7],'Responsive hero, public delivery terms, account destinations and sticky controls',async(p,t)=>{
  await t.open('/')
  await t.visible(p.getByRole('heading',{name:'Everyday freshness, delivered with care.'}),'Approved headline')
  t.check(!await p.getByRole('dialog').count()&&await p.locator('.hero-floating-product').count()===3,'Featured picks, no forced prompt')
  t.check(await p.evaluate(()=>document.documentElement.scrollWidth<=innerWidth),'No page overflow')
  await openPin(p,t);await checkPin(p,'122001')
  await t.visible(p.getByText('Delivery available',{exact:true}),'Serviceable fixture PIN')
  await p.keyboard.press('Escape')
  await t.visible(p.locator('.announcement-action').filter({hasText:/122001|Free delivery/}),'Public announcement')
  await button(p,'Account').click()
  const links=await p.locator('nav[aria-label="Account links"] a').evaluateAll(xs=>xs.map(a=>a.getAttribute('href')))
  t.check(links.join()==='/login,/register,/login?returnTo=orders,/contact','Guest destinations')
  await p.keyboard.press('Escape')
  await p.evaluate(()=>scrollTo({top:900,behavior:'instant'}))
  t.check(await p.evaluate(()=>['.shopping-header','.live-search input','.shopping-cart'].every(s=>document.querySelector(s).getBoundingClientRect().top>=0)&&document.querySelector('.shopping-categories').getBoundingClientRect().bottom<=0),'Only shopping row pinned')
},[1440,1280,768,390,360],true)

module.exports={cases,extras,hosted,flows}
