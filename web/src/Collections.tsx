import {specValues} from './boardValues'
import {thumbnail} from './media'
import type {BrowseProps} from './navigation'
import {useEffect,useState,useRef} from 'react'
import {LayoutGrid,List,ChevronRight,ChevronLeft,Plus,ArrowUpRight,Box,Download,RefreshCw,Boxes,Layers} from 'lucide-react'
import {choices,useOptions} from './Choice'
import {attributes,type Item,isComponent,nameOf,download,filterCatalog,whereabouts} from './catalog'
import {availablePart,collections,groupsOf,fitsCollection} from './groups'

export type Show={items:Item[];open:(d:Item)=>void;add:(group:string)=>void;view:(group:string)=>void}
const count=(n:number)=>n+' item'+(n===1?'':'s')
const options=(a:string[])=>[...new Set(a.filter(Boolean))].sort().map(v=><option key={v}>{v}</option>)
// The first row is collection art. Later rows in the 6 × 6 sprite are item defaults.
const sprites:[string,number][]=[
 ['Motherboard',8],['CPU',9],['Memory',10],['Video card',11],['Sound card',12],['Network card',13],
 ['Controller',14],['Power supply',15],['Floppy drive',16],['Hard drive',17],['Optical drive',18],
 ['Monitor',19],['Keyboard',20],['Mouse',21],['Game',22],['Game cartridge',22],['Game disc',23],
 ['Game controller',24],['Console accessory',25],['IC',26],['Resistor',27],['Capacitor',28],
 ['Transistor',29],['Diode',30],['Connector',31],['Printed circuit board',32],['Software',33],
 ['Drive',34],['Peripheral',35],['Console',4],['Game console',4]
]
const typeIcons=new Map(sprites.map(([name,slot])=>[name.toLowerCase(),slot]))

function Artwork({name,itemType=''}:{name:string;itemType?:string}){
 const group=collections.findIndex(c=>c.toLowerCase()===name.trim().toLowerCase())
 const kind=itemType.trim().toLowerCase()
 const laptop=collections[group]==='Apple'?7:6
 const index=kind==='laptop'?laptop:typeIcons.get(kind)??group
 if(index<0)return <Box aria-hidden="true"/>
 const x=index%6*20
 const y=Math.floor(index/6)*20
 return <span className="art" style={{backgroundPosition:x+'% '+y+'%'}} aria-hidden="true"/>
}

export function Thumbnail({item}:{item:Item}){
 const first=item.photos[0]
 const src=first&&(item.thumbnail??thumbnail(first))
 const [failed,fail]=useState('')
 if(src&&failed!==src)return <img src={src} alt="" loading="lazy" onError={()=>fail(src)}/>
 return <span className="missing"><Artwork name={item.collection} itemType={item.itemType}/></span>
}

export function ItemCard({item,open}:{item:Item;open:(d:Item)=>void}){
 const label=nameOf(item)
 return <button className="item-card" onClick={()=>open(item)}>
   <div className={'item-image color-'+collections.indexOf(item.collection)}>
    <Thumbnail item={item}/>
   </div>
   <span className="caption"><b>{label}</b><small>{item.itemType||item.collection}{isComponent(item.collection)&&' · Qty '+item.details.quantity}</small></span>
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

const normalize=(v:string)=>v.trim().toLowerCase()

// Start from the whole type so changing one filter never hides the other choices.
function properties(items:Item[],type:string,selected:Record<string,string>){
 const fields=new Map<string,{label:string;values:string[]}>()
 function add(label:string,value:string){
   const id=normalize(label)
   if(!id||!value.trim())return
   if(!fields.has(id))fields.set(id,{label:label.trim(),values:[]})
   fields.get(id)!.values.push(value)
 }
 for(const d of items){
   for(const [field,value] of Object.entries(d.details.specs))for(const option of specValues(d.itemType,field,value))add(field,option)
 }
 for(const [label,value] of Object.entries(selected))add(label,value)
 const order=attributes[type]??[]
 return [...fields.values()].map(f=>({...f,values:choices(f.values)})).sort((a,b)=>{
   const rank=(label:string)=>order.indexOf(label)<0?order.length:order.indexOf(label)
   return rank(a.label)-rank(b.label)||a.label.localeCompare(b.label)
 })
}

export function PhotoFilter({filters,changeFilters}:BrowseProps){
 return <label className="tick photo-filter"><input type="checkbox" checked={filters.noPhoto}
   onChange={e=>changeFilters({noPhoto:e.target.checked})}/>No photo</label>
}

export function matchesPhoto(item:Item,missing:boolean){
 return !missing||item.photos.length===0
}

export function matchesSpecs(item:Item,selected:Record<string,string>){

 return Object.entries(selected).every(([label,value])=>Object.entries(item.details.specs).some(
   ([key,stored])=>normalize(label)===normalize(key)&&specValues(item.itemType,key,stored).some(option=>normalize(value)===normalize(option))))
}

export function useInventoryLayout(){
 const [grid,setGrid]=useState(()=>{try{return localStorage.getItem('inventory-layout')==='grid'}catch{return false}})
 function layout(grid:boolean){
   setGrid(grid)
   try{localStorage.setItem('inventory-layout',grid?'grid':'list')}catch{/* Storage can be disabled. */}
 }
 return {grid,layout}
}

export function InventoryFilters({items,grid,layout,filters,changeFilters,clear,collection,status}:BrowseProps&{
 items:Item[];grid:boolean;layout:(grid:boolean)=>void;clear?:()=>void;collection?:React.ReactNode;status?:React.ReactNode
}){
 const {type,specs}=filters
 const [expanded,expand]=useState(false)
 const kind=(type:string)=>{expand(false);changeFilters({type,specs:{}})}
 const fields=type?properties(items.filter(d=>d.itemType===type),type,specs):[]
 function selectSpec(label:string,value:string){
   const next={...specs}
   if(value)next[label]=value
   else delete next[label]
   changeFilters({specs:next})
 }
 return <>
  <div className="filters">
    <div className="view-switch" role="group" aria-label="Inventory layout">
      <button title="List view" aria-label="List view" aria-pressed={!grid} onClick={()=>layout(false)}><List/></button>
      <button title="Grid view" aria-label="Grid view" aria-pressed={grid} onClick={()=>layout(true)}><LayoutGrid/></button>
    </div>
    {collection}
    <select aria-label="Filter type" value={type} onChange={e=>kind(e.target.value)}>
      <option value="">All types</option>{options(items.map(d=>d.itemType))}</select>
    {status}
    <PhotoFilter filters={filters} changeFilters={changeFilters}/>
    {clear&&<button onClick={clear}>Clear filters</button>}
  </div>
  {fields.length>0&&<div className="spec-filters" role="group" aria-label={type+' filters'}>
    {fields.map(({label,values},i)=> (expanded||i<3||specs[label])&&<label key={label}>{label}
      <select value={specs[label]??''} onChange={e=>selectSpec(label,e.target.value)}>
        <option value="">Any</option>{values.map(v=><option key={v}>{v}</option>)}
      </select>
    </label>)}
    {fields.length>3&&<button className="link" aria-expanded={expanded} onClick={()=>expand(!expanded)}>{expanded?'Fewer filters':'More filters'}</button>}
  </div>}
 </>
}

export function InventoryList({items,open,add,view,group,term,clear,refresh,build,filters,changeFilters}:Show&BrowseProps&{
 group:string;term:string;clear:()=>void;refresh:()=>void;build:()=>void
}){
 const conditions=useOptions()('condition')
 const {type,status:state,specs}=filters
 const {grid,layout}=useInventoryLayout()
 const kind=(type:string)=>changeFilters({type,specs:{}})
 const filter=(status:string)=>changeFilters({status})
 const inGroup=(d:Item)=>!group||normalize(d.collection)===normalize(group)
 const found=filterCatalog(items,term,'',type,state).filter(d=>inGroup(d)&&matchesPhoto(d,filters.noPhoto)&&matchesSpecs(d,specs))
 const hasFilter=!!(state||type||term||filters.noPhoto)
 return <>
  <div className="page-title">
    <div><h1>{group||'Inventory'}</h1><p role="status">{count(found.length)}{hasFilter?' matching your filters':''}</p></div>
    <div className="row">
      {fitsCollection('Computer',group)&&<button className="secondary" disabled={!items.some(d=>availablePart(group||'PC',d))} onClick={build}><Boxes/>Create system</button>}
      <button className="icon" aria-label="Refresh inventory" onClick={refresh}><RefreshCw/></button>
      <button className="icon" aria-label="Export matching items" title="Export JSON" disabled={!found.length} onClick={()=>download(found)}><Download/></button>
    </div>
  </div>
  <InventoryFilters items={items.filter(inGroup)} grid={grid} layout={layout} filters={filters} changeFilters={changeFilters}
    clear={hasFilter?()=>{changeFilters({type:'',status:'',specs:{},noPhoto:false});clear()}:undefined}
    collection={<select aria-label="Filter collection" value={group} onChange={e=>{kind('');filter('');view(e.target.value)}}>
      <option value="">All collections</option>{options(groupsOf(items))}</select>}
    status={<select aria-label="Filter status" value={state} onChange={e=>filter(e.target.value)}>
      <option value="">All statuses</option>{options(['Needs review',...(!isComponent(group)?['Listed for sale']:[]),...(!group||isComponent(group)?['Out of stock']:[]),
        'Loose','Installed','Assemblies',...(isComponent(group)?[]:conditions)])}</select>}/>
  {!found.length?<div className="nothing sheet">
   <Layers/><h2>{hasFilter?'No matching items':group?'No items in '+group+' yet':'Your inventory is empty'}</h2>
   {hasFilter?<button onClick={()=>{changeFilters({type:'',status:'',specs:{},noPhoto:false});clear();view('')}}>Show all items</button>:
     <button className="primary" onClick={()=>add(group)}><Plus/>Add first item</button>}
  </div>:grid?<section className="inventory-grid">
    {found.map(d=><ItemCard key={d.id} item={d} open={open}/>)}
  </section>:<section className="box list">
    {found.map(d=><button key={d.id} onClick={()=>open(d)}>
      <Thumbnail item={d}/>
      <span><b>{nameOf(d)}</b>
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
