import {difference} from './suggestions'
import {useState} from 'react'
import {request} from './media'
import {downloadBoard,preview} from './transport'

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
 const changes=Object.entries(result?.fields??{}).flatMap(([field,value])=>difference(specs,field,value)??[])
 const picked=changes.filter(x=>selected.includes(x.field))
 const unsupported=!preview&&!url&&sources.split('\n').some(v=>/^\s*https?:\/\/(?:www\.)?theretroweb\.com\/motherboards(?:[/?#]|$)/i.test(v))
 async function lookup(device=false){
   remember(url)
   report('')
   show(undefined)
   busy(true)
   try{
     const slug=preview?'sample-board':page.exec(url)?.[1].toLowerCase()
     if(!slug)throw Error('Choose a board reference.')
     const html=device?await downloadBoard(slug):undefined
     const response=await request('boards/lookup',{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify({slug,html})})
     show(await response.json())
     check([])
   }catch(e){
     const info=e as Error
     report(info.name==='AbortError'?'Board lookup was interrupted. Try again.':
       info instanceof TypeError?'Board lookup · Could not reach the catalog. Check your connection.':info.message)
   }
   finally{busy(false)}
 }
 return <section className="board-lookup">
   <h3>The Retro Web</h3>
   <p>{preview?'Preview a sample board lookup.':url?'Check the board revision before applying specifications.':'Paste a motherboard page from theretroweb.com into References below to look up its specifications.'}</p>
   {!preview&&links.length>1&&<label>Board reference<select value={url} disabled={working} onChange={e=>{choose(e.target.value);show(undefined)}}>
     {links.map(v=><option key={v}>{v}</option>)}</select></label>}
   {unsupported&&<p role="alert">Board link format · Paste the full HTTPS address from the motherboard page, one per line. Use a /motherboards/s/ link. No request has been made.</p>}
   {error&&(preview||url===requested)&&<p role="alert">{error}</p>}
   {result&&(preview||url===requested)?<>
     <p>{preview?'Sample specifications':<>Adapted from <a href={result.source} target="_blank" rel="noreferrer">The Retro Web contributors</a> · <a href="https://creativecommons.org/licenses/by-sa/4.0/" target="_blank" rel="noreferrer">CC BY-SA 4.0</a></>}</p>
     {!changes.length&&<p role="status">The returned specifications already match this item.</p>}
     {changes.map(({field,value,current})=><label key={field}>
       <input type="checkbox" checked={selected.includes(field)} onChange={e=>check(e.target.checked?[...selected,field]:selected.filter(f=>f!==field))}/>
       {field} · {value}{current&&<small>{'\n'}Currently {current}</small>}
     </label>)}
     <div className="inline">
      {changes.length>0&&<button type="button" disabled={!picked.length} onClick={()=>{
        apply(Object.fromEntries(picked.map(x=>[x.field,x.value])))
        show(undefined)
      }}>Apply selected</button>}
      <button type="button" onClick={()=>show(undefined)}>Dismiss</button>
     </div>
   </>:<>
    <div className="inline">
     <button type="button" disabled={working||!preview&&!url} onClick={()=>void lookup()}>
       {working?'Looking up… This can take up to 45 seconds.':'Look up on The Retro Web'}
     </button>
     {!preview&&url&&<button type="button" disabled={working} onClick={()=>void lookup(true)}>Try from this browser</button>}
    </div>
    {!preview&&url&&<p>If the catalog can’t download the page, your browser can request it without cookies and send the public HTML to your catalog for preview.</p>}
   </>}
 </section>
}
