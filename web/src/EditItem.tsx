import {copySpecs,modelSpecs,laptopPairs,installed} from './laptop'
import {BoardEditor} from './Board'
import {BoardLookup} from './BoardLookup'
import {board,layouts,processorFields} from './boardValues'
import {useDraft} from './navigation'
import {useEffect,useRef,useState,type FormEvent} from 'react'
import {Check,BookOpen,Plus,Trash2,Search} from 'lucide-react'
import {attributes,retiredSpec,initialCondition,change,isComponent,nameOf,modelName,type SharedModel,type Item,type Profile} from './catalog'
import {PhotoPicker} from './Photos'
import {request,validate,type Shot} from './media'
import {Review} from './Research'

type Props={models:SharedModel[];item:Item;items:Item[];cancel:()=>void;saved:(d:Item)=>void;lock:(busy:boolean)=>void}
const textFields={title:'Display name',manufacturer:'Manufacturer',model:'Model',partNumber:'Part number',revision:'Revision',serial:'Serial number'}
import {builtInTypes,collectionsFor,fitsCollection,groupsOf,preferredGroup} from './groups'
import {Choice,choices,useOptions} from './Choice'

export function EditItem({models:library,item,items,cancel,saved,lock}:Props){
 const [form,edit]=useState(()=>{
   const collection=preferredGroup(item.itemType,item.collection)
   return collection===item.collection?item:{...item,collection}
 })
 const [generation,resetBoard]=useState(0)
 const [key,enter]=useState('')
 const [busy,wait]=useState(false)
 const [error,fail]=useState('')
 const creating=!item.id
 const [approved,permit]=useState(false)
 const common=library.find(m=>m.id===form.modelId)
 function link(id:string){
   const match=library.find(m=>m.id===id)
   permit(false)
   resetBoard(g=>g+1)
   if(!match){edit({...form,modelId:null});return}
   const {manufacturer,model,partNumber,revision,description,sources,specs}=match.details
   addType(false)
   edit({...form,...placement(match.itemType),modelId:match.id,
     details:{...d,manufacturer,model,partNumber,revision,description,sources,specs:copySpecs(match.itemType,specs,d.specs)}})
 }
 const [other,addType]=useState(false)
 const [scope,restrict]=useState(!!item.collection)
 const [hint,tell]=useState(form.collection!==item.collection?
   'Corrected collection for '+item.itemType+'. Save to apply this change.':'')
 const [newShots,shots]=useState<Shot[]>([])
 const [index,select]=useState(0)
 const previews=useRef(new Set<string>())
 const requestId=useRef(crypto.randomUUID())
 const assisted=useRef(new Map<string,{ticket:string;value:string}>())
 const submitting=useRef(false)
 const [cover,mark]=useState<string>()
 const photos=creating?newShots.map(s=>s.preview):item.photos
 // Compare saved values rather than object identity: reverting an edit restores a clean form.
 const primary=Math.max(0,photos.indexOf(cover??''))
 const dirty=newShots.length>0||!!key.trim()||
   (form!==item&&JSON.stringify(form)!==JSON.stringify(item))
 useDraft(dirty,busy)
 useEffect(()=>{
   const urls=previews.current
   return ()=>urls.forEach(u=>URL.revokeObjectURL(u))
 },[])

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
 const active=scope?form.collection:''
 const validGroups=collectionsFor(form.itemType,groupsOf(items))
 const presets=builtInTypes(active)
 const matching=items.filter(x=>x.itemType && fitsCollection(x.itemType,active) &&
     (!active||x.collection.toLowerCase()===active.toLowerCase()))
 const builtins=new Set(presets.map(t=>t.toLowerCase()))
 const itemTypes=[...presets,...choices(matching.map(x=>x.itemType)).filter(x=>
   x!=='Other'&&!builtins.has(x.toLowerCase()))]
 const optionsFor=useOptions()
 const conditions=optionsFor('condition')
 const condition=creating&&!conditions.includes(d.condition)?'':d.condition
 const electronics=isComponent(form.collection)
 // Keep entered custom data across type changes, but drop blank fields from the previous template.
 const isBoard=form.itemType===board
 function placement(value:string){
   const collection=preferredGroup(value,form.collection)
   tell(collection!==form.collection ? value+' belongs in '+collection+'.':'')
   return {itemType:value,collection}
 }
 function chooseType(value:string){
   const specs=Object.fromEntries(Object.entries(d.specs).filter(([,v])=>v.trim()))
   addType(value==='Other'||!!value&&!itemTypes.includes(value))
   edit({...form,...placement(value),details:{...d,specs}})
 }
 function switchGroup(collection:string){
   restrict(!!collection)
   const reset=!fitsCollection(form.itemType,collection)
   if(reset)addType(false)
   tell(reset?'Choose a new item type for '+collection+'.':'')
   edit({...form,collection,itemType:reset?'':form.itemType})
 }
 const models=items.filter(x=>!!form.itemType&&x.id!==item.id&&x.details.model&&x.itemType===form.itemType&&
     fitsCollection(x.itemType,active))
 const reusable=models.filter((x,i)=>models.findIndex(y=>y.details.manufacturer===x.details.manufacturer&&y.details.model===x.details.model&&y.details.revision===x.details.revision)===i)
 function patch(change:Partial<Profile>){edit({...form,details:{...d,...change}})}
 function spec(label:string,value:string){patch({specs:{...d.specs,[label]:value}})}
 function reuse(id:string){
   const existing=reusable.find(x=>x.id===id)
   if(!existing)return
   resetBoard(g=>g+1)
   const {manufacturer,model,partNumber,revision,description,sources,specs}=existing.details
   addType(false)
   edit({...form,...placement(existing.itemType),details:{...d,manufacturer,model,partNumber,revision,description,sources,specs:copySpecs(existing.itemType,specs,d.specs)}})
 }
 const sharedFields=(v:Profile)=>JSON.stringify([v.manufacturer,v.model,v.partNumber,v.revision,v.description,v.sources,
   Object.entries(modelSpecs(form.itemType,v.specs)).filter(([,value])=>value.trim()).sort()])
 const different=common&&sharedFields(d)!==sharedFields(common.details)
 const publishing=different&&item.id&&common.id===item.modelId
 const fields:Record<string,string>={title:d.title,manufacturer:d.manufacturer,model:d.model,partNumber:d.partNumber,
   revision:d.revision,itemType:form.itemType,...Object.fromEntries(Object.entries(d.specs).filter(([k])=>!retiredSpec(form.itemType,k)).map(([k,v])=>['spec:'+k,v]))}
 function accept(k:string,v:string,ticket?:string){
   if(ticket)assisted.current.set(k==='sources'?v:k,{ticket,value:v})
   if(k==='sources')patch({sources:choices([...d.sources.split('\n'),v]).join('\n')})
   else if(k==='itemType')chooseType(v)
   else if(k.startsWith('spec:')){resetBoard(g=>g+1);spec(k.slice(5),v)}
   else if(Object.hasOwn(textFields,k)&&k!=='serial')patch({[k]:v})
 }
 async function submit(e:FormEvent){
   e.preventDefault()
   if(submitting.current)return
   const {collection,itemType,location,notes}=form
   const specs=Object.fromEntries(Object.entries(d.specs).filter(([,v])=>v.trim()))
   if(isBoard&&layouts.some(key=>(specs[key]?.length??0)>300)){
     fail('Shorten the motherboard rows to 300 characters per section.');return
   }
   if(!collection.trim()||form.itemType==='Other'||!fitsCollection(itemType,collection)){
     fail('Choose a collection that matches this item type.');return
   }
   const details={...d,specs,reviewReason:d.reviewReason===undefined?undefined:d.reviewReason.trim()||'Needs review',condition:electronics?initialCondition:condition}
   if(different&&!approved){fail('Review the shared specifications and confirm the update.');return}
   const shared={id:common?.id??null,version:common?.version,expectedCopies:common?.copies,updateCopies:!!publishing&&approved}
   const acceptedRuns=[...new Set([...assisted.current].filter(([key,{value}])=>
     fields[key]?.trim()===value.trim() || d.sources.split('\n').some(link=>link.trim()===key&&key===value)
   ).map(([,result])=>result.ticket))]
   submitting.current=true;wait(true);lock(true);fail('')
   try{
     if(creating){
       const data=new FormData()
       data.set('requestId',requestId.current)
       if(common){
         data.set('sharedId',common.id)
         data.set('modelVersion',common.version)
       }
       for(const ticket of acceptedRuns)data.append('acceptedRuns',ticket)
       for(const [field,value] of Object.entries({collection,itemType,location,notes}))data.set(field,value)
       data.set('details',JSON.stringify(details))
       if(primary)data.set('primary',String(primary))
       for(const shot of newShots)data.append('photos',shot.file)
       saved(await (await request('items',{method:'POST',body:data})).json())
     }else{
       saved(await change<Item>(item,'',{collection,itemType,location,notes,details,acceptedRuns,shared},'PUT'))
     }
   }catch(e){fail((e as Error).message)}
   finally{submitting.current=false;wait(false);lock(false)}
 }
 const reviewItem={...item,photos}
 return <form className="edit-form" onSubmit={submit}>
   <fieldset disabled={busy} className="editor">
    <div className="sheet identity">
      <h2>Collection &amp; item type</h2>
      <div className="fields">
       <Choice label="Collection" maxLength={60} value={form.collection} required
         values={validGroups} empty="Choose collection" change={switchGroup}
         allowNew={fitsCollection(form.itemType,'Custom collection')}/>
       <label>Item type<select value={other?'Other':form.itemType} onChange={e=>chooseType(e.target.value)}>
         <option value="">Select item type</option>
         {itemTypes.map(t=><option key={t}>{t}</option>)}
         <option value="Other">+ Add item type…</option>
       </select></label>
      </div>
      {other&&<label>Custom item type<input required maxLength={80} autoFocus placeholder="e.g. Oscilloscope" value={form.itemType==='Other'?'':form.itemType}
        onBlur={()=>chooseType(form.itemType.trim())}
        onChange={e=>edit({...form,itemType:e.target.value||'Other'})}/></label>}
      <small className="group-hint" aria-live="polite">{hint||(
        active?'Showing item types for '+active+'.':'Choose a type to narrow the collections, or choose a collection first.')}</small>
    </div>
    <aside className="side">
      {creating&&<section className="sheet"><PhotoPicker {...{photos,index,select,add,remove,busy,primary,mark}}/></section>}
      <Review item={reviewItem} sources={d.sources} requestId={requestId.current} fields={fields} apply={accept}/>
    </aside>
    <div className="sheet properties">
    <h2>Item details</h2>
    {(common||library.some(m=>m.itemType===form.itemType))&&<div className="model-selection">
      <label>Shared model<select aria-label="Shared model" value={form.modelId??''} onChange={event=>link(event.target.value)}>
        <option value="">Independent item</option>
        {library.filter(m=>m.itemType===form.itemType||m.id===form.modelId).map(m=>
          <option key={m.id} value={m.id}>{modelName(m)} · {m.copies} linked</option>)}
      </select></label>
      <p>{common?'Linked. Manufacturer, model, part number, revision, description, specifications and references are shared. Configured laptop values stay with this copy. Choose Independent item to keep a private copy.':'Linking replaces model fields and specifications when you save. Photos, title, serial number, condition, location and notes remain yours.'}</p>
    </div>}
    {!common&&reusable.length>0&&<details><summary>Reuse an existing model</summary>
      <p>Copy model specifications and references. This replaces the model fields in this form only.</p>
      <select aria-label="Copy model" value="" onChange={e=>reuse(e.target.value)}><option value="">Select a model</option>
        {reusable.map(x=><option value={x.id} key={x.id}>{[nameOf(x),x.details.serial,x.location].filter(Boolean).join(' · ')}</option>)}</select>
    </details>}
    <div className="fields">
     <Identity d={d} patch={patch}/>
     {!electronics&&<label>Condition<select aria-label="Condition" required value={condition} onChange={e=>patch({condition:e.target.value})}>
       {!condition&&<option value="">Choose a condition…</option>}
       {conditions.concat(condition&&!conditions.includes(condition)?[condition]:[]).map(c=><option key={c}>{c}</option>)}
     </select><small className="condition-tip">Current state. Log tests and repairs in History.</small></label>}
     <label>Quantity<input type="number" min={electronics?0:1} max={1000000} required value={Number.isNaN(d.quantity)?'':d.quantity} onChange={e=>patch({quantity:e.target.valueAsNumber})}/></label>
    </div>
    {!item.parentId&&<Choice label="Location" value={form.location} maxLength={100} empty="Optional"
      values={optionsFor('location')} change={location=>edit({...form,location})}/>}
    <small className="choice-note">Choose + Add to save a new option with the item. To rename or clear saved values, open Manage dropdowns from the navigation menu.</small>
    <Specifications type={form.itemType} d={d} patch={patch} items={items} generation={generation}
       resetBoard={resetBoard} keyText={key} enter={enter} fail={fail}/>
    <label className="confirm-model"><input type="checkbox" checked={d.reviewReason!==undefined}
      onChange={e=>patch({reviewReason:e.target.checked?'':undefined})}/>Needs review</label>
    {d.reviewReason!==undefined&&<label>What needs review?<input value={d.reviewReason} maxLength={300}
      placeholder="Optional reason" onChange={e=>patch({reviewReason:e.target.value})}/></label>}
    <label>Private notes<textarea rows={3} maxLength={1200} value={form.notes} onChange={e=>edit({...form,notes:e.target.value})}/></label>
   </div></fieldset>
   {error&&<p role="alert">{error}</p>}
   <div className="actions sticky"><button type="button" disabled={busy} onClick={cancel}>Cancel</button>
     {different&&!publishing&&<p role="alert">Save this link with the current shared values first, or select Independent item to customize this copy.</p>}
     {publishing&&<label className="confirm-model"><input type="checkbox" checked={approved}
       onChange={e=>permit(e.target.checked)}/>Update shared specifications on all {common.copies} linked items, including archived copies</label>}
     <button className="primary" disabled={busy||(!!different&&(!publishing||!approved))}><Check/>{busy?'Saving…':creating?'Add to inventory':'Save details'}</button></div>
 </form>
}

type Write=(change:Partial<Profile>)=>void

export function Identity({d,patch,library=false}:{d:Profile;patch:Write;library?:boolean}){
 const optionsFor=useOptions()
 return <>
     {Object.entries(textFields).filter(([k])=>!library||!['serial','title'].includes(k)).map(([k,label])=>k==='manufacturer'?
       <Choice key={k} label={label} value={d.manufacturer} maxLength={90}
         values={optionsFor('manufacturer')}
         change={manufacturer=>patch({manufacturer})}/>:<label key={k}>{label}<input required={library&&k==='model'} maxLength={({title:150,manufacturer:90,model:120,partNumber:120,revision:64,serial:128})[k as keyof typeof textFields]}
        value={d[k as keyof typeof textFields]} onChange={e=>patch({[k]:e.target.value})}/></label>)}
 </>
}

type SpecProps={type:string;d:Profile;patch:Write;items:Item[];generation:number;resetBoard:(fn:(n:number)=>number)=>void
 keyText:string;enter:(name:string)=>void;fail:(s:string)=>void;library?:boolean}

export function Specifications({type,d,patch,items,generation,resetBoard,keyText:key,enter,fail,library=false}:SpecProps){
 const optionsFor=useOptions()
 const template=Object.hasOwn(attributes,type)?attributes[type]:[]
 // Reuse field names for this type. Values, including serial numbers, belong to the individual unit.
 const known=template.filter(key=>!library||!installed(type,key))
 const existing=new Set([...template,...Object.keys(d.specs)].map(k=>k.toLowerCase()))
 for(const other of items){
   if(!type||other.itemType.toLowerCase()!==type.toLowerCase())continue
   for(const field of Object.keys(other.details.specs)){
     if(retiredSpec(type,field)||(library&&installed(type,field)))continue
     if(existing.size>=40||existing.has(field.toLowerCase()))continue
     known.push(field)
     existing.add(field.toLowerCase())
   }
 }
 const isBoard=type===board
 const grouped=[...layouts,...processorFields,'Memory banks','CPU family']
 const specFields=[...new Set([...known,...Object.keys(d.specs)])].filter(k=>!retiredSpec(type,k))

 function spec(label:string,value:string){
   patch({specs:{...d.specs,[label]:value}})
 }
 function addSpec(){
   const label=key.trim()
   if(!label||retiredSpec(type,label)||(library&&installed(type,label))||['__proto__','prototype','constructor'].includes(label)||[...specFields,...(isBoard?grouped:[])].some(k=>k.toLowerCase()===label.toLowerCase())){
     fail('Enter a new specification name.');return
   }
   spec(label,'');enter('');fail('')
 }

 const laptop=type==='Laptop'?laptopPairs(specFields,d.specs):undefined
 function field(k:string,label=k,caption=label){
        const options=optionsFor('spec',type,k)
        if(options.length&&(known.includes(k)||type==='Laptop'))return <Choice key={k} label={label} caption={caption} values={options}
          value={d.specs[k]??''} maxLength={300} change={v=>spec(k,v)}/>
        return <label key={k}>{caption}
        <div className="inline"><input aria-label={label} value={d.specs[k]??''} maxLength={300} onChange={e=>spec(k,e.target.value)}/>
         {caption===label&&!known.includes(k)&&<button type="button" aria-label={'Remove '+k} onClick={()=>{
           const specs={...d.specs};delete specs[k];patch({specs})}}><Trash2/></button>}</div>

      </label>
 }
 return <>
    <section className="block">
      <h2>{type?type+' specifications':'Specifications'}</h2>
      {isBoard&&<>
       <BoardLookup key={'reference-'+generation} sources={d.sources} specs={d.specs} apply={updates=>{
         resetBoard(g=>g+1)
         const specs={...d.specs,...updates}
         if(updates['RAM sockets'])delete specs['Memory banks']
         if(updates['Processor family'])delete specs['CPU family']
         patch({specs})
       }}/>
       <BoardEditor key={generation} specs={d.specs} edit={specs=>patch({specs})}/>
      </>}
      {laptop&&<div className="laptop-pairs">
        <p>{library?'Stock specifications apply to every linked laptop.':'Stock is the factory specification. Configured is what this laptop has installed.'}</p>
        {laptop.rows.map(({name,stock,configured})=><fieldset key={stock} className="laptop-pair">
          <legend>{name}</legend>
          {field(stock,'Stock '+name,'Stock')}
          {!library&&field(configured,'Configured '+name,'Configured')}
        </fieldset>)}
      </div>}
      <div className="fields">{(laptop?.extra??specFields).filter(k=>!isBoard||!grouped.includes(k)).map(k=>field(k,laptop&&Object.hasOwn(d.specs,k)&&!known.includes(k)?'Saved '+k:k))}</div>
      <div className="inline spacing"><input aria-label="Custom specification" placeholder="Custom field, e.g. RAMDAC" maxLength={60}
        value={key} onChange={e=>enter(e.target.value)} onKeyDown={e=>{if(e.key==='Enter'){e.preventDefault();addSpec()}}}/>
        <button type="button" disabled={!key.trim()||Object.keys(d.specs).length>=40} onClick={addSpec}><Plus/>Add field</button></div>
    </section>
    <label>Description<textarea rows={3} maxLength={3000} value={d.description} placeholder="Model features, distinguishing details" onChange={e=>patch({description:e.target.value})}/></label>
    <label>References · one HTTPS link per line<textarea rows={2} maxLength={4000} value={d.sources} onChange={e=>patch({sources:e.target.value})}/></label>

 </>
}
