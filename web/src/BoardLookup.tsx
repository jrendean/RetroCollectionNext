import {useState} from 'react'
import {request} from './media'
import {preview} from './transport'

type Specs=Record<string,string>
type Result={source:string;fields:Specs}
const page=/^https:\/\/(?:www\.)?theretroweb\.com\/motherboards\/s\/([a-z0-9][a-z0-9_.,-]{0,145})\/?(?:[?#].*)?$/i

export function BoardLookup({sources,specs,apply}:{sources:string;specs:Specs;apply:(values:Specs)=>void}){
 const links=sources.split('\n').map(s=>s.trim().replace(/%2c/ig,',').replace(/%2e/ig,'.')).filter(v=>page.test(v))
 const [source,choose]=useState('')
 const [working,busy]=useState(false)
 const [error,report]=useState('')
 const [result,show]=useState<Result>()
 const [requested,remember]=useState('')
 const [selected,check]=useState<string[]>([])
 const url=links.includes(source)?source:links[0]
 async function lookup(){
   report('')
   busy(true)
   try{
     const slug=preview?'sample-board':page.exec(url)?.[1].toLowerCase()
     if(!slug)throw Error('Choose a board reference.')
     const response=await request('boards/lookup',{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify({slug})})
     remember(url)
     show(await response.json())
     check([])
   }catch(e){report((e as Error).message)}
   finally{busy(false)}
 }
 return <section className="board-lookup">
   <h3>The Retro Web</h3>
   <p>{preview?'Preview a sample board lookup.':url?'Only the public board identifier is sent. Verify your revision and any unusual bus connectors before applying.':'Paste a motherboard page from theretroweb.com into References below to look up its specifications.'}</p>
   {!preview&&links.length>1&&<label>Board reference<select value={url} disabled={working} onChange={e=>{choose(e.target.value);show(undefined)}}>
     {links.map(v=><option key={v}>{v}</option>)}</select></label>}
   {error&&<p role="alert">{error}</p>}
   {result&&(preview||url===requested)?<>
     <p>{preview?'Sample specifications':<>Adapted from <a href={result.source} target="_blank" rel="noreferrer">The Retro Web contributors</a> · <a href="https://creativecommons.org/licenses/by-sa/4.0/" target="_blank" rel="noreferrer">CC BY-SA 4.0</a></>}</p>
     {Object.entries(result.fields).map(([field,value])=><label key={field}>
       <input type="checkbox" checked={selected.includes(field)} onChange={e=>check(e.target.checked?[...selected,field]:selected.filter(f=>f!==field))}/>
       {field} · {value}{specs[field]&&<small>{'\n'}Currently {specs[field]}</small>}
     </label>)}
     <div className="inline">
      <button type="button" disabled={!selected.length} onClick={()=>{
        apply(Object.fromEntries(selected.map(k=>[k,result.fields[k]])))
        show(undefined)
      }}>Apply selected</button>
      <button type="button" onClick={()=>show(undefined)}>Dismiss</button>
     </div>
   </>:<button type="button" disabled={working||!preview&&!url} onClick={lookup}>
     {working?'Looking up… This can take 20 seconds.':'Look up on The Retro Web'}
   </button>}
 </section>
}
