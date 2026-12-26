import {type RefObject,useState} from 'react'
import {request} from './media'

type Props={sandbox:string;empty:boolean;modal:RefObject<HTMLDialogElement|null>;complete:(summary:string)=>void}

export function ImportBackup({sandbox,empty,modal,complete}:Props){
 const [file,select]=useState<File>()
 const [running,working]=useState(false)
 const [error,report]=useState('')
 const ready=sandbox&&empty
 async function restore(){
   if(!file||running||!ready)return
   working(true)
   report('')
   try{
     const response=await request('import',{method:'POST',body:file,
       headers:{'Content-Type':'application/zip','X-Sandbox':sandbox}})
     const {items,photos,movements,research}=await response.json()
     modal.current?.close()
     complete(`Restored ${items} items, ${photos} photos, ${movements} history entries and ${research} research runs to ${sandbox}.`)
   }catch(e){
     report((e as Error).message)
   }finally{working(false)}
 }
 return <dialog ref={modal} className="export-dialog" aria-labelledby="import-title"
     onCancel={e=>{if(running)e.preventDefault()}} onClose={()=>{select(undefined);report('')}}>
    <h2 id="import-title">Import backup</h2>
    {ready ? <>
     <p className="space">Restore all saved records and original photos into local sandbox <strong>{sandbox}</strong>. Changes here stay on this PC.</p>
     <label className="space">Catalog ZIP
      <input type="file" accept=".zip,application/zip" disabled={running}
       onChange={e=>{select(e.target.files?.[0]);report('')}}/>
     </label>
     <p className="hint">Choose the ZIP from Export catalog. Leave it zipped and keep this page open during restore.</p>
    </> : <>
     <p className="space">{sandbox?'This sandbox already contains items.':'Your usual catalog is protected.'} Stop Aspire and run this command from the project folder with a fresh sandbox name.</p>
     <pre>.\\Start-Capture.ps1 -Sandbox test1</pre>
     <p>Open https://127.0.0.1:7444/ and choose Import backup.</p>
    </>}
    {error&&<p role="alert">{error}</p>}
    {running&&<p role="status">Restoring records and photos…</p>}
    <div className="row space">
     <button disabled={running} onClick={()=>modal.current?.close()}>{ready?'Cancel':'Close'}</button>
     {ready&&<button className="primary" disabled={running||!file} onClick={()=>void restore()}>Restore backup</button>}
    </div>
   </dialog>
}
