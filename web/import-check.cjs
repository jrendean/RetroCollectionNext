// The test host passes a generated ZIP through stdin. No local catalog or cloud accounts.
const {launch,snapshot}=require('./browser.cjs')
const assert=require('node:assert/strict')
const root='https://127.0.0.1:7745'

async function run(){
 const chunks=[]
 for await(const part of process.stdin)chunks.push(part)
 const data=Buffer.concat(chunks)
 const browser=await launch()
 try{
   const ctx=await browser.newContext({ignoreHTTPSErrors:true,viewport:{width:390,height:875}})
   const page=await ctx.newPage()
   page.setDefaultTimeout(15000)
   const click=name=>page.getByRole('button',{name,exact:true}).first().click()
   const dialog=page.getByRole('dialog',{name:'Import backup'})
   const select=buffer=>dialog.locator('input[type=file]').setInputFiles({name:'trial.zip',mimeType:'application/zip',buffer})
   await page.goto(root)
   const {sandbox}=await (await ctx.request.get(root+'/api/access')).json()
   assert.match(sandbox,/^restore-/)
   const send=async (name,payload=data)=>ctx.request.post(root+'/api/import',{headers:{
     'Content-Type':'application/zip','X-Retro':'capture','X-Sandbox':name},data:payload})
   assert.equal((await send('another')).status(),403)
   await click('Navigation menu')
   await click('Import backup')
   await select(Buffer.from('not a zip'))
   await click('Restore backup')
   await dialog.getByRole('alert').waitFor()
   assert.equal((await (await ctx.request.get(root+'/api/items')).json()).length,0)
   // Change the second stored photo after its header. The first upload must be undone.
   const damaged=Buffer.from(data)
   const offset=damaged.lastIndexOf(Buffer.from([137,80,78,71,13,10,26,10]))
   assert.ok(offset>0)
   damaged[offset+(process.argv.includes('--legacy')?0:12)]^=1
   assert.equal((await send(sandbox,damaged)).status(),400)
   assert.equal((await (await ctx.request.get(root+'/api/items')).json()).length,0)
   await select(data)
   await click('Restore backup')
   await page.getByText(/Restored 2 items, 2 photos/).waitFor()
   const items=await (await ctx.request.get(root+'/api/items')).json()
   assert.equal(items.length,2)
   const board=items.find(i=>i.photos.length)
   const image=await ctx.request.get(root+board.photos[0])
   assert.equal(image.status(),200)
   assert.equal(image.headers()['content-type'],'image/png')
   assert.deepEqual(await image.body(),Buffer.from('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+aLgAAAABJRU5ErkJggg==','base64'))
   assert.equal((await send(sandbox)).status(),409)
   await click('Navigation menu')
   await click('Import backup')
   await dialog.getByText(/already contains items/).waitFor()
   await click('Close')
   await snapshot(page)
   await ctx.close()
 }finally{await browser.close()}
}
run().catch(error=>{console.error(error);process.exitCode=1})
