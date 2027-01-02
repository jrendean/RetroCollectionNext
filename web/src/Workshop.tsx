import {useDraft,emptyFilters} from './navigation'
import {InventoryFilters,Thumbnail,matchesSpecs,matchesPhoto,useInventoryLayout} from './Collections'
import {useState,useEffect} from 'react'
import {Plus,Minus,History,ArrowLeft,Download,Search,ChevronRight,Boxes} from 'lucide-react'
import {type Item,ancestors,whereabouts,nameOf,endpoint,change,download,filterCatalog} from './catalog'
import {request} from './media'

type Link={items:Item[];open:(d:Item)=>void}
const options=(values:string[])=>[...new Set(values.filter(Boolean))].sort().map(v=><option key={v}>{v}</option>)
function Summary({item}:{item:Item}){
  return <><strong>{nameOf(item)}</strong><small>{item.itemType}{item.details.serial&&' · '+item.details.serial} {item.slot&&' · '+item.slot}</small></>
}

import {Choice,choices,useOptions} from './Choice'
import {collections,systemPart,availablePart,groupsOf,collectionsFor,fitsCollection} from './groups'

const board=(d:Item)=>d.itemType.trim().toLowerCase()==='motherboard'
function assemblyParts(items:Item[]){
 const attached=new Map<string,Item[]>()
 for(const d of items){
   if(!d.parentId)continue
   for(const owner of ancestors(d,items)){
     const list=attached.get(owner.id)
     if(list)list.push(d)
     else attached.set(owner.id,[d])
   }
 }
 return attached
}

const boardRule='One motherboard per system. Remove the selected board to choose another.'

function PartChoice({item,checked,locked,busy,grid,installed,toggle}:{
 item:Item;checked:boolean;locked:boolean;busy:boolean;grid:boolean;installed:Item[];toggle:()=>void
}){
 const specs=Object.values(item.details.specs).filter(Boolean).slice(0,2).join(' · ')
 return <label data-item-id={item.id} className={'partrow build-part'+(grid?' item-card':'')+(checked?' picked':'')+(locked?' locked':'')}>
   <input type="checkbox" disabled={busy||locked} checked={checked} onChange={toggle}/>
   <span className={'item-image color-'+collections.indexOf(item.collection)}><Thumbnail item={item}/></span>
   <span className="part-description">
     <Summary item={item}/>
     {specs&&<small>{specs}</small>}
     {item.location&&<small>{item.location}</small>}
     {installed.length>0&&<small>Includes {installed.map(nameOf).join(' · ')}</small>}
     {locked&&<small>Motherboard limit reached</small>}
   </span>
 </label>
}

export function Build({items,cancel,done,initial}:{initial?:string;items:Item[];cancel:()=>void;done:(d:Item)=>void}){
 const [title,setTitle]=useState('')
 const optionsFor=useOptions()
 const initialCollection=initial&&fitsCollection('Computer',initial)?initial:'PC'
 const [collection,group]=useState(initialCollection)
 const [location,place]=useState('')
 const [q,search]=useState('')
 const [filters,setFilters]=useState(emptyFilters)
 const {grid,layout}=useInventoryLayout()
 const filtered=!!(q||filters.type||filters.noPhoto)
 function reset(){
   search('')
   setFilters(emptyFilters)
 }
 const [selected,pick]=useState<Item[]>([])
 const [msg,fail]=useState('')
 const [busy,wait]=useState(false)
 useDraft(!!(title||location||collection!==initialCollection||selected.length),busy)
 const [key]=useState(()=>crypto.randomUUID())
 const available=items.filter(d=>availablePart(collection,d))
 const matches=filterCatalog(available,q,'',filters.type,'').filter(d=>matchesPhoto(d,filters.noPhoto)&&matchesSpecs(d,filters.specs))
 const attached=assemblyParts(items)
 const parts=selected.flatMap(d=>[d,...(attached.get(d.id)??[])])
 const boards=parts.filter(board).length
 const sounds=parts.filter(d=>d.itemType.trim().toLowerCase()==='sound card').length
 const drives=parts.filter(d=>/^(?:(hard|floppy|optical) )?drive$/i.test(d.itemType.trim())).length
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
   <div className="layout builder">
    <section className="box">
      <div className="heading"><h2>Available parts</h2><small role="status">{matches.length} of {available.length} loose</small></div>
      <label className="part-search">Find parts<input type="search" value={q} onChange={e=>search(e.target.value)} placeholder="Search by type, model, ID…"/></label>
      <InventoryFilters items={available} grid={grid} layout={layout} filters={filters}
        changeFilters={patch=>setFilters(old=>({...old,...patch}))} clear={filtered?reset:undefined}/>
      {!matches.length&&<p>{filtered?'No matching parts.':'No loose hardware parts available for this collection.'}</p>}
      <div className={grid?'inventory-grid':'part-list'}>
       {matches.map(d=>{
         const installed=attached.get(d.id)??[]
         const checked=selected.includes(d)
         const locked=!checked&&boards+Number(board(d))+installed.filter(board).length>1
         return <PartChoice key={d.id} item={d} checked={checked} locked={locked} busy={busy}
           grid={grid} installed={installed} toggle={()=>pick(checked?selected.filter(x=>x!==d):[...selected,d])}/>
       })}
      </div>
    </section>
    <section className="box build-summary">
      <h2>New system</h2>
      <label>System name<input maxLength={150} value={title} onChange={e=>setTitle(e.target.value)} placeholder="DOS gaming tower"/></label>
      <Choice label="Collection" value={collection} values={collectionsFor('Computer',groupsOf(items))} maxLength={60} required change={next=>{
        group(next)
        reset()
        pick(selected.filter(d=>availablePart(next,d)))
      }}/>
      <Choice label="Location" value={location} values={optionsFor('location')} maxLength={100} empty="Optional" change={place}/>
      <div className="block">
        <h3 aria-live="polite">Selected parts ({parts.length})</h3>
        <p className="board-rule">{boards?boardRule:'Choose up to one motherboard.'}</p>
        {sounds>1&&<p className="notice" role="status">{sounds} sound cards selected. Check available slots and IRQ settings. You can keep all of them.</p>}
        {drives>0&&<p>{drives} {drives===1?'drive':'drives'} · Check bays, power and controller connections.</p>}
        <div className="build-items">
          {parts.map(d=><div key={d.id} className={d.parentId?'attached':''}>
            <span><Summary item={d}/></span>
            {!d.parentId&&<button className="link" disabled={busy} aria-label={'Remove '+nameOf(d)+' from build'}
              onClick={()=>pick(selected.filter(x=>x!==d))}>Remove</button>}
          </div>)}
        </div>
      </div>
      <button onClick={submit} className="primary save" disabled={busy||!title.trim()||!collection.trim()||!fitsCollection("Computer",collection)||selected.length===0||boards>1}>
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

function Provenance({info,id}:{info:Metadata;id:string}){
 const ai=info.completed>0?`${info.completed} completed`: 'No completed AI lookup recorded'
 return <dl className="provenance" aria-label="Record information">
   <div><dt>Catalog ID</dt><dd>{id}</dd></div>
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
 const optionsFor=useOptions()
 const [install,adding]=useState(false)
 const [target,choose]=useState('')
 const [group,setGroup]=useState(item.collection)
 const [kind,setKind]=useState('')
 const [query,setQuery]=useState('')
 const [location,setLocation]=useState('')
 const [slot,setSlot]=useState('')
 const [metadata,setMetadata]=useState<Metadata>()
 const [history,show]=useState(readOnly)
 const [events,record]=useState<EventEntry[]>([])
 const [note,setNote]=useState('')
 const [activity,category]=useState('Maintenance')
 const [error,fail]=useState('')
 const [busy,wait]=useState(false)
 const parents=ancestors(item,items)
 const inside=(p:Item)=>ancestors(p,items).includes(item)||ancestors(p,items).some(x=>x.id===item.id)
 const attached=assemblyParts(items)
 const boards=(d:Item)=>Number(board(d))+(attached.get(d.id)??[]).filter(board).length
 function compatible(host:Item,child:Item){
   const system=[host,...ancestors(host,items)].find(p=>p.itemType.trim().toLowerCase()==='computer')
   if(!system)return true
   if(host===system&&!systemPart(host.collection,child))return false
   return boards(system)+boards(child)<=1
 }
 const free=items.filter(p=>!p.parentId&&!p.details.listedOn&&p.id!==item.id&&p.details.quantity===1&&
   compatible(item,p)&&!parents.some(x=>x.id===p.id))
 const targets=items.filter(p=>p.id!==item.id&&compatible(p,item)&&!inside(p)&&!p.details.listedOn&&p.details.quantity===1)
 const installed=items.filter(inside)
 const buildOrder=(d:Item):Item[]=>items.filter(x=>x.parentId===d.id).flatMap(y=>[y,...buildOrder(y)])
 function start(row:Item|undefined,attach:boolean){
   setGroup(item.collection);setKind('');setQuery('')
   focus(row);adding(attach);choose('');setSlot('');setLocation('');fail('')
 }
 async function move(){
   if(!part)return
   wait(true);fail('')
   try{
    const subject=install&&!self?selected:part
    if(!subject||(install&&!selected))throw Error('Choose an available item.')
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
   try{await change(item,'/history',{text:activity+': '+note.trim()});setNote('');await load()}
   catch(e){fail((e as Error).message)}
   finally{wait(false)}
 }
 const self=part?.id===item.id
 const choices=self?targets:free
 const scoped=group?choices.filter(x=>x.collection===group):choices
 const matches=install?filterCatalog(scoped,query,'',kind,''):[]
 const selected=matches.find(x=>x.id===target)
 const moving=part&&<section className="actionPanel">
  <h3>{install?(self?'Install this item in another assembly':'Install part'):'Remove '+nameOf(part)+'?'}</h3>
  {install?<>
    <div className="fields">
     <label>Collection<select value={group} onChange={e=>{setGroup(e.target.value);setKind('');choose('')}}>
       <option value="">All collections</option>{options([item.collection,...choices.map(x=>x.collection)])}
     </select></label>
     <label>Item type<select value={kind} onChange={e=>{setKind(e.target.value);choose('')}}>
       <option value="">All types</option>{options(scoped.map(x=>x.itemType))}
     </select></label>
    </div>
    <label>{self?'Search destinations':'Search parts'}<input type="search" placeholder="Model, serial, ID or specification…"
      value={query} onChange={e=>{setQuery(e.target.value);choose('')}}/></label>
    <label>{self?'Destination system or board':'Available part'}<select value={target} onChange={e=>choose(e.target.value)}>
       <option value="">Choose an item</option>{matches.map(x=><option key={x.id} value={x.id}>{[nameOf(x),x.id,x.details.serial,whereabouts(x,items)].filter(Boolean).join(' · ')}</option>)}</select></label>
    {choices.length>0&&<small role="status">{matches.length?matches.length+' of '+choices.length+' available':'No matches. Try another collection, type or search.'}</small>}
    <label>Slot or bay<input maxLength={64} value={slot} placeholder="Optional, e.g. DIMM 1" onChange={e=>setSlot(e.target.value)}/></label>
    {!choices.length&&<p>No available items. Inventory lots must be tracked individually for installation.</p>}
   </>:<>
    <p>Returns to loose parts. {buildOrder(part).length>0?'These parts stay attached: '+buildOrder(part).map(nameOf).join(', ')+'.':''}</p>
    <label>Move to · optional<input list="shelves" value={location} maxLength={100} onChange={e=>setLocation(e.target.value)} placeholder="Shelf, bin or workbench"/></label>
    <datalist id="shelves">{options(optionsFor('location'))}</datalist>
   </>}
   <div className="actions"><button disabled={busy} onClick={()=>start(undefined,false)}>Cancel</button>
   <button disabled={busy||(install&&!selected)} className="primary" onClick={move}>{install?'Confirm installation':'Confirm removal'}</button></div>
 </section>
 return <section className="box assembly">
  {!readOnly&&<div className="tabs"><button aria-pressed={!history} onClick={()=>show(false)}>Installed parts ({installed.length})</button>
   <button onClick={()=>{start(undefined,false);show(true)}} aria-pressed={history}><History/>History</button></div>}
  {history?<>{metadata&&<Provenance info={metadata} id={item.id}/>}{readOnly?<h2>History</h2>:<><label>Activity type<select value={activity} onChange={e=>category(e.target.value)}>
      {['Maintenance','Test','Repair'].map(kind=><option key={kind}>{kind}</option>)}
    </select></label>
    <label>Test, repair or maintenance note<textarea maxLength={1180} value={note} rows={2} onChange={e=>setNote(e.target.value)}/></label>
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
