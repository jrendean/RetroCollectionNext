const fs=require('node:fs')
const {createCoverageMap}=require('istanbul-lib-coverage')
const root='work/coverage'
const map=createCoverageMap({})
for(const file of fs.readdirSync(root).filter(file=>file.endsWith('.json'))){
  map.merge(JSON.parse(fs.readFileSync(root+'/'+file,'utf8')))
}
const sources=fs.readdirSync('web/src').filter(file=>/\.tsx?$/.test(file))
const summary=map.getCoverageSummary().lines
for(const file of sources){
  if(!map.files().includes(file))throw Error('Missing browser coverage for '+file)
  const lines=map.fileCoverageFor(file).getLineCoverage()
  console.log(file,Object.values(lines).filter(n=>n>0).length+'/'+Object.keys(lines).length)
}
console.log('React lines: '+summary.covered+'/'+summary.total+' ('+summary.pct+'%)')
if(!summary.total||summary.covered*100<80*summary.total)process.exitCode=1
