import {useDraft} from './navigation'
import {useState,useEffect} from 'react'
import {Plus,Minus,History,ArrowLeft,Download,Search,ChevronRight,Boxes} from 'lucide-react'
import {type Item,ancestors,whereabouts,nameOf,endpoint,change,conditions,download,filterCatalog} from './catalog'
import {request} from './media'

type Link={items:Item[];open:(d:Item)=>void}
const options=(values:string[])=>[...new Set(values.filter(Boolean))].sort().map(v=><option key={v}>{v}</option>)
function Summary({item}:{item:Item}){
  return <><strong>{nameOf(item)}</strong><small>{item.id} · {item.itemType} {item.slot&&' · '+item.slot}</small></>
}

import {Choice,choices} from './Choice'
import {systemPart,availablePart,groupsOf,collectionsFor,fitsCollection} from './groups'

export function Build({items,cancel,done,initial}:{initial?:string;items:Item[];cancel:()=>void;done:(d:Item)=>void}){
 const [title,setTitle]=useState('')
 const initialCollection=initial&&fitsCollection('Computer',initial)?initial:'PC'
 const [collection,group]=useState(initialCollection)
 const [location,place]=useState('')
 const [q,search]=useState('')
 const [selected,pick]=useState<Item[]>([])
 const [msg,fail]=useState('')
 const [busy,wait]=useState(false)
 useDraft(!!(title||location||collection!==initialCollection||selected.length),busy)
 const [key]=useState(()=>crypto.randomUUID())
 const available=items.filter(d=>availablePart(collection,d))
 const matches=filterCatalog(available,q,'','','')
 const included=items.filter(d=>ancestors(d,items).some(p=>selected.includes(p)))
 async function submit(){
  wait(true);fail('')
  try{
   const components=Object.fromEntries(selected.map(x=>[x.id,x.version]))
   const r=await request('systems',{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify({key,title,collection,location,components})})
   done(await r.json())
  }catch(e){fail((e as Error).message)}
  finally{wait(false)}
 }
 return <>
   <div className="heading"><h1>Create system</h1><button disabled={busy} onClick={cancel}>Cancel</button></div>
   <div className="layout">
    <section className="box">
      <div className="heading"><h2>Available parts</h2><small>{available.length} loose</small></div>
      <label>Find parts<input type="search" value={q} onChange={e=>search(e.target.value)} placeholder="Search by type, model, ID…"/></label>
      {!matches.length&&<p>{q?'No matching parts.':'No loose hardware parts available for this collection.'}</p>}
      {matches.map(d=><label className="partrow" key={d.id}><input type="checkbox" disabled={busy} checked={selected.includes(d)}
        onChange={()=>pick(selected.includes(d)?selected.filter(x=>x!==d):[...selected,d])}/>
        <span><Summary item={d}/><small>{[d.location,...items.filter(p=>p.parentId===d.id).map(nameOf)].filter(Boolean).join(' · ')}</small></span></label>)}
    </section>
    <section className="box">
      <h2>New system</h2>
      <label>System name<input maxLength={150} value={title} onChange={e=>setTitle(e.target.value)} placeholder="DOS gaming tower"/></label>
      <Choice label="Collection" value={collection} values={collectionsFor('Computer',groupsOf(items))} maxLength={60} required change={next=>{
        group(next)
        pick(selected.filter(d=>availablePart(next,d)))
      }}/>
      <Choice label="Location" value={location} values={choices(items.map(i=>i.location))} maxLength={100} empty="Optional" change={place}/>
      <div className="block"><h3>Selected parts ({selected.length+included.length})</h3>
      {[...selected,...included].map(d=><p key={d.id}>{nameOf(d)} · {d.id} {d.parentId&&'on '+d.parentId}</p>)}</div>
      <button onClick={submit} className="primary save" disabled={busy||!title.trim()||!collection.trim()||!fitsCollection("Computer",collection)||selected.length===0}>
        <Plus/>{busy?'Building…':'Create system'}</button>
      {msg&&<p role="alert">{msg}</p>}
    </section>
   </div>
 </>
}

type EventEntry={createdUtc:string;description:string;actor?:string}
type Metadata={createdUtc:string;createdBy?:string;modifiedUtc?:string;modifiedBy?:string;
  completed:number;failed:number;simulated:number;lastAppliedUtc?:string}
const localTime=(stamp:string)=>new Date(stamp.endsWith('Z')?stamp:stamp+'Z').toLocaleString()

function Provenance({info}:{info:Metadata}){
 const ai=info.completed>0?`${info.completed} completed`: 'No completed AI lookup recorded'
 return <dl className="provenance" aria-label="Record information">
   <div><dt>Created</dt><dd>{localTime(info.createdUtc)} · {info.createdBy??'Unknown creator'}</dd></div>
   <div><dt>Last modified</dt><dd>{info.modifiedUtc?
     localTime(info.modifiedUtc)+' · '+(info.modifiedBy??'Unknown editor'):
     info.createdBy?'No changes since creation':'Unknown'}</dd></div>
   <div><dt>AI research</dt><dd>{ai}{info.failed>0&&` · ${info.failed} failed`}{info.simulated>0&&` · ${info.simulated} simulated`}</dd></div>
   <div><dt>AI suggestions saved</dt><dd>{info.lastAppliedUtc?localTime(info.lastAppliedUtc):'None recorded'}</dd></div>
 </dl>
}
export function Workshop({item,items,open,changed,readOnly=false}:Link&{item:Item;readOnly?:boolean;changed:(x:Item)=>void}){
 const [part,focus]=useState<Item>()
 const [install,adding]=useState(false)
 const [target,choose]=useState('')
 const [location,setLocation]=useState('')
 const [slot,setSlot]=useState('')
 const [metadata,setMetadata]=useState<Metadata>()
 const [history,show]=useState(readOnly)
 const [events,record]=useState<EventEntry[]>([])
 const [note,setNote]=useState('')
 const [error,fail]=useState('')
 const [busy,wait]=useState(false)
 const parents=ancestors(item,items)
 const inside=(p:Item)=>ancestors(p,items).includes(item)||ancestors(p,items).some(x=>x.id===item.id)
 const compatible=(host:Item,child:Item)=>host.itemType.trim().toLowerCase()!=='computer'||systemPart(host.collection,child)
 const free=items.filter(p=>!p.parentId&&!p.details.listedOn&&p.id!==item.id&&p.details.quantity===1&&
   compatible(item,p)&&!parents.some(x=>x.id===p.id))
 const targets=items.filter(p=>p.id!==item.id&&compatible(p,item)&&!inside(p)&&!p.details.listedOn&&p.details.quantity===1)
 const installed=items.filter(inside)
 const buildOrder=(d:Item):Item[]=>items.filter(x=>x.parentId===d.id).flatMap(y=>[y,...buildOrder(y)])
 function start(row:Item|undefined,attach:boolean){
   focus(row);adding(attach);choose('');setSlot('');setLocation('');fail('')
 }
 async function move(){
   if(!part)return
   wait(true);fail('')
   try{
    const subject=install&&part.id!==item.id?free.find(d=>d.id===target):part
    if(!subject)throw Error('Select an available part.')
    const parent=install?(part.id===item.id?target:item.id):null
    const saved=await change<Item>(subject,'/move',{parent,location,slot})
    start(undefined,false)
    changed(saved)
   }catch(e){fail((e as Error).message)}
   finally{wait(false)}
 }
 async function load(){
    try{
      const [log,info]=await Promise.all([request(endpoint(item)+'/history'),request(endpoint(item)+'/metadata')])
      record(await log.json())
      setMetadata(await info.json())
    }
    catch(e){fail((e as Error).message)}
 }
 useEffect(()=>{if(history)void load()},[history,item.id])
 async function addNote(){
   wait(true);fail('')
   try{await change(item,'/history',{text:note});setNote('');await load()}
   catch(e){fail((e as Error).message)}
   finally{wait(false)}
 }
 const self=part?.id===item.id
 const choices=self?targets:free
 const moving=part&&<section className="actionPanel">
  <h3>{install?(self?'Install this item in another assembly':'Install part'):'Remove '+nameOf(part)+'?'}</h3>
  {install?<>
    <label>{self?'Destination system or board':'Available part'}<select value={target} onChange={e=>choose(e.target.value)}>
       <option value="">Choose an item</option>{choices.map(x=><option key={x.id} value={x.id}>{nameOf(x)} · {x.id} · {whereabouts(x,items)}</option>)}</select></label>
    <label>Slot or bay<input maxLength={64} value={slot} placeholder="Optional, e.g. DIMM 1" onChange={e=>setSlot(e.target.value)}/></label>
    {!choices.length&&<p>No available items. Inventory lots must be tracked individually for installation.</p>}
   </>:<>
    <p>Returns to loose parts. {buildOrder(part).length>0?'These parts stay attached: '+buildOrder(part).map(p=>nameOf(p)+' '+p.id).join(', ')+'.':''}</p>
    <label>Move to · optional<input list="shelves" value={location} maxLength={100} onChange={e=>setLocation(e.target.value)} placeholder="Shelf, bin or workbench"/></label>
    <datalist id="shelves">{options(['Workbench','Shelf A',...items.map(x=>x.location)])}</datalist>
   </>}
   <div className="actions"><button disabled={busy} onClick={()=>start(undefined,false)}>Cancel</button>
   <button disabled={busy||(install&&!target)} className="primary" onClick={move}>{install?'Confirm installation':'Confirm removal'}</button></div>
 </section>
 return <section className="box assembly">
  {!readOnly&&<div className="tabs"><button aria-pressed={!history} onClick={()=>show(false)}>Installed parts ({installed.length})</button>
   <button onClick={()=>{start(undefined,false);show(true)}} aria-pressed={history}><History/>History</button></div>}
  {history?<>{metadata&&<Provenance info={metadata}/>}{readOnly?<h2>History</h2>:<><label>Test, repair or maintenance note<textarea maxLength={1200} value={note} rows={2} onChange={e=>setNote(e.target.value)}/></label>
    <button disabled={busy||!note.trim()} onClick={addNote}>Log activity</button></>}
    {events.map((event,i)=><div className="block" key={i}><small>{localTime(event.createdUtc)}{event.actor&&' · '+event.actor}</small><p>{event.description}</p></div>)}
  </>:<>
   {parents.length>0&&<div className="crumbs">{parents.reverse().map(p=><button className="text" key={p.id} onClick={()=>open(p)}>{nameOf(p)} ›</button>)}</div>}
   <div className="row spacing">
    <button disabled={busy||!!item.details.listedOn||item.details.quantity!==1} onClick={()=>start({...item,id:''},true)}><Plus/>Install part</button>
    {item.parentId?<button disabled={busy||!!item.details.listedOn} onClick={()=>start(item,false)}>Remove from parent</button>:
      <button disabled={busy||!!item.details.listedOn||item.details.quantity!==1} onClick={()=>start(item,true)}>Install in…</button>}
   </div>
   {(!part?.id||self)&&moving}
   {buildOrder(item).map(child=><div key={child.id} className={child.parentId===item.id?'':'nested'}>
    <div className="partrow">
      <button className="partlink" disabled={busy} onClick={()=>open(child)}><span><Summary item={child}/></span></button>
      <button className="removePart" disabled={busy||!!item.details.listedOn} onClick={()=>start(child,false)}><Minus/>Remove</button>
    </div>
    {part?.id===child.id&&moving}
   </div>)}
   {!installed.length&&!part&&<p>No components installed.</p>}
  </>}
  {error&&<p role="alert">{error}</p>}
 </section>
}
