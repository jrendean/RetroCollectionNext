const http=require('node:http'), fs=require('node:fs'),path=require('node:path')
const measure=process.argv.includes('--coverage')
const root=path.resolve(measure?'work/demo-coverage':'work/public-demo')
const config=JSON.parse(fs.readFileSync(root+'/staticwebapp.config.json','utf8'))
// Serve the exact bytes checked below. Request paths never become filesystem paths.
const assets=new Map()
const types={'.html':'text/html; charset=utf-8','.js':'text/javascript','.css':'text/css','.png':'image/png','.jpg':'image/jpeg','.svg':'image/svg+xml','.txt':'text/plain','.json':'application/json'}
const server=http.createServer((req,res)=>{
  const url=new URL(req.url,'http://localhost')
  const asset=assets.get(url.pathname)
  if(!asset||!['GET','HEAD'].includes(req.method)){
    res.writeHead(404)
    res.end()
    return
  }
  res.writeHead(200,{'Content-Type':asset.type,...config.globalHeaders})
  res.end(asset.bytes)
})
const {launch}=require('./browser.cjs'),assert=require('node:assert/strict')
const start=async(fn)=>{
 const browser=await launch()
 await new Promise(res=>server.listen(0,'127.0.0.1',res))
 try{
  const base='http://127.0.0.1:'+server.address().port
  await fn(browser,base)
 }finally{await browser.close();server.close()}
}

const {createCoverageMap}=require('istanbul-lib-coverage')
const map=createCoverageMap({})
const policy=config.globalHeaders['Content-Security-Policy']
assert.match(policy,/connect-src 'none'/)
assert.match(config.globalHeaders['X-Robots-Tag'],/noindex/)
assert.equal(config.globalHeaders['TDM-Reservation'],'1')
assert(config.routes.some(r=>r.route==='/.well-known/tdmrep.json'&&r.rewrite==='/tdmrep.json'))
assert(config.routes.some(r=>r.route==='/favicon.ico'&&r.redirect==='/favicon.svg'))
for(const file of ['favicon.svg','robots.txt','tdmrep.json']){
  assert.deepEqual(fs.readFileSync(path.join(root,file)),fs.readFileSync('web/public/'+file))
}
assert.match(policy,/frame-ancestors 'none'/)
for(const entry of fs.readdirSync(root,{recursive:true,withFileTypes:true})){
  if(entry.isDirectory())continue
  assert(entry.isFile(),'Only regular assets can ship')
  const file=path.join(entry.parentPath,entry.name)
  const name=path.relative(root,file).replaceAll('\\','/')
  assert.match(name,/^(index\.html|staticwebapp\.config\.json|favicon\.svg|robots\.txt|tdmrep\.json|collection-icons\.png|assets\/[\w.-]+\.(js|css)|hardware\/[a-z]+\.jpg)$/)
  if(name==='staticwebapp.config.json')continue
  const bytes=fs.readFileSync(file)
  assets.set(name==='index.html'?'/':'/'+name,{type:types[path.extname(file)],bytes})
  if(name.endsWith('.js')){
    const code=bytes.toString('utf8')
    for(const forbidden of ['/api/','fetch(','login.microsoftonline.com','.blob.core.','127.0.0.1','azurewebsites.net']){
      assert(!code.includes(forbidden),'Private transport in public demo: '+forbidden)
    }
    assert.equal(code.includes('__coverage__'),measure)
  }
}

start(async(browser,base)=>{
 for(const width of measure?[390]:[390,820,1280]){
  const page=await browser.newPage({viewport:{width,height:900},hasTouch:true})
  const errors=[]
  page.setDefaultTimeout(3500)
  page.on('pageerror',e=>errors.push(e.message))
  page.on('response',r=>{if(r.status()>=400)errors.push('Broken asset '+r.status())})
  page.on('request',r=>{
    if(r.url()===base+'/favicon.svg'&&r.method()==='GET')return
    if(/^(data:|blob:)/.test(r.url())&&r.resourceType()==='image')return
    if(!r.url().startsWith(base+'/')||r.method()!=='GET'||!['image','document','stylesheet','script'].includes(r.resourceType()))errors.push(r.resourceType()+' '+r.url().slice(0,65))
  })
  page.on('console',m=>{if(m.type()==='error')errors.push(m.text().slice(0,120))})
  const click=name=>page.getByRole('button',{name,exact:true}).first().click()
  const home=()=>click('RetroCollection home')
  const heading=name=>page.getByRole('heading',{name,exact:true}).waitFor()
  try{
    const landing=await page.goto(base)
    assert.match(landing.headers()['x-robots-tag'],/noindex/)
    assert.equal(await page.locator('link[rel="icon"]').getAttribute('href'),'/favicon.svg')
    assert.match(await page.locator('meta[name=robots]').getAttribute('content'),/nofollow/)
    await page.getByText('© '+new Date().getFullYear()+' RetroCollection',{exact:true}).waitFor()
    assert.equal(await page.getByRole('button',{name:'Sign out'}).count(),0)
    await heading('Explore a sample collection')
    assert(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth))
    assert.equal(await page.locator('.try-catalog h1').evaluate(h=>getComputedStyle(h).color),'rgb(255, 255, 255)')
    assert.doesNotMatch(await page.locator('main').innerText(),/RC-\d+/)
    await require('./catalog-flow.cjs')(page)
    await click('Adjust stock')
    const total=page.locator('.stock-tools p')
    const initial=parseInt(await total.innerText())
    await page.getByLabel('Units',{exact:true}).fill('3')
    await click('Use stock')
    await page.getByText((initial-3)+' on hand',{exact:true}).waitFor()
    if(measure)map.merge(await page.evaluate(()=>globalThis.__coverage__))
    await page.reload()
    await home()
    await click('Adjust stock')
    assert.equal(await total.innerText(),(initial-3)+' on hand')
    await click('Add stock')
    await page.getByText((initial-2)+' on hand',{exact:true}).waitFor()
    await home()
    await click('Inspect a card')
    await click('Edit details')
    await page.getByRole('button',{name:/Research with AI/}).click()
    await page.getByLabel('Photo 1',{exact:true}).check()
    await click('Estimate cost locally')
    await click('Run simulation')
    await click('Use suggestion')
    assert.equal(await page.getByText('Fictional example using sample board markings.',{exact:true}).count(),0)
    await click('Save details')
    await page.getByText('Details saved',{exact:true}).waitFor()
    const physicalName=await page.locator('h1').first().innerText()
    await click('Create shared model')
    await page.getByText('Shared model created',{exact:true}).waitFor()
    await home()
    await click('Navigation menu')
    await click('Shared models')
    await click('Edit model')
    await page.getByLabel('Revision',{exact:true}).fill('Sample library edit')
    await page.getByRole('checkbox',{name:/Update all/}).check()
    await click('Save shared model')
    await page.getByText('Shared model updated.',{exact:true}).waitFor()
    await page.locator('.model-grid h2').filter({hasText:'Sample library edit'}).first().waitFor()
    await click('Delete model')
    assert(await page.getByRole('button',{name:'Confirm deletion'}).evaluate(button=>!button.form.checkValidity()))
    await page.getByRole('checkbox',{name:/Unlink all/}).check()
    await click('Confirm deletion')
    await page.getByText(/Shared model deleted/).waitFor()
    await home()
    await click('Navigation menu')
    await click('Inventory')
    await page.getByText(physicalName,{exact:true}).first().click()
    await page.getByRole('button',{name:'Create shared model',exact:true}).waitFor()
    await click('List for sale')
    await click('Confirm list for sale')
    await click('Remove listing')
    await click('Confirm remove listing')
    await click('History')
    await page.getByRole('textbox',{name:/maintenance note/}).fill('Verified jumpers')
    await click('Log activity')
    await page.getByText(/Verified jumpers/).first().waitFor()
    await home()
    await click('Build a PC')
    await page.getByLabel('System name').fill('Studio machine')
    const board=page.locator('.partrow').filter({hasText:'Crosswind'})
    await board.locator('input').check()
    await click('Create system')
    await heading('Studio machine')
    await click('Remove')
    await page.getByPlaceholder('Shelf, bin or workbench').fill('Bench 9')
    await click('Confirm removal')
    await click('Install part')
    const available=page.locator('select').filter({has:page.locator('option',{hasText:'Crosswind'})})
    await available.selectOption(await available.locator('option').filter({hasText:'Crosswind'}).first().getAttribute('value'))
    await page.getByLabel('Slot or bay').fill('Tray')
    await click('Confirm installation')
    await page.locator('.partlink').filter({hasText:'Crosswind'}).first().waitFor()
    await home()
    await click('Navigation menu')
    await click('Inventory')
    await page.getByLabel('Filter type').selectOption('CPU')
    await click('Grid view')
    await click('List view')
    await click('Clear filters')
    await home()
    if(measure)map.merge(await page.evaluate(()=>globalThis.__coverage__))
    const isolated=await browser.newPage()
    await isolated.goto(base)
    await isolated.getByRole('button',{name:'Adjust stock'}).click()
    assert.equal(await isolated.locator('.stock-tools p').innerText(),initial+' on hand')
    await isolated.close()
    page.once('dialog',dialog=>dialog.accept())
    await click('Reset demo')
    await heading('Explore a sample collection')
    await click('Adjust stock')
    await page.getByText(initial+' on hand',{exact:true}).waitFor()
    assert.deepEqual(errors,[])
    console.log('Static demo passed',width)
  }catch(e){
    console.error(errors,(await page.locator('body').innerText()).slice(-380))
    throw e
  }finally{await page.close()}
 }
 if(measure){
   for(const file of fs.readdirSync('web/demo').filter(f=>f.endsWith('.ts'))){
     const lines=map.fileCoverageFor(file).getLineCoverage()
     console.log(file,Object.keys(lines).filter(k=>!lines[k]).join(','))
   }
   const stats=map.getCoverageSummary().lines
   console.log('Demo lines',stats.pct)
   assert(stats.total>0&&stats.covered*100>=stats.total*80)
 }
}).catch(e=>{console.error(e);process.exitCode=1})
