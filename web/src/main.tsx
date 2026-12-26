import {useEffect,useRef,useState,type FormEvent} from 'react'
import {createRoot} from 'react-dom/client'
import {Layers,Boxes,Menu,Search,Plus,Camera,ChevronRight,LockKeyhole,ArrowLeft,Trash2,LogOut,MapPin,RefreshCw,Package,ArrowRight,X,Library} from 'lucide-react'
import {request} from './media'
import {type Item,change,endpoint,nameOf,whereabouts} from './catalog'
import {groupsOf,newItem} from './groups'
import {Collections,InventoryList} from './Collections'
import {EditItem} from './EditItem'
import {Gallery,EditPhotos} from './Photos'
import {Build,Workshop} from './Workshop'
import './collections.css'
import './forms.css'

type Screen='loading'|'pair'|'home'|'inventory'|'add'|'detail'|'edit'|'photos'|'build'

function App(){
 const [screen,setScreen]=useState<Screen>('loading')
 const [source,returnTo]=useState<Screen>('home')
 const [items,setItems]=useState<Item[]>([])
 const [record,setRecord]=useState<Item>()
 const [group,choose]=useState('')
 const [term,search]=useState('')
 const [index,show]=useState(0)
 const [menu,toggle]=useState(false)
 const [mobile,find]=useState(false)
 const [busy,setBusy]=useState(false)
 const [error,report]=useState('')
 const [notice,notify]=useState('')
 const [local,setLocal]=useState(true)
 const [deleting,confirmDelete]=useState(false)
 const [adding,create]=useState<Item>()
 const ref=useRef<HTMLInputElement>(null)
 const panel=useRef<HTMLDialogElement>(null)
 const connected=!['pair','loading'].includes(screen)
 const locked=busy||['add','edit','photos','build'].includes(screen)
 const filters=groupsOf(items)
 const backLabel=source==='inventory'?group||'Inventory':'Collections'
 function go(next:Screen,message=''){
   toggle(false);find(false);report('');notify(message);setScreen(next)
   if(next!=='inventory')window.scrollTo(0,0)
 }
 function home(){search('');choose('');go('home')}
 function view(collection:string,reset=true){
   choose(collection);if(reset)search('');go('inventory');window.scrollTo(0,0)
 }
 function open(d:Item,note=''){
   if(screen==='home'||screen==='inventory')returnTo(screen)
   setRecord(d);show(0);go('detail',note)
 }
 function add(c:string){
   returnTo(screen==='inventory'?'inventory':'home')
   create(newItem(c));go('add')
 }
 function back(){go(source)}
 function fail(e:unknown){report((e as Error).message)}
 async function refresh(initial=false){
   setBusy(true);report('')
   try {
     const [mode,list]=await Promise.all([request('access'),request('items')])
     setLocal((await mode.json()).local)
     setItems(await list.json())
     if(initial)go('home')
   }catch(e){
     if(initial&&((e as Error).message.includes('pairing code')||location.hostname==='localhost'||/^\d+\./.test(location.hostname)))setScreen('pair')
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
 async function pair(e:FormEvent<HTMLFormElement>){
   e.preventDefault()
   const code=String(new FormData(e.currentTarget).get('code')).trim()
   setBusy(true);report('')
   try {await request('pair',{method:'POST',headers:{'X-Pair-Code':code}});await refresh(true)}
   catch(e){fail(e);setBusy(false)}
 }
 function update(d:Item){
   setItems(previous=>[d,...previous.filter(x=>x.id!==d.id)].sort((a,b)=>b.id.localeCompare(a.id,undefined,{numeric:true})))
 }
 function commit(d:Item,msg:string){
   update(d);create(undefined);open(d,msg)
 }
 async function savePhotos(data:FormData,i:number){
   if(!record||busy)return
   setBusy(true);report('')
   try{
     const d:Item=await (await request(endpoint(record)+'/photos',{method:'PUT',body:data})).json()
     commit(d,'Photos saved');show(Math.min(i,Math.max(0,d.photos.length-1)))
   }catch(e){fail(e)}finally{setBusy(false)}
 }
 async function erase(d:Item){
   if(busy)return
   setBusy(true);report('')
   try{
     await change(d,'',{},'DELETE')
     setItems(list=>list.filter(x=>x.id!==d.id));setRecord(undefined)
     go(source,'Item deleted')
   }catch(e){fail(e)}
   finally{setBusy(false);panel.current?.close();confirmDelete(false)}
 }
 async function logout(){
    try{await request('logout',{method:'POST'});window.location.replace('https://login.microsoftonline.com/common/oauth2/v2.0/logout')}catch(e){fail(e)}
 }
 function query(value:string){
   search(value)
   if(screen!=='inventory'){choose('');setScreen('inventory');notify('');toggle(false)}
 }
 const props={items,open:(d:Item)=>open(d),view,add}
 const linked=record&&(record.parentId||items.some(d=>d.parentId===record.id))
 const showSearch=mobile||!!term
 return <>
 <header className="mast">
  <div className="nav-inner">
    <button className="wordmark" disabled={locked} onClick={home} aria-label="RetroCollection home">
      <span className="logomark" aria-hidden="true"><span>&gt;_</span></span><span>Retro<strong>Collection</strong></span>
    </button>
    {connected&&<>
      <nav aria-label="Main">
        <button disabled={locked} aria-pressed={screen==='home'} onClick={home}><Layers/>Collections</button>
        <button disabled={locked} aria-pressed={screen==='inventory'} onClick={()=>view('')}><Boxes/>Inventory</button>
      </nav>
      <div className={'search-field'+(showSearch?' show-search':'')}>
       <Search/><input ref={ref} type="search" aria-label="Search inventory" placeholder="Search inventory" disabled={locked}
         onFocus={()=>{toggle(false)}} value={term} onChange={e=>query(e.target.value)}
         onKeyDown={e=>{if(e.key==='Escape'){search('');find(false);e.currentTarget.blur()}if(e.key==='Enter'){query(term);e.currentTarget.blur()}}}/>
       {term&&<button aria-label="Clear search" onClick={()=>search('')}><X/></button>}
      </div>
      <button className="icon small-search" aria-label="Show search" disabled={locked} onClick={()=>{find(!mobile);toggle(false);if(!mobile)requestAnimationFrame(()=>ref.current?.focus())}}><Search/></button>
      <button className="primary new-item" aria-label="Add item" disabled={locked} onClick={()=>add(group)}><Plus/><span>Add item</span></button>
      <div className="popup">
        <button className="icon menu-switch" aria-label="Navigation menu" disabled={locked} aria-expanded={menu} onClick={()=>toggle(!menu)}><Menu/></button>
        {menu&&<div className="flyout">
         <button onClick={home}><Layers/>Collections</button>
         <button onClick={()=>view('')}><Boxes/>Inventory</button>
         <button onClick={()=>{returnTo(screen==='home'?'home':'inventory');go('build')}}><Package/>Create system</button>
         <small>Collections</small>
         {filters.map(c=><button key={c} onClick={()=>view(c)}>{c}<ChevronRight/></button>)}
         <hr/><button onClick={()=>{toggle(false);void refresh()}}><RefreshCw/>Refresh catalog</button>
         {!local&&<button onClick={()=>void logout()}><LogOut/>Sign out</button>}
        </div>}
      </div>
    </>}
  </div>
 </header>
 <main>
  {error&&<p role="alert">{error} <button onClick={()=>{if(locked&&!busy&&!confirm('Discard changes and refresh?'))return;void refresh(true)}} disabled={busy}>Reload</button></p>}
  {notice&&<p role="status" className="notice">{notice}</p>}
  {screen==='loading'&&!error&&<p>Connecting to your catalog…</p>}
  {screen==='pair'&&<form className="box pair" onSubmit={pair}>
      <div className="badge"><LockKeyhole/></div>
      <h1>Pair this device</h1><p>Enter the eight-digit code shown on your PC.</p>
      <label>Pairing code<input name="code" inputMode="numeric" autoComplete="one-time-code" required pattern="[0-9]{8}" maxLength={8} placeholder="00000000"/></label>
      <button className="primary" disabled={busy}>Connect to catalog<ChevronRight/></button>
    </form>}
  {screen==='home'&&<Collections {...props}/>}
  {screen==='inventory'&&<InventoryList {...props} term={term} group={group} clear={()=>search('')} view={g=>view(g,false)}
    refresh={()=>void refresh()} build={()=>{returnTo('inventory');go('build')}}/>}
  {screen==='build'&&<Build items={items} initial={group} done={d=>{commit(d,'System created');void refresh()}} cancel={back}/>}
  {screen==='add'&&adding&&<>
    <div className="page-title"><h1>Add item</h1></div>
    <EditItem item={adding} items={items} lock={setBusy} saved={d=>commit(d,'Item added')} cancel={()=>{create(undefined);back()}}/>
  </>}
  {screen==='edit'&&record&&<>
    <div className="page-title"><h1>Edit item</h1><small>{record.id}</small></div>
    <EditItem item={record} items={items} lock={setBusy} cancel={()=>go('detail')} saved={d=>commit(d,'Details saved')}/>
  </>}
  {screen==='photos'&&record&&<div className="box edit-shots">
    <EditPhotos item={record} initial={index} busy={busy} save={savePhotos} cancel={()=>go('detail')}/>
  </div>}
  {screen==='detail'&&record&&<>
    <div className="subnav"><button className="link" onClick={back}><ArrowLeft/>{backLabel}</button>
    <button className="link" onClick={()=>add(record.collection)}><Plus/>Add another item</button></div>
    <div className="layout">
     <section className="sheet">
      <div className="heading"><h2>Photos ({record.photos.length})</h2>
       <button className="secondary" onClick={()=>go('photos')}><Camera/>{record.photos.length?'Edit photos':'Add photos'}</button>
      </div>
      {record.photos.length?<Gallery photos={record.photos} index={index} select={show}/>:<p>No photos yet.</p>}
     </section>
     <section className="sheet description">
      <small>{[record.collection,record.itemType,record.id].filter(Boolean).join(' · ')}</small>
      <h1>{nameOf(record)}</h1>
      <div className="row"><span className="flag">{record.details.condition}</span><small>Qty {record.details.quantity}</small></div>
      {whereabouts(record,items)&&<p><MapPin/>{whereabouts(record,items)}</p>}
      <button className="primary" onClick={()=>go('edit')}>Edit details</button>
          <dl>{Object.entries({Manufacturer:record.details.manufacturer,Model:record.details.model,'Part number':record.details.partNumber,
            Revision:record.details.revision,Serial:record.details.serial,...record.details.specs}).filter(([,v])=>!!v)
            .map(([k,v])=><div key={k}><dt>{k}</dt><dd>{v}</dd></div>)}</dl>
          {record.details.description&&<p>{record.details.description}</p>}
          {record.notes&&<><h2>Private notes</h2><p>{record.notes}</p></>}
          {record.details.sources&&<><h2>References</h2>{record.details.sources.split(String.fromCharCode(10)).map(v=>v.trim()).filter(v=>v.toLowerCase().startsWith('https://')).map(url=><p key={url}>
            <a href={url} target="_blank" rel="noreferrer">{url}</a></p>)}</>}


      <button className="danger" onClick={()=>{confirmDelete(true);panel.current?.showModal()}}><Trash2/>Delete item</button>
      <dialog className="confirm-delete" ref={panel} onClose={()=>confirmDelete(false)} onCancel={e=>{if(busy)e.preventDefault()}}>
       {deleting&&<>
        <h2>Delete {nameOf(record)}?</h2>
        <p>{linked?'Detach this item and any installed parts before deleting.':'This permanently removes '+record.id+', its history and '+record.photos.length+' photos from your inventory.'}</p>
        <div className="row"><button disabled={busy} onClick={()=>panel.current?.close()}>Cancel</button>
         {!linked&&<button className="danger" disabled={busy} onClick={()=>void erase(record)}>{busy?'Deleting…':'Confirm deletion'}</button>}</div>
       </>}
      </dialog>
     </section>
    </div>
    <Workshop key={record.id+record.version} item={record} items={items} open={props.open}
      changed={d=>{update(d);if(d.id===record.id)setRecord(d);void refresh()}}/>
  </>}
 </main>
 </>
}
createRoot(document.getElementById('root')!).render(<App/>)
