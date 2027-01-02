import {PhotoFilter,matchesPhoto} from './Collections'
import type {BrowseProps} from './navigation'
import {useRef,useState} from 'react'
import {BookOpen,RotateCcw,Trash2,ChevronRight,Plus,Link2} from 'lucide-react'
import {isComponent,active,ancestors,change,modelName,nameOf, type Item,type SharedModel} from './catalog'

type Browse={items:Item[];open:(d:Item)=>void}

const states=['Loaned','Sold','Retired','Trash']
const status=(i:Item)=>i.trashedUtc?'Trash':i.ownership||'Owned'
const date=(stamp:string)=>new Date(stamp.endsWith('Z')?stamp:stamp+'Z').toLocaleDateString()
function Copy({row,open}:{row:Item;open:(d:Item)=>void}){
 return <button className="copy-link" data-item-id={row.id} onClick={()=>open(row)}>
   <span><strong>{nameOf(row)}</strong><small>{[row.details.serial,row.slot,row.location,status(row)].filter(Boolean).join(' · ')}</small></span>
   <ChevronRight/>
 </button>
}

export function Records({items,open,models,library,add,manage,filters,changeFilters}:Browse&BrowseProps&{
  models:SharedModel[];library:boolean;add:(m:SharedModel)=>void;manage:(m:SharedModel,remove:boolean)=>void
}){
 const {keyword:term,ownership:filter}=filters
 const type=(keyword:string)=>changeFilters({keyword})
 const select=(ownership:string)=>changeFilters({ownership})
 const matches=(word:string)=>word.toLowerCase().includes(term.toLowerCase().trim())
 const archived=items.filter(x=>!active(x))
 const entries=archived.filter(x=>matchesPhoto(x,filters.noPhoto)&&(filter==='All'||filter===status(x))&&
   matches([x.id,nameOf(x),x.details.serial,x.details.manufacturer,x.details.model,x.location].join(' ')))
 const groups=models.map(m=>({m,rows:items.filter(x=>x.modelId===m.id)}))
   .filter(({m,rows})=>matches([m.itemType,modelName(m),m.details.description,...Object.values(m.details.specs),
     ...rows.flatMap(i=>[i.id,i.details.serial])].join(' ')))
 return <>
  <div className="page-title"><h1>{library?'Shared models':'Archive & trash'}</h1></div>
  <div className="record-search">
   <label>Search {library?'models':'archived items'}<input type="search" value={term} onChange={e=>type(e.target.value)}/></label>
   {!library&&<PhotoFilter filters={filters} changeFilters={changeFilters}/>}
   {!library&&<label>Show<select aria-label="Show" value={filter} onChange={e=>select(e.target.value)}>
    {['All',...states].map(s=><option key={s} value={s}>{s} ({s==='All'?archived.length:archived.filter(d=>status(d)===s).length})</option>)}
   </select></label>}
  </div>
  {library?<>
    {!groups.length&&<section className="box"><h2>{models.length?'No matching models':'Build your model library'}</h2>
     <p>Open a saved item with a model name and choose Create shared model. Link another copy from its details form.</p></section>}
    <div className="model-grid">{groups.map(({m,rows})=><section className="box" key={m.id}>
      <small>{m.itemType} · {rows.length} linked</small>
      <h2>{modelName(m)}</h2>
      {m.details.description&&<p>{m.details.description}</p>}
      <div className="library-actions">
        <button className="secondary" onClick={()=>add(m)}><Plus/>Add a copy</button>
        <button className="secondary" onClick={()=>manage(m,false)}>Edit model</button>
        <button className="danger" onClick={()=>manage(m,true)}>Delete model</button>
      </div>
      {rows.map(row=><Copy key={row.id} row={row} open={open}/>)}
    </section>)}</div>
   </>:<section className="box">
    <p>Sold, loaned and retired items keep their photos and history. Trash has no automatic expiry.</p>
    {!entries.length&&<p className="space">No matching records</p>}
    {entries.map(row=><Copy key={row.id} row={row} open={open}/>)}
   </section>}
 </>
}

export function Stock({item,busy,adjust}:{item:Item;busy:boolean;adjust:(quantity:number)=>void}){
 const [amount,setAmount]=useState('1')
 const n=Number(amount)
 const total=item.details.quantity
 const invalid=busy||!Number.isInteger(n)||n<1
 return <section className="box stock-tools" aria-label="Component stock">
  <div><h2>Component stock</h2><p>{total===0?'Out of stock':total+' on hand'}</p></div>
  <div className="row">
   <label>Units<input type="number" inputMode="numeric" min={1} max={1000000}
     value={amount} disabled={busy} onChange={e=>setAmount(e.target.value)}/></label>
   <button disabled={invalid||n>total} onClick={()=>adjust(total-n)}>Use stock</button>
   <button className="primary" disabled={invalid||total+n>1000000} onClick={()=>adjust(total+n)}>Add stock</button>
  </div>
 </section>
}

type Action='List'|'Unlist'|'Sold'|'Loaned'|'Retired'|'Owned'|'Trash'|'Restore'
const verbs={List:'List for sale',Unlist:'Remove listing',Sold:'Mark sold',Loaned:'Loan out',Retired:'Retire',Owned:'Return to inventory',Trash:'Move to trash',Restore:'Restore item'}
export function ItemActions({item,models,items,open,finish,edit,busy,lock}:Browse&{
 item:Item;models:SharedModel[];finish:(d:Item,message:string)=>void;edit:()=>void;busy:boolean;lock:(value:boolean)=>void
}){
 const dialog=useRef<HTMLDialogElement>(null)
 const [action,choose]=useState<Action>('Sold')
 const [problem,fail]=useState('')
 const [note,describe]=useState('')
 const [when,time]=useState('')
 const [confirmed,review]=useState(false)
 const parent=items.find(i=>i.id===item.parentId)
 const parts=items.filter(d=>ancestors(d,items).some(a=>a.id===item.id))
 const shared=models.find(m=>m.id===item.modelId)
 const common=items.filter(d=>d.modelId===item.modelId&&item.id!==d.id)
 const available=active(item)
 const stock=isComponent(item.collection)
 const listed=item.details.listedOn
 const trashed=!!item.trashedUtc
 const selling=action==='Sold'
 const prompt=(next:Action)=>{
    choose(next);describe('');review(false);fail('')
    const now=new Date()
    time(new Date(now.getTime()-now.getTimezoneOffset()*60000).toISOString().slice(0,10))
    dialog.current?.showModal()
 }
 async function save(model=false){
   if(busy)return
   lock(true);fail('')
   try{
     const result=await change<Item>(item,model?'/model':'/state',model?{}:{action,date:when,note,
       parts:Object.fromEntries(parts.map(p=>[p.id,p.version]))})
     dialog.current?.close()
     finish(result,model?'Shared model created':action==='Restore'?'Item restored':action==='Trash'?'Moved to trash':verbs[action]+' · Saved')
   }catch(e){fail((e as Error).message)}
   finally{lock(false)}
 }
 const errors=problem&&<p role="alert">{problem}</p>
 return <section className="box record-tools">
  <div>
   <h2><BookOpen/>Shared model</h2>
   {shared?<><p><strong>{modelName(shared)}</strong> · {shared.copies} linked</p>
    <p>Manufacturer, model, part number, revision, description, specifications and references are shared.</p>
    {available&&<button onClick={edit} disabled={busy}>Manage link &amp; specifications</button>}
    {common.map(row=><Copy key={row.id} row={row} open={open}/>)}
    </>:available?<><p>Share specifications and references across copies. Each keeps its own serial, photos, condition and history.</p>
     {item.details.model?.trim()?<button onClick={()=>void save(true)} disabled={busy}><Link2/>Create shared model</button>:
       <p>Enter a model in Edit details to create a shared record.</p>}
     {models.some(m=>m.itemType===item.itemType)&&<button onClick={edit}>Link existing model</button>}</>:<p>Independent copy</p>}
  </div>
  <div>
   <h2>{stock?'Record management':'Catalog status'}</h2>
   {available&&stock?<p>Stock changes are recorded in History.</p>:listed&&!trashed?<p><b>Listed for sale</b> · {listed}</p>:<p><b>{status(item)}</b> {trashed?'· '+date(item.trashedUtc!)+' · Previously '+item.ownership:item.statusDate?'· '+item.statusDate:''}</p>}
   {parent?<><p>Installed parts follow their assembly. Remove this part first to change its status separately.</p>
     <button onClick={()=>open(parent)}>Open {nameOf(parent)}</button></>:<div className="row">
     {available&&!stock&&<button disabled={busy} onClick={()=>prompt(listed?'Unlist':'List')}>{listed?verbs.Unlist:verbs.List}</button>}
     {available&&!stock&&(['Sold','Loaned','Retired'] as const).map(state=>
       <button key={state} disabled={busy} onClick={()=>prompt(state)}>{verbs[state]}</button>)}
     {!available&&!trashed&&<button disabled={busy} onClick={()=>prompt('Owned')}><RotateCcw/>{verbs.Owned}</button>}
     {trashed?<button className="primary" disabled={busy} onClick={()=>prompt('Restore')}><RotateCcw/>{verbs.Restore}</button>:
       <button className="danger" disabled={busy} onClick={()=>prompt('Trash')}><Trash2/>{verbs.Trash}</button>}
   </div>}
   {!dialog.current?.open&&errors}
   <dialog ref={dialog} className="export-dialog" aria-labelledby="state-title" onCancel={e=>{if(busy)e.preventDefault()}} onClose={()=>fail('')}>
    <h2 id="state-title">{verbs[action]}</h2>
    <p className="space">{nameOf(item)} {item.details.quantity>1&&' · All '+item.details.quantity+' units'}</p>
    {action==='List'&&<p>This private listing keeps the item in inventory. Remove the listing before changing installed parts.</p>}
    {action==='Trash'&&<p>Recover this record, history and photos from Archive &amp; trash at any time.</p>}
    {action==='Restore'&&<p>Return to {item.ownership} with original photos and history.</p>}
    {parts.length>0&&<>
     <h3 className="space">Included parts ({parts.length})</h3>
     {parts.map(d=><p key={d.id}>{nameOf(d)} {d.slot&&' · '+d.slot}</p>)}
     <label className="confirm-model"><input type="checkbox" checked={confirmed}
       onChange={e=>review(e.target.checked)}/>Include every listed part. Detach parts first to keep them separate.</label>
    </>}
    <label className="space">Event date<input type="date" value={when} disabled={busy} onChange={e=>time(e.target.value)}/></label>
    <label className="space">{selling?'Sale details (price, currency, buyer)':action==='List'?'Listing details (price, marketplace, link)':action==='Loaned'?'Borrower and return arrangements':'History note (optional)'}
     <textarea maxLength={900} rows={3} value={note} disabled={busy} onChange={e=>describe(e.target.value)}/></label>
    {errors}
    <div className="row space"><button disabled={busy} onClick={()=>dialog.current?.close()}>Cancel</button>
     <button className={action==='Trash'?'danger':'primary'} disabled={busy||!when||!!parts.length&&!confirmed}
       onClick={()=>void save()}>{busy?'Saving…':'Confirm '+verbs[action].toLowerCase()}</button></div>
   </dialog>
  </div>
 </section>
}
