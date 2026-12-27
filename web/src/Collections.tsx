import type {BrowseProps} from './navigation'
import {useEffect,useState,useRef} from 'react'
import {ChevronRight,ChevronLeft,Plus,ArrowUpRight,Box,ImageOff,Download,RefreshCw,Boxes,Layers} from 'lucide-react'
import {type Item,isComponent,nameOf,conditions,download,filterCatalog,whereabouts} from './catalog'
import {collections,groupsOf,fitsCollection} from './groups'

export type Show={items:Item[];open:(d:Item)=>void;add:(group:string)=>void;view:(group:string)=>void}
const count=(n:number)=>n+' item'+(n===1?'':'s')
const options=(a:string[])=>[...new Set(a.filter(Boolean))].sort().map(v=><option key={v}>{v}</option>)
function Artwork({name}:{name:string}){
 const i=collections.indexOf(name)
 return i<0?<Box aria-hidden="true"/>:<span className={'art art-'+i} aria-hidden="true"/>
}

export function ItemCard({item,open}:{item:Item;open:(d:Item)=>void}){
 const [failed,fail]=useState(false)
 const label=nameOf(item)
 const src=item.photos[0]
 return <button className="item-card" onClick={()=>open(item)}>
   <div className={'item-image color-'+collections.indexOf(item.collection)}>
    {src&&!failed?<img src={src} alt="" loading="lazy" onError={()=>fail(true)}/>:failed?<ImageOff/>:<Artwork name={item.collection}/>}
   </div>
   <span className="caption"><b>{label}</b><small>{item.id} · {item.itemType||item.collection}{isComponent(item.collection)&&' · Qty '+item.details.quantity}</small></span>
 </button>
}

function Shelf({group,items,view,open,add}:Show&{group:string}){
 const scroll=useRef<HTMLDivElement>(null)
 const [position,update]=useState({left:false,right:false})
 useEffect(()=>{
    const el=scroll.current!
    function check(){
      update({left:el.scrollLeft>2,right:el.scrollLeft+el.clientWidth<el.scrollWidth-2})
    }
    const obs=new ResizeObserver(check)
    obs.observe(el)
    el.addEventListener('scroll',check,{passive:true})
    check()
    return ()=>{obs.disconnect();el.removeEventListener('scroll',check)}
 },[items.length])
 const move=(dir:number)=>{
    const el=scroll.current!
    el.scrollBy({left:dir*(el.firstElementChild!.clientWidth+16),behavior:matchMedia('(prefers-reduced-motion: reduce)').matches?'instant':'smooth'})
 }
 return <section className="shelf" aria-label={group}>
   <div className="heading">
     <button className="group-link" onClick={()=>view(group)}><h2>{group}</h2><small>{count(items.length)}</small><ChevronRight/></button>
     <div className="row">
       <button className="minimal" onClick={()=>add(group)}><Plus/>Add item</button>
       {(position.left||position.right)&&<>
          <button className="arrow" aria-label={'Previous '+group+' items'} disabled={!position.left} onClick={()=>move(-1)}><ChevronLeft/></button>
          <button className="arrow" aria-label={'Next '+group+' items'} disabled={!position.right} onClick={()=>move(1)}><ChevronRight/></button>
       </>}
     </div>
   </div>
   <div className="rail" ref={scroll}>
     {items.map(i=><ItemCard key={i.id+i.photoVersion} item={i} open={open}/>)}
   </div>
 </section>
}

export function Collections(props:Show&{review:()=>void}){
 const {items,view,add}=props
 const sections=groupsOf(items).map(name=>({name,items:items.filter(i=>i.collection.toLowerCase()===name.toLowerCase())}))
 const pending=items.filter(i=>i.details.reviewReason).length
 const empty=sections.filter(g=>!g.items.length)
 return <>
  <div className="page-title">
    <div><h1>My collections</h1><p>{sections.length} collections <span>·</span> {count(items.length)}</p></div>
    <div className="row">
     {pending>0&&<button className="secondary" onClick={props.review}>Needs review ({pending})</button>}
     <button className="link" onClick={()=>view('')}>View inventory <ChevronRight/></button>
    </div>
  </div>
  {sections.filter(g=>g.items.length).map(g=><Shelf key={g.name} {...props} group={g.name} items={g.items}/>)}
  {empty.length>0&&<>
   {items.length>0&&<h2 className="less-title">Empty collections</h2>}
   <div className="collection-grid">
    {empty.map(g=><section className={'category color-'+collections.indexOf(g.name)} key={g.name}>
      <button className="cover" onClick={()=>view(g.name)} aria-label={'Open '+g.name+' collection'}>
       <span className="texture"/><Artwork name={g.name}/><ArrowUpRight/>
      </button>
      <div className="category-info">
       <button onClick={()=>view(g.name)}><strong>{g.name}</strong><small>{count(0)}</small></button>
       <button className="quick-add" aria-label={'Add item to '+g.name} onClick={()=>add(g.name)}><Plus/>Add item</button>
      </div>
    </section>)}
   </div>
  </>}
 </>
}

export function InventoryList({items,open,add,view,group,term,clear,refresh,build,filters,changeFilters}:Show&BrowseProps&{
 group:string;term:string;clear:()=>void;refresh:()=>void;build:()=>void
}){
 const {type,status:state}=filters
 const kind=(type:string)=>changeFilters({type})
 const filter=(status:string)=>changeFilters({status})
 const found=filterCatalog(items,term,'',type,state).filter(x=>!group||x.collection.toLowerCase()===group.toLowerCase())
 const hasFilter=!!(state||type||term)
 return <>
  <div className="page-title">
    <div><h1>{group||'Inventory'}</h1><p role="status">{count(found.length)}{hasFilter?' matching your filters':''}</p></div>
    <div className="row">
      {fitsCollection('Computer',group)&&<button className="secondary" disabled={!items.some(d=>!d.parentId&&!d.details.listedOn&&d.details.quantity===1)} onClick={build}><Boxes/>Create system</button>}
      <button className="icon" aria-label="Refresh inventory" onClick={refresh}><RefreshCw/></button>
      <button className="icon" aria-label="Export matching items" title="Export JSON" disabled={!found.length} onClick={()=>download(found)}><Download/></button>
    </div>
  </div>
  <div className="filters">
    <select aria-label="Filter collection" value={group} onChange={e=>{kind('');filter('');view(e.target.value)}}>
      <option value="">All collections</option>{options(groupsOf(items))}</select>
    <select aria-label="Filter type" value={type} onChange={e=>kind(e.target.value)}>
      <option value="">All types</option>{options(items.filter(d=>!group||d.collection.toLowerCase()===group.toLowerCase()).map(d=>d.itemType))}</select>
    <select aria-label="Filter status" value={state} onChange={e=>filter(e.target.value)}>
      <option value="">All statuses</option>{options(['Needs review',...(!isComponent(group)?['Listed for sale']:[]),...(!group||isComponent(group)?['Out of stock']:[]),
        'Loose','Installed','Assemblies',...(isComponent(group)?[]:conditions)])}</select>
    {hasFilter&&<button onClick={()=>{kind('');filter('');clear()}}>Clear filters</button>}
  </div>
  {!found.length?<div className="nothing sheet">
   <Layers/><h2>{hasFilter?'No matching items':group?'No items in '+group+' yet':'Your inventory is empty'}</h2>
   {hasFilter?<button onClick={()=>{kind('');filter('');clear();view('')}}>Show all items</button>:
     <button className="primary" onClick={()=>add(group)}><Plus/>Add first item</button>}
  </div>:<section className="box list">
    {found.map(d=><button key={d.id} onClick={()=>open(d)}>
      {d.photos[0]?<img loading="lazy" src={d.photos[0]} alt=""/>:<span className="missing"><Artwork name={d.collection}/></span>}
      <span><b>{nameOf(d)} · {d.id}</b>
        <small>{[d.collection,d.itemType,!isComponent(d.collection)&&d.details.condition,whereabouts(d,items)].filter(Boolean).join(' · ')}</small>
        {(d.details.reviewReason||d.details.listedOn)&&<small className="item-flags">
          {d.details.reviewReason&&<strong>Needs review</strong>}{d.details.listedOn&&<strong>Listed for sale</strong>}
        </small>}
        <small>{countPhotos(d)}{d.details.quantity!==1||isComponent(d.collection)?' · Qty '+d.details.quantity:''}{d.notes&&' · '+d.notes.slice(0,55)}</small>
      </span><ChevronRight/>
    </button>)}
  </section>}
 </>
}
const countPhotos=(d:Item)=>d.photos.length+' photo'+(d.photos.length===1?'':'s')
