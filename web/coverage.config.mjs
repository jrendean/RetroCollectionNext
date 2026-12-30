import {createInstrumenter} from 'istanbul-lib-instrument'
import {relative, resolve} from 'node:path'
import {defineConfig, transformWithOxc} from 'vite'

// Test build only. Keep the production Vite configuration and publish tree clean.
export function coverage(directory){
  return {
    name:'measure-catalog',
    enforce:'pre',
    async transform(code,id){
      const file=relative(resolve(import.meta.dirname,directory),id).replaceAll('\\','/')
      if(file.startsWith('..') || !/\.tsx?$/.test(file))return
      const {code:js}=await transformWithOxc(code,id,{jsx:{runtime:'automatic'},target:'esnext'})
      const meter=createInstrumenter({esModules:true,compact:false,autoWrap:false,coverageGlobalScope:'globalThis',coverageGlobalScopeFunc:false})
      return meter.instrumentSync(js,file)
    }
  }
}

export default defineConfig({
  build:{outDir:'../work/browser-site',emptyOutDir:true,minify:false},
  plugins:[coverage('src')]
})
