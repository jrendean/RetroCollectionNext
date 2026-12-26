const {chromium}=require('playwright-core')
const fs=require('node:fs')
const {randomUUID}=require('node:crypto')

async function launch(){
  return chromium.launch({channel:process.env.CI?'chromium':'msedge',headless:true})
}

async function snapshot(page){
  if(process.env.CATALOG_COVERAGE!=='true')return
  const data=await page.evaluate(()=>window.__coverage__)
  if(!data)throw Error('Expected instrumented browser build')
  fs.writeFileSync('work/coverage/'+randomUUID()+'.json',JSON.stringify(data))
}
module.exports={launch,snapshot}
