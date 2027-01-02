import {difference,newReference} from './suggestions'
import {useEffect,useState} from 'react'
import {Sparkles,ExternalLink,Check} from 'lucide-react'
import {retiredSpec,type Item,endpoint,nameOf,change} from './catalog'
import {request,thumbnail} from './media'
import {useRef} from 'react'

type Feature={searchModel?:string;provider:string;enabled:boolean;model:string;search:boolean;count:number;daily:number}
type Suggestion={field:string;value:string;evidence:string;confidence:string}
type Report={ticket?:string;suggestions:Suggestion[];sources:string[];inputTokens:number;outputTokens:number;searchRequests?:number}
type Estimate={ticket:string;estimate:number;model?:string}
type Props={item:Item;sources:string;fields:Record<string,string>;requestId:string;apply:(key:string,value:string,ticket?:string)=>void}
const toggle=(values:string[],key:string)=>values.includes(key)?values.filter(p=>p!==key):[...values,key]
const fieldLabel=(s:string)=>s.replace(/^spec:/,'').replace(/([A-Z])/g,' $1')

// Canvas draws pixels only. Never send an original's EXIF, location, or embedded thumbnails.
async function reduce(url:string){
  const img=new Image()
  img.src=url
  try {await img.decode()} catch {throw Error('This browser cannot read that image. Select a JPEG instead.')}
  const canvas=document.createElement('canvas')
  const scale=Math.min(1,768/Math.max(img.naturalWidth,img.naturalHeight))
  canvas.width=Math.max(1,Math.round(img.naturalWidth*scale))
  canvas.height=Math.max(1,Math.round(img.naturalHeight*scale))
  canvas.getContext('2d')!.drawImage(img,0,0,canvas.width,canvas.height)
  return canvas.toDataURL('image/jpeg',0.87)
}

export function Review({item,sources,fields,requestId,apply}:Props){
  const [config,configure]=useState<Feature>()
  const recipient=config?.provider??"OpenAI"
  const simulated=recipient==="Simulation"
  const [expanded,expand]=useState(false)
  const inflight=useRef(false)
  async function post<T>(path:string,body:unknown):Promise<T>{
    if(item.id)return change<T>(item,'/research/'+path,body)
    const response=await request('research/'+path,{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify(body)})
    return response.json()
  }
  const [selected,select]=useState<string[]>([])
  const [photos,choose]=useState<string[]>([])
  const [search,web]=useState(false)
  const [quote,estimate]=useState<Estimate>()
  const [results,review]=useState<Report>()
  const [busy,wait]=useState(false)
  const [error,fail]=useState('')
  const proposals=(results?.suggestions??[]).flatMap(s=>{
    if(s.field.startsWith('spec:')&&retiredSpec(fields.itemType,s.field.slice(5)))return []
    const proposal=difference(fields,s.field,s.value)
    return proposal?[{...s,...proposal}]:[]
  })
  function refreshAllowance(){
    request('research').then(r=>r.json()).then(configure).catch(()=>fail('Research unavailable. Check your Azure sign-in and connection.'))
  }
  useEffect(refreshAllowance,[])
  const payload=JSON.stringify(Object.fromEntries(Object.entries(fields).filter(([k,v])=>v&&selected.includes(k))))
  useEffect(()=>estimate(undefined),[payload,photos,search])
  async function run(){
    if(inflight.current)return
    inflight.current=true
    wait(true);fail('')
    try{
      if(!quote){
        const images=await Promise.all(photos.map(reduce))
        estimate(await post<Estimate>('quote',{fields:JSON.parse(payload),images,search,requestId:item.id?undefined:requestId}))
      }else{
        estimate(undefined)
        try{
          const result=await post<Report>('check',{ticket:quote.ticket})
          review({...result,ticket:quote.ticket})
        }finally{refreshAllowance()}
      }
    }catch(e){fail(e instanceof Error?e.message:'Research failed.')}
    finally{inflight.current=false;wait(false)}
  }
  return <section className="review">
    <button type="button" className="ai-toggle" disabled={busy} aria-expanded={expanded} onClick={()=>{
        if(!expanded&&(!config||config.count>=config.daily)){fail('');refreshAllowance()}
        expand(!expanded)
      }}>
      <Sparkles/> Research with AI <span>{!config?'…':!config.enabled?'Off':expanded?'Close':'Review inputs'}</span>
    </button>
    {expanded&&<>
    {!config?(error?null:<p>Checking settings…</p>):!config.enabled?
      <p>AI is off. Saving is free of AI charges. No photos or details are sent to an AI provider.</p>:
      <>
        {simulated&&<p>Local simulation. Suggestions are examples. No external calls or charges.</p>}
        <p>{search&&config.searchModel?config.searchModel:config.model} · {config.count} of {config.daily} daily lookups used. Resets at midnight UTC. Only send public markings. Exclude private labels and serial numbers.</p>
        <fieldset disabled={busy}>
          <legend>Choose what to share with {recipient}</legend>
          {Object.entries(fields).filter(([,v])=>v.trim()).map(([k,v])=>
            <label className="tick" key={k}><input type="checkbox" checked={selected.includes(k)}
              onChange={()=>select(toggle(selected,k))}/>{fieldLabel(k)} · {v}</label>)}
          <div className="checkphotos">{item.photos.map((p,i)=>
            <label key={p}><img src={thumbnail(p)} alt="" loading="lazy"/><input type="checkbox" checked={photos.includes(p)}
              disabled={!photos.includes(p)&&photos.length>=2} onChange={()=>choose(toggle(photos,p))}/> Photo {i+1}</label>)}</div>
          <small>Up to two reduced JPEGs. Text visible in a photo is shared too.</small>
          {config.search&&<label className="tick"><input type="checkbox" checked={search}
            onChange={()=>web(!search)}/>{simulated?'Simulate web search':'Search the web for specs, datasheets, manuals and drivers (paid).'}
            {recipient==='Azure OpenAI'&&<small>Public search terms go to Microsoft Web IQ and may leave Azure’s data boundary.</small>}</label>}
        </fieldset>
        {quote&&<p role="status">{quote.model&&quote.model+' · '}{simulated?'Simulated':'Estimated'} USD ${quote.estimate.toFixed(5)} for {photos.length} photos, {selected.length} fields and {search?'a web search':'no web search'}. The estimate includes up to 1,500 output tokens. An approved attempt counts even if it fails. {search?'Assumes three billable searches per tool call. Actual usage varies.':'Actual usage varies.'} Approval expires after three minutes.</p>}
        <button type="button" disabled={busy||(!photos.length&&!selected.length)||config.count>=config.daily} onClick={run}>
          {busy?'Working…':quote?(simulated?'Run simulation':'Approve and send to '+recipient):'Estimate cost locally'}</button>
      </>}
    {error&&<p role="alert">{error}</p>}
    {results&&<>
      <h3>Review suggestions</h3>{proposals.length>0&&<p>Verify the markings and sources. Apply individual changes, then save.</p>}
      {proposals.map(s=><div className="proposal" key={s.field}>
        <small>{fieldLabel(s.field)} · {s.confidence} confidence</small>
        <p>{s.current||'Unknown'} → <b>{s.value}</b></p><small>{s.evidence}</small>
        <button type="button" onClick={()=>apply(s.field,s.value,results.ticket)}>
          <Check/>Use suggestion</button></div>)}
      {!proposals.length&&<p>{results.suggestions.length?'All suggested values match this item.':'No extra details suggested.'}</p>}
      {results.sources.map(url=><div key={url}><a href={url} target="_blank" rel="noreferrer">{new URL(url).hostname} <ExternalLink/></a>
        {newReference(sources,url)&&<button type="button" onClick={()=>apply('sources',url,results.ticket)}>Add reference</button>}</div>)}
      <small>{results.inputTokens} input tokens · {results.outputTokens} output tokens{!!results.searchRequests&&<> · {results.searchRequests} web requests</>}</small>
    </>}
    </>}
  </section>
}
