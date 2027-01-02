import {matchesOption} from './boardValues'
import {useContext,useState} from 'react'
import {attributes,retiredSpec,isComponent,type Item,nameOf} from './catalog'
import {Dropdowns,type DropdownValue} from './Choice'
import {request} from './media'
import {useDraft} from './navigation'

type Field={kind:DropdownValue['kind'];field:string;itemType:string;label:string;limit:number}
const fieldKey=(f:Pick<Field,'kind'|'itemType'|'field'>)=>JSON.stringify([f.kind,f.itemType,f.field])
type Props={items:Item[];busy:boolean;lock:(value:boolean)=>void;refresh:()=>Promise<void>;back:()=>void}

function fieldsFor(items:Item[],options:DropdownValue[]):Field[]{
 const fields=new Map<string,Field>()
 function register(itemType:string,field:string){
   if(!itemType||retiredSpec(itemType,field)||itemType==='Motherboard'&&['Memory banks','RAM'].includes(field))return
   const label=itemType+' · '+field
   fields.set(JSON.stringify([itemType,field]),{kind:'spec',field,itemType,label,limit:itemType==='Motherboard'&&['RAM sockets','Expansion slots'].includes(field)?100:300})
 }
 for(const [type,keys] of Object.entries(attributes))for(const field of keys)register(type,field)
 for(const item of items)for(const field of Object.keys(item.details.specs))register(item.itemType,field)
 for(const option of options)if(option.kind==='spec')register(option.itemType,option.field)
 return [
   {kind:'condition',itemType:'',field:'',label:'Condition',limit:60},
   {kind:'manufacturer',itemType:'',field:'',label:'Manufacturer',limit:90},
   {kind:'location',itemType:'',field:'',label:'Location',limit:100},
   ...[...fields.values()].sort((a,b)=>{
     const boardOrder=(f:Field)=>f.itemType==='Motherboard'?
       ['Processor family','CPU socket','CPU','RAM sockets','Expansion slots'].indexOf(f.field):-1
     return (a.itemType===b.itemType?(boardOrder(a)+1||100)-(boardOrder(b)+1||100):0)||a.label.localeCompare(b.label)
   })
 ]
}

export function ManageChoices({items,busy,lock,refresh,back}:Props){
 const options=useContext(Dropdowns)
 const fields=fieldsFor(items,options)
 const [key,choose]=useState('')
 const [value,pick]=useState('')
 const [replacement,edit]=useState('')
 const [confirming,confirm]=useState(false)
 const [message,notify]=useState('')
 const [error,fail]=useState('')
 const selected=fields.find(f=>fieldKey(f)===key)
 function read(row:Item){
   if(selected?.kind==='spec'&&row.itemType===selected.itemType&&matchesOption(row.itemType,row.details.specs,selected.field,value))
     return [row.details.specs[selected.field],...(selected.field==='RAM sockets'?[row.details.specs.RAM]:[])].filter(Boolean).join(' / ')
   if(selected?.kind==='condition')return isComponent(row.collection)?'':row.details.condition
   if(selected?.kind==='manufacturer')return row.details.manufacturer
   if(selected?.kind==='location')return row.location
   return selected&&row.itemType===selected.itemType&&Object.hasOwn(row.details.specs,selected.field)
     ?row.details.specs[selected.field]:''
 }
 const list=options.filter(v=>fieldKey(v)===key)
 const values=list.map(v=>v.value)
 const original=list.find(v=>v.value===value)
 const rows=value?items.filter(row=>
   (selected?.kind==='spec'&&row.itemType===selected.itemType&&matchesOption(row.itemType,row.details.specs,selected.field,value))||
   read(row).trim().toLowerCase()===value.toLowerCase()):[]
 const next=replacement.trim()
 const deleting=!next
 useDraft(replacement!==value,busy)
 function select(v:string){
   pick(v);edit(v);confirm(false);notify('');fail('')
 }
 async function apply(){
   if(!selected||busy||(value?!confirming||!original:!next))return
   lock(true);fail('')
   try{
     const versions=Object.fromEntries(rows.map(row=>[row.id,row.version]))
     await request('choices',{method:'POST',headers:{'Content-Type':'application/json'},
       body:JSON.stringify({kind:selected.kind,field:selected.field,itemType:selected.itemType,value,replacement:next,versions,optionVersion:original?.version})})
     select('')
     await refresh()
     notify(!value?'Added “'+next+'”.':!rows.length?(deleting?'Value deleted.':'Value renamed.'):(deleting?'Cleared':'Updated')+' the value on '+rows.length+(rows.length===1?' item.':' items.'))
   }catch(e){fail((e as Error).message);confirm(false)}
   finally{lock(false)}
 }
 return <section className="box choice-manager">
   <button className="text" disabled={busy} onClick={back}>Back</button>
   <h1>Manage dropdowns</h1>
   <p>Choose a field to add a value. Select an existing option to rename or delete it.</p>
   {selected?.kind==='condition'&&<aside className="condition-guide">
     <h2>Current condition</h2>
     <p>Use the result you know now. Record tests, repairs and dates in the item’s History.</p>
     <p>Use a result such as Working or Faulty for the current condition. Tested and Repaired describe earlier work. Needs repair marks an item for work.</p>
     <p>Rename a label to an existing condition to merge it. This updates the active items shown below and keeps their history.</p>
   </aside>}
   {message&&<p role="status">{message}</p>}
   {error&&<p role="alert">{error}</p>}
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
     {selected&&!value&&<form className="row" onSubmit={e=>{e.preventDefault();void apply()}}>
       <label>Add value<input placeholder="Enter an option" maxLength={selected.limit} value={replacement} disabled={busy} onChange={e=>edit(e.target.value)}/></label>
       <button className="primary" disabled={busy||!next}>Add value</button>
     </form>}
     {selected&&value&&original&&<>
       <p>{rows.length?'Confirming will also update these active items.':'This option is available for new items. No active items use it.'}</p>
       {rows.length>0&&<>
       <details>
         <summary>{rows.length} affected {rows.length===1?'item':'items'}</summary>
         <ul>{rows.map(row=><li key={row.id}>{nameOf(row)} · {row.id} · {read(row)}</li>)}</ul>
       </details></>}
       {!confirming?<div className="row">
         <label>New value<input maxLength={selected.limit} value={replacement} onChange={e=>edit(e.target.value)}/></label>
         <button className="primary" disabled={busy||!next||next===value} onClick={()=>confirm(true)}>Rename value</button>
         {selected.kind==='condition'&&rows.length?
           <label>Merge into<select value={list.some(v=>v.value===next&&next!==value)?next:''}
             onChange={e=>{edit(e.target.value||value);if(e.target.value)confirm(true)}}>
             <option value="">Choose another condition…</option>
             {values.filter(v=>v!==value).map(v=><option key={v}>{v}</option>)}
           </select></label>:
           <button className="danger" disabled={busy||(selected.kind==='condition'&&list.length<2)} onClick={()=>{edit('');confirm(true)}}>Delete value</button>}
       </div>:<div className="sheet">
          <strong>{deleting?'Delete “'+value+'”':'Rename “'+value+'” to “'+next+'”'}{rows.length?' on '+rows.length+(rows.length===1?' item':' items'):' from this list'}?</strong>
         <p>{deleting?(selected.itemType==='Motherboard'&&['RAM sockets','Expansion slots'].includes(selected.field)?
            'Matching rows will be removed, including installed modules of a removed socket type. Other rows will stay.':
            'Only this field will be cleared. All items will be kept.'):'Any matching options will be combined.'} {rows.length>0?'Changes appear in item history.':''}</p>
         <div className="actions">
           <button disabled={busy} onClick={()=>{confirm(false);edit(value)}}>Cancel</button>
           <button className={deleting?'danger':'primary'} disabled={busy} onClick={()=>void apply()}>{deleting?'Confirm deletion':'Confirm rename'}</button>
         </div>
       </div>}
     </>}
 </section>
}
