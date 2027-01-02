import {useState,type FormEvent} from 'react'
import {modelName,nameOf,type SharedModel,type Item,type Profile} from './catalog'
import {Identity,Specifications} from './EditItem'
import {request} from './media'
import {useDraft} from './navigation'

export type LibraryAction={model:SharedModel;remove:boolean}
type Props=LibraryAction&{items:Item[];cancel:()=>void;complete:(message:string)=>void;lock:(v:boolean)=>void}

export function ModelEditor({model,remove,items,cancel,complete,lock}:Props){
 const [d,set]=useState(model.details)
 const [generation,resetBoard]=useState(0)
 const [key,enter]=useState('')
 const [busy,wait]=useState(false)
 const [error,fail]=useState('')
 const copies=items.filter(row=>row.modelId===model.id)
 const count=copies.length
 const dirty=!!key.trim()||JSON.stringify(d)!==JSON.stringify(model.details)
 useDraft(dirty,busy)
 function patch(values:Partial<Profile>){set({...d,...values})}

 async function submit(e:FormEvent){
   e.preventDefault()
   if(busy)return
   const specs=Object.fromEntries(Object.entries(d.specs).filter(([,value])=>value.trim()))
   if(!remove&&key.trim()){fail('Add the pending specification or clear its name first.');return}
   wait(true);lock(true);fail('')
   try{
     await request('models/'+model.id,{method:remove?'DELETE':'PUT',headers:{'Content-Type':'application/json'},
       body:JSON.stringify({version:model.version,expectedCopies:count,details:remove?undefined:{...d,specs}})})
     complete(remove?'Shared model deleted. Items kept.':'Shared model updated.')
   }catch(e){fail((e as Error).message)}
   finally{wait(false);lock(false)}
 }

 return <form className="edit-form" onSubmit={submit}>
   <header className="page-title"><h1>{remove?'Delete shared model':'Edit shared model'}</h1></header>
   <fieldset className="editor" disabled={busy}>
     <section className="block">
       <small>{model.itemType}</small>
       <h2>{modelName(model)}</h2>
       <p>{remove?'This removes the library entry and unlinks every copy. Each item keeps its current specifications, photos and history.':
         'Saving updates the shared fields on every linked copy, including archived items. Serial numbers, condition, location, notes and photos stay with each item.'}</p>
       <h3>Linked items ({count})</h3>
       {!count&&<p>This model has no linked copies.</p>}
       {count>0&&<ul className="affected-copies">{copies.map(row=><li key={row.id}>
         {nameOf(row)} · {row.id}{row.trashedUtc?' · Trash':row.ownership&&row.ownership!=='Owned'?' · '+row.ownership:''}
       </li>)}</ul>}
     </section>
     {!remove&&<>
       <div className="fields"><Identity d={d} patch={patch} library/></div>
       <Specifications type={model.itemType} d={d} patch={patch} items={items} generation={generation}
         resetBoard={resetBoard} keyText={key} enter={enter} fail={fail} library/>
     </>}


     <div className="actions sticky">
       <button type="button" onClick={cancel}>Cancel</button>
       {count>0&&<label className="confirm-model"><input type="checkbox" required/>
         {remove?'Unlink':'Update'} all {count} linked {count===1?'item':'items'}</label>}
       {error&&<p role="alert">{error}</p>}
       <button className={remove?'danger':'primary'} disabled={busy||count!==model.copies||!remove&&!dirty}>
         {remove?'Confirm deletion':'Save shared model'}
       </button>
     </div>
     {count!==model.copies&&<p role="alert">This form shows {count} linked copies but the library reports {model.copies}. Reopen Shared models and check the list before continuing.</p>}
   </fieldset>
 </form>
}
