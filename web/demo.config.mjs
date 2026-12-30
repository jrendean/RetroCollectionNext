import {defineConfig} from 'vite'
import {resolve} from 'node:path'
import {copyFileSync} from 'node:fs'

import {coverage} from './coverage.config.mjs'

const here=import.meta.dirname
export default defineConfig(({mode})=>{
 const measure=mode==='coverage'
 const outDir=resolve(here,measure?'../work/demo-coverage':'../work/public-demo')
 return {
  root:resolve(here,'demo'),
  envDir:false,
  // The owner transport and its auth flow are never inputs to the static artifact.
  resolve:{alias:[{find:/^\.\/transport$/,replacement:resolve(here,'demo/transport.ts')}]},
  build:{modulePreload:false,outDir,emptyOutDir:true,sourcemap:false},
  plugins:[measure&&coverage('demo'),{
    name:'collection-icons',
    closeBundle(){
      for(const file of ['collection-icons.png','favicon.svg','robots.txt','tdmrep.json']){
        copyFileSync(resolve(here,'public',file),resolve(outDir,file))
      }
    }
  }]
 }
})
