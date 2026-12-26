import { useEffect, useState, useRef, type ChangeEvent, type FormEvent } from 'react'
import { Monitor, Camera, Images, Check, Inbox, Trash2, ScanLine, ArrowLeft, Plus, MapPin, ChevronRight, RefreshCw, LockKeyhole, CircleCheck, Maximize2 } from 'lucide-react'
import { request, validate, limit, type Shot } from './media'
import {type Item as Draft} from './catalog'

function Photo({src,alt}:{src:string;alt:string}) {
  const [failed,setFailed] = useState(false)
  return failed ? <span className="fallback">Preview unavailable · Original retained</span>
    : <img alt={alt} src={src} onError={()=>setFailed(true)}/>
}

export function Gallery({photos,index,select,remove}:{photos:string[]; index:number; select:(i:number)=>void; remove?:()=>void}) {
  const modal = useRef<HTMLDialogElement>(null)
  return <>
    <div className="viewer">
      <button type="button" className="enlarge" aria-label="Enlarge photo" onClick={()=>modal.current?.showModal()}>
        <Photo key={photos[index]} src={photos[index]} alt={'Photo '+(index+1)}/><Maximize2/>
      </button>
    </div>
    <div className="thumbs">
      {photos.map((p,i)=><button key={p} type="button" aria-label={'View photo '+(i+1)} aria-pressed={i===index} onClick={()=>select(i)}>
        <Photo src={p} alt=""/>
      </button>)}
      {remove && <button className="remove" type="button" aria-label="Remove selected photo" onClick={remove}><Trash2/></button>}
    </div>
    <dialog ref={modal}>
      <Photo key={photos[index]} src={photos[index]} alt="Full size"/>
      <button type="button" onClick={()=>modal.current?.close()}>Close</button>
    </dialog>
  </>
}

export function PhotoPicker({photos,index,select,add,remove,busy}:{
  photos:string[];index:number;select:(i:number)=>void;add:(files:File[])=>void;remove:()=>void;busy:boolean
}){
  const camera=useRef<HTMLInputElement>(null)
  const library=useRef<HTMLInputElement>(null)
  const full=photos.length>=limit
  function pick(e:ChangeEvent<HTMLInputElement>){
    const files=Array.from(e.target.files??[])
    e.target.value=''
    if(files.length&&!busy)add(files)
  }
  return <>
    <div className="heading"><h2>Photos</h2><small>{photos.length} / {limit}</small></div>
    {photos.length ? <Gallery photos={photos} index={index} select={select} remove={busy?undefined:remove}/>
      : <button type="button" className="empty" disabled={busy} onClick={()=>camera.current?.click()}>
        <span className="badge"><ScanLine/></span>
        <b>Photograph the item</b><span>Start with the front, then add labels or markings.</span>
      </button>}
    <div className="actions">
      <input hidden ref={camera} type="file" aria-label="Camera" accept="image/*" capture="environment" onChange={pick}/>
      <input hidden ref={library} type="file" aria-label="Photo library" accept="image/*" multiple onChange={pick}/>
      <button type="button" disabled={busy||full} className="primary" onClick={()=>camera.current?.click()}><Camera/>{photos.length?'Take another':'Take photo'}</button>
      <button type="button" disabled={busy||full} onClick={()=>library.current?.click()}><Images/>Library</button>
    </div>
    <p className="hint">Up to 20 MB per photo · 100 MB per item</p>
  </>
}

export function EditPhotos({item,initial,busy,cancel,save}:{
  item:Draft; initial:number; busy:boolean; cancel:()=>void; save:(data:FormData,selected:number)=>void
}){
  const [kept,keep]=useState(item.photos)
  const [newShots,change]=useState<Shot[]>([])
  const [index,select]=useState(initial)
  const [error,report]=useState('')
  const previews=useRef(new Set<string>())
  const photos=[...kept,...newShots.map(s=>s.preview)]
  const removed=item.photos.filter(url=>!kept.includes(url))
  const changed=!!(newShots.length||removed.length)
  useEffect(()=>{
    const warn=(e:BeforeUnloadEvent)=>{if(changed){e.preventDefault();e.returnValue=true}}
    window.addEventListener('beforeunload',warn)
    return ()=>window.removeEventListener('beforeunload',warn)
  },[changed])
  useEffect(()=>{
    const urls=previews.current
    return ()=>urls.forEach(url=>URL.revokeObjectURL(url))
  },[])
  function add(files:File[]){
    const msg=validate([...newShots.map(p=>p.file),...files],kept.length)
    if(msg){report(msg);return}
    const next=files.map(file=>{
      const preview=URL.createObjectURL(file)
      previews.current.add(preview)
      return {file,preview}
    })
    change([...newShots,...next])
    select(photos.length+next.length-1)
    report('')
  }
  function remove(){
    if(index<kept.length)keep(kept.filter((_,i)=>i!==index))
    else {
      const url=photos[index]
      URL.revokeObjectURL(url)
      previews.current.delete(url)
      change(newShots.filter(p=>p.preview!==url))
    }
    select(Math.max(0,index-1))
    report('')
  }
  function submit(){
    const data=new FormData()
    data.set('version',item.photoVersion)
    removed.forEach(url=>data.append('remove',url.split('/').pop()!))
    newShots.forEach(p=>data.append('photos',p.file))
    save(data,index)
  }
  return <>
    <PhotoPicker {...{photos,index,select,add,remove,busy}}/>
    {error&&<p role="alert">{error}</p>}
    {removed.length>0&&<p className="pending" role="status">Saving will remove {removed.length} saved photo{removed.length===1?'':'s'} from this item.{!photos.length?' The item will have no photos.':''}</p>}
    <div className="actions">
      <button disabled={busy} onClick={cancel}>Cancel</button>
      <button className="primary" disabled={busy||!changed} onClick={submit}><Check/>{busy?'Saving…':'Save photos'}</button>
    </div>
  </>
}
