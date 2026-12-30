import {preview} from './transport'
import {useEffect,useRef,useState} from 'react'
import {createRoot} from 'react-dom/client'
import {Layers,Boxes,Menu,Search,Plus,Camera,ChevronRight,ArrowLeft,Trash2,LogOut,MapPin,RefreshCw,Package,ArrowRight,X,Library,Download,Upload} from 'lucide-react'
import {ItemActions,Records,Stock} from './Records'
import {ImportBackup} from './ImportBackup'
import {request} from './media'
import {active,type SharedModel,type Item,isComponent,change,endpoint,nameOf,whereabouts} from './catalog'
import {collections,groupsOf,newItem} from './groups'
import {Collections,InventoryList,Thumbnail} from './Collections'
import {EditItem} from './EditItem'
import {Gallery,EditPhotos} from './Photos'
import {Build,Workshop} from './Workshop'
import './collections.css'
import './forms.css'
import {DraftContext,canLeave,emptyFilters,useCatalogHistory,type Screen,type DraftState} from './navigation'

function App(){
 const [screen,setScreen]=useState<Screen>('loading')
 const [browse,setBrowse]=useState(emptyFilters)
 const [allRows,setItems]=useState<Item[]>([])
 const [models,setModels]=useState<SharedModel[]>([])
 const items=allRows.filter(active)
 const [recordId,select]=useState<string>()
 const record=allRows.find(row=>row.id===recordId)
 const [group,choose]=useState('')
 const [term,search]=useState('')
 const [index,show]=useState(0)
 const [menu,toggle]=useState(false)
 const [mobile,find]=useState(false)
 const [busy,setBusy]=useState(false)
 const [error,report]=useState('')
 const [notice,notify]=useState('')
 const [local,setLocal]=useState(true)
 const [sandbox,setSandbox]=useState('')
 const [canExport,setCanExport]=useState(false)
 const restore=useRef<HTMLDialogElement>(null)
 const backup=useRef<HTMLDialogElement>(null)
 const [adding,create]=useState<Item>()
 const ref=useRef<HTMLInputElement>(null)
 const connected=screen!=='loading'
 const draft=useRef<DraftState>({dirty:false,saving:false})
 const [sequence,newDraft]=useState(0)
 const leave=()=>!busy&&canLeave(draft.current)
 const filters=groupsOf(items)
 const navigation=useCatalogHistory({screen,id:recordId,group,term,index,filters:browse},leave,(page,message)=>{
   select(page.id);choose(page.group);search(page.term);show(page.index);setBrowse(page.filters)
   display(page.screen,message)
 })
 const source=navigation.previous
 const backLabel=source?.screen==='archive'?'Archive & trash':source?.screen==='models'?'Shared models':
   source?.screen==='inventory'?source.group||'Inventory':source?.screen==='detail'?'Previous item':'Collections'
 const browsing={filters:browse,changeFilters:(changes:Partial<typeof browse>)=>setBrowse(old=>({...old,...changes}))}
 function display(next:Screen,message=''){
   toggle(false);find(false);report('');notify(message);setScreen(next)
 }
 function go(next:Screen,message=''){
   // Leaving a form replaces it so Back cannot reopen a submitted draft.
   const editor=(value:Screen)=>['add','build','photos','edit'].includes(value)
   if(screen!=='loading'&&(!editor(screen)||editor(next))&&(next!==screen||next==='detail'))navigation.push()
   if(next!==screen)setBrowse(emptyFilters)
   display(next,message)
   window.scrollTo(0,0)
 }
 function home(){
   if(!leave())return
   search('');choose('');go('home')
 }
 function view(collection:string,reset=true){
   if(!leave())return
   choose(collection);if(reset)search('');go('inventory')
 }
 function open(d:Item,note=''){
   if(screen==='detail'&&recordId===d.id)return
   select(d.id);show(0);go('detail',note)
 }
 function add(c:string){
   if(!leave())return
   newDraft(n=>n+1)
   create(newItem(c));go('add')
 }
 function copy(model:SharedModel){
   if(!leave())return
   const sample=allRows.find(d=>d.modelId===model.id)
   const blank=newItem(sample?.collection??'')
   newDraft(n=>n+1)
   create({...blank,modelId:model.id,itemType:model.itemType,details:{...blank.details,...model.details}})
   go('add')
 }
 function build(){
   if(!leave())return
   newDraft(n=>n+1)
   go('build')
 }
 function back(){if(leave())navigation.back()}
 function fail(e:unknown){report((e as Error).message)}
 async function refresh(initial=false){
   setBusy(true);report('')
   try {
     const [mode,list,past,library]=await Promise.all([request('access'),request('items'),request('archive'),request('models')])
     const access=await mode.json()
     setLocal(access.local)
     setSandbox(access.sandbox??'')
     setCanExport(access.canExport===true)
     const rows:Item[]=[...await list.json(),...await past.json()]
     setItems(rows);setModels(await library.json())
     if(initial)go('home')
   }catch(e){
     fail(e)
   }finally{setBusy(false)}
 }
 useEffect(()=>{void refresh(true)},[])
 useEffect(()=>{
   if(!menu)return
   const outside=(e:Event)=>{if(!(e.target as Element).closest('.popup'))toggle(false)}
   const escape=(e:KeyboardEvent)=>{if(e.key==='Escape')toggle(false)}
   document.addEventListener('pointerdown',outside)
   document.addEventListener('keydown',escape)
   return ()=>{document.removeEventListener('pointerdown',outside);document.removeEventListener('keydown',escape)}
 },[menu])
 function update(d:Item){
   setItems(previous=>[d,...previous.filter(x=>x.id!==d.id)].sort((a,b)=>b.id.localeCompare(a.id,undefined,{numeric:true})))
 }
 async function revise(row:Item,patch:Partial<Item['details']>,message:string){
   if(busy)return
   const {collection,itemType,location,notes,details}=row
   setBusy(true);report('');notify('')
   try{
     const saved=await change<Item>(row,'',{collection,itemType,location,notes,details:{...details,...patch}},'PUT')
     update(saved);notify(message)
   }catch(e){fail(e)}finally{setBusy(false)}
 }
 function commit(d:Item,msg:string,photo?:number){
   update(d)
   if(screen==='edit'||screen==='photos')navigation.back(msg,photo)
   else open(d,msg)
 }
 async function savePhotos(data:FormData,i:number){
   if(!record||busy)return
   setBusy(true);report('')
   try{
     const d:Item=await (await request(endpoint(record)+'/photos',{method:'PUT',body:data})).json()
     commit(d,'Photos saved',Math.min(i,Math.max(0,d.photos.length-1)))
   }catch(e){fail(e)}finally{setBusy(false)}
 }
 async function logout(){
    if(preview)return
    try{await request('logout',{method:'POST'});draft.current.dirty=false;window.location.replace('https://login.microsoftonline.com/common/oauth2/v2.0/logout')}catch(e){fail(e)}
 }
 function query(value:string){
   if(screen!=='inventory'&&!leave())return
   search(value)
   if(screen!=='inventory'){choose('');go('inventory');find(true)}
 }
 const editable=record&&active(record)
 const props={items,open:(d:Item)=>open(d),view,add}
 const showSearch=mobile||!!term
 return <DraftContext.Provider value={draft}>
 {preview&&<aside className="preview-bar" aria-label="Demo session">
  <div><span><strong>Interactive demo</strong> <span>Changes stay in this tab</span></span>
    <button disabled={busy} onClick={()=>{if(leave()&&confirm('Reset the sample catalog? This will discard all changes in this tab.')){
       sessionStorage.removeItem('retro-demo')
       window.location.reload()
    }}}><RefreshCw/>Reset demo</button>
  </div>
 </aside>}
 <header className="mast">
  <div className="nav-inner">
    <button className="wordmark" disabled={!connected||busy} onClick={home} aria-label="RetroCollection home">
      <span className="logomark" aria-hidden="true"><span>&gt;_</span></span><span>Retro<strong>Collection</strong></span>
    </button>
    {connected&&<>
      <nav aria-label="Main">
        <button disabled={busy} aria-pressed={screen==='home'} onClick={home}><Layers/>Collections</button>
        <button disabled={busy} aria-pressed={screen==='inventory'} onClick={()=>view('')}><Boxes/>Inventory</button>
      </nav>
      <div className={'search-field'+(showSearch?' show-search':'')}>
       <Search/><input ref={ref} type="search" aria-label="Search inventory" placeholder="Search inventory" disabled={busy}
         onFocus={()=>{toggle(false)}} value={term} onChange={e=>query(e.target.value)}
         onKeyDown={e=>{if(e.key==='Escape'){search('');find(false);e.currentTarget.blur()}if(e.key==='Enter'){query(term);e.currentTarget.blur()}}}/>
       {term&&<button aria-label="Clear search" onClick={()=>search('')}><X/></button>}
      </div>
      <button className="icon small-search" aria-label="Show search" disabled={busy} onClick={()=>{find(!mobile);toggle(false);if(!mobile)requestAnimationFrame(()=>ref.current?.focus())}}><Search/></button>
      <button className="primary new-item" aria-label="Add item" disabled={busy} onClick={()=>add(screen==='inventory'?group:'')}><Plus/><span>Add item</span></button>
      <div className="popup">
        <button className="icon menu-switch" aria-label="Navigation menu" disabled={busy} aria-expanded={menu} onClick={()=>toggle(!menu)}><Menu/></button>
        {menu&&<div className="flyout">
         <button onClick={home}><Layers/>Collections</button>
         <button onClick={()=>view('')}><Boxes/>Inventory</button>
         <button onClick={build}><Package/>Create system</button>
         <small>Collections</small>
         {filters.map(c=><button key={c} onClick={()=>view(c)}>{c}<ChevronRight/></button>)}
         <hr/>
         <button onClick={()=>{if(leave()){go('models');void refresh()}}}><Library/>Shared models</button>
         <button onClick={()=>{if(leave()){go('archive');void refresh()}}}><Trash2/>Archive &amp; trash</button>
         <button onClick={()=>{toggle(false);void refresh()}}><RefreshCw/>Refresh catalog</button>
         {canExport&&<button onClick={()=>{toggle(false);backup.current?.showModal()}}><Download/>Export catalog</button>}
         {!preview&&local&&canExport&&<button onClick={()=>{if(leave()){toggle(false);restore.current?.showModal()}}}><Upload/>Import backup</button>}
         {!preview&&!local&&<button onClick={()=>{if(leave())void logout()}}><LogOut/>Sign out</button>}
        </div>}
      </div>
    </>}
  </div>
 </header>
 <main>
  {sandbox&&<p className="sandbox">Local sandbox <strong>{sandbox}</strong> · Changes stay on this PC</p>}
  {!preview&&local&&canExport&&<ImportBackup modal={restore} sandbox={sandbox} empty={allRows.length===0}
    complete={message=>{search('');choose('');go('home',message);void refresh()}}/>}
  {!preview&&<dialog ref={backup} className="export-dialog" aria-labelledby="export-title">
   <h2 id="export-title">Export catalog</h2>
   <p className="space">Download all saved records, private notes, research history and original photos. The ZIP includes a SQL restore script.</p>
   <p>Keep the ZIP private. It’s unencrypted and may contain photo location data.</p>
   <div className="row space">
    <button onClick={()=>backup.current?.close()}>Cancel</button>
    <a href="/api/export" download onClick={()=>backup.current?.close()}><Download/>Download ZIP</a>
   </div>
  </dialog>}
  {error&&<p role="alert">{error} <button onClick={()=>{if(!leave())return;void refresh(true)}} disabled={busy}>Reload</button></p>}
  {notice&&<p role="status" className="notice">{notice}</p>}
  {screen==='loading'&&!error&&<p>Connecting to your catalog…</p>}
  {(screen==='archive'||screen==='models')&&<Records key={screen} {...browsing} items={allRows} models={models} open={props.open} library={screen==='models'} add={copy}/>}
  {preview&&screen==='home'&&<section className="try-catalog" aria-label="Demo activities">
   <div><h1>Explore a sample collection</h1>
    <p>Try a build, review a mystery card or update stock. The records and images are fictional. Photos stay in this tab and AI lookups are simulated.</p>
   </div>
   <div className="try-actions">
     <button className="primary" onClick={build}><Package/>Build a PC</button>
     {['Sound card','Capacitor'].map(kind=>{
       const sample=items.find(d=>d.itemType===kind)
       return sample&&<button key={kind} onClick={()=>open(sample)}>{kind==='Sound card'?'Inspect a card':'Adjust stock'}</button>
     })}
   </div>
  </section>}
  {screen==='home'&&<Collections {...props} review={()=>{view('');setBrowse({...emptyFilters,status:'Needs review'})}}/>}
  {screen==='inventory'&&<InventoryList {...props} {...browsing} term={term} group={group} clear={()=>search('')} view={g=>view(g,false)}
    refresh={()=>void refresh()} build={build}/>}
  {screen==='build'&&<Build key={sequence} items={items} initial={group} done={d=>{commit(d,'System created');void refresh()}} cancel={back}/>}
  {screen==='add'&&adding&&<>
    <div className="page-title"><h1>Add item</h1></div>
    <EditItem models={models} key={sequence} item={adding} items={items} lock={setBusy} saved={d=>{commit(d,'Item added');if(d.modelId||record?.modelId)void refresh()}} cancel={back}/>
  </>}
  {screen==='edit'&&record&&<>
    <div className="page-title"><h1>Edit item</h1><small>{record.id}</small></div>
    <EditItem models={models} item={record} items={items} lock={setBusy} cancel={back} saved={d=>{commit(d,'Details saved');if(d.modelId||record?.modelId)void refresh()}}/>
  </>}
  {screen==='photos'&&record&&<div className="box edit-shots">
    <EditPhotos item={record} initial={index} busy={busy} save={savePhotos} cancel={back}/>
  </div>}
  {screen==='detail'&&record&&<>
    <div className="subnav"><button className="link" onClick={back}><ArrowLeft/>{backLabel}</button>
    <button className="link" onClick={()=>add(record.collection)}><Plus/>Add another item</button></div>
    <div className="layout">
     <section className="sheet">
      <div className="heading"><h2>Photos ({record.photos.length})</h2>
       {editable&&<button className="secondary" onClick={()=>go('photos')}><Camera/>{record.photos.length?'Edit photos':'Add photos'}</button>}
      </div>
      {record.photos.length?<Gallery photos={record.photos} index={index} select={show}/>:<><div className={'detail-art color-'+collections.indexOf(record.collection)}><Thumbnail item={record}/></div><p>No photos yet.</p></>}
     </section>
     <section className="sheet description">
      <small>{[record.collection,record.itemType,record.id].filter(Boolean).join(' · ')}</small>
      <h1>{nameOf(record)}</h1>
      <div className="row">{!isComponent(record.collection)&&<span className="flag">{record.details.condition}</span>}<small>Qty {record.details.quantity}</small></div>
      {record.details.reviewReason&&<div className="review-panel">
        <strong>Needs review</strong>
        {record.details.reviewReason!=='Needs review'&&<p>{record.details.reviewReason}</p>}
        {editable&&<button disabled={busy} onClick={()=>void revise(record,{reviewReason:undefined},'Marked reviewed')}>Mark reviewed</button>}
      </div>}
      {record.details.listedOn&&<p className="flag">Listed for sale · {record.details.listedOn}</p>}
      {whereabouts(record,items)&&<p><MapPin/>{whereabouts(record,items)}</p>}
      {editable&&<button className="primary" onClick={()=>go('edit')}>Edit details</button>}
          <dl>{Object.entries({Manufacturer:record.details.manufacturer,Model:record.details.model,'Part number':record.details.partNumber,
            Revision:record.details.revision,Serial:record.details.serial,...record.details.specs}).filter(([,v])=>!!v)
            .map(([k,v])=><div key={k}><dt>{k}</dt><dd>{v}</dd></div>)}</dl>
          {record.details.description&&<p>{record.details.description}</p>}
          {record.notes&&<><h2>Private notes</h2><p>{record.notes}</p></>}
          {record.details.sources&&<><h2>References</h2>{record.details.sources.split(String.fromCharCode(10)).map(v=>v.trim()).filter(v=>v.toLowerCase().startsWith('https://')).map(url=><p key={url}>
            <a href={url} target="_blank" rel="noreferrer">{url}</a></p>)}</>}



     </section>
    </div>
    {editable&&isComponent(record.collection)&&!record.parentId&&!items.some(i=>i.parentId===record.id)&&
      <Stock key={'stock'+record.id+record.version} item={record} busy={busy}
        adjust={quantity=>void revise(record,{quantity},'Stock updated')}/>}
    <ItemActions key={'actions'+record.id+record.version} item={record} models={models} items={allRows} open={props.open}
      busy={busy} lock={setBusy} edit={()=>go('edit')}
      finish={(d,msg)=>{update(d);display('detail',msg);void refresh()}}/>
    <Workshop readOnly={!editable} key={record.id+record.version} item={record} items={editable?items:allRows} open={props.open}
      changed={d=>{update(d);void refresh()}}/>
  </>}
 </main>
 </DraftContext.Provider>
}
createRoot(document.getElementById('root')!).render(<App/>)
