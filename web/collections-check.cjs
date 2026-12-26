// Run only against the isolated AppHost. Never use the personal catalog for fixtures.
const {request}=require('playwright-core')
const {launch,snapshot}=require('./browser.cjs')
const assert=require("node:assert/strict")
const root='https://127.0.0.1:7744'
const code=process.env.CATALOG_TEST_CODE
assert(/^\d{8}$/.test(code||''),'Set CATALOG_TEST_CODE to the isolated capture PIN')
const headers={'X-Retro':'capture'}
const create=async()=>request.newContext({baseURL:root,ignoreHTTPSErrors:true,extraHTTPHeaders:headers})
const token=Date.now().toString()
const sample={name:'front.png',mimeType:'image/png',buffer:Buffer.from('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+aLgAAAABJRU5ErkJggg==','base64')}

async function check(){
 const browser=await launch()
 try{
   for(const width of [1320,390]){
     const ctx=await browser.newContext({ignoreHTTPSErrors:true,hasTouch:true,viewport:{width,height:930}})
     const page=await ctx.newPage()
     page.setDefaultTimeout(6000)
     const requests=[]
     const errors=[]
     page.on('pageerror',e=>errors.push(e.message))
     page.on('request',req=>{
       if(req.method()==='POST'&&req.url().endsWith('/api/items'))requests.push(req)
     })
     let rows=[]
     await page.route('**/api/items',r=>r.request().method()==='GET'?r.fulfill({json:rows}):r.continue())
     await page.goto(root)
     await page.locator('[name=code]').fill(code)
     await page.locator('form button').click()
     await page.locator('.category').first().waitFor()
     await page.evaluate(()=>document.fonts.ready)
     await page.screenshot({path:'work/empty-'+width+'.jpg',fullPage:true})
     assert.equal(await page.locator('.category').count(),6)
     assert.equal(await page.locator('.arrow').count(),0)
     const click=n=>page.getByRole('button',{name:n,exact:true}).first().click()
     await click('Add item to Amiga')
     assert.equal(await page.locator('input[list="groups"]').inputValue(),'Amiga')
     await page.getByRole('combobox',{name:'Item type',exact:true}).selectOption('CPU')
     await page.getByRole('textbox',{name:'Model',exact:true}).fill('68030')
     await page.getByRole('textbox',{name:'Socket',exact:true}).fill('PGA')
     await page.locator('[multiple]').setInputFiles(sample)
     await page.getByRole('button',{name:/Research with AI/}).click()
     await page.getByText('AI is off.',{exact:false}).waitFor()
     await page.screenshot({path:'work/add-'+width+'.jpg',fullPage:true})
     page.once('dialog',dialog=>dialog.accept())
     await click('Cancel')
     await page.locator('.category').first().waitFor()
     assert.equal(requests.length,0)
     rows=Array.from({length:9},(_,id)=>({id:'RC-'+(4200+id),collection:'Amiga',parentId:null,photos:[],details:{title:'Unit '+id,quantity:1,condition:'Working',specs:{}},itemType:'CPU'}))
     await snapshot(page)
     await page.reload()
     await page.getByRole('button',{name:'Next Amiga items'}).click()
     await page.waitForFunction(()=>document.querySelector('.rail').scrollLeft>0)
     await page.locator('.item-card').last().click()
     await page.getByRole('heading',{name:'Unit 8'}).waitFor()
     assert.deepEqual(errors,[])
     console.log('Empty, cancel, search navigation and overflowing carousel passed at '+width)
     await snapshot(page)
     await ctx.close()
   }
 }finally{await browser.close()}
}
check().catch(e=>{console.error(e);process.exitCode=1})
