import {useEffect,useLayoutEffect,useRef,useState} from 'react'
import {Minus,Plus,X} from 'lucide-react'

// A dialog covers the viewport even where the iPhone cannot use the Fullscreen API.
// Use the original at its catalog URL. Browser page zoom stays enabled as well.
export function PhotoViewer({src,close}:{src:string;close:()=>void}){
 const frame=useRef<HTMLDialogElement>(null)
 const area=useRef<HTMLDivElement>(null)
 const img=useRef<HTMLImageElement>(null)
 const grip=useRef<{x:number;y:number;left:number;top:number}|undefined>(undefined)
 const [size,setSize]=useState({width:0,height:0})
 const [fit,setFit]=useState(1)
 const [zoom,setZoom]=useState<number>()
 const [failed,fail]=useState(false)
 const scale=zoom??fit
 const ready=size.width>0
 useLayoutEffect(()=>{
   const modal=frame.current!
   modal.showModal()
   return ()=>modal.close()
 },[])
 useEffect(()=>{
   const viewport=area.current!
   if(!ready)return
   function update(){
     setFit(Math.min(viewport.clientWidth/size.width,viewport.clientHeight/size.height))
   }
   update()
   const resize=new ResizeObserver(update)
   resize.observe(viewport)
   return ()=>resize.disconnect()
 },[ready,size])

 const point=useRef<{x:number;y:number;left:number;top:number}|undefined>(undefined)
 function magnify(level?:number,x?:number,y?:number){
   const panel=area.current
   if(!panel||!ready)return
   const bounds=panel.getBoundingClientRect()
   const u=x===undefined?panel.clientWidth/2:x-bounds.left
   const v=y===undefined?panel.clientHeight/2:y-bounds.top
   const rect=img.current!.getBoundingClientRect()
   point.current={x:(bounds.left+u-rect.left)/rect.width,y:(bounds.top+v-rect.top)/rect.height,left:u,top:v}
   setZoom(level===undefined?undefined:Math.min(Math.max(8,fit*4),Math.max(Math.min(1,fit),level)))
 }
 useLayoutEffect(()=>{
   const p=point.current
   if(!p||!img.current||!area.current)return
   const panel=area.current
   panel.scrollLeft=p.x*img.current.width-p.left
   panel.scrollTop=p.y*img.current.height-p.top
   point.current=undefined
 },[scale])
 return <dialog className="photo-viewer" ref={frame} aria-label="Full size photo"
    onCancel={e=>{e.preventDefault();close()}} onKeyDown={e=>{
      if(e.metaKey||e.altKey||e.ctrlKey)return
      if(e.key==='+'||e.key==='=')magnify(scale*1.5)
      else if(e.key==='-')magnify(scale/1.5)
      else if(e.key==='0')magnify()
      else return
      e.preventDefault()
    }}>
   <div className="photo-tools">
     <button type="button" aria-label="Zoom out" disabled={!ready||scale<=Math.min(fit,1)} onClick={()=>magnify(scale/1.5)}><Minus/></button>
     <output aria-label="Zoom level">{ready?Math.round(scale*100)+'%':'…'}</output>
     <button type="button" aria-label="Zoom in" disabled={!ready||scale>=Math.max(8,fit*4)} onClick={()=>magnify(scale*1.5)}><Plus/></button>
     <button type="button" disabled={!ready} onClick={()=>magnify(1)}>100%</button>
     <button type="button" disabled={!ready} onClick={()=>magnify()}>Fit</button>
     <button type="button" autoFocus className="exit-photo" aria-label="Close" onClick={close}><X/></button>
   </div>
   <div className="photo-pan" ref={area} tabIndex={0} role="region" aria-label="Photo area"
     onDoubleClick={e=>magnify(zoom===undefined?Math.max(1,fit*2):undefined,e.clientX,e.clientY)}
     onPointerDown={e=>{
       if(e.pointerType!=='mouse'||e.button!==0||!ready)return
       const panel=e.currentTarget
       panel.setPointerCapture(e.pointerId)
       grip.current={x:e.clientX,y:e.clientY,left:panel.scrollLeft,top:panel.scrollTop}
     }}
     onLostPointerCapture={()=>{grip.current=undefined}}
     onPointerMove={e=>{
       if(!grip.current||!e.currentTarget.hasPointerCapture(e.pointerId))return
       const g=grip.current
       e.currentTarget.scrollTo(g.left+g.x-e.clientX,g.top+g.y-e.clientY)
     }}>
     {failed?<p role="alert">This browser could not display the original photo.</p>:
      <img ref={img} draggable={false} src={src} alt="Full size" onError={()=>fail(true)}
        onLoad={e=>setSize({width:e.currentTarget.naturalWidth,height:e.currentTarget.naturalHeight})}
        style={ready?{width:Math.max(1,Math.round(size.width*scale))}:undefined}/>}
   </div>
 </dialog>
}
