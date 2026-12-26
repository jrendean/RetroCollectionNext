import {useEffect,useRef,useState,type FormEvent} from 'react'
import {Check,BookOpen,Plus,Trash2,Search} from 'lucide-react'
import {attributes,conditions,change,itemTypes,nameOf,type Item,type Profile} from './catalog'
import {PhotoPicker} from './Photos'
import {request,validate,type Shot} from './media'
import {Review} from './Research'

type Props={item:Item;items:Item[];cancel:()=>void;saved:(d:Item)=>void;lock:(busy:boolean)=>void}
const textFields={title:'Display name',manufacturer:'Manufacturer',model:'Model',partNumber:'Part number',revision:'Revision',serial:'Serial number'}
import {collections} from './groups'
const groups=collections

export function EditItem({item,items,cancel,saved,lock}:Props){
 const [form,edit]=useState(item)
 const [key,enter]=useState('')
 const [busy,wait]=useState(false)
 const [error,fail]=useState('')
 const creating=!item.id
 const [custom,customize]=useState(!!item.itemType&&!itemTypes.includes(item.itemType))
 const [newShots,shots]=useState<Shot[]>([])
 const [index,select]=useState(0)
 const previews=useRef(new Set<string>())
 const requestId=useRef(crypto.randomUUID())
 const submitting=useRef(false)
 const photos=creating?newShots.map(s=>s.preview):item.photos
 const dirty=form!==item||newShots.length>0
 useEffect(()=>{
   const warn=(e:BeforeUnloadEvent)=>{if(dirty){e.preventDefault();e.returnValue=true}}
   window.addEventListener('beforeunload',warn)
   return ()=>window.removeEventListener('beforeunload',warn)
 },[dirty])
 useEffect(()=>{
   const urls=previews.current
   return ()=>urls.forEach(u=>URL.revokeObjectURL(u))
 },[])
 function discard(){
   if(!dirty||window.confirm('Discard these unsaved changes?'))cancel()
 }
 function add(files:File[]){
    const message=validate([...newShots.map(s=>s.file),...files])
    if(message){fail(message);return}
    const next=files.map(file=>{
      const preview=URL.createObjectURL(file)
      previews.current.add(preview)
      return {file,preview}
    })
    shots([...newShots,...next]);select(newShots.length+next.length-1);fail('')
 }
 function remove(){
   URL.revokeObjectURL(photos[index])
   previews.current.delete(photos[index])
   shots(newShots.filter((_,i)=>i!==index))
   select(Math.max(0,index-1))
 }
 const d=form.details
 // Keep entered custom data across type changes, but drop blank fields from the previous template.
 const template=Object.hasOwn(attributes,form.itemType)?attributes[form.itemType]:[]
 // Reuse field names for this type. Values, including serial numbers, belong to the individual unit.
 const known=[...template]
 const existing=new Set([...template,...Object.keys(d.specs)].map(k=>k.toLowerCase()))
 for(const other of items){
   if(!form.itemType||other.itemType.toLowerCase()!==form.itemType.toLowerCase())continue
   for(const field of Object.keys(other.details.specs)){
     if(existing.size>=40||existing.has(field.toLowerCase()))continue
     known.push(field)
     existing.add(field.toLowerCase())
   }
 }
 const specFields=[...new Set([...known,...Object.keys(d.specs)])]
 function chooseType(value:string){
   const specs=Object.fromEntries(Object.entries(d.specs).filter(([,v])=>v.trim()))
   customize(value==='Other'||!!value&&!itemTypes.includes(value))
   edit({...form,itemType:value,details:{...d,specs}})
 }
 const list=(values:string[])=>[...new Set(values.filter(Boolean))].sort()
 const models=items.filter(x=>x.id!==item.id&&x.details.model&&(x.itemType===form.itemType||!form.itemType))
 const reusable=models.filter((x,i)=>models.findIndex(y=>y.details.manufacturer===x.details.manufacturer&&y.details.model===x.details.model&&y.details.revision===x.details.revision)===i)
 function patch(change:Partial<Profile>){edit({...form,details:{...d,...change}})}
 function spec(label:string,value:string){
   patch({specs:{...d.specs,[label]:value}})
 }
 function addSpec(){
   const label=key.trim()
   if(!label||['__proto__','prototype','constructor'].includes(label)||specFields.some(k=>k.toLowerCase()===label.toLowerCase())){
     fail('Enter a new specification name.');return
   }
   spec(label,'');enter('');fail('')
 }
 function reuse(id:string){
   const existing=reusable.find(x=>x.id===id)
   if(!existing)return
   const {manufacturer,model,partNumber,revision,description,sources,specs}=existing.details
   edit({...form,itemType:existing.itemType,details:{...d,manufacturer,model,partNumber,revision,description,sources,specs}})
 }
 const fields:Record<string,string>={title:d.title,manufacturer:d.manufacturer,model:d.model,partNumber:d.partNumber,
   revision:d.revision,itemType:form.itemType,...Object.fromEntries(Object.entries(d.specs).map(([k,v])=>['spec:'+k,v]))}
 function accept(k:string,v:string){
   if(k==='sources')patch({sources:list([...d.sources.split('\n'),v]).join('\n')})
   else if(k==='itemType')chooseType(v)
   else if(k.startsWith('spec:'))spec(k.slice(5),v)
   else if(Object.hasOwn(textFields,k)&&k!=='serial')patch({[k]:v})
 }
 async function submit(e:FormEvent){
   e.preventDefault()
   if(submitting.current)return
   const {collection,itemType,location,notes}=form
   const specs=Object.fromEntries(Object.entries(d.specs).filter(([,v])=>v.trim()))
   const details={...d,specs}
   submitting.current=true;wait(true);lock(true);fail('')
   try{
     if(creating){
       const data=new FormData()
       data.set('requestId',requestId.current)
       for(const [field,value] of Object.entries({collection,itemType,location,notes}))data.set(field,value)
       data.set('details',JSON.stringify(details))
       for(const shot of newShots)data.append('photos',shot.file)
       saved(await (await request('items',{method:'POST',body:data})).json())
     }else{
       saved(await change<Item>(item,'',{collection,itemType,location,notes,details},'PUT'))
     }
   }catch(e){fail((e as Error).message)}
   finally{submitting.current=false;wait(false);lock(false)}
 }
 const reviewItem={...item,photos}
 return <form className="edit-form" onSubmit={submit}>
   <fieldset disabled={busy} className="editor">
    <div className="sheet identity">
      <h2>Item type &amp; collection</h2>
      <div className="fields">
       <label>Item type<select value={custom?'Other':form.itemType} onChange={e=>chooseType(e.target.value)}>
         <option value="">Select item type</option>
         {itemTypes.map(t=><option key={t}>{t}</option>)}
       </select></label>
       <label>Collection<input required list="groups" maxLength={60} value={form.collection} onChange={e=>edit({...form,collection:e.target.value})}/></label>
       <datalist id="groups">{list([...groups,...items.map(i=>i.collection)]).map(x=><option key={x}>{x}</option>)}</datalist>
      </div>
      {custom&&<label>Custom item type<input maxLength={80} placeholder="e.g. Oscilloscope" value={form.itemType==='Other'?'':form.itemType}
        onChange={e=>edit({...form,itemType:e.target.value||'Other'})}/></label>}
    </div>
    <aside className="side">
      {creating&&<section className="sheet"><PhotoPicker {...{photos,index,select,add,remove,busy}}/></section>}
      <Review item={reviewItem} fields={fields} apply={accept}/>
    </aside>
    <div className="sheet properties">
    <h2>Item details</h2>
    {reusable.length>0&&<details><summary>Reuse an existing model</summary>
      <p>Copy model specifications and references. This replaces the model fields in this form only.</p>
      <select aria-label="Copy model" value="" onChange={e=>reuse(e.target.value)}><option value="">Select a model</option>
        {reusable.map(x=><option value={x.id} key={x.id}>{nameOf(x)} · {x.id}</option>)}</select>
    </details>}
    <div className="fields">
     {Object.entries(textFields).map(([k,label])=><label key={k}>{label}<input maxLength={({title:150,manufacturer:90,model:120,partNumber:120,revision:64,serial:128})[k as keyof typeof textFields]}
        value={d[k as keyof typeof textFields]} onChange={e=>patch({[k]:e.target.value})}/></label>)}
     <label>Condition<select value={d.condition} onChange={e=>patch({condition:e.target.value})}>{conditions.map(c=><option key={c}>{c}</option>)}</select></label>
     <label>Quantity<input type="number" min={1} max={1000000} required value={d.quantity||''} onChange={e=>patch({quantity:Number(e.target.value)})}/></label>
    </div>
    {!item.parentId&&<label>Location<input list="storage" value={form.location} maxLength={100} onChange={e=>edit({...form,location:e.target.value})} placeholder="Optional"/>
      <datalist id="storage">{list(items.map(i=>i.location)).map(p=><option key={p}>{p}</option>)}</datalist></label>}
    <section className="block">
      <h2>{form.itemType?form.itemType+' specifications':'Specifications'}</h2>
      <div className="fields">{specFields.map(k=><label key={k}>{k}
        <div className="inline"><input value={d.specs[k]??''} maxLength={300} onChange={e=>spec(k,e.target.value)}/>
         {!known.includes(k)&&<button type="button" aria-label={'Remove '+k} onClick={()=>{
           const specs={...d.specs};delete specs[k];patch({specs})}}><Trash2/></button>}</div>
      </label>)}</div>
      <div className="inline spacing"><input aria-label="Custom specification" placeholder="Custom field, e.g. RAMDAC" maxLength={60}
        value={key} onChange={e=>enter(e.target.value)} onKeyDown={e=>{if(e.key==='Enter'){e.preventDefault();addSpec()}}}/>
        <button type="button" disabled={!key.trim()||specFields.length>=40} onClick={addSpec}><Plus/>Add field</button></div>
    </section>
    <label>Description<textarea rows={3} maxLength={3000} value={d.description} placeholder="Model features, distinguishing details" onChange={e=>patch({description:e.target.value})}/></label>
    <label>References · one HTTPS link per line<textarea rows={2} maxLength={4000} value={d.sources} onChange={e=>patch({sources:e.target.value})}/></label>
    <label>Private notes<textarea rows={3} maxLength={1200} value={form.notes} onChange={e=>edit({...form,notes:e.target.value})}/></label>
   </div></fieldset>
   {error&&<p role="alert">{error}</p>}
   <div className="actions sticky"><button type="button" disabled={busy} onClick={discard}>Cancel</button>
     <button className="primary" disabled={busy}><Check/>{busy?'Saving…':creating?'Add to inventory':'Save details'}</button></div>
 </form>
}
