import {useState} from 'react'
import {type Item,nameOf} from './catalog'
import {choices} from './Choice'
import {request} from './media'
import {useDraft} from './navigation'

type Field={kind:'spec'|'manufacturer'|'location';field:string;itemType:string;label:string;limit:number}
const fieldKey=(f:Field)=>JSON.stringify([f.kind,f.itemType,f.field])
type Props={items:Item[];busy:boolean;lock:(value:boolean)=>void;refresh:()=>Promise<void>;back:()=>void}

function fieldsFor(items:Item[]):Field[]{
 const fields=new Map<string,Field>()
 for(const row of items){
   for(const [field,value] of Object.entries(row.details.specs)){
     if(!value.trim()||!row.itemType)continue
     const label=row.itemType+' · '+field
     fields.set(JSON.stringify([row.itemType,field]),{kind:'spec',field,itemType:row.itemType,label,limit:300})
   }
 }
 return [
   {kind:'manufacturer',itemType:'',field:'',label:'Manufacturer',limit:90},
   {kind:'location',itemType:'',field:'',label:'Location',limit:100},
   ...[...fields.values()].sort((a,b)=>a.label.localeCompare(b.label))
 ]
}

export function ManageChoices({items,busy,lock,refresh,back}:Props){
 const fields=fieldsFor(items)
 const [key,choose]=useState('')
 const [value,pick]=useState('')
 const [replacement,edit]=useState('')
 const [confirming,confirm]=useState(false)
 const [message,notify]=useState('')
 const [error,fail]=useState('')
 const selected=fields.find(f=>fieldKey(f)===key)
 function read(row:Item){
   if(selected?.kind==='manufacturer')return row.details.manufacturer
   if(selected?.kind==='location')return row.location
   return selected&&row.itemType===selected.itemType&&Object.hasOwn(row.details.specs,selected.field)
     ?row.details.specs[selected.field]:''
 }
 const values=choices(items.map(read))
 const rows=value?items.filter(row=>read(row).trim().toLowerCase()===value.toLowerCase()):[]
 const next=replacement.trim()
 const deleting=!next
 useDraft(!!value&&replacement!==value,busy)
 function select(v:string){
   pick(v);edit(v);confirm(false);notify('');fail('')
 }
 async function apply(){
   if(!selected||!rows.length||busy||!confirming)return
   lock(true);fail('')
   try{
     const versions=Object.fromEntries(rows.map(row=>[row.id,row.version]))
     await request('choices',{method:'POST',headers:{'Content-Type':'application/json'},
       body:JSON.stringify({kind:selected.kind,field:selected.field,itemType:selected.itemType,value,replacement:next,versions})})
     select('')
     await refresh()
     notify((deleting?'Cleared':'Updated')+' the value on '+rows.length+(rows.length===1?' item.':' items.'))
   }catch(e){fail((e as Error).message);confirm(false)}
   finally{lock(false)}
 }
 return <section className="box choice-manager">
   <button className="text" disabled={busy} onClick={back}>Back</button>
   <h1>Manage dropdowns</h1>
   <p>Change saved values across active items. Specifications are grouped by item type. Built-in suggestions stay available.</p>
   {message&&<p role="status">{message}</p>}
   {error&&<p role="alert">{error}</p>}
   {!items.length?<p>Add an item to start managing saved values.</p>:<>
     <fieldset disabled={busy||confirming} className="fields">
       <label>Dropdown<select value={key} onChange={e=>{choose(e.target.value);select('')}}>
         <option value="">Choose a field…</option>
         {fields.map(f=>{
           const id=fieldKey(f)
           return <option key={id} value={id}>{f.label}</option>
         })}
       </select></label>
       {selected&&<label>Saved value<select value={value} onChange={e=>select(e.target.value)}>
         <option value="">{values.length?'Choose a value…':'No saved values'}</option>
         {values.map(v=><option key={v}>{v}</option>)}
       </select></label>}
     </fieldset>
     {selected&&rows.length>0&&<>
       <details>
         <summary>{rows.length} affected {rows.length===1?'item':'items'}</summary>
         <ul>{rows.map(row=><li key={row.id}>{nameOf(row)} · {row.id} · {read(row)}</li>)}</ul>
       </details>
       {!confirming?<div className="row">
         <label>New value<input maxLength={selected.limit} value={replacement} onChange={e=>edit(e.target.value)}/></label>
         <button className="primary" disabled={busy||!next||next===value} onClick={()=>confirm(true)}>Rename value</button>
         <button className="danger" disabled={busy} onClick={()=>{edit('');confirm(true)}}>Delete value</button>
       </div>:<div className="sheet">
         <strong>{deleting?'Clear “'+value+'”':'Replace “'+value+'” with “'+next+'”'} on {rows.length} {rows.length===1?'item':'items'}?</strong>
         <p>{deleting?'Only this field will be cleared. All items will be kept.':'Any matching options will be combined.'} Changes appear in item history.</p>
         <div className="actions">
           <button disabled={busy} onClick={()=>{confirm(false);edit(value)}}>Cancel</button>
           <button className={deleting?'danger':'primary'} disabled={busy} onClick={()=>void apply()}>{deleting?'Confirm deletion':'Confirm rename'}</button>
         </div>
       </div>}
     </>}
   </>}
 </section>
}
